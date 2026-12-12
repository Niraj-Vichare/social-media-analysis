"""Result of the LLM (Gemini) tier."""
from dataclasses import dataclass


@dataclass
class Tier3Result:
    """Gemini verdict. ``failed=True`` means no usable answer (disabled, API error, invalid output)."""

    label: str
    confidence: float
    reason: str
    latency_ms: int = 0
    failed: bool = False
