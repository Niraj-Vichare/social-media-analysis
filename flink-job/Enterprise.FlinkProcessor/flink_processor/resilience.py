"""Retry with jittered exponential backoff and a circuit breaker for remote calls (TARGET_SPEC §6).

Composition: ``CircuitBreaker( Retry( call ) )``. The breaker is consulted once per logical call and
records one outcome per logical call, so "5 consecutive failures" means five records whose call to a
service failed after all retries, not five attempts. Every attempt receives a timeout that never exceeds
the caller's absolute deadline (per-record budget, ST-03).

Clock, sleep and random source are injectable so the behaviour is testable without real time.
"""
from __future__ import annotations

import random
import threading
import time
from dataclasses import dataclass
from typing import Callable, Generic, Optional, TypeVar

from flink_processor.settings import CircuitBreakerSettings, RetrySettings

T = TypeVar("T")

# Do not start an attempt with less than this much budget left: it would almost surely time out.
MIN_ATTEMPT_SECONDS = 0.05


class CircuitOpenError(Exception):
    """The circuit breaker is open: the call was not attempted."""


class BudgetExhaustedError(Exception):
    """The per-record time budget ran out before an attempt could be made."""


class CircuitBreaker:
    """Consecutive-failure circuit breaker (closed -> open -> half-open -> closed/open). Thread-safe.

    * closed: calls flow; ``failure_threshold`` consecutive failures open the circuit.
    * open: calls are rejected until ``reset_timeout_seconds`` have elapsed.
    * half-open: exactly one probe call is allowed; success closes, failure re-opens.
    """

    CLOSED = "closed"
    OPEN = "open"
    HALF_OPEN = "half_open"

    def __init__(self, settings: CircuitBreakerSettings, clock: Callable[[], float] = time.monotonic):
        self._threshold = settings.failure_threshold
        self._reset_timeout = settings.reset_timeout_seconds
        self._clock = clock
        self._lock = threading.Lock()
        self._state = self.CLOSED
        self._failures = 0
        self._opened_at = 0.0
        self._probe_in_flight = False

    @property
    def state(self) -> str:
        """Current state, after applying the open -> half-open timeout."""
        with self._lock:
            self._refresh()
            return self._state

    def _refresh(self) -> None:
        if self._state == self.OPEN and self._clock() - self._opened_at >= self._reset_timeout:
            self._state = self.HALF_OPEN
            self._probe_in_flight = False

    def allow_request(self) -> bool:
        """Return True if a call may proceed. In half-open state only one concurrent probe is allowed."""
        with self._lock:
            self._refresh()
            if self._state == self.CLOSED:
                return True
            if self._state == self.HALF_OPEN and not self._probe_in_flight:
                self._probe_in_flight = True
                return True
            return False

    def release(self) -> None:
        """Give back a permission obtained from :meth:`allow_request` without recording an outcome."""
        with self._lock:
            self._probe_in_flight = False

    def record_success(self) -> None:
        """The service answered: close the circuit and reset the failure count."""
        with self._lock:
            self._state = self.CLOSED
            self._failures = 0
            self._probe_in_flight = False

    def record_failure(self) -> None:
        """The service failed: re-open from half-open, or open after ``failure_threshold`` failures."""
        with self._lock:
            self._probe_in_flight = False
            self._failures += 1
            if self._state == self.HALF_OPEN or self._failures >= self._threshold:
                self._state = self.OPEN
                self._opened_at = self._clock()


class RetryPolicy:
    """Exponential backoff with symmetric jitter: ``base * multiplier**(n-1) * (1 ± jitter)``, capped."""

    def __init__(self, settings: RetrySettings, rng: Optional[random.Random] = None):
        self.max_attempts = settings.max_attempts
        self._base = settings.base_delay_seconds
        self._multiplier = settings.multiplier
        self._jitter = settings.jitter_ratio
        self._max_delay = settings.max_delay_seconds
        self._rng = rng or random.Random()

    def backoff(self, attempt: int) -> float:
        """Delay to wait after failed attempt number ``attempt`` (1-based)."""
        delay = min(self._max_delay, self._base * (self._multiplier ** (attempt - 1)))
        return max(0.0, delay * (1.0 + self._rng.uniform(-self._jitter, self._jitter)))


@dataclass(frozen=True)
class CallOutcome(Generic[T]):
    """Result of a resilient call: either ``value`` (ok) or ``error`` with the number of attempts made."""

    value: Optional[T]
    error: Optional[BaseException]
    attempts: int

    @property
    def ok(self) -> bool:
        """True when the call produced a value."""
        return self.error is None


class ResilientCaller:
    """Runs an operation under a :class:`CircuitBreaker` and a :class:`RetryPolicy`. Never raises.

    ``is_retryable(exc)`` selects transient errors worth another attempt; ``is_service_fault(exc)``
    decides whether an error counts against the service's health (client-side errors such as
    INVALID_ARGUMENT prove the service is up and are neither retried nor counted).
    """

    def __init__(
        self,
        policy: RetryPolicy,
        breaker: CircuitBreaker,
        is_retryable: Callable[[BaseException], bool],
        is_service_fault: Callable[[BaseException], bool],
        clock: Callable[[], float] = time.monotonic,
        sleep: Callable[[float], None] = time.sleep,
    ):
        self._policy = policy
        self._breaker = breaker
        self._is_retryable = is_retryable
        self._is_service_fault = is_service_fault
        self._clock = clock
        self._sleep = sleep

    @property
    def breaker(self) -> CircuitBreaker:
        """The breaker guarding this caller (exposed for observability and tests)."""
        return self._breaker

    def call(self, operation: Callable[[float], T], per_attempt_timeout: float, deadline_at: float) -> CallOutcome[T]:
        """Invoke ``operation(timeout_seconds)`` until success, a non-retryable error, attempt
        exhaustion or the absolute ``deadline_at`` (same clock as ``clock``)."""
        if not self._breaker.allow_request():
            return CallOutcome(None, CircuitOpenError("circuit open"), 0)
        attempts = 0
        last_error: BaseException = BudgetExhaustedError("record budget exhausted")
        while True:
            remaining = deadline_at - self._clock()
            if remaining < MIN_ATTEMPT_SECONDS:
                if attempts == 0:
                    self._breaker.release()
                    return CallOutcome(None, last_error, 0)
                break
            attempts += 1
            try:
                value = operation(min(per_attempt_timeout, remaining))
            except Exception as exc:  # classified below; never propagated (caller degrades instead)
                last_error = exc
                if not self._is_service_fault(exc):
                    self._breaker.record_success()
                    return CallOutcome(None, exc, attempts)
                if not self._is_retryable(exc) or attempts >= self._policy.max_attempts:
                    break
                delay = self._policy.backoff(attempts)
                if self._clock() + delay + MIN_ATTEMPT_SECONDS > deadline_at:
                    break
                self._sleep(delay)
                continue
            self._breaker.record_success()
            return CallOutcome(value, None, attempts)
        self._breaker.record_failure()
        return CallOutcome(None, last_error, attempts)
