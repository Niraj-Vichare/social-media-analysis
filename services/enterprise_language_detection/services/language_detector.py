import logging
from langdetect import detect, detect_langs, LangDetectException

import protos.generated.language.detector.v1.language_detector_pb2 as pb2
import protos.generated.language.detector.v1.language_detector_pb2_grpc as pb2_grpc

logger = logging.getLogger(__name__)


class LanguageDetectorService(pb2_grpc.LanguageDetectionServiceServicer):

    def DetectLanguage(self, request, context):
        logger.info(
            "DetectLanguage called | comment_id=%s text_len=%d",
            request.comment_id,
            len(request.comment),
        )
        try:
            language = detect(request.comment)
            confidence = detect_langs(request.comment)[0].prob

            logger.info(
                "Language detected | comment_id=%s language=%s confidence=%.2f",
                request.comment_id, language, confidence,
            )

            return pb2.DetectLanguageResponse(
                language=language,
                confidence=confidence,
            )

        except LangDetectException as e:
            logger.warning(
                "Language detection failed | comment_id=%s error=%s",
                request.comment_id, str(e),
            )
            return pb2.DetectLanguageResponse(
                language="unknown",
                confidence=0.0,
            )