"""gRPC servicer and server entry point: ``python -m enterprise_content_classifier.main``.

Status mapping (ST-17): text longer than the contract limit -> INVALID_ARGUMENT; unexpected error ->
INTERNAL with a generic message (exception type logged with ``comment_id``, never the text).
Admission is bounded with ``maximum_concurrent_rpcs`` (excess -> RESOURCE_EXHAUSTED; ST-16).
``grpc.health.v1`` reports SERVING once the models are loaded; SIGTERM drains gracefully.
"""
from __future__ import annotations

import signal
import threading
from concurrent import futures
from time import monotonic

import grpc
from grpc_health.v1 import health, health_pb2, health_pb2_grpc

from enterprise_content_classifier.classifier import TieredClassifier
from enterprise_content_classifier.config.setting import Settings, get_logger, get_settings
from enterprise_content_classifier.services.bert_based import ZeroShotClassifier
from enterprise_content_classifier.services.gemini_based import GeminiBasedClassifier
from enterprise_content_classifier.services.rule_based import RuleBasedClassifier
from protos.generated.content.classifier.v1 import content_classifier_pb2, content_classifier_pb2_grpc

logger = get_logger(__name__)

SERVICE_NAME = "protos.content.classifier.v1.ContentClassifierService"
MAX_TEXT_LENGTH = 5000  # comments.raw v1 text maxLength


class ContentClassifierService(content_classifier_pb2_grpc.ContentClassifierServiceServicer):
    """Implements ``Classify`` on top of :class:`TieredClassifier`."""

    def __init__(self, classifier: TieredClassifier):
        self._classifier = classifier

    def Classify(self, request, context):
        """Classify ``request.text``; see module docstring for the status mapping."""
        if len(request.text) > MAX_TEXT_LENGTH:
            context.abort(grpc.StatusCode.INVALID_ARGUMENT, f"text exceeds {MAX_TEXT_LENGTH} characters")
        started = monotonic()
        try:
            result = self._classifier.classify(request.text)
        except Exception as exc:  # mapped to INTERNAL; no exception text to the client
            logger.error("classification failed",
                         extra={"comment_id": request.comment_id, "error_type": type(exc).__name__})
            context.abort(grpc.StatusCode.INTERNAL, "classification failed")
        return content_classifier_pb2.ClassifyResponse(
            comment_id=request.comment_id,
            label=result.label,
            confidence=result.confidence,
            tier_used=result.tier,
            latency_ms=int((monotonic() - started) * 1000),
            failed=result.failed,
            reason=result.reason,
            all_scores=result.all_scores,
            matched_signals=result.matched_signals,
        )


def build_classifier(cfg: Settings) -> TieredClassifier:
    """Create the tiers enabled by configuration (loads the zero-shot model when ``tier2_enabled``)."""
    return TieredClassifier(
        cfg,
        RuleBasedClassifier(),
        ZeroShotClassifier(cfg) if cfg.tier2_enabled else None,
        GeminiBasedClassifier(cfg),
    )


def serve() -> None:
    """Start the server, flip health to SERVING after model load, drain on SIGTERM/SIGINT."""
    cfg = get_settings()
    server = grpc.server(
        futures.ThreadPoolExecutor(max_workers=cfg.grpc_max_workers),
        maximum_concurrent_rpcs=cfg.grpc_max_concurrent_rpcs,
        options=[("grpc.max_receive_message_length", 1024 * 1024)],
    )
    health_servicer = health.HealthServicer()
    health_pb2_grpc.add_HealthServicer_to_server(health_servicer, server)
    for name in ("", SERVICE_NAME):
        health_servicer.set(name, health_pb2.HealthCheckResponse.NOT_SERVING)
    server.add_insecure_port(f"[::]:{cfg.grpc_port}")
    server.start()  # health answers NOT_SERVING while the model loads

    content_classifier_pb2_grpc.add_ContentClassifierServiceServicer_to_server(
        ContentClassifierService(build_classifier(cfg)), server)
    for name in ("", SERVICE_NAME):
        health_servicer.set(name, health_pb2.HealthCheckResponse.SERVING)
    logger.info("content classifier ready", extra={
        "port": cfg.grpc_port, "tier2_enabled": cfg.tier2_enabled, "tier2_model": cfg.tier2_model,
        "llm_enabled": cfg.llm_enabled, "gemini_model": cfg.gemini_model})

    stopping = threading.Event()

    def _stop(signum, _frame):
        if stopping.is_set():
            return
        stopping.set()
        logger.info("shutting down", extra={"signal": signum})
        health_servicer.enter_graceful_shutdown()
        server.stop(cfg.shutdown_grace_seconds)

    signal.signal(signal.SIGTERM, _stop)
    signal.signal(signal.SIGINT, _stop)
    server.wait_for_termination()


if __name__ == "__main__":
    serve()
