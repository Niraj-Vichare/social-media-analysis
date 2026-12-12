"""Server entry point: ``python -m enterprise_language_detection.main``.

Starts the language servicer plus ``grpc.health.v1``. Health reports SERVING only after the language
profiles are loaded; on SIGTERM/SIGINT it flips to NOT_SERVING and stops with a grace period so in-flight
calls complete (ST-23).
"""
from __future__ import annotations

import json
import logging
import signal
import sys
import threading
from concurrent import futures

import grpc
from grpc_health.v1 import health, health_pb2, health_pb2_grpc

from enterprise_language_detection import detector
from enterprise_language_detection.config import SERVICE_NAME, Settings, load_settings
from enterprise_language_detection.servicer import LanguageDetectorServicer
from protos.generated.language.detector.v1 import language_detector_pb2_grpc as pb2_grpc

logger = logging.getLogger("enterprise_language_detection")


class _JsonFormatter(logging.Formatter):
    _std = frozenset(logging.LogRecord("", 0, "", 0, "", (), None).__dict__) | {"message", "asctime"}

    def format(self, record: logging.LogRecord) -> str:
        entry = {"timestamp": self.formatTime(record), "level": record.levelname,
                 "logger": record.name, "message": record.getMessage()}
        entry.update({k: v for k, v in record.__dict__.items() if k not in self._std})
        return json.dumps(entry, default=str, ensure_ascii=False)


def configure_logging(level: str) -> None:
    """JSON logs to stdout."""
    handler = logging.StreamHandler(sys.stdout)
    handler.setFormatter(_JsonFormatter())
    logging.basicConfig(level=level, handlers=[handler], force=True)


def build_server(settings: Settings) -> tuple[grpc.Server, health.HealthServicer]:
    """Create (not start) the server with the language and health services registered."""
    server = grpc.server(
        futures.ThreadPoolExecutor(max_workers=settings.max_workers),
        maximum_concurrent_rpcs=settings.max_concurrent_rpcs,
    )
    pb2_grpc.add_LanguageDetectionServiceServicer_to_server(LanguageDetectorServicer(), server)
    health_servicer = health.HealthServicer()
    health_pb2_grpc.add_HealthServicer_to_server(health_servicer, server)
    for name in ("", SERVICE_NAME):
        health_servicer.set(name, health_pb2.HealthCheckResponse.NOT_SERVING)
    server.add_insecure_port(f"[::]:{settings.grpc_port}")
    return server, health_servicer


def serve() -> None:
    """Run until SIGTERM/SIGINT, then drain gracefully."""
    settings = load_settings()
    configure_logging(settings.log_level)
    server, health_servicer = build_server(settings)
    server.start()
    detector.initialise()
    for name in ("", SERVICE_NAME):
        health_servicer.set(name, health_pb2.HealthCheckResponse.SERVING)
    logger.info("language detection ready", extra={"port": settings.grpc_port, "max_workers": settings.max_workers})

    stopping = threading.Event()

    def _stop(signum, _frame):
        if stopping.is_set():
            return
        stopping.set()
        logger.info("shutting down", extra={"signal": signum})
        health_servicer.enter_graceful_shutdown()
        server.stop(settings.shutdown_grace_seconds)

    signal.signal(signal.SIGTERM, _stop)
    signal.signal(signal.SIGINT, _stop)
    server.wait_for_termination()


if __name__ == "__main__":
    serve()
