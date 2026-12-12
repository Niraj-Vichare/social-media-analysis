"""DLQ replay core (no Kafka dependency; unit-testable).

A ``comments.dlq`` v1 record carries the original message in ``payload`` and its origin in
``source_topic``. Replay re-publishes ``payload`` unchanged to ``source_topic`` with key = the payload's
``comment_id`` when it can be read (otherwise no key). Consumers are idempotent (ADR-0005), so replaying
a record that was already processed is harmless. Records that are not valid DLQ v1 are never replayed.
Nothing here logs or prints payloads (they contain comment text).
"""
from __future__ import annotations

import json
from dataclasses import dataclass, field
from typing import Callable, Iterable, Optional

STAGES = frozenset({"parse", "validate", "enrich", "persist"})
SOURCE_TOPICS = frozenset({"comments.raw", "comments.enriched"})

REPLAYED = "replayed"
DRY_RUN = "dry_run"
SKIPPED = "skipped"
INVALID = "invalid"


class InvalidDlqRecord(ValueError):
    """The DLQ message is not a valid comments.dlq v1 record (message names the rule, never values)."""


@dataclass(frozen=True)
class DlqRecord:
    """The fields replay needs from a DLQ v1 message."""

    stage: str
    source_topic: str
    error_type: str
    payload: str


@dataclass(frozen=True)
class ReplayOptions:
    """``stages``: only replay these stages (None = all). ``limit``: max records to replay (None = no limit)."""

    dry_run: bool = False
    limit: Optional[int] = None
    stages: Optional[frozenset] = None


@dataclass
class ReplayStats:
    """Counters reported at the end of a run."""

    read: int = 0
    replayed: int = 0
    would_replay: int = 0
    skipped: int = 0
    invalid: int = 0
    by_stage: dict = field(default_factory=dict)


def parse_dlq_value(value: bytes | str) -> DlqRecord:
    """Validate the parts of comments.dlq v1 that replay relies on and return a :class:`DlqRecord`."""
    try:
        data = json.loads(value)
    except (ValueError, UnicodeDecodeError):
        raise InvalidDlqRecord("not valid JSON") from None
    if not isinstance(data, dict):
        raise InvalidDlqRecord("not a JSON object")
    if data.get("schema_version") != 1 or isinstance(data.get("schema_version"), bool):
        raise InvalidDlqRecord("schema_version must be 1")
    if data.get("stage") not in STAGES:
        raise InvalidDlqRecord("stage invalid")
    if data.get("source_topic") not in SOURCE_TOPICS:
        raise InvalidDlqRecord("source_topic invalid")
    if not isinstance(data.get("payload"), str):
        raise InvalidDlqRecord("payload must be a string")
    return DlqRecord(data["stage"], data["source_topic"], str(data.get("error_type", "")), data["payload"])


def replay_key(payload: str) -> Optional[str]:
    """Return the payload's ``comment_id`` (the topic's message key) if it is a JSON object with a string id."""
    try:
        data = json.loads(payload)
    except (ValueError, UnicodeDecodeError):
        return None
    comment_id = data.get("comment_id") if isinstance(data, dict) else None
    return comment_id if isinstance(comment_id, str) and comment_id else None


class Replayer:
    """Decides per DLQ message whether to replay it, and publishes through ``publish(topic, key, value)``."""

    def __init__(self, publish: Callable[[str, Optional[str], str], None], options: ReplayOptions):
        self._publish = publish
        self._options = options
        self.stats = ReplayStats()

    @property
    def limit_reached(self) -> bool:
        """True once ``limit`` records were replayed (or would have been, in dry-run)."""
        done = self.stats.would_replay if self._options.dry_run else self.stats.replayed
        return self._options.limit is not None and done >= self._options.limit

    def handle(self, value: bytes | str) -> str:
        """Process one DLQ message value; returns REPLAYED, DRY_RUN, SKIPPED or INVALID."""
        self.stats.read += 1
        try:
            record = parse_dlq_value(value)
        except InvalidDlqRecord:
            self.stats.invalid += 1
            return INVALID
        if self._options.stages is not None and record.stage not in self._options.stages:
            self.stats.skipped += 1
            return SKIPPED
        self.stats.by_stage[record.stage] = self.stats.by_stage.get(record.stage, 0) + 1
        if self._options.dry_run:
            self.stats.would_replay += 1
            return DRY_RUN
        self._publish(record.source_topic, replay_key(record.payload), record.payload)
        self.stats.replayed += 1
        return REPLAYED


def run(values: Iterable[bytes | str], replayer: Replayer) -> ReplayStats:
    """Feed DLQ values to ``replayer`` until the source is exhausted or the limit is reached.

    The limit is checked *after* each message so no message is pulled from the source without being
    handled (the CLI commits consumer positions; an unhandled pulled message would be skipped).
    """
    if replayer.limit_reached:
        return replayer.stats
    for value in values:
        replayer.handle(value)
        if replayer.limit_reached:
            break
    return replayer.stats
