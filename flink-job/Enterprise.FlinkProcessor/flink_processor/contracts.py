"""Kafka contracts v1 for the Python side (mirror of contracts/kafka/*.schema.json and Enterprise.Shared/Contracts).

Responsibilities
----------------
* :func:`parse_raw_comment` turns one ``comments.raw`` message into a :class:`RawCommentV1` or raises a
  :class:`ContractError` whose ``stage`` is ``"parse"`` (not a JSON object) or ``"validate"``
  (schema violation). Both are permanent failures: the caller dead-letters the record.
* :func:`build_enriched` produces the ``comments.enriched`` v1 dict: every raw field passed through
  unchanged plus the enrichment fields; :func:`validate_enriched` re-checks it before emission so a
  non-contract record can never reach ``comments.enriched``.
* :func:`build_dlq_message` produces the ``comments.dlq`` v1 dict.

Validation is the intersection of the JSON Schema and the C# validator, so anything accepted here is
accepted by both: e.g. string lengths are checked in code points (JSON Schema) *and* UTF-16 units
(C# ``string.Length``); ``creator_id`` must fit a C# ``int``; timestamps must carry a zero UTC offset.
Error messages name fields and rules only. They never contain field values (PII-safe for logs/DLQ).
"""
from __future__ import annotations

import json
import re
from dataclasses import dataclass, field
from datetime import datetime, timezone
from typing import Any, Iterable, Mapping

SCHEMA_VERSION = 1
SOURCES = ("webhook", "csv")
DEGRADABLE_SERVICES = ("spam", "language", "content")
DLQ_STAGES = ("parse", "validate", "enrich", "persist")
DLQ_SOURCE_TOPICS = ("comments.raw", "comments.enriched")
DLQ_MAX_ERROR_MESSAGE = 500
DLQ_MAX_ERROR_TYPE = 200
INT32_MAX = 2**31 - 1

RAW_FIELDS = (
    "schema_version", "event_id", "source", "comment_id", "post_id", "creator_id", "user_id",
    "username", "text", "parent_comment_id", "created_at", "ingested_at",
)
ENRICHMENT_FIELDS = (
    "is_spam", "spam_score", "triggered_signals", "signal_scores", "language", "language_confidence",
    "content_label", "content_confidence", "content_tier", "degraded_services", "enriched_at", "processing_ms",
)
DLQ_FIELDS = (
    "schema_version", "failed_at", "stage", "error_type", "error_message", "source_topic",
    "source_partition", "source_offset", "attempts", "payload",
)

_ID = re.compile(r"[0-9A-Za-z_-]{1,64}")
_UUID = re.compile(r"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}")
_EMPTY_UUID = "00000000-0000-0000-0000-000000000000"
_RFC3339 = re.compile(
    r"(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,9}))?(Z|[+-]\d{2}:\d{2})"
)


class ContractError(Exception):
    """A message that can never be processed successfully. ``stage`` is the DLQ stage."""

    stage = "validate"


class ContractParseError(ContractError):
    """The payload is not a JSON object (DLQ stage ``parse``)."""

    stage = "parse"


class ContractValidationError(ContractError):
    """The payload is JSON but violates comments.raw v1 (DLQ stage ``validate``)."""

    stage = "validate"

    def __init__(self, errors: list[str]):
        self.errors = errors
        super().__init__("Invalid RawCommentV1: " + "; ".join(errors))


@dataclass(frozen=True)
class RawCommentV1:
    """A validated ``comments.raw`` v1 message. Timestamps keep their original string form for pass-through."""

    schema_version: int
    event_id: str
    source: str
    comment_id: str
    post_id: str
    creator_id: int
    user_id: str
    username: str
    text: str
    parent_comment_id: str | None
    created_at: str
    ingested_at: str

    def to_dict(self) -> dict[str, Any]:
        """Return the raw fields in contract order (values unchanged)."""
        return {name: getattr(self, name) for name in RAW_FIELDS}


@dataclass(frozen=True)
class SpamResult:
    """Spam service verdict (``signal_scores`` values in [0, 1])."""

    is_spam: bool
    spam_score: float
    triggered_signals: tuple[str, ...] = ()
    signal_scores: Mapping[str, float] = field(default_factory=dict)


@dataclass(frozen=True)
class LanguageResult:
    """Language service verdict (ISO-639-1 code or ``"unknown"``)."""

    language: str
    confidence: float


@dataclass(frozen=True)
class ContentResult:
    """Content classifier verdict and the tier that produced it."""

    label: str
    confidence: float
    tier: str


# Neutral defaults used when a service is degraded (TARGET_SPEC §4). They match the C# defaults in
# EnrichedCommentV1 and contracts/fixtures/enriched.valid.degraded.json.
NEUTRAL_SPAM = SpamResult(is_spam=False, spam_score=0.0)
NEUTRAL_LANGUAGE = LanguageResult(language="unknown", confidence=0.0)
NEUTRAL_CONTENT = ContentResult(label="unknown", confidence=0.0, tier="none")


# ── helpers ──────────────────────────────────────────────────────────────────

def _is_int(value: Any) -> bool:
    return isinstance(value, int) and not isinstance(value, bool)


def _is_number(value: Any) -> bool:
    return (isinstance(value, (int, float)) and not isinstance(value, bool)) and value == value \
        and value not in (float("inf"), float("-inf"))


def _utf16_len(value: str) -> int:
    return len(value.encode("utf-16-le", "surrogatepass")) // 2


def _is_encodable(value: str) -> bool:
    """False for lone surrogates (valid in JSON escapes, but not encodable as UTF-8 on the way out)."""
    try:
        value.encode("utf-8")
    except UnicodeEncodeError:
        return False
    return True


def _check_str(errors: list[str], name: str, value: Any, min_len: int, max_len: int) -> None:
    if not isinstance(value, str):
        errors.append(f"{name} must be a string")
    elif not _is_encodable(value):
        errors.append(f"{name} contains invalid unicode")
    elif not (min_len <= len(value) <= max_len and min_len <= _utf16_len(value) <= max_len):
        errors.append(f"{name} length must be {min_len}..{max_len}")


def _check_id(errors: list[str], name: str, value: Any) -> None:
    if not isinstance(value, str):
        errors.append(f"{name} must be a string")
    elif not _ID.fullmatch(value):
        errors.append(f"{name} must match ^[0-9A-Za-z_-]{{1,64}}$")


def parse_utc_timestamp(value: str) -> datetime | None:
    """Parse an RFC 3339 timestamp with a zero UTC offset (``Z`` or ``+00:00``); ``None`` if invalid.

    Accepts up to 9 fractional digits (System.Text.Json writes 7). Uppercase ``T``/``Z`` only (the
    intersection of RFC 3339 and the .NET ISO-8601 reader). Works on Python 3.10, whose
    ``datetime.fromisoformat`` does not accept ``Z``.
    """
    match = _RFC3339.fullmatch(value)
    if not match:
        return None
    year, month, day, hour, minute, second, fraction, offset = match.groups()
    if offset not in ("Z", "+00:00", "-00:00"):
        return None
    micros = int((fraction or "0")[:6].ljust(6, "0"))
    try:
        return datetime(int(year), int(month), int(day), int(hour), int(minute), int(second), micros,
                        tzinfo=timezone.utc)
    except ValueError:
        return None


def _check_timestamp(errors: list[str], name: str, value: Any) -> None:
    if not isinstance(value, str):
        errors.append(f"{name} must be a string")
    elif parse_utc_timestamp(value) is None:
        errors.append(f"{name} must be an ISO-8601 UTC date-time")


def format_utc(moment: datetime) -> str:
    """Format as ``YYYY-MM-DDTHH:MM:SS.mmmZ`` (contract timestamp form)."""
    utc = moment.astimezone(timezone.utc)
    return utc.strftime("%Y-%m-%dT%H:%M:%S.") + f"{utc.microsecond // 1000:03d}Z"


def _reject_constant(name: str) -> Any:
    raise ValueError(f"non-standard JSON constant {name}")


# ── raw v1 ───────────────────────────────────────────────────────────────────

def validate_raw_dict(payload: Mapping[str, Any]) -> list[str]:
    """Return every comments.raw v1 violation in ``payload`` (empty list = valid)."""
    errors: list[str] = []
    missing = [name for name in RAW_FIELDS if name not in payload]
    if missing:
        errors.append("missing required field(s): " + ", ".join(missing))
    unexpected = len([k for k in payload if k not in RAW_FIELDS])
    if unexpected:
        errors.append(f"{unexpected} unexpected field(s)")

    if "schema_version" in payload and not (_is_int(payload["schema_version"]) and payload["schema_version"] == SCHEMA_VERSION):
        errors.append(f"schema_version must be {SCHEMA_VERSION}")
    if "event_id" in payload:
        event_id = payload["event_id"]
        if not (isinstance(event_id, str) and _UUID.fullmatch(event_id)) or event_id == _EMPTY_UUID:
            errors.append("event_id must be a non-empty UUID")
    if "source" in payload and payload["source"] not in SOURCES:
        errors.append("source must be webhook|csv")
    if "comment_id" in payload:
        _check_id(errors, "comment_id", payload["comment_id"])
    if "post_id" in payload:
        _check_id(errors, "post_id", payload["post_id"])
    if "creator_id" in payload:
        creator_id = payload["creator_id"]
        if not (_is_int(creator_id) and 1 <= creator_id <= INT32_MAX):
            errors.append("creator_id must be an integer in 1..2147483647")
    if "user_id" in payload:
        _check_str(errors, "user_id", payload["user_id"], 1, 64)
    if "username" in payload:
        _check_str(errors, "username", payload["username"], 1, 100)
    if "text" in payload:
        _check_str(errors, "text", payload["text"], 0, 5000)
    if "parent_comment_id" in payload and payload["parent_comment_id"] is not None:
        _check_str(errors, "parent_comment_id", payload["parent_comment_id"], 0, 64)
    for name in ("created_at", "ingested_at"):
        if name in payload:
            _check_timestamp(errors, name, payload[name])
    return errors


def parse_raw_comment(raw: str | bytes | None) -> RawCommentV1:
    """Parse and strictly validate one ``comments.raw`` v1 message.

    Raises:
        ContractParseError: not valid JSON / not a JSON object.
        ContractValidationError: JSON object that violates the v1 contract (numeric ids, wrong
            ``schema_version``, missing or unexpected fields, non-UTC timestamps, ...).
    """
    if raw is None:
        raise ContractParseError("Empty payload")
    try:
        payload = json.loads(raw, parse_constant=_reject_constant)
    except (ValueError, UnicodeDecodeError) as exc:
        position = getattr(exc, "pos", None)
        suffix = f" at char {position}" if position is not None else ""
        raise ContractParseError(f"Invalid JSON payload{suffix}") from None
    if not isinstance(payload, dict):
        raise ContractParseError("Payload must be a JSON object")
    errors = validate_raw_dict(payload)
    if errors:
        raise ContractValidationError(errors)
    return RawCommentV1(**{name: payload[name] for name in RAW_FIELDS})


# ── enriched v1 ──────────────────────────────────────────────────────────────

def _unit(value: float) -> float:
    """Round float32 noise away (CT-09) and clamp to [0, 1]."""
    return min(1.0, max(0.0, round(float(value), 6)))


def build_enriched(
    raw: RawCommentV1,
    spam: SpamResult,
    language: LanguageResult,
    content: ContentResult,
    degraded_services: Iterable[str],
    enriched_at: datetime,
    processing_ms: float,
) -> dict[str, Any]:
    """Build a ``comments.enriched`` v1 dict: all raw fields unchanged plus enrichment fields.

    ``degraded_services`` is de-duplicated and emitted in canonical order (spam, language, content).
    """
    degraded = set(degraded_services)
    unknown = degraded.difference(DEGRADABLE_SERVICES)
    if unknown:
        raise ValueError("degraded_services contains an unknown service")
    message = raw.to_dict()
    message.update(
        is_spam=bool(spam.is_spam),
        spam_score=_unit(spam.spam_score),
        triggered_signals=[str(s) for s in spam.triggered_signals],
        signal_scores={str(k): _unit(v) for k, v in spam.signal_scores.items()},
        language=language.language,
        language_confidence=_unit(language.confidence),
        content_label=content.label,
        content_confidence=_unit(content.confidence),
        content_tier=content.tier,
        degraded_services=[s for s in DEGRADABLE_SERVICES if s in degraded],
        enriched_at=format_utc(enriched_at),
        processing_ms=round(max(0.0, float(processing_ms)), 3),
    )
    return message


def validate_enriched(message: Mapping[str, Any]) -> list[str]:
    """Return every comments.enriched v1 violation (raw rules + enrichment rules); empty list = valid."""
    raw_part = {k: v for k, v in message.items() if k in RAW_FIELDS}
    errors = validate_raw_dict(raw_part)
    expected = set(RAW_FIELDS) | set(ENRICHMENT_FIELDS)
    missing = [name for name in ENRICHMENT_FIELDS if name not in message]
    if missing:
        errors.append("missing required field(s): " + ", ".join(missing))
        return errors
    if any(k not in expected for k in message):
        errors.append("unexpected field(s)")
    if not isinstance(message["is_spam"], bool):
        errors.append("is_spam must be a boolean")
    for name in ("spam_score", "language_confidence", "content_confidence"):
        if not (_is_number(message[name]) and 0 <= message[name] <= 1):
            errors.append(f"{name} must be within [0,1]")
    signals = message["triggered_signals"]
    if not (isinstance(signals, list) and all(isinstance(s, str) for s in signals)):
        errors.append("triggered_signals must be an array of strings")
    scores = message["signal_scores"]
    if not (isinstance(scores, dict) and all(isinstance(k, str) and _is_number(v) and 0 <= v <= 1
                                             for k, v in scores.items())):
        errors.append("signal_scores values must be within [0,1]")
    _check_str(errors, "language", message["language"], 1, 16)
    _check_str(errors, "content_label", message["content_label"], 1, 64)
    _check_str(errors, "content_tier", message["content_tier"], 1, 32)
    degraded = message["degraded_services"]
    if not (isinstance(degraded, list) and all(d in DEGRADABLE_SERVICES for d in degraded)
            and len(set(degraded)) == len(degraded)):
        errors.append("degraded_services must be unique values of spam|language|content")
    _check_timestamp(errors, "enriched_at", message["enriched_at"])
    if not (_is_number(message["processing_ms"]) and message["processing_ms"] >= 0):
        errors.append("processing_ms must be >= 0")
    return errors


def to_json(message: Mapping[str, Any]) -> str:
    """Serialize a contract message: compact UTF-8 JSON, NaN/Infinity rejected (CT-09)."""
    return json.dumps(message, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


# ── dlq v1 ───────────────────────────────────────────────────────────────────

def safe_error_message(error: BaseException) -> str:
    """PII-safe, length-bounded error text.

    Only :class:`ContractError` messages are produced by this code base from field *names*; any other
    exception text may echo user data, so it is replaced by a generic message.
    """
    if isinstance(error, ContractError):
        text = str(error)
    else:
        text = f"Unexpected {type(error).__name__} during processing"
    return text[:DLQ_MAX_ERROR_MESSAGE]


def build_dlq_message(
    stage: str,
    error: BaseException,
    payload: str,
    source_topic: str,
    failed_at: datetime,
    attempts: int = 1,
    source_partition: int | None = None,
    source_offset: int | None = None,
) -> dict[str, Any]:
    """Build a ``comments.dlq`` v1 dict. ``payload`` is the original message, unchanged, for replay."""
    if stage not in DLQ_STAGES:
        raise ValueError("invalid DLQ stage")
    if source_topic not in DLQ_SOURCE_TOPICS:
        raise ValueError("invalid DLQ source_topic")
    return {
        "schema_version": SCHEMA_VERSION,
        "failed_at": format_utc(failed_at),
        "stage": stage,
        "error_type": type(error).__name__[:DLQ_MAX_ERROR_TYPE],
        "error_message": safe_error_message(error),
        "source_topic": source_topic,
        "source_partition": source_partition,
        "source_offset": source_offset,
        "attempts": max(1, int(attempts)),
        "payload": payload,
    }


def validate_dlq(message: Mapping[str, Any]) -> list[str]:
    """Return every comments.dlq v1 violation; empty list = valid."""
    errors: list[str] = []
    missing = [name for name in DLQ_FIELDS if name not in message]
    if missing:
        return ["missing required field(s): " + ", ".join(missing)]
    if any(k not in DLQ_FIELDS for k in message):
        errors.append("unexpected field(s)")
    if not (_is_int(message["schema_version"]) and message["schema_version"] == SCHEMA_VERSION):
        errors.append("schema_version must be 1")
    _check_timestamp(errors, "failed_at", message["failed_at"])
    if message["stage"] not in DLQ_STAGES:
        errors.append("stage invalid")
    _check_str(errors, "error_type", message["error_type"], 0, DLQ_MAX_ERROR_TYPE)
    _check_str(errors, "error_message", message["error_message"], 0, DLQ_MAX_ERROR_MESSAGE)
    if message["source_topic"] not in DLQ_SOURCE_TOPICS:
        errors.append("source_topic invalid")
    for name in ("source_partition", "source_offset"):
        if message[name] is not None and not _is_int(message[name]):
            errors.append(f"{name} must be an integer or null")
    if not (_is_int(message["attempts"]) and message["attempts"] >= 1):
        errors.append("attempts must be >= 1")
    if not isinstance(message["payload"], str):
        errors.append("payload must be a string")
    return errors


def utc_now() -> datetime:
    """Current time as an aware UTC datetime (single seam for tests)."""
    return datetime.now(timezone.utc)


__all__ = [
    "ContentResult", "ContractError", "ContractParseError", "ContractValidationError", "LanguageResult",
    "NEUTRAL_CONTENT", "NEUTRAL_LANGUAGE", "NEUTRAL_SPAM", "RawCommentV1", "SpamResult", "build_dlq_message",
    "build_enriched", "format_utc", "parse_raw_comment", "parse_utc_timestamp", "safe_error_message",
    "to_json", "utc_now", "validate_dlq", "validate_enriched", "validate_raw_dict",
]
