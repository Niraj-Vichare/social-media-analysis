from dataclasses import dataclass,field
from enterprise_content_classifier.config.setting import get_settings

@dataclass
class Tier1Result:
    """
    Typed result from Tier 1.
    Always populated — confidence=0.0 means "no match, escalate".
    Avoids None return type ambiguity.
    """
    label: str
    confidence: float
    matched_signals: list[str] = field(default_factory=list)
    all_rules: dict[str, float] = field(default_factory=dict)

    @property
    def is_confident(self) -> bool:
        return self.confidence >= get_settings().rulebased_threshold