"""Deterministic language detection on top of ``langdetect`` (ST-22).

``langdetect`` is probabilistic; with ``DetectorFactory.seed`` fixed, the same text always yields the
same answer. One ``detect_langs`` call returns both the language and its probability, so the label and
the confidence always belong together (the old code ran two independent detections).
"""
from __future__ import annotations

import threading
from dataclasses import dataclass

from langdetect import DetectorFactory, LangDetectException, detect_langs
from langdetect.detector_factory import init_factory

UNKNOWN = "unknown"
SEED = 0

_init_lock = threading.Lock()
_initialised = False


@dataclass(frozen=True)
class Detection:
    """Detected ISO-639-1 code (or ``unknown``) and its probability in [0, 1]."""

    language: str
    confidence: float


def initialise() -> None:
    """Seed the factory and load language profiles once (langdetect's lazy init is not thread-safe)."""
    global _initialised
    with _init_lock:
        if not _initialised:
            DetectorFactory.seed = SEED
            init_factory()
            _initialised = True


def detect(text: str) -> Detection:
    """Detect the language of ``text``.

    Text without detectable features (empty, emoji-only, digits) yields ``unknown`` with confidence 0.0;
    that is an expected outcome, not an error. Other exceptions propagate to the caller.
    """
    initialise()
    if not text or not text.strip():
        return Detection(UNKNOWN, 0.0)
    try:
        candidates = detect_langs(text)
    except LangDetectException:
        return Detection(UNKNOWN, 0.0)
    if not candidates:
        return Detection(UNKNOWN, 0.0)
    best = candidates[0]
    return Detection(best.lang, min(1.0, max(0.0, float(best.prob))))
