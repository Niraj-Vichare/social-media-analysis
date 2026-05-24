from dataclasses import dataclass


@dataclass
class Tier3Result:
    label:      str
    confidence: float
    reason:     str              # Gemini explains WHY it chose this label
    latency_ms: int = 0
    failed:     bool = False     # True = caller should use safe default
    

