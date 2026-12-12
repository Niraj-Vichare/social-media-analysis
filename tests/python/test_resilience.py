"""Retry/backoff and circuit-breaker behaviour with a fake clock; settings parsing."""
from __future__ import annotations

import random

import grpc
import pytest

from fakes import FakeClock, FakeRpcError
from flink_processor.grpc_clients import is_retryable, is_service_fault
from flink_processor.resilience import (BudgetExhaustedError, CircuitBreaker, CircuitOpenError, ResilientCaller,
                                        RetryPolicy)
from flink_processor.settings import CircuitBreakerSettings, RetrySettings, load_settings

UNAVAILABLE = FakeRpcError(grpc.StatusCode.UNAVAILABLE)
INTERNAL = FakeRpcError(grpc.StatusCode.INTERNAL)


def _caller(clock, attempts=3, threshold=5, reset=30.0):
    return ResilientCaller(
        RetryPolicy(RetrySettings(max_attempts=attempts), rng=random.Random(1)),
        CircuitBreaker(CircuitBreakerSettings(threshold, reset), clock=clock),
        is_retryable, is_service_fault, clock=clock, sleep=clock.sleep)


def _failing(error, log):
    def op(timeout):
        log.append(timeout)
        raise error
    return op


def test_backoff_is_exponential_with_bounded_jitter():
    policy = RetryPolicy(RetrySettings(base_delay_seconds=0.2, multiplier=2, jitter_ratio=0.2, max_delay_seconds=2.0),
                         rng=random.Random(3))
    for attempt, nominal in [(1, 0.2), (2, 0.4), (3, 0.8), (4, 1.6), (6, 2.0)]:
        delays = [policy.backoff(attempt) for _ in range(200)]
        assert min(delays) >= nominal * 0.8 - 1e-9 and max(delays) <= nominal * 1.2 + 1e-9
        assert len(set(delays)) > 1  # jitter present


def test_retries_only_unavailable_and_deadline_exceeded():
    assert is_retryable(UNAVAILABLE) and is_retryable(FakeRpcError(grpc.StatusCode.DEADLINE_EXCEEDED))
    assert not is_retryable(INTERNAL) and not is_retryable(ValueError())
    assert not is_service_fault(FakeRpcError(grpc.StatusCode.INVALID_ARGUMENT)) and is_service_fault(INTERNAL)


def test_retry_exhaustion_returns_error_after_max_attempts():
    clock, calls = FakeClock(), []
    outcome = _caller(clock).call(_failing(UNAVAILABLE, calls), 2.0, clock() + 30)
    assert not outcome.ok and outcome.attempts == 3 and len(calls) == 3 and len(clock.sleeps) == 2


def test_non_retryable_error_is_not_retried():
    clock, calls = FakeClock(), []
    outcome = _caller(clock).call(_failing(INTERNAL, calls), 2.0, clock() + 30)
    assert outcome.attempts == 1 and outcome.error is INTERNAL and not clock.sleeps


def test_attempt_timeout_is_clipped_to_remaining_budget():
    clock, calls = FakeClock(), []
    def times_out(timeout):
        calls.append(timeout)
        clock.advance(timeout)  # a DEADLINE_EXCEEDED consumes the whole attempt timeout
        raise FakeRpcError(grpc.StatusCode.DEADLINE_EXCEEDED)
    outcome = _caller(clock).call(times_out, per_attempt_timeout=6.0, deadline_at=clock() + 7.0)
    assert calls[0] == 6.0 and len(calls) == 2
    assert 0.0 < calls[1] < 1.0  # second attempt only gets what is left of the budget
    assert clock() <= 1000.0 + 7.0 + 1e-9 and not outcome.ok


def test_no_attempt_when_budget_exhausted():
    clock = FakeClock()
    outcome = _caller(clock).call(lambda t: "never", 2.0, deadline_at=clock() + 0.01)
    assert isinstance(outcome.error, BudgetExhaustedError) and outcome.attempts == 0


def test_no_retry_sleep_past_deadline():
    clock, calls = FakeClock(), []
    def slow_fail(timeout):
        calls.append(timeout)
        clock.advance(timeout)
        raise FakeRpcError(grpc.StatusCode.DEADLINE_EXCEEDED)
    outcome = _caller(clock).call(slow_fail, 2.0, deadline_at=clock() + 2.1)
    assert outcome.attempts == 1 and not clock.sleeps


def test_breaker_opens_after_five_failed_calls_and_half_opens_after_30s():
    clock = FakeClock()
    caller = _caller(clock, attempts=1)
    for _ in range(5):
        caller.call(_failing(INTERNAL, []), 1.0, clock() + 10)
    assert caller.breaker.state == CircuitBreaker.OPEN

    calls = []
    outcome = caller.call(_failing(INTERNAL, calls), 1.0, clock() + 10)
    assert isinstance(outcome.error, CircuitOpenError) and not calls

    clock.advance(29.9)
    assert caller.breaker.state == CircuitBreaker.OPEN
    clock.advance(0.2)
    assert caller.breaker.state == CircuitBreaker.HALF_OPEN

    outcome = caller.call(lambda t: "ok", 1.0, clock() + 10)  # probe succeeds -> closed
    assert outcome.ok and caller.breaker.state == CircuitBreaker.CLOSED


def test_failed_probe_reopens_and_only_one_probe_allowed():
    clock = FakeClock()
    breaker = CircuitBreaker(CircuitBreakerSettings(5, 30.0), clock=clock)
    for _ in range(5):
        breaker.record_failure()
    clock.advance(30)
    assert breaker.allow_request() is True
    assert breaker.allow_request() is False  # second concurrent probe refused
    breaker.record_failure()
    assert breaker.state == CircuitBreaker.OPEN


def test_success_resets_consecutive_failure_count():
    clock = FakeClock()
    breaker = CircuitBreaker(CircuitBreakerSettings(5, 30.0), clock=clock)
    for _ in range(4):
        breaker.record_failure()
    breaker.record_success()
    for _ in range(4):
        breaker.record_failure()
    assert breaker.state == CircuitBreaker.CLOSED


def test_client_error_does_not_count_against_breaker():
    clock = FakeClock()
    caller = _caller(clock, attempts=1)
    for _ in range(10):
        caller.call(_failing(FakeRpcError(grpc.StatusCode.INVALID_ARGUMENT), []), 1.0, clock() + 10)
    assert caller.breaker.state == CircuitBreaker.CLOSED


# ── settings ─────────────────────────────────────────────────────────────────

def test_settings_defaults_and_env_names():
    s = load_settings({"KAFKA_DLQ_TOPIC": "comments.dlq", "FLINK_CHECKPOINT_DIR": "file:///flink-checkpoints",
                       "SPAM_SERVICE_HOST": "spam-detection", "CONTENT_CLASSIFIER_PORT": "50053",
                       "KAFKA_BOOTSTRAP_SERVERS": "kafka:29092"})
    assert (s.dlq_topic, s.checkpoint_dir, s.spam.target, s.content.port) == \
        ("comments.dlq", "file:///flink-checkpoints", "spam-detection:50052", 50053)
    assert (s.retry.max_attempts, s.retry.base_delay_seconds, s.breaker.failure_threshold,
            s.breaker.reset_timeout_seconds) == (3, 0.2, 5, 30.0)
    assert s.record_budget_seconds >= max(s.spam.deadline_seconds, s.content.deadline_seconds)


@pytest.mark.parametrize("env", [
    {"FLINK_PARALLELISM": "zero"}, {"FLINK_PARALLELISM": "0"}, {"SPAM_SERVICE_TIMEOUT_SECONDS": "nan"},
    {"GRPC_WAIT_FOR_READY": "maybe"}, {"ENRICHMENT_RECORD_BUDGET_SECONDS": "1", "CONTENT_CLASSIFIER_TIMEOUT_SECONDS": "6"},
    {"KAFKA_RAW_COMMENTS_TOPIC": "other"},
])
def test_invalid_settings_fail_fast(env):
    with pytest.raises(ValueError):
        load_settings(env)
