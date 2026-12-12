"""Enricher routing: enriched output, degraded services, DLQ stages. Uses scripted gRPC stubs (no network)."""
from __future__ import annotations

import json
from datetime import datetime, timezone

import grpc
import pytest

from conftest import FIXTURES, assert_schema_valid
from fakes import (FakeClock, FakeRpcError, ScriptedMethod, content_response, language_response, make_enricher,
                   spam_response)
from flink_processor.contracts import RAW_FIELDS
from flink_processor.enricher import DLQ, ENRICHED

RAW_TEXT = (FIXTURES / "raw.valid.webhook-reply.json").read_text(encoding="utf-8").strip()
UNAVAILABLE = FakeRpcError(grpc.StatusCode.UNAVAILABLE)


def _enriched(record) -> dict:
    assert record.kind == ENRICHED
    message = json.loads(record.value)
    assert_schema_valid("comments.enriched", message)
    return message


@pytest.mark.parametrize("name", sorted(p.name for p in FIXTURES.glob("raw.valid.*.json")))
def test_healthy_services_produce_schema_valid_enriched_message(name):
    enricher, stubs = make_enricher()
    text = (FIXTURES / name).read_text(encoding="utf-8").strip()

    record = enricher.process(text)

    message = _enriched(record)
    assert record.key == message["comment_id"]
    assert {k: message[k] for k in RAW_FIELDS} == json.loads(text)
    assert message["degraded_services"] == []
    assert message["language"] == "en" and message["content_label"] == "Question / Curiosity"
    # ContentClient sends the contract creator_id (CT-08), not the author's user id
    assert stubs["content"].Classify.calls[0]["request"].creator_id == str(message["creator_id"])


def test_each_call_gets_configured_deadline_and_wait_for_ready():
    enricher, stubs = make_enricher(env={"SPAM_SERVICE_TIMEOUT_SECONDS": "1.5", "GRPC_WAIT_FOR_READY": "false"})
    enricher.process(RAW_TEXT)
    call = stubs["spam"].CheckComment.calls[0]
    assert call["timeout"] == 1.5 and call["wait_for_ready"] is False
    assert stubs["content"].Classify.calls[0]["timeout"] == 6.0


def test_spam_service_down_marks_spam_degraded_with_neutral_defaults():
    clock = FakeClock()
    spam = ScriptedMethod(UNAVAILABLE)
    enricher, _ = make_enricher(spam=spam, clock=clock)

    message = _enriched(enricher.process(RAW_TEXT))

    assert message["degraded_services"] == ["spam"]
    assert (message["is_spam"], message["spam_score"], message["triggered_signals"], message["signal_scores"]) == \
        (False, 0.0, [], {})
    assert message["language"] == "en"  # other services unaffected
    assert len(spam.calls) == 3          # bounded retries
    assert len(clock.sleeps) == 2


def test_all_services_down_degrades_all_three_without_exception():
    enricher, _ = make_enricher(spam=ScriptedMethod(UNAVAILABLE),
                                language=ScriptedMethod(FakeRpcError(grpc.StatusCode.DEADLINE_EXCEEDED)),
                                content=ScriptedMethod(FakeRpcError(grpc.StatusCode.INTERNAL)))
    message = _enriched(enricher.process(RAW_TEXT))
    assert message["degraded_services"] == ["spam", "language", "content"]
    assert (message["language"], message["content_label"], message["content_tier"]) == ("unknown", "unknown", "none")


def test_transient_failure_then_success_is_not_degraded():
    enricher, stubs = make_enricher(spam=ScriptedMethod(UNAVAILABLE, spam_response(0.9, True), repeat_last=False))
    message = _enriched(enricher.process(RAW_TEXT))
    assert message["degraded_services"] == [] and message["is_spam"] is True
    assert message["signal_scores"]["KeywordSignal"] == 0.9  # float32 noise rounded (CT-09)


@pytest.mark.parametrize("bad", [
    content_response(failed=True), content_response(label=""), content_response(label="x" * 65),
    content_response(tier=""), content_response(confidence=float("nan")),
])
def test_invalid_content_response_degrades_content(bad):
    enricher, _ = make_enricher(content=ScriptedMethod(bad))
    assert _enriched(enricher.process(RAW_TEXT))["degraded_services"] == ["content"]


def test_invalid_spam_or_language_response_degrades_that_service():
    enricher, _ = make_enricher(spam=ScriptedMethod(spam_response(float("inf"))),
                                language=ScriptedMethod(language_response("x" * 17)))
    assert _enriched(enricher.process(RAW_TEXT))["degraded_services"] == ["spam", "language"]


def test_empty_language_maps_to_unknown_without_degrading():
    enricher, _ = make_enricher(language=ScriptedMethod(language_response("", 0.0)))
    message = _enriched(enricher.process(RAW_TEXT))
    assert message["language"] == "unknown" and message["degraded_services"] == []


def test_invalid_argument_is_not_retried_and_degrades():
    spam = ScriptedMethod(FakeRpcError(grpc.StatusCode.INVALID_ARGUMENT))
    enricher, _ = make_enricher(spam=spam)
    assert _enriched(enricher.process(RAW_TEXT))["degraded_services"] == ["spam"]
    assert len(spam.calls) == 1


def test_client_bug_raising_from_future_degrades_only_that_service(monkeypatch):
    enricher, _ = make_enricher()
    language_client = enricher._clients[1]
    monkeypatch.setattr(language_client, "call", lambda raw, deadline: (_ for _ in ()).throw(RuntimeError("bug")))
    message = _enriched(enricher.process(RAW_TEXT))
    assert message["degraded_services"] == ["language"]


def test_open_circuit_skips_calls_for_following_records():
    spam = ScriptedMethod(FakeRpcError(grpc.StatusCode.INTERNAL))  # not retried: 1 call per record
    enricher, _ = make_enricher(spam=spam)
    for _ in range(5):
        enricher.process(RAW_TEXT)
    assert len(spam.calls) == 5
    message = _enriched(enricher.process(RAW_TEXT))
    assert len(spam.calls) == 5 and message["degraded_services"] == ["spam"]


@pytest.mark.parametrize("payload,stage", [
    ("{not json", "parse"),
    ((FIXTURES / "raw.invalid.numeric-id.json").read_text(encoding="utf-8").strip(), "validate"),
    (json.dumps({**json.loads(RAW_TEXT), "schema_version": 2}), "validate"),
])
def test_bad_records_go_to_dlq_never_to_enriched(payload, stage):
    enricher, stubs = make_enricher(now=lambda: datetime(2026, 12, 12, 10, 0, 2, tzinfo=timezone.utc))

    record = enricher.process(payload, partition=None, offset=None)

    assert record.kind == DLQ and record.key is None
    dlq = json.loads(record.value)
    assert_schema_valid("comments.dlq", dlq)
    assert dlq["stage"] == stage and dlq["payload"] == payload and dlq["source_topic"] == "comments.raw"
    assert dlq["attempts"] == 1 and dlq["failed_at"] == "2026-12-12T10:00:02.000Z"
    assert not stubs["spam"].CheckComment.calls  # no remote calls for poison records


def test_unexpected_enrichment_error_goes_to_dlq_stage_enrich_without_text(monkeypatch):
    enricher, _ = make_enricher()
    import flink_processor.enricher as module
    monkeypatch.setattr(module, "build_enriched", lambda *a, **k: (_ for _ in ()).throw(KeyError("WIN a FREE iPhone")))
    dlq = json.loads(enricher.process(RAW_TEXT).value)
    assert dlq["stage"] == "enrich" and "iPhone" not in dlq["error_message"]
    assert_schema_valid("comments.dlq", dlq)


def test_logs_never_contain_comment_text(caplog):
    caplog.set_level("DEBUG")
    enricher, _ = make_enricher(spam=ScriptedMethod(UNAVAILABLE))
    enricher.process(RAW_TEXT)
    enricher.process("{bad json with secret text")
    assert caplog.records
    for record in caplog.records:
        rendered = record.getMessage() + json.dumps(record.__dict__, default=str)
        assert "FREE iPhone" not in rendered and "secret text" not in rendered


def test_processing_ms_reflects_budgeted_time():
    clock = FakeClock()
    enricher, _ = make_enricher(spam=ScriptedMethod(UNAVAILABLE), clock=clock)
    message = _enriched(enricher.process(RAW_TEXT))
    assert message["processing_ms"] == pytest.approx(sum(clock.sleeps) * 1000, rel=1e-6)


def test_close_is_idempotent():
    enricher, _ = make_enricher()
    enricher.close()
    enricher.close()
