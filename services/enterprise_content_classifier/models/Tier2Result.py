from dataclasses import dataclass, field


@dataclass
class Tier2Result:
    label: str
    confidence: float
    all_scores: dict[str, float] = field(default_factory=dict)
    latency_ms: float = 0.0
    failed: bool = False

    @property
    def is_confident(self) -> bool:
        return self.confidence >= 0.0 and not self.failed
