

from dataclasses import dataclass
import logging
from protos.generated.spam.detector.v1 import spam_pb2, spam_pb2_grpc

import grpc

logger = logging.getLogger(__name__)
@dataclass
class SpamResult:
    """
    Strongly typed result from SpamFilterDetection service.
    We never pass raw proto objects beyond this layer —
    proto types are an implementation detail, not a domain type."""
    comment_id:str
    spam_score:float
    is_spam:bool
    signal_scores:dict[str,float]
    triggered_signals:list[str]



class SpamDetectionClient:
    def __init__(self,host:str,port:int,timeout_seconds:float=3.0):
        self.timeout_seconds = timeout_seconds
        self._address = f"{host}:{port}"
        self.stub = None
        self._channel = grpc.insecure_channel(self._address,options=[
            ("grpc.max_receive_message_length", 10 * 1024 * 1024),  # 10 MB
            ("grpc.keepalive_time_ms", 30_000),
            ("grpc.keepalive_timeout_ms", 5_000),
        ])

        self._stub = spam_pb2_grpc.SpamFilterDetectionServiceStub(self._channel)
        logger.info(f"Initialized SpamDetectionClient with address {self._address}")
    
    def check_comment(self, comment_id:str, comment_text:str,username:str,user_id:str) -> SpamResult:
        try:

            request = spam_pb2.CommentRequest(
                comment_id=comment_id,
                comment_text=comment_text,
                username=username,
                user_id=user_id
            )
            response = self._stub.CheckComment(request, timeout=self.timeout_seconds)
            
            result = self._map_response(response)

            logger.debug(
                "Spam scored | comment_id=%s score=%.2f is_spam=%s triggered=%s",
                comment_id,
                result.spam_score,
                result.is_spam,
                result.triggered_signals,
            )
            return result
        
        
        except grpc.RpcError as e:
            logger.warning(
                "SpamClient failed | comment_id=%s code=%s details=%s — using default",
                comment_id,
                e.code(),
                e.details(),
            )
            return self._default_result(comment_id)
    
    def close(self):
        self._channel.close()
        logger.info("Closed SpamDetectionClient channel to %s", self._address)

    @staticmethod
    def _map_response(response) -> SpamResult:
        """
        Translate proto response → domain type.
        Isolated here so if proto fields change,
        only this method needs updating.
        """
        return SpamResult(
            comment_id=response.comment_id,
            spam_score=response.spam_score,
            is_spam=response.is_spam,
            signal_scores=dict(response.signal_scores),
            triggered_signals=list(response.triggered_signals),
        )
    

    @staticmethod
    def _default_result(comment_id: str) -> SpamResult:
        """
        Safe fallback when the service is unavailable.
        Score 0.0, is_spam False — comment passes through unscored.
        Better than blocking the pipeline.
        """
        return SpamResult(
            comment_id=comment_id,
            spam_score=0.0,
            is_spam=False,
            signal_scores={},
            triggered_signals=[],
        )