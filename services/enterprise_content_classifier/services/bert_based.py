"""Tier 2: zero-shot classification with a Hugging Face NLI model (default ``facebook/bart-large-mnli``).

``torch``/``transformers`` are imported lazily in the constructor so the rest of the service (and its
tests) does not need them. Inference is serialised through a bounded semaphore: one shared CPU model
served by many gRPC threads only thrashes (ST-16).
"""
from __future__ import annotations

import threading
from time import monotonic
from typing import Any, Callable, Optional

from enterprise_content_classifier.config.categories import LABELS
from enterprise_content_classifier.config.setting import Settings, get_logger
from enterprise_content_classifier.models.Tier2Result import Tier2Result

logger = get_logger(__name__)
HYPOTHESIS_TEMPLATE = "This comment is {}."


class ZeroShotClassifier:
    """Wraps a zero-shot pipeline. ``pipe`` may be injected (tests); otherwise the model is loaded here."""

    def __init__(self, settings: Settings, pipe: Optional[Callable[..., Any]] = None) -> None:
        self._gate = threading.BoundedSemaphore(settings.inference_concurrency)
        if pipe is not None:
            self.pipe = pipe
            return
        import torch  # heavy; only when the BERT tier is enabled
        from transformers import pipeline as hf_pipeline

        if settings.torch_num_threads:
            torch.set_num_threads(settings.torch_num_threads)
        device = "cuda" if torch.cuda.is_available() else "cpu"
        logger.info("loading zero-shot model", extra={"model": settings.tier2_model, "device": device})
        started = monotonic()
        self.pipe = hf_pipeline("zero-shot-classification", model=settings.tier2_model, device=device)
        logger.info("zero-shot model loaded", extra={"seconds": round(monotonic() - started, 2)})

    def classify(self, comment: str, multi_label: bool, confidence_threshold: float) -> Tier2Result:
        """Return the top label and score (even when below the threshold; see ``Tier2Result.is_confident``).

        Inference errors are caught and reported as ``failed=True`` (the caller falls back to other tiers).
        """
        if not comment or not comment.strip():
            return Tier2Result(label="", confidence=0.0, threshold=confidence_threshold)
        started = monotonic()
        try:
            with self._gate:
                # One forward pass for all labels instead of one per label (about 2x faster on CPU).
                raw = self.pipe(comment, candidate_labels=LABELS, hypothesis_template=HYPOTHESIS_TEMPLATE,
                                multi_label=multi_label, batch_size=len(LABELS))
            all_scores = {str(k): float(v) for k, v in zip(raw["labels"], raw["scores"])}
            best_label, best_score = str(raw["labels"][0]), float(raw["scores"][0])
        except Exception as exc:  # defined outcome: failed tier, caller falls back
            logger.error("tier 2 inference failed", extra={"error_type": type(exc).__name__})
            return Tier2Result(label="", confidence=0.0, latency_ms=int((monotonic() - started) * 1000),
                               failed=True, threshold=confidence_threshold)
        return Tier2Result(label=best_label, confidence=best_score, all_scores=all_scores,
                           latency_ms=int((monotonic() - started) * 1000), threshold=confidence_threshold)
