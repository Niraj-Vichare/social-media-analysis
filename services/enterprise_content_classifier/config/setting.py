"""
Configuration management for ContentClassifier service.
"""

from typing import Optional
from functools import lru_cache
import json
import logging
import sys

from pydantic import Field
from pydantic_settings import BaseSettings


class JsonFormatter(logging.Formatter):
    def format(self, record: logging.LogRecord) -> str:
        log_record = {
            "timestamp": self.formatTime(record, self.datefmt),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }

        if record.exc_info:
            log_record["exception"] = self.formatException(record.exc_info)

        if hasattr(record, "__dict__"):
            extras = {
                k: v
                for k, v in record.__dict__.items()
                if k not in logging.LogRecord("", 0, "", 0, "", (), None).__dict__
            }

            if extras:
                log_record["extra"] = extras

        return json.dumps(log_record)


def get_logger(name: str) -> logging.Logger:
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
    service_name: str = "ContentClassifier"
    environment: str = "development"

    # Thresholds
    rulebased_threshold: float = Field(
        default=0.85,
        description="Confidence threshold for rule-based classification",
    )

    ml_threshold: float = Field(
        default=0.80,
        description="Confidence threshold for ML classification",
    )

    llm_threshold: float = Field(
        default=0.50,
        description="Confidence threshold for LLM classification",
    )

    # Model configuration
    tier2_model: str = Field(
        default="facebook/bart-large-mnli",
        description="HF model for classification",
    )
    tier2_enabled: bool = Field(default=True)

    llm_enabled: bool = Field(default=False)

    gemini_api_key: Optional[str] = Field(default=None, description="API key for Google Gemini access")
    # gRPC configuration
    grpc_port: int = Field(default=50053)
    grpc_max_workers: int = Field(default=10)

    class Config:
        env_file = ".env"
        case_sensitive = False
        extra = "ignore"


@lru_cache(maxsize=1)
def get_settings() -> Settings:
    return Settings()