"""Environment configuration for the language service. Invalid values fail fast with ``ValueError``."""
from __future__ import annotations

import os
from dataclasses import dataclass
from typing import Mapping

SERVICE_NAME = "protos.language.detector.v1.LanguageDetectionService"
MAX_TEXT_LENGTH = 5000  # comments.raw v1 text maxLength


@dataclass(frozen=True)
class Settings:
    """Server settings: port, worker threads, admission limit and shutdown grace period."""

    grpc_port: int = 50051
    max_workers: int = 4
    max_concurrent_rpcs: int = 64
    shutdown_grace_seconds: float = 5.0
    log_level: str = "INFO"


def _int(env: Mapping[str, str], name: str, default: int) -> int:
    raw = env.get(name, "").strip()
    if not raw:
        return default
    value = int(raw)
    if value < 1:
        raise ValueError(f"{name} must be >= 1")
    return value


def load_settings(env: Mapping[str, str] | None = None) -> Settings:
    """Read ``GRPC_PORT``, ``GRPC_MAX_WORKERS``, ``GRPC_MAX_CONCURRENT_RPCS``, ``SHUTDOWN_GRACE_SECONDS``, ``LOG_LEVEL``."""
    env = os.environ if env is None else env
    return Settings(
        grpc_port=_int(env, "GRPC_PORT", 50051),
        max_workers=_int(env, "GRPC_MAX_WORKERS", 4),
        max_concurrent_rpcs=_int(env, "GRPC_MAX_CONCURRENT_RPCS", 64),
        shutdown_grace_seconds=float(env.get("SHUTDOWN_GRACE_SECONDS", "") or 5.0),
        log_level=(env.get("LOG_LEVEL", "") or "INFO").upper(),
    )
