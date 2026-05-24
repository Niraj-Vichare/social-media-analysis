from time import monotonic, time 

import torch

from config.setting import get_settings
from models.Tier2Result import Tier2Result
from transformers import pipeline as hf_pipeline
from config.categories import LABELS
from config.setting import get_logger
logger = get_logger(__name__)

class ZeroShotClassifier:

    def __init__(self)->None:
        cfg = get_settings()
        if torch.cuda.is_available():
            self.device = torch.device("cuda")
        elif torch.backends.mps.is_available():
            self.device = torch.device("mps")
        else:
            self.device = torch.device("cpu")
        logger.info("Loading zero-shot model: %s on %s", cfg.tier2_model, self.device)

        t0 = monotonic()
        self.pipe = hf_pipeline("zero-shot-classification", model=cfg.tier2_model, device=self.device)
        logger.info("Model loaded in %.2fs", monotonic() - t0)

    
    def classify(self,comment:str,multi_label:bool,confidence_threshold:float)->Tier2Result:
        """
        Classify a comment using rule-based signals.

        Always returns a Tier2Result. Check `.is_confident` to decide
        whether to escalate to Tier 2.

        Args:
            text:                 Raw comment text.
            multi_label:          Whether to allow multiple labels.
            confidence_threshold: Minimum score to be considered confident.

        Returns:
            Tier2Result with best label and confidence.
            If no label clears the threshold, confidence == 0.0.
        """    
        if not comment:
            logger.warning("Received empty comment for classification")
            return Tier2Result(label="", confidence=0.0, all_scores={})
        
        try:
            t0 = monotonic()
            raw = self.pipe(comment, candidate_labels=LABELS, hypothesis_template="This comment is {}.", multi_label=multi_label)
        except Exception as e:
            latency_ms = int((monotonic() - t0) * 1000)
            logger.error("Tier 2 inference failed: %s", e)
            return Tier2Result(label="", confidence=0.0, latency_ms=latency_ms, failed=True)

        latency_ms = int((monotonic() - t0) * 1000)
        all_scores = dict(zip(raw["labels"], raw["scores"]))
        best_label = raw["labels"][0]
        best_score = raw["scores"][0]
        logger.info(
            "Tier 2 complete | label=%s confidence=%.2f latency_ms=%d above_threshold=%s",
            best_label, best_score, latency_ms, best_score >= confidence_threshold,
        )
        return Tier2Result(
            label=best_label if best_score >= confidence_threshold else "",
            confidence=best_score if best_score >= confidence_threshold else 0.0,
            all_scores=all_scores,
            latency_ms=latency_ms,
        )


def get_zero_shot_classifier() -> ZeroShotClassifier:
    global _zero_shot_classifier
    if _zero_shot_classifier is None:
        _zero_shot_classifier = ZeroShotClassifier()
    return _zero_shot_classifier