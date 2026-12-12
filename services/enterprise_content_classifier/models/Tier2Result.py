"""Result of the zero-shot (BERT/BART) tier."""
from dataclasses import dataclass, field


@dataclass
class Tier2Result:
    """Best label/score of the zero-shot model. ``label`` is the top label even when below ``threshold``,
    so a later fallback can still use it; ``failed`` marks an inference error."""

    label: str
    confidence: float
    all_scores: dict[str, float] = field(default_factory=dict)
    latency_ms: float = 0.0
    failed: bool = False
    threshold: float = 1.0

    @property
    def is_confident(self) -> bool:
        """True only for a successful inference whose top score reaches the threshold (ST-16)."""
        return not self.failed and bool(self.label) and self.confidence >= self.threshold
