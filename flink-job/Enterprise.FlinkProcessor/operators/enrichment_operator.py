import json
import logging
import time
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone

from pyflink.datastream.functions import MapFunction
from grpc_clients.language_client import LanguageDetectionClient
from grpc_clients.spam_client import SpamDetectionClient
from grpc_clients.content_classifier_client import ContentClassifierClient
from models.enriched_comment import EnrichedComment
from utils.exceptions import EnrichmentError
from utils.parser import parse_raw_comment
from utils.validation import validate_comment_payload
from config.settings import (
    SPAM_SERVICE,
    LANGUAGE_SERVICE,
    CONTENT_CLASSIFIER_SERVICE,
)

logger = logging.getLogger(__name__)


class EnrichmentOperator(MapFunction):
    def open(self, runtime_context):
        self._subtask_index = runtime_context.get_index_of_this_subtask()

        self._spam_client = SpamDetectionClient(
            host=SPAM_SERVICE.host,
            port=SPAM_SERVICE.port,
            timeout_seconds=6.0,
        )
        self._lang_client = LanguageDetectionClient(
            host=LANGUAGE_SERVICE.host,
            port=LANGUAGE_SERVICE.port,
            timeout_seconds=6.0,
        )
        self._classifier_client = ContentClassifierClient(
            host=CONTENT_CLASSIFIER_SERVICE.host,
            port=CONTENT_CLASSIFIER_SERVICE.port,
            timeout_seconds=6.0,
        )

        self._executor = ThreadPoolExecutor(
            max_workers=3,
            thread_name_prefix="enrichment"
        )

        logger.info("EnrichmentOperator opened | subtask=%s", self._subtask_index)

    def map(self, raw: str) -> str:
        start = time.perf_counter()

        try:
            payload = parse_raw_comment(raw)
            validate_comment_payload(payload)

            comment_id   = str(payload["comment_id"])
            comment_text = str(payload["comment_text"])
            username     = str(payload["username"])
            user_id      = str(payload["user_id"])

            spam_future       = self._executor.submit(
                self._spam_client.check_comment,
                comment_id, comment_text, username, user_id,
            )
            lang_future       = self._executor.submit(
                self._lang_client.detect_language,
                comment_id, comment_text,
            )
            classifier_future = self._executor.submit(
                self._classifier_client.classify,
                comment_id, user_id, comment_text,
            )

            spam_result       = spam_future.result(timeout=6)
            lang_result       = lang_future.result(timeout=6)
            classifier_result = classifier_future.result(timeout=6)

            processing_ms = round((time.perf_counter() - start) * 1000, 2)

            enriched = EnrichedComment(
                comment_id=comment_id,
                comment_text=comment_text,
                username=username,
                user_id=user_id,
                is_spam=spam_result.is_spam,
                spam_score=spam_result.spam_score,
                triggered_signals=spam_result.triggered_signals,
                signal_scores=spam_result.signal_scores,
                language=lang_result.language,
                language_confidence=lang_result.confidence,
                content_label=classifier_result.label,
                content_confidence=classifier_result.confidence,
                content_tier=classifier_result.tier_used,
                enriched_at=datetime.now(timezone.utc).isoformat(),
                processing_ms=processing_ms,
            )

            logger.info(
                "Comment enriched | comment_id=%s is_spam=%s language=%s label=%s latency_ms=%s",
                comment_id,
                spam_result.is_spam,
                lang_result.language,
                classifier_result.label,
                processing_ms,
            )

            return json.dumps(enriched.to_dict(), ensure_ascii=False)

        except Exception as exc:
            logger.exception("Enrichment failed | error=%s raw=%s", str(exc), raw)
            return json.dumps(
                {"error": str(exc), "raw": raw},
                ensure_ascii=False,
            )

    def close(self):
        try:
            if hasattr(self, "_executor"):
                self._executor.shutdown(wait=True)
            if hasattr(self, "_spam_client"):
                self._spam_client.close()
            if hasattr(self, "_lang_client"):
                self._lang_client.close()
            if hasattr(self, "_classifier_client"):
                self._classifier_client.close()
            logger.info(
                "EnrichmentOperator closed | subtask=%s",
                getattr(self, "_subtask_index", "unknown"),
            )
        except Exception as exc:
            logger.error("Error during close | error=%s", str(exc))