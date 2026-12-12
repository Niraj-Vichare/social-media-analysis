"""DLQ replay core: validation, stage filter, dry-run, limit, key extraction."""
from __future__ import annotations

import json

import pytest

from conftest import FIXTURES
from dlq_replay.core import DRY_RUN, INVALID, REPLAYED, SKIPPED, ReplayOptions, Replayer, parse_dlq_value, replay_key, run

RAW = (FIXTURES / "raw.valid.csv-source.json").read_text(encoding="utf-8").strip()


def dlq(stage="validate", payload=RAW, topic="comments.raw"):
    base = json.loads((FIXTURES / "dlq.valid.json").read_text(encoding="utf-8"))
    base.update(stage=stage, payload=payload, source_topic=topic)
    return json.dumps(base).encode("utf-8")


def make(options=ReplayOptions()):
    published = []
    return Replayer(lambda topic, key, value: published.append((topic, key, value)), options), published


def test_replays_payload_unchanged_to_source_topic_with_comment_id_key():
    replayer, published = make()
    assert replayer.handle(dlq()) == REPLAYED
    assert published == [("comments.raw", "17841400455970147", RAW)]


def test_unparseable_payload_replayed_without_key():
    replayer, published = make()
    replayer.handle(dlq(stage="parse", payload="{not json"))
    assert published == [("comments.raw", None, "{not json")]


@pytest.mark.parametrize("value", [b"{oops", b"[]", json.dumps({"schema_version": 1}).encode(),
                                   dlq(topic="elsewhere"), dlq(stage="weird")])
def test_invalid_dlq_records_are_never_replayed(value):
    replayer, published = make()
    assert replayer.handle(value) == INVALID and not published


def test_stage_filter_dry_run_and_limit():
    values = [dlq("parse"), dlq("validate"), dlq("validate"), dlq("enrich"), dlq("validate")]
    replayer, published = make(ReplayOptions(dry_run=True, stages=frozenset({"validate"})))
    stats = run(values, replayer)
    assert not published and stats.would_replay == 3 and stats.skipped == 2

    replayer, published = make(ReplayOptions(limit=2, stages=frozenset({"validate"})))
    pulled = []
    stats = run((pulled.append(v) or v for v in values), replayer)
    assert len(published) == 2 and stats.replayed == 2
    assert len(pulled) == 3  # stops right after the 2nd replay: no message pulled without being handled


def test_parse_and_key_helpers():
    assert parse_dlq_value(dlq()).stage == "validate"
    assert replay_key('{"comment_id": 5}') is None and replay_key("[]") is None
    assert SKIPPED and DRY_RUN
