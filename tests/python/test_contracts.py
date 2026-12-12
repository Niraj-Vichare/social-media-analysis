"""Contract tests: the Python parser/validators against contracts/fixtures and the JSON Schemas."""
from __future__ import annotations

import json
from datetime import datetime, timezone

import pytest

from conftest import FIXTURES, assert_schema_valid
from flink_processor import contracts as c

RAW_VALID = sorted(p.name for p in FIXTURES.glob("raw.valid.*.json"))
RAW_INVALID = sorted(p.name for p in FIXTURES.glob("raw.invalid.*.json"))
ENRICHED_VALID = sorted(p.name for p in FIXTURES.glob("enriched.valid*.json"))


def _raw(**overrides):
    base = json.loads((FIXTURES / "raw.valid.csv-source.json").read_text(encoding="utf-8"))
    base.update(overrides)
    return base


def test_fixture_sets_are_present():
    assert RAW_VALID and RAW_INVALID and ENRICHED_VALID


@pytest.mark.parametrize("name", RAW_VALID)
def test_valid_raw_fixture_is_accepted(name, raw_fixture_text):
    text = raw_fixture_text(name)
    raw = c.parse_raw_comment(text)
    assert raw.to_dict() == json.loads(text)  # every field passes through unchanged


@pytest.mark.parametrize("name", RAW_INVALID)
def test_invalid_raw_fixture_is_rejected(name, raw_fixture_text):
    with pytest.raises(c.ContractValidationError):
        c.parse_raw_comment(raw_fixture_text(name))


@pytest.mark.parametrize("payload,stage", [
    ("{not json", "parse"), ("[1,2]", "parse"), ('"str"', "parse"), ("", "parse"),
    ('{"schema_version": NaN}', "parse"),
])
def test_unparseable_payload_is_a_parse_error(payload, stage):
    with pytest.raises(c.ContractError) as info:
        c.parse_raw_comment(payload)
    assert info.value.stage == stage


@pytest.mark.parametrize("overrides", [
    {"comment_id": 17841400455970147},          # numeric id (X-01/CT-02)
    {"post_id": "3.41E+16"},                     # scientific notation string
    {"comment_id": ""}, {"comment_id": "a" * 65}, {"comment_id": "bad id"}, {"comment_id": None},
    {"schema_version": 2}, {"schema_version": True}, {"schema_version": "1"},
    {"event_id": "not-a-uuid"}, {"event_id": "00000000-0000-0000-0000-000000000000"},
    {"source": "api"},
    {"creator_id": "1001"}, {"creator_id": 0}, {"creator_id": 2**31}, {"creator_id": True}, {"creator_id": 1001.0},
    {"user_id": ""}, {"user_id": 123}, {"username": ""}, {"username": "u" * 101},
    {"text": None}, {"text": "x" * 5001}, {"text": "😀" * 2501},  # 2501 code points but 5002 UTF-16 units (C# limit)
    {"text": "\ud800"},                                             # lone surrogate: cannot be emitted as UTF-8
    {"parent_comment_id": "p" * 65}, {"parent_comment_id": 5},
    {"created_at": "2024-01-15T08:23:11"}, {"created_at": "2024-01-15T08:23:11+05:30"},
    {"created_at": "2024-13-15T08:23:11Z"}, {"created_at": "2024-01-15t08:23:11z"}, {"ingested_at": "yesterday"}, {"ingested_at": 1700000000},
    {"unexpected": "field"},
])
def test_contract_violations_are_rejected(overrides):
    payload = _raw(**overrides)
    with pytest.raises(c.ContractValidationError) as info:
        c.parse_raw_comment(json.dumps(payload))
    assert info.value.stage == "validate"


def test_missing_field_is_rejected_and_named():
    payload = _raw()
    del payload["parent_comment_id"]
    with pytest.raises(c.ContractValidationError, match="parent_comment_id"):
        c.parse_raw_comment(json.dumps(payload))


def test_error_messages_never_contain_values():
    secret_text = "my private comment"
    payload = _raw(text=secret_text, username="", comment_id="x y")
    with pytest.raises(c.ContractValidationError) as info:
        c.parse_raw_comment(json.dumps(payload))
    assert secret_text not in str(info.value) and "x y" not in str(info.value)


@pytest.mark.parametrize("ts", [
    "2026-12-12T10:00:00Z", "2026-12-12T10:00:00.1234567+00:00", "2026-12-12T10:00:00.25Z", "2026-12-12T10:00:00-00:00",
])
def test_csharp_and_spec_timestamp_forms_are_accepted(ts):
    raw = c.parse_raw_comment(json.dumps(_raw(created_at=ts, ingested_at=ts)))
    assert raw.created_at == ts  # passed through verbatim


def test_text_at_exact_limits_is_accepted():
    c.parse_raw_comment(json.dumps(_raw(text="x" * 5000, parent_comment_id="p" * 64, username="u" * 100)))
    c.parse_raw_comment(json.dumps(_raw(text="😀" * 2500)))


@pytest.mark.parametrize("name", ENRICHED_VALID)
def test_enriched_fixtures_pass_python_validator(name, raw_fixture_text):
    assert c.validate_enriched(json.loads(raw_fixture_text(name))) == []


def test_build_enriched_matches_schema_and_passes_raw_through(raw_fixture_text):
    raw = c.parse_raw_comment(raw_fixture_text("raw.valid.webhook-reply.json"))
    message = c.build_enriched(
        raw,
        c.SpamResult(True, 0.8999999761581421, ("KeywordSignal",), {"KeywordSignal": 1.0000001}),
        c.LanguageResult("en", 0.97),
        c.ContentResult("Spam / Promotion", 0.5, "bert"),
        ["content", "spam", "content"],
        enriched_at=datetime(2026, 12, 12, 10, 0, 1, 250000, tzinfo=timezone.utc),
        processing_ms=12.34567,
    )
    assert_schema_valid("comments.enriched", message)
    assert c.validate_enriched(message) == []
    assert {k: message[k] for k in c.RAW_FIELDS} == json.loads(raw_fixture_text("raw.valid.webhook-reply.json"))
    assert list(message) == list(c.RAW_FIELDS) + list(c.ENRICHMENT_FIELDS)  # exactly the contract fields
    assert message["degraded_services"] == ["spam", "content"]
    assert message["spam_score"] == 0.9 and message["signal_scores"]["KeywordSignal"] == 1.0
    assert message["enriched_at"] == "2026-12-12T10:00:01.250Z"
    assert message["processing_ms"] == 12.346


def test_build_enriched_rejects_unknown_degraded_service(raw_fixture_text):
    raw = c.parse_raw_comment(raw_fixture_text("raw.valid.csv-source.json"))
    with pytest.raises(ValueError):
        c.build_enriched(raw, c.NEUTRAL_SPAM, c.NEUTRAL_LANGUAGE, c.NEUTRAL_CONTENT, ["db"],
                         datetime.now(timezone.utc), 1.0)


def test_to_json_rejects_nan():
    with pytest.raises(ValueError):
        c.to_json({"x": float("nan")})


def test_dlq_fixture_valid_and_builder_matches_schema(raw_fixture_text):
    assert c.validate_dlq(json.loads(raw_fixture_text("dlq.valid.json"))) == []
    error = c.ContractValidationError(["comment_id must be a string"])
    message = c.build_dlq_message("validate", error, '{"comment_id": 1}', "comments.raw",
                                  datetime(2026, 12, 12, tzinfo=timezone.utc), source_partition=None, source_offset=None)
    assert_schema_valid("comments.dlq", message)
    assert c.validate_dlq(message) == []


def test_dlq_message_hides_unexpected_exception_text_and_truncates():
    leaky = KeyError("user typed: my secret address")
    message = c.build_dlq_message("enrich", leaky, "{}", "comments.raw", datetime.now(timezone.utc))
    assert "secret" not in message["error_message"] and message["error_type"] == "KeyError"
    long_error = c.ContractValidationError(["x" * 900])
    assert len(c.build_dlq_message("validate", long_error, "{}", "comments.raw",
                                   datetime.now(timezone.utc))["error_message"]) == 500


@pytest.mark.parametrize("stage,topic", [("bogus", "comments.raw"), ("parse", "other.topic")])
def test_dlq_builder_rejects_values_outside_enums(stage, topic):
    with pytest.raises(ValueError):
        c.build_dlq_message(stage, ValueError(), "{}", topic, datetime.now(timezone.utc))
