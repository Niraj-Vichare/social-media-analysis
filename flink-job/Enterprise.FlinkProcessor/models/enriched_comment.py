from dataclasses import dataclass, asdict
from typing import Any
 
 
@dataclass(frozen=True)
class EnrichedComment:
    comment_id: str
    comment_text: str
    username: str
    user_id: str
    is_spam: bool
    spam_score: float
    triggered_signals: list[str]
    signal_scores: dict[str, float]
    language: str
    language_confidence: float
    content_label: str
    content_confidence: float
    content_tier: str
    enriched_at: str
    processing_ms: float
 
    def to_dict(self) -> dict[str, Any]:
        return asdict(self)
