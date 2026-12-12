"""gRPC servicer for ``DetectLanguage``.

Status mapping (ST-23): text longer than the contract limit -> INVALID_ARGUMENT; undetectable text ->
OK with ``unknown``; any unexpected error -> INTERNAL with a generic message (details only in logs, and
logs never contain the comment text).
"""
from __future__ import annotations

import logging

import grpc

from enterprise_language_detection import detector
from enterprise_language_detection.config import MAX_TEXT_LENGTH
from protos.generated.language.detector.v1 import language_detector_pb2 as pb2
from protos.generated.language.detector.v1 import language_detector_pb2_grpc as pb2_grpc

logger = logging.getLogger(__name__)


class LanguageDetectorServicer(pb2_grpc.LanguageDetectionServiceServicer):
    """Implements ``protos.language.detector.v1.LanguageDetectionService``."""

    def DetectLanguage(self, request, context):
        """Return the language and confidence for ``request.comment``."""
        if len(request.comment) > MAX_TEXT_LENGTH:
            context.abort(grpc.StatusCode.INVALID_ARGUMENT, f"comment exceeds {MAX_TEXT_LENGTH} characters")
        try:
            result = detector.detect(request.comment)
        except Exception as exc:  # mapped to INTERNAL; never leaks exception text to the client
            logger.error("language detection failed",
                         extra={"comment_id": request.comment_id, "error_type": type(exc).__name__})
            context.abort(grpc.StatusCode.INTERNAL, "language detection failed")
        logger.debug("language detected", extra={"comment_id": request.comment_id, "language": result.language})
        return pb2.DetectLanguageResponse(language=result.language, confidence=result.confidence)
