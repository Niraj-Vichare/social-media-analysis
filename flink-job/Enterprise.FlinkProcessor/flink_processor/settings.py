"""Environment-driven configuration for the enrichment job.

Environment names follow TARGET_SPEC §10 and docker-compose. Every value has a safe
default so the job can start in local development; invalid values fail fast at startup
with ``ValueError`` (a misconfigured job must not run with silently wrong settings).
"""
from __future__ import annotations

import os
from dataclasses import dataclass, field
from typing import Mapping


@dataclass(frozen=True)
class RetrySettings:
    """Bounded retry policy for transient gRPC failures (TARGET_SPEC §6: 3 attempts, 200 ms base, x2, ±20 % jitter)."""

    max_attempts: int = 3
    base_delay_seconds: float = 0.2
    multiplier: float = 2.0
    jitter_ratio: float = 0.2
    max_delay_seconds: float = 2.0


@dataclass(frozen=True)
class CircuitBreakerSettings:
    """Per-client circuit breaker (TARGET_SPEC §6: open after 5 consecutive failures, half-open after 30 s)."""

    failure_threshold: int = 5
    reset_timeout_seconds: float = 30.0


@dataclass(frozen=True)
class GrpcServiceSettings:
    """Address and per-call deadline of one downstream gRPC service."""

    name: str
    host: str
    port: int
    deadline_seconds: float

    @property
    def target(self) -> str:
        """``host:port`` string used to open the channel."""
        return f"{self.host}:{self.port}"


@dataclass(frozen=True)
class JobSettings:
    """Complete job configuration. Built once at job-graph construction time and shipped to the operators."""

    kafka_bootstrap_servers: str
    raw_topic: str
    enriched_topic: str
    dlq_topic: str
    consumer_group_id: str
    parallelism: int
    checkpoint_dir: str
    checkpoint_interval_ms: int
    spam: GrpcServiceSettings
    language: GrpcServiceSettings
    content: GrpcServiceSettings
    record_budget_seconds: float
    wait_for_ready: bool
    retry: RetrySettings = field(default_factory=RetrySettings)
    breaker: CircuitBreakerSettings = field(default_factory=CircuitBreakerSettings)


def _get_str(env: Mapping[str, str], name: str, default: str) -> str:
    value = env.get(name, "").strip()
    return value or default


def _get_int(env: Mapping[str, str], name: str, default: int, minimum: int = 1) -> int:
    raw = env.get(name, "").strip()
    if not raw:
        return default
    try:
        value = int(raw)
    except ValueError as exc:
        raise ValueError(f"{name} must be an integer") from exc
    if value < minimum:
        raise ValueError(f"{name} must be >= {minimum}")
    return value


def _get_float(env: Mapping[str, str], name: str, default: float, minimum: float = 0.001) -> float:
    raw = env.get(name, "").strip()
    if not raw:
        return default
    try:
        value = float(raw)
    except ValueError as exc:
        raise ValueError(f"{name} must be a number") from exc
    if value != value or value < minimum:  # NaN check without importing math
        raise ValueError(f"{name} must be >= {minimum}")
    return value


def _get_bool(env: Mapping[str, str], name: str, default: bool) -> bool:
    raw = env.get(name, "").strip().lower()
    if not raw:
        return default
    if raw in ("1", "true", "yes", "on"):
        return True
    if raw in ("0", "false", "no", "off"):
        return False
    raise ValueError(f"{name} must be a boolean")


def load_settings(env: Mapping[str, str] | None = None) -> JobSettings:
    """Read :class:`JobSettings` from ``env`` (defaults to ``os.environ``).

    Raises:
        ValueError: when a variable is present but malformed or out of range.
    """
    env = os.environ if env is None else env
    retry = RetrySettings(
        max_attempts=_get_int(env, "GRPC_RETRY_MAX_ATTEMPTS", 3),
        base_delay_seconds=_get_int(env, "GRPC_RETRY_BASE_DELAY_MS", 200) / 1000.0,
    )
    breaker = CircuitBreakerSettings(
        failure_threshold=_get_int(env, "GRPC_CIRCUIT_FAILURE_THRESHOLD", 5),
        reset_timeout_seconds=_get_float(env, "GRPC_CIRCUIT_RESET_SECONDS", 30.0),
    )
    settings = JobSettings(
        kafka_bootstrap_servers=_get_str(env, "KAFKA_BOOTSTRAP_SERVERS", "localhost:9092"),
        raw_topic=_get_str(env, "KAFKA_RAW_COMMENTS_TOPIC", "comments.raw"),
        enriched_topic=_get_str(env, "KAFKA_ENRICHED_COMMENTS_TOPIC", "comments.enriched"),
        dlq_topic=_get_str(env, "KAFKA_DLQ_TOPIC", "comments.dlq"),
        consumer_group_id=_get_str(env, "KAFKA_CONSUMER_GROUP_ID", "enterprise-flink-processor"),
        parallelism=_get_int(env, "FLINK_PARALLELISM", 2),
        checkpoint_dir=_get_str(env, "FLINK_CHECKPOINT_DIR", "file:///flink-checkpoints"),
        checkpoint_interval_ms=_get_int(env, "FLINK_CHECKPOINT_INTERVAL_MS", 10_000, minimum=1_000),
        spam=GrpcServiceSettings(
            name="spam",
            host=_get_str(env, "SPAM_SERVICE_HOST", "localhost"),
            port=_get_int(env, "SPAM_SERVICE_PORT", 50052),
            deadline_seconds=_get_float(env, "SPAM_SERVICE_TIMEOUT_SECONDS", 2.0),
        ),
        language=GrpcServiceSettings(
            name="language",
            host=_get_str(env, "LANGUAGE_SERVICE_HOST", "localhost"),
            port=_get_int(env, "LANGUAGE_SERVICE_PORT", 50051),
            deadline_seconds=_get_float(env, "LANGUAGE_SERVICE_TIMEOUT_SECONDS", 2.0),
        ),
        content=GrpcServiceSettings(
            name="content",
            host=_get_str(env, "CONTENT_CLASSIFIER_HOST", "localhost"),
            port=_get_int(env, "CONTENT_CLASSIFIER_PORT", 50053),
            deadline_seconds=_get_float(env, "CONTENT_CLASSIFIER_TIMEOUT_SECONDS", 6.0),
        ),
        record_budget_seconds=_get_float(env, "ENRICHMENT_RECORD_BUDGET_SECONDS", 15.0),
        wait_for_ready=_get_bool(env, "GRPC_WAIT_FOR_READY", True),
        retry=retry,
        breaker=breaker,
    )
    _validate_budget(settings)
    return settings


def _validate_budget(settings: JobSettings) -> None:
    """ST-03: the per-record budget must allow at least one full attempt of the slowest service.

    Also checks that the raw topic is a legal DLQ ``source_topic`` (contract enum), since DLQ replay
    re-publishes to that topic.
    """
    if settings.raw_topic != "comments.raw":
        raise ValueError("KAFKA_RAW_COMMENTS_TOPIC must be comments.raw (comments.dlq v1 source_topic enum)")
    slowest = max(s.deadline_seconds for s in (settings.spam, settings.language, settings.content))
    if settings.record_budget_seconds < slowest:
        raise ValueError(
            "ENRICHMENT_RECORD_BUDGET_SECONDS must be >= the largest per-call deadline "
            f"({slowest:.3f}s)"
        )
