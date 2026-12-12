"""Per-record enrichment logic, independent of the Flink runtime (unit-testable).

:meth:`Enricher.process` maps one ``comments.raw`` message to exactly one :class:`RoutedRecord`:

* ``ENRICHED`` -- a ``comments.enriched`` v1 JSON string keyed by ``comment_id``; services that failed
  after retries are listed in ``degraded_services`` with neutral defaults (never silently "clean").
* ``DLQ`` -- a ``comments.dlq`` v1 JSON string: stage ``parse``/``validate`` for contract violations,
  ``enrich`` for an unexpected processing error or an enriched message that fails its own contract check.

Nothing else is ever produced, so error envelopes can no longer reach ``comments.enriched`` (X-09/CT-04).
Duplicate semantics: the job is at-least-once; a record replayed after a restart is enriched again and
re-emitted with a newer ``enriched_at``. Consumers upsert by ``comment_id`` (ADR-0005), so this is harmless.
"""
from __future__ import annotations

import logging
import time
from concurrent.futures import Future, ThreadPoolExecutor
from concurrent.futures import TimeoutError as FutureTimeoutError
from dataclasses import dataclass
from datetime import datetime
from typing import Callable, Optional

from flink_processor.contracts import (
    ContractError,
    RawCommentV1,
    build_dlq_message,
    build_enriched,
    parse_raw_comment,
    to_json,
    utc_now,
    validate_dlq,
    validate_enriched,
)
from flink_processor.grpc_clients import ContentClient, LanguageClient, ServiceOutcome, SpamClient
from flink_processor.settings import JobSettings

logger = logging.getLogger(__name__)

ENRICHED = "enriched"
DLQ = "dlq"
# Extra wait on top of the record budget before a future is abandoned. Every call already honours the
# budget through its gRPC deadlines, so this only fires on a client bug; it is never a race with the RPC.
FUTURE_GRACE_SECONDS = 1.0


class EnrichedContractError(ContractError):
    """The enriched message failed its own v1 contract check (DLQ stage ``enrich``)."""

    stage = "enrich"


@dataclass(frozen=True)
class RoutedRecord:
    """One output of :meth:`Enricher.process`: ``kind`` is ``ENRICHED`` or ``DLQ``; ``key`` is the Kafka key."""

    kind: str
    key: Optional[str]
    value: str


class Enricher:
    """Owns the three service clients and a small thread pool; enriches one record at a time.

    Lifecycle: :meth:`open` once (operator ``open``), :meth:`process` per record, :meth:`close` once.
    """

    def __init__(
        self,
        settings: JobSettings,
        spam: SpamClient,
        language: LanguageClient,
        content: ContentClient,
        clock: Callable[[], float] = time.monotonic,
        now: Callable[[], datetime] = utc_now,
        max_workers: int = 6,
    ):
        self._settings = settings
        self._clients = (spam, language, content)
        self._clock = clock
        self._now = now
        self._max_workers = max_workers
        self._executor: Optional[ThreadPoolExecutor] = None

    @classmethod
    def from_settings(cls, settings: JobSettings) -> "Enricher":
        """Build an enricher with real gRPC clients configured from ``settings``."""
        common = dict(retry=settings.retry, breaker=settings.breaker, wait_for_ready=settings.wait_for_ready)
        return cls(
            settings,
            SpamClient(settings.spam, **common),
            LanguageClient(settings.language, **common),
            ContentClient(settings.content, **common),
        )

    def open(self) -> None:
        """Open all client channels and the worker pool."""
        for client in self._clients:
            client.open()
        self._executor = ThreadPoolExecutor(max_workers=self._max_workers, thread_name_prefix="enrich")

    def close(self) -> None:
        """Release the pool and channels. Errors are logged per resource so one failure cannot leak the rest."""
        if self._executor is not None:
            self._executor.shutdown(wait=False, cancel_futures=True)
            self._executor = None
        for client in self._clients:
            try:
                client.close()
            except Exception as exc:  # defined outcome: log and continue closing the others
                logger.error("client close failed", extra={"service": client.name, "error_type": type(exc).__name__})

    def process(self, payload: str, partition: Optional[int] = None, offset: Optional[int] = None) -> RoutedRecord:
        """Route one raw message to ``ENRICHED`` or ``DLQ``. Raises only if a DLQ record cannot be built (bug)."""
        started = self._clock()
        try:
            raw = parse_raw_comment(payload)
        except ContractError as exc:
            logger.warning("raw message rejected", extra={"stage": exc.stage, "error_type": type(exc).__name__,
                                                          "source_partition": partition, "source_offset": offset})
            return self._dead_letter(exc.stage, exc, payload, partition, offset)
        try:
            return self._enrich(raw, started)
        except Exception as exc:  # defined outcome: dead-letter with stage "enrich" (no text, no payload logged)
            logger.error("enrichment failed", extra={"stage": "enrich", "error_type": type(exc).__name__,
                                                     "event_id": raw.event_id, "comment_id": raw.comment_id})
            return self._dead_letter("enrich", exc, payload, partition, offset)

    def _enrich(self, raw: RawCommentV1, started: float) -> RoutedRecord:
        if self._executor is None:
            raise RuntimeError("Enricher used before open()")
        deadline_at = started + self._settings.record_budget_seconds
        futures = [(client, self._executor.submit(client.call, raw, deadline_at)) for client in self._clients]
        outcomes = [self._collect(client, future, deadline_at, raw) for client, future in futures]
        spam, language, content = (o.result for o in outcomes)
        degraded = [o.service for o in outcomes if o.degraded]
        message = build_enriched(
            raw, spam, language, content, degraded,
            enriched_at=self._now(),
            processing_ms=(self._clock() - started) * 1000.0,
        )
        errors = validate_enriched(message)
        if errors:
            raise EnrichedContractError("Invalid EnrichedCommentV1: " + "; ".join(errors))
        logger.debug("comment enriched", extra={"event_id": raw.event_id, "comment_id": raw.comment_id,
                                                "degraded_services": degraded,
                                                "processing_ms": message["processing_ms"]})
        return RoutedRecord(ENRICHED, raw.comment_id, to_json(message))

    def _collect(self, client, future: Future, deadline_at: float, raw: RawCommentV1) -> ServiceOutcome:
        """Per-future fallback: a failure of one service never loses the other results (ST-03)."""
        wait = max(0.0, deadline_at - self._clock()) + FUTURE_GRACE_SECONDS
        try:
            return future.result(timeout=wait)
        except FutureTimeoutError:
            future.cancel()
            error_type = "FutureTimeout"
        except Exception as exc:  # client bug; degrade this service only
            error_type = type(exc).__name__
        logger.error("service call aborted", extra={"service": client.name, "error_type": error_type,
                                                    "event_id": raw.event_id, "comment_id": raw.comment_id})
        return ServiceOutcome(client.name, client.neutral, True, 0, error_type)

    def _dead_letter(self, stage: str, error: BaseException, payload: str,
                     partition: Optional[int], offset: Optional[int]) -> RoutedRecord:
        message = build_dlq_message(
            stage=stage,
            error=error,
            payload=payload if isinstance(payload, str) else str(payload),
            source_topic=self._settings.raw_topic,
            failed_at=self._now(),
            attempts=1,
            source_partition=partition,
            source_offset=offset,
        )
        errors = validate_dlq(message)
        if errors:  # programming error: fail loudly, Flink restarts the task and the record is re-read
            raise RuntimeError("DLQ message violates its contract: " + "; ".join(errors))
        return RoutedRecord(DLQ, None, to_json(message))
