"""Tier orchestration (pure logic, no gRPC): rules -> zero-shot -> Gemini -> fallback.

Fallback rule (ST-15): when no tier is confident, or Gemini is disabled/fails/is below ``llm_threshold``,
the answer is the best available lower-tier guess -- the zero-shot top label if inference succeeded,
else the best rule score if any signal matched, else ``unknown``. A label is never empty.
``failed`` is True only when an inference error left nothing better than ``unknown``.
"""
from __future__ import annotations

from dataclasses import dataclass, field
from typing import Optional

from enterprise_content_classifier.config.setting import Settings
from enterprise_content_classifier.models.Tier2Result import Tier2Result
from enterprise_content_classifier.services.gemini_based import GeminiBasedClassifier
from enterprise_content_classifier.services.rule_based import RuleBasedClassifier
from enterprise_content_classifier.services.bert_based import ZeroShotClassifier

UNKNOWN_LABEL = "unknown"


@dataclass(frozen=True)
class Classification:
    """Final verdict returned to the gRPC layer."""

    label: str
    confidence: float
    tier: str
    failed: bool = False
    reason: str = ""
    all_scores: dict[str, float] = field(default_factory=dict)
    matched_signals: list[str] = field(default_factory=list)


class TieredClassifier:
    """Runs the tiers in order and applies the fallback rule. Tier 2/3 are optional (``None``/disabled)."""

    def __init__(
        self,
        settings: Settings,
        rules: RuleBasedClassifier,
        bert: Optional[ZeroShotClassifier] = None,
        gemini: Optional[GeminiBasedClassifier] = None,
    ):
        self._settings = settings
        self._rules = rules
        self._bert = bert
        self._gemini = gemini if gemini is not None and gemini.enabled else None

    def classify(self, text: str) -> Classification:
        """Classify ``text``. Never returns an empty label; tier errors are folded into the fallback."""
        cfg = self._settings
        tier1 = self._rules.classify(text, cfg.rulebased_threshold)
        if tier1.label and tier1.confidence >= cfg.rulebased_threshold:
            return Classification(tier1.label, tier1.confidence, "rule_based",
                                  all_scores=dict(tier1.all_rules), matched_signals=list(tier1.matched_signals))

        tier2: Optional[Tier2Result] = None
        if self._bert is not None:
            tier2 = self._bert.classify(comment=text, multi_label=False, confidence_threshold=cfg.ml_threshold)
            if tier2.is_confident:
                return Classification(tier2.label, tier2.confidence, "bert", all_scores=dict(tier2.all_scores))

        notes = ["bert_failed"] if tier2 is not None and tier2.failed else []
        if self._gemini is not None:
            tier3 = self._gemini.classify(text)
            if not tier3.failed and tier3.label and tier3.confidence >= cfg.llm_threshold:
                return Classification(tier3.label, tier3.confidence, "gemini", reason=tier3.reason)
            notes.append("gemini_failed" if tier3.failed else "gemini_low_confidence")
        return self._fallback(tier1.all_rules, tier2, notes)

    @staticmethod
    def _fallback(rule_scores: dict[str, float], tier2: Optional[Tier2Result], notes: list[str]) -> Classification:
        reason = ",".join(notes) or "below all thresholds"
        if tier2 is not None and not tier2.failed and tier2.label:
            return Classification(tier2.label, tier2.confidence, "bert_fallback", reason=reason,
                                  all_scores=dict(tier2.all_scores))
        if rule_scores:
            best = max(rule_scores, key=rule_scores.get)
            if rule_scores[best] > 0.0:
                return Classification(best, rule_scores[best], "rule_based_fallback", reason=reason,
                                      all_scores=dict(rule_scores))
        failed = tier2 is not None and tier2.failed
        return Classification(UNKNOWN_LABEL, 0.0, "rule_based_fallback", failed=failed, reason=reason,
                              all_scores=dict(rule_scores))
