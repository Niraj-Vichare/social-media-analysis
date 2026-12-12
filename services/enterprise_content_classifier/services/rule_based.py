"""
Tier 1: Rule-Based Classifier

Fastest layer (10-20ms). Pure keyword/pattern matching — no ML, no model loading.
Handles the ~60% of comments that are unambiguous.

Scoring rationale:
  Signals are designed to be independent indicators. Each additional
  independent signal multiplicatively reduces the chance of a false positive.
  1 signal: plausible match  → 0.60
  2 signals: likely match    → 0.80
  3+ signals: strong match   → 0.95
  These are calibrated against the Tier 1 threshold (default 0.85),
  meaning 1-2 signals deliberately escalate to Tier 2.
"""
import re

from enterprise_content_classifier.config.categories import CATEGORIES
from enterprise_content_classifier.config.setting import get_logger
from enterprise_content_classifier.models.Tier1Result import Tier1Result

logger = get_logger(__name__)

_SIGNAL_CONFIDENCE: dict[int, float] = {
    0: 0.00,
    1: 0.60,
    2: 0.80,
}
_SIGNAL_CONFIDENCE_DEFAULT = 0.95


def _term_pattern(term: str) -> re.Pattern:
    """Whole-word match for a keyword or phrase.

    Boundaries are only asserted on sides that start/end with a word character, so terms beginning or
    ending with emoji/punctuation still match (``\\b`` next to a non-word char never does; ST-18).
    Phrases used to match as bare substrings ("love the" inside "glove they").
    """
    escaped = re.escape(term.lower())
    prefix = r"(?<!\w)" if re.match(r"\w", term) else ""
    suffix = r"(?!\w)" if re.search(r"\w$", term) else ""
    return re.compile(prefix + escaped + suffix)


class RuleBasedClassifier:
    """Tier 1: keyword/pattern signals per category; confidence grows with the number of matched signals."""

    def __init__(self) -> None:
        self.complied: dict[str, dict[str, list[tuple[str, re.Pattern]]]] = {}

        for category in CATEGORIES:
            label = category["label"]
            keyword_config = category.get("keywords", {})
            self.complied[label] = {}

            for key_type, items in keyword_config.items():
                self.complied[label][key_type] = [(term, _term_pattern(term)) for term in items]

    def classify(self, comment: str, confidence_threshold: float) -> Tier1Result:
        """
        Classify a comment using rule-based signals.

        Always returns a Tier1Result. Check .confidence against the
        threshold at the call site to decide whether to escalate to Tier 2.

        Args:
            comment:              Raw comment text.
            confidence_threshold: Minimum score to be considered confident.

        Returns:
            Tier1Result with best label and confidence.
            If no label clears the threshold, label="" and confidence=0.0.
        """
        comment_lower = comment.lower()

        if not comment_lower:
            logger.warning("Received empty comment for classification")
            return Tier1Result(label="", confidence=0.0, matched_signals=[], all_rules={})

        all_scores: dict[str, float] = {}
        best_label = ""
        best_score = -1.0
        best_signals: list[str] = []

        for cat in CATEGORIES:
            label = cat["label"]
            matched_signals = self._match_signals(comment_lower, label)
            confidence = self._score(len(matched_signals))
            all_scores[label] = confidence

            if confidence > best_score:
                best_score = confidence
                best_label = label
                best_signals = matched_signals

        if best_score >= confidence_threshold:
            logger.info(
                "Tier 1 confident | label=%s confidence=%.2f signals=%s",
                best_label, best_score, best_signals,
            )
            return Tier1Result(
                label=best_label,
                confidence=best_score,
                matched_signals=best_signals,
                all_rules=all_scores,
            )

        logger.debug(
            "Tier 1 not confident | best_label=%s best_score=%.2f — escalating",
            best_label, best_score,
        )
        return Tier1Result(
            label="",
            confidence=0.0,
            matched_signals=[],
            all_rules=all_scores,
        )

    def _score(self, n_signals: int) -> float:
        """Convert number of matched signals to a confidence score."""
        return _SIGNAL_CONFIDENCE.get(n_signals, _SIGNAL_CONFIDENCE_DEFAULT)

    def _match_signals(self, comment: str, label: str) -> list[str]:
        """Return list of signal identifiers that matched in the comment."""
        matched_signals = []
        for key_type, entries in self.complied.get(label, {}).items():
            for term, pattern in entries:
                if pattern.search(comment):
                    matched_signals.append(f"{key_type}:{term}")
        return matched_signals

