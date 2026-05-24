import grpc
import logging
from dataclasses import dataclass
from protos.generated.content.classifier.v1 import content_classifier_pb2, content_classifier_pb2_grpc

logger = logging.getLogger(__name__)


@dataclass
class ClassificationResult:
    comment_id: str
    label: str
    confidence: float
    tier_used: str
    all_scores: dict
    matched_signals: list


class ContentClassifierClient:
    def __init__(self, host: str, port: int, timeout_seconds: float = 6.0):
        self.timeout_seconds = timeout_seconds
        self._address = f"{host}:{port}"
        self._channel = grpc.insecure_channel(self._address, options=[
            ("grpc.max_receive_message_length", 10 * 1024 * 1024),
            ("grpc.keepalive_time_ms", 30_000),
            ("grpc.keepalive_timeout_ms", 5_000),
        ])
        self._stub = content_classifier_pb2_grpc.ContentClassifierServiceStub(self._channel)
        logger.info("Initialized ContentClassifierClient with address %s", self._address)

    def classify(self, comment_id: str, user_id: str, comment_text: str) -> ClassificationResult:
        try:
            request = content_classifier_pb2.ClassifyRequest(
                comment_id=comment_id,
                creator_id=user_id,
                text=comment_text,
            )
            response = self._stub.Classify(request, timeout=self.timeout_seconds)
            return self._map_response(response)

        except grpc.RpcError as e:
            logger.error(
                "ContentClassifierClient failed | comment_id=%s code=%s details=%s — using default",
                comment_id, e.code(), e.details(),
            )
            return self._default_result(comment_id)

    @staticmethod
    def _map_response(response) -> ClassificationResult:
        return ClassificationResult(
            comment_id=response.comment_id,
            label=response.label,
            confidence=response.confidence,
            tier_used=response.tier_used,
            all_scores=dict(response.all_scores),
            matched_signals=list(response.matched_signals),
        )

    @staticmethod
    def _default_result(comment_id: str) -> ClassificationResult:
        return ClassificationResult(
            comment_id=comment_id,
            label="unknown",
            confidence=0.0,
            tier_used="none",
            all_scores={},
            matched_signals=[],
        )

    def close(self) -> None:
        self._channel.close()
        logger.info("ContentClassifierClient channel closed → %s", self._address)