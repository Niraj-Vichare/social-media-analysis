from time import monotonic

import grpc
from concurrent import futures

from config.setting import get_settings, get_logger

from protos.generated.content.classifier.v1 import content_classifier_pb2
from protos.generated.content.classifier.v1 import content_classifier_pb2_grpc
from services.bert_based import ZeroShotClassifier
from services.rule_based import RuleBasedClassifier
from services.gemini_based import GeminiBasedClassifier

logger = get_logger(__name__)


class ContentClassifierService(
    content_classifier_pb2_grpc.ContentClassifierServiceServicer
):
    """Implementation of ContentClassifier gRPC service."""
    def __init__(self):
        cfg = get_settings()

        self._rule_classifier = RuleBasedClassifier()
        self._gemini_classifier = GeminiBasedClassifier() if cfg.llm_enabled else None
        self._bert_classifier = ZeroShotClassifier() if cfg.tier2_enabled else None
    
    def Classify(self, request, context):
        t0 = monotonic()
        cfg = get_settings()

        # Tier 1: Rule-based
        tier1 = self._rule_classifier.classify(request.text, cfg.rulebased_threshold)
        if tier1.is_confident:
            return content_classifier_pb2.ClassifyResponse(
                comment_id=request.comment_id,
                label=tier1.label,
                confidence=tier1.confidence,
                tier_used="rule_based",
                latency_ms=int((monotonic() - t0) * 1000),
                failed=False,
                matched_signals=tier1.matched_signals,
                all_scores=tier1.all_rules,
            )

        # Tier 2: BERT
        if self._bert_classifier is not None:
            tier2 = self._bert_classifier.classify(
                comment=request.text,
                multi_label=False,
                confidence_threshold=cfg.ml_threshold,
            )
            if tier2.is_confident and tier2.label:
                return content_classifier_pb2.ClassifyResponse(
                    comment_id=request.comment_id,
                    label=tier2.label,
                    confidence=tier2.confidence,
                    tier_used="bert",
                    latency_ms=int((monotonic() - t0) * 1000),
                    failed=False,
                    all_scores=tier2.all_scores,
                )

        # Tier 3: Gemini
        if self._gemini_classifier is not None:
            tier3 = self._gemini_classifier.classify(request.text)
            return content_classifier_pb2.ClassifyResponse(
                comment_id=request.comment_id,
                label=tier3.label,
                confidence=tier3.confidence,
                tier_used="gemini",
                latency_ms=int((monotonic() - t0) * 1000),
                failed=tier3.failed,
                reason=tier3.reason,
            )

        # Fallback: best rule-based guess
        best_label = max(tier1.all_rules, key=tier1.all_rules.get) if tier1.all_rules else ""
        return content_classifier_pb2.ClassifyResponse(
            comment_id=request.comment_id,
            label=best_label,
            confidence=tier1.all_rules.get(best_label, 0.0),
            tier_used="rule_based_fallback",
            latency_ms=int((monotonic() - t0) * 1000),
            failed=False,
            reason="below all thresholds — best guess",
            all_scores=tier1.all_rules,
        )



def _build_server(cfg) -> grpc.Server:
    server = grpc.server(
        futures.ThreadPoolExecutor(max_workers=cfg.grpc_max_workers),
        options=[
            ("grpc.max_send_message_length", 50 * 1024 * 1024),
            ("grpc.max_receive_message_length", 50 * 1024 * 1024),
            ("grpc.keepalive_time_ms", 10_000),
            ("grpc.keepalive_timeout_ms", 5_000),
        ],
    )

    content_classifier_pb2_grpc.add_ContentClassifierServiceServicer_to_server(
        ContentClassifierService(),
        server,
    )

    server.add_insecure_port(f"[::]:{cfg.grpc_port}")

    return server


def serve() -> None:
    configuration = get_settings()

    server = _build_server(configuration)

    server.start()

    logger.info(
        "ContentClassifier gRPC server ready",
        extra={
            "port": configuration.grpc_port,
            "max_workers": configuration.grpc_max_workers,
            "tier2_model": configuration.tier2_model,
            "llm_enabled": configuration.llm_enabled,
            "environment": configuration.environment,
        },
    )

    server.wait_for_termination()


def main() -> None:
    logger.info("ContentClassifier service starting")
    serve()


if __name__ == "__main__":
    main()