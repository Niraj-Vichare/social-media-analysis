import grpc
from concurrent import futures

from config.setting import get_settings, get_logger

import protos.generated.content.classifier.v1.content_classifier_pb2_grpc as content_classifier_pb2_grpc
import services as RuleBasedClassifier
import services as GeminiBasedClassifier
import services as BertBasedClassifier

logger = get_logger(__name__)


class ContentClassifierService(
    content_classifier_pb2_grpc.ContentClassifierServiceServicer
):
    """Implementation of ContentClassifier gRPC service."""
    def __init__(self):
        cfg = get_settings()

        self._rule_classifier = RuleBasedClassifier(cfg.rulebased_threshold)
        self._gemini_classifier = GeminiBasedClassifier(cfg) if cfg.llm_enabled else None
        self._bert_classifier = BertBasedClassifier() if cfg.tier2_enabled else None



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