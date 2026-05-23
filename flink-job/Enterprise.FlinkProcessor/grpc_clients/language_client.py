import grpc
import logging
from dataclasses import dataclass
from protos.generated.language.detector.v1 import language_detector_pb2, language_detector_pb2_grpc

logger = logging.getLogger(__name__)

@dataclass
class LanguageResult:
    comment_id: str
    confidence: float
    language: str

class LanguageDetectionClient:
    def __init__(self,host:str,port:int,timeout_seconds:float=3.0):
        self.timeout_seconds = timeout_seconds
        self._address = f"{host}:{port}"
        self._channel = grpc.insecure_channel(self._address,options=[
            ("grpc.max_receive_message_length", 10 * 1024 * 1024),  # 10 MB
            ("grpc.keepalive_time_ms", 30_000),
            ("grpc.keepalive_timeout_ms", 5_000),
        ])

        self._stub = language_detector_pb2_grpc.LanguageDetectionServiceStub(self._channel)
        logger.info(f"Initialized LanguageDetectionClient with address {self._address}")
    
    def detect_language(self, comment_id:str, comment_text:str) -> LanguageResult:
        try:

            request = language_detector_pb2.LanguageRequest(
                comment_id=comment_id,
                comment=comment_text,
            )
            response = self._stub.DetectLanguage(request, timeout=self.timeout_seconds)
            
            result = self._map_response(response)

            logger.debug(
                "Language detected | comment_id=%s language=%s confidence=%.2f",
                comment_id,
                result.language,
                result.confidence,
            )
            return result
        
        
        except grpc.RpcError as e:
            logger.warning(
                "LanguageDetectionClient failed | comment_id=%s code=%s details=%s — using default",
                comment_id,
                e.code(),
                e.details(),
            )
            return self._default_result(comment_id)
        
    @staticmethod
    def _map_response(response) -> LanguageResult:
        return LanguageResult(
            comment_id=response.comment_id,
            language=response.language,
            confidence=response.confidence,
        )
    
    @staticmethod
    def _default_result(comment_id:str) -> LanguageResult:
        return LanguageResult(
            comment_id=comment_id,
            language="unknown",
            confidence=0.0,
        )
    
    def close(self) -> None:
        self._channel.close()
        logger.info("LanguageDetectionClient channel closed → %s", self._address)
    