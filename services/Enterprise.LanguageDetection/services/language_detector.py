from langdetect import detect, detect_langs, LangDetectException

import protos.generated.language.detector.v1.language_detector_pb2 as pb2
import protos.generated.language.detector.v1.language_detector_pb2_grpc as pb2_grpc


class LanguageDetectorService(pb2_grpc.LanguageDetectionServiceServicer):

    def DetectLanguage(self, request, context):
        try:
            language = detect(request.comment)
            confidence = detect_langs(request.comment)[0].prob

            return pb2.LanguageReply(
                language=language,
                confidence=confidence
            )

        except LangDetectException as e:
            print(f"Error detecting language: {e}")

            return pb2.LanguageReply(
                language="",
                confidence=0.0
            )