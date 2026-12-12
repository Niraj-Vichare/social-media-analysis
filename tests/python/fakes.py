"""Test doubles: fake clock, fake gRPC errors/stubs and an Enricher factory wired to fakes."""
from __future__ import annotations

from types import SimpleNamespace
from typing import Any, Callable

import grpc

from flink_processor.enricher import Enricher
from flink_processor.grpc_clients import ContentClient, LanguageClient, SpamClient
from flink_processor.resilience import RetryPolicy
from flink_processor.settings import load_settings


class FakeClock:
    """Monotonic clock advanced only by ``sleep``/``advance``."""

    def __init__(self, start: float = 1000.0):
        self.now = start
        self.sleeps: list[float] = []

    def __call__(self) -> float:
        return self.now

    def sleep(self, seconds: float) -> None:
        self.sleeps.append(seconds)
        self.now += seconds

    def advance(self, seconds: float) -> None:
        self.now += seconds


class FakeRpcError(grpc.RpcError):
    """A ``grpc.RpcError`` carrying a status code, like the real ``_InactiveRpcError``."""

    def __init__(self, code: grpc.StatusCode):
        super().__init__(code.name)
        self._code = code

    def code(self) -> grpc.StatusCode:
        return self._code

    def details(self) -> str:
        return self._code.name


class ScriptedMethod:
    """Callable stub method: each call consumes the next scripted item (exception -> raised, else returned)."""

    def __init__(self, *script: Any, repeat_last: bool = True):
        self.script = list(script)
        self.repeat_last = repeat_last
        self.calls: list[dict] = []

    def __call__(self, request, timeout=None, wait_for_ready=None):
        self.calls.append({"request": request, "timeout": timeout, "wait_for_ready": wait_for_ready})
        item = self.script[0] if (len(self.script) == 1 and self.repeat_last) else self.script.pop(0)
        if isinstance(item, BaseException):
            raise item
        if callable(item):
            return item(request)
        return item


def spam_response(score: float = 0.12, is_spam: bool = False):
    return SimpleNamespace(is_spam=is_spam, spam_score=score, triggered_signals=["KeywordSignal"] if is_spam else [],
                           signal_scores={"KeywordSignal": 0.8999999761581421 if is_spam else 0.0})


def language_response(language: str = "en", confidence: float = 0.99):
    return SimpleNamespace(language=language, confidence=confidence)


def content_response(label: str = "Question / Curiosity", confidence: float = 0.91, tier: str = "rule_based",
                     failed: bool = False):
    return SimpleNamespace(label=label, confidence=confidence, tier_used=tier, failed=failed)


def make_enricher(spam=None, language=None, content=None, env: dict | None = None, clock: FakeClock | None = None,
                  now: Callable | None = None) -> tuple[Enricher, dict]:
    """Build an opened Enricher whose clients use scripted stubs (defaults: all services healthy)."""
    settings = load_settings(env or {})
    clock = clock or FakeClock()
    stubs = {
        "spam": SimpleNamespace(CheckComment=spam or ScriptedMethod(spam_response())),
        "language": SimpleNamespace(DetectLanguage=language or ScriptedMethod(language_response())),
        "content": SimpleNamespace(Classify=content or ScriptedMethod(content_response())),
    }
    common = dict(retry=settings.retry, breaker=settings.breaker, wait_for_ready=settings.wait_for_ready,
                  clock=clock, sleep=clock.sleep,
                  policy=RetryPolicy(settings.retry, rng=__import__("random").Random(7)))
    enricher = Enricher(
        settings,
        SpamClient(settings.spam, stub=stubs["spam"], **common),
        LanguageClient(settings.language, stub=stubs["language"], **common),
        ContentClient(settings.content, stub=stubs["content"], **common),
        clock=clock,
        **({"now": now} if now else {}),
    )
    enricher.open()
    return enricher, stubs
