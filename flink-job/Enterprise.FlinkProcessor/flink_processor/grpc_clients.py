"""gRPC clients for the spam, language and content-classifier services.

Contract of every client
------------------------
* ``open()`` creates the channel and stub (called from the Flink operator's ``open``); ``close()``
  closes the channel. No channel is created per record.
* ``call(raw, deadline_at)`` never raises. It returns a :class:`ServiceOutcome`: the mapped result, or
  -- after bounded retries on UNAVAILABLE / DEADLINE_EXCEEDED, an open circuit, an exhausted record
  budget, a non-OK status or an invalid response -- the service's neutral default with
  ``degraded=True`` (the service name then goes into ``degraded_services``; ADR-0005).
* Each attempt carries a deadline: ``min(service deadline, time left in the record budget)``.
* Logs carry ids, status codes and attempt counts only, never comment text.
"""
from __future__ import annotations

import logging
import math
import time
from dataclasses import dataclass
from typing import Any, Callable, Generic, Optional, TypeVar

import grpc

from flink_processor.contracts import (
    NEUTRAL_CONTENT,
    NEUTRAL_LANGUAGE,
    NEUTRAL_SPAM,
    ContentResult,
    LanguageResult,
    RawCommentV1,
    SpamResult,
)
from flink_processor.resilience import CircuitBreaker, ResilientCaller, RetryPolicy
from flink_processor.settings import CircuitBreakerSettings, GrpcServiceSettings, RetrySettings
from protos.generated.content.classifier.v1 import content_classifier_pb2, content_classifier_pb2_grpc
from protos.generated.language.detector.v1 import language_detector_pb2, language_detector_pb2_grpc
from protos.generated.spam.detector.v1 import spam_pb2, spam_pb2_grpc

logger = logging.getLogger(__name__)

T = TypeVar("T")

RETRYABLE_CODES = frozenset({grpc.StatusCode.UNAVAILABLE, grpc.StatusCode.DEADLINE_EXCEEDED})
# The service answered, the request was at fault: proves the service is healthy; never retried.
CLIENT_FAULT_CODES = frozenset({
    grpc.StatusCode.INVALID_ARGUMENT,
    grpc.StatusCode.FAILED_PRECONDITION,
    grpc.StatusCode.OUT_OF_RANGE,
})
_CHANNEL_OPTIONS = (
    ("grpc.max_receive_message_length", 4 * 1024 * 1024),
    ("grpc.keepalive_time_ms", 30_000),
    ("grpc.keepalive_timeout_ms", 5_000),
    ("grpc.keepalive_permit_without_calls", 0),
)
_MAX_LANGUAGE_LEN = 16
_MAX_LABEL_LEN = 64
_MAX_TIER_LEN = 32


class InvalidServiceResponse(Exception):
    """The service answered OK but the response violates the expected shape (counts as a service fault)."""


def status_code_of(error: BaseException) -> Optional[grpc.StatusCode]:
    """Return the gRPC status code carried by ``error`` (``grpc.RpcError``/``grpc.Call``), else None."""
    code = getattr(error, "code", None)
    if callable(code):
        try:
            value = code()
        except Exception:  # a broken error object must not break classification
            return None
        return value if isinstance(value, grpc.StatusCode) else None
    return None


def is_retryable(error: BaseException) -> bool:
    """Only UNAVAILABLE and DEADLINE_EXCEEDED are retried (TARGET_SPEC §6)."""
    return status_code_of(error) in RETRYABLE_CODES


def is_service_fault(error: BaseException) -> bool:
    """Everything except client-side status codes counts against the service's circuit breaker."""
    return status_code_of(error) not in CLIENT_FAULT_CODES


def _finite(value: Any, name: str) -> float:
    number = float(value)
    if math.isnan(number) or math.isinf(number):
        raise InvalidServiceResponse(f"{name} is not finite")
    return number


@dataclass(frozen=True)
class ServiceOutcome(Generic[T]):
    """Typed outcome of one service call for one record."""

    service: str
    result: T
    degraded: bool
    attempts: int
    error_type: Optional[str] = None


class _ResilientClient(Generic[T]):
    """Shared channel lifecycle + resilience for one service. Subclasses implement ``_invoke``."""

    stub_class: Callable[[grpc.Channel], Any]
    neutral: T

    def __init__(
        self,
        settings: GrpcServiceSettings,
        retry: RetrySettings,
        breaker: CircuitBreakerSettings,
        wait_for_ready: bool = True,
        stub: Any = None,
        clock: Callable[[], float] = time.monotonic,
        sleep: Callable[[float], None] = time.sleep,
        policy: Optional[RetryPolicy] = None,
    ):
        self._settings = settings
        self._wait_for_ready = wait_for_ready
        self._stub = stub
        self._channel: Optional[grpc.Channel] = None
        self._caller = ResilientCaller(
            policy=policy or RetryPolicy(retry),
            breaker=CircuitBreaker(breaker, clock=clock),
            is_retryable=is_retryable,
            is_service_fault=is_service_fault,
            clock=clock,
            sleep=sleep,
        )

    @property
    def name(self) -> str:
        """Service name as used in ``degraded_services``."""
        return self._settings.name

    @property
    def breaker(self) -> CircuitBreaker:
        """Circuit breaker of this client."""
        return self._caller.breaker

    def open(self) -> None:
        """Create the channel and stub once (no-op when a stub was injected)."""
        if self._stub is not None:
            return
        self._channel = grpc.insecure_channel(self._settings.target, options=list(_CHANNEL_OPTIONS))
        self._stub = self.stub_class(self._channel)
        logger.info("gRPC channel opened", extra={"service": self.name, "target": self._settings.target})

    def close(self) -> None:
        """Close the channel if this client created one."""
        if self._channel is not None:
            self._channel.close()
            self._channel = None
            logger.info("gRPC channel closed", extra={"service": self.name})

    def call(self, raw: RawCommentV1, deadline_at: float) -> ServiceOutcome[T]:
        """Call the service for ``raw``; degrade to the neutral result on any failure (never raises)."""
        if self._stub is None:
            raise RuntimeError(f"{self.name} client used before open()")
        outcome = self._caller.call(
            lambda timeout: self._invoke(raw, timeout),
            per_attempt_timeout=self._settings.deadline_seconds,
            deadline_at=deadline_at,
        )
        if outcome.ok:
            return ServiceOutcome(self.name, outcome.value, False, outcome.attempts)
        code = status_code_of(outcome.error) if outcome.error else None
        logger.warning(
            "service degraded",
            extra={
                "service": self.name,
                "event_id": raw.event_id,
                "comment_id": raw.comment_id,
                "error_type": type(outcome.error).__name__,
                "status_code": code.name if code else None,
                "attempts": outcome.attempts,
                "breaker_state": self.breaker.state,
            },
        )
        return ServiceOutcome(self.name, self.neutral, True, outcome.attempts, type(outcome.error).__name__)

    def _invoke(self, raw: RawCommentV1, timeout: float) -> T:  # pragma: no cover - abstract
        raise NotImplementedError


class SpamClient(_ResilientClient[SpamResult]):
    """``protos.spam.detection.v1.SpamFilterDetectionService/CheckComment``."""

    stub_class = spam_pb2_grpc.SpamFilterDetectionServiceStub
    neutral = NEUTRAL_SPAM

    def _invoke(self, raw: RawCommentV1, timeout: float) -> SpamResult:
        request = spam_pb2.CheckCommentRequest(
            comment_id=raw.comment_id, comment=raw.text, username=raw.username, user_id=raw.user_id,
        )
        response = self._stub.CheckComment(request, timeout=timeout, wait_for_ready=self._wait_for_ready)
        return SpamResult(
            is_spam=bool(response.is_spam),
            spam_score=_finite(response.spam_score, "spam_score"),
            triggered_signals=tuple(str(s) for s in response.triggered_signals),
            signal_scores={str(k): _finite(v, "signal_scores") for k, v in response.signal_scores.items()},
        )


class LanguageClient(_ResilientClient[LanguageResult]):
    """``protos.language.detector.v1.LanguageDetectionService/DetectLanguage``."""

    stub_class = language_detector_pb2_grpc.LanguageDetectionServiceStub
    neutral = NEUTRAL_LANGUAGE

    def _invoke(self, raw: RawCommentV1, timeout: float) -> LanguageResult:
        request = language_detector_pb2.DetectLanguageRequest(comment_id=raw.comment_id, comment=raw.text)
        response = self._stub.DetectLanguage(request, timeout=timeout, wait_for_ready=self._wait_for_ready)
        language = response.language or NEUTRAL_LANGUAGE.language
        if len(language) > _MAX_LANGUAGE_LEN:
            raise InvalidServiceResponse("language code too long")
        return LanguageResult(language=language, confidence=_finite(response.confidence, "confidence"))


class ContentClient(_ResilientClient[ContentResult]):
    """``protos.content.classifier.v1.ContentClassifierService/Classify``.

    ``creator_id`` now carries the contract ``creator_id`` (it carried the comment author's user id; CT-08).
    A response with ``failed=True`` or an empty label is treated as a service fault (degraded).
    """

    stub_class = content_classifier_pb2_grpc.ContentClassifierServiceStub
    neutral = NEUTRAL_CONTENT

    def _invoke(self, raw: RawCommentV1, timeout: float) -> ContentResult:
        request = content_classifier_pb2.ClassifyRequest(
            comment_id=raw.comment_id, creator_id=str(raw.creator_id), text=raw.text,
        )
        response = self._stub.Classify(request, timeout=timeout, wait_for_ready=self._wait_for_ready)
        if response.failed:
            raise InvalidServiceResponse("classifier reported failure")
        if not response.label or len(response.label) > _MAX_LABEL_LEN:
            raise InvalidServiceResponse("label missing or too long")
        if not response.tier_used or len(response.tier_used) > _MAX_TIER_LEN:
            raise InvalidServiceResponse("tier missing or too long")
        return ContentResult(
            label=response.label,
            confidence=_finite(response.confidence, "confidence"),
            tier=response.tier_used,
        )
