"""Configuration and JSON logging for the content classifier.

Settings come from environment variables only (case-insensitive field names, e.g. ``GRPC_PORT``,
``LLM_ENABLED``, ``GEMINI_API_KEY``, ``GEMINI_MODEL``). There is deliberately no ``.env`` file support:
secrets are injected at runtime, never baked into the image (ST-19/ST-20). ``gemini_api_key`` is a
``SecretStr`` so it is masked in reprs and logs.
"""
from __future__ import annotations

import json
import logging
import sys
from functools import lru_cache
from typing import Optional

from pydantic import Field, SecretStr
from pydantic_settings import BaseSettings, SettingsConfigDict

_STANDARD_ATTRS = frozenset(logging.LogRecord("", 0, "", 0, "", (), None).__dict__) | {"message", "asctime"}


class JsonFormatter(logging.Formatter):
    """One JSON object per line with ``extra`` fields flattened in. Exception *type* only, never its text."""

    def format(self, record: logging.LogRecord) -> str:
        entry = {
            "timestamp": self.formatTime(record, self.datefmt),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }
        entry.update({k: v for k, v in record.__dict__.items() if k not in _STANDARD_ATTRS})
        if record.exc_info and record.exc_info[0] is not None:
            entry["exception_type"] = record.exc_info[0].__name__
        return json.dumps(entry, default=str, ensure_ascii=False)


def get_logger(name: str) -> logging.Logger:
    """Return a logger writing JSON to stdout (handler installed once per logger)."""
    logger = logging.getLogger(name)
    if logger.handlers:
        return logger
    logger.setLevel(logging.INFO)
    handler = logging.StreamHandler(sys.stdout)
    handler.setFormatter(JsonFormatter())
    logger.addHandler(handler)
    logger.propagate = False
    return logger


class Settings(BaseSettings):
    """Service settings. Thresholds are in [0, 1]; timeouts in seconds."""

    model_config = SettingsConfigDict(case_sensitive=False, extra="ignore")

    service_name: str = "ContentClassifier"
    environment: str = "development"

    rulebased_threshold: float = Field(default=0.85, ge=0, le=1)
    ml_threshold: float = Field(default=0.80, ge=0, le=1)
    llm_threshold: float = Field(default=0.50, ge=0, le=1)

    tier2_model: str = "facebook/bart-large-mnli"
    tier2_enabled: bool = True
    # Max concurrent zero-shot inferences; CPU inference thrashes when many threads share one model (ST-16).
    inference_concurrency: int = Field(default=1, ge=1)
    # Must match the container's CPU limit: torch sizes its pool from the host's cores, and the extra threads get
    # throttled (11 s instead of 1.6 s per comment with 10 threads on 2 CPUs), which exceeds the caller's deadline.
    torch_num_threads: Optional[int] = Field(default=None, ge=1)

    llm_enabled: bool = False
    gemini_api_key: Optional[SecretStr] = None
    gemini_model: str = "gemini-2.0-flash"
    gemini_timeout_seconds: float = Field(default=5.0, gt=0)
    gemini_max_attempts: int = Field(default=2, ge=1, le=5)

    grpc_port: int = 50053
    grpc_max_workers: int = Field(default=4, ge=1)
    # Requests beyond this are rejected with RESOURCE_EXHAUSTED instead of queueing unboundedly (ST-16).
    grpc_max_concurrent_rpcs: int = Field(default=16, ge=1)
    shutdown_grace_seconds: float = Field(default=10.0, ge=0)


@lru_cache(maxsize=1)
def get_settings() -> Settings:
    """Process-wide settings instance."""
    return Settings()
