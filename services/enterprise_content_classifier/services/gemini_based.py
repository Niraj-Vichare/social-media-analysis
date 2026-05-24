import logging
import json
from time import monotonic 
from typing import Tuple

# Standardized SDK imports
from google import genai
from google.genai import types

from config.setting import get_settings,get_logger
from config.categories import LABELS, CATEGORIES  
from models.Tier3Result import Tier3Result

logger = get_logger(__name__)


class GeminiBasedClassifier:
    """
    Wraps Google Gemini Flash for comment classification.
    """
    def __init__(self):
        cfg = get_settings()

        if not cfg.llm_enabled:
            logger.info("Tier 3 (Gemini) is disabled via llm_enabled=False. Skipping model init.")
            self._enabled = False
            return
        
        if not cfg.gemini_api_key:
            logger.error(
                "llm_enabled=True but GEMINI_API_KEY is not set. "
                "Tier 3 will return failed=True on every call."
            )
            self._enabled = False
            return

        self._client = genai.Client(api_key=cfg.gemini_api_key)
        self._model_name = "gemini-2.0-flash"  # Active standard production model
        self._enabled = True  

        self._config = types.GenerateContentConfig(
            temperature=0.0,
            max_output_tokens=150,
            response_mime_type="application/json",
            response_schema=types.Schema(
                type=types.Type.OBJECT,
                properties={
                    "label": types.Schema(type=types.Type.STRING, enum=LABELS),
                    "confidence": types.Schema(type=types.Type.NUMBER),
                    "reason": types.Schema(type=types.Type.STRING),
                },
                required=["label", "confidence", "reason"],
            )
        )

    def _build_prompt(self, comment: str) -> str:
        """
        Build the classification prompt sent to Gemini.
        """
        category_lines = []

        # FIX: Corrected loop variable references and scopes
        for category in CATEGORIES:
            examples = category.get("examples", [])[:2]
            examples_str = " | ".join(f'"{e}"' for e in examples)
            category_lines.append(
                f'- {category["label"]}: {category["description"]}\n'
                f'  Examples: {examples_str}'
            )
            
        categories_block = "\n".join(category_lines)
        valid_labels = ", ".join(f'"{l}"' for l in LABELS)

        return f"""You are a comment classifier for an Instagram analytics platform. 
Your job is to read a user comment and classify it into exactly one category.

CATEGORIES:
{categories_block}

RULES:
1. Choose exactly one label from this list: {valid_labels}
2. Set confidence between 0.0 and 1.0 (how certain you are).
3. Write a short reason (max 5 words) explaining your choice.

COMMENT TO CLASSIFY:
"{comment}"
"""

    def _parse_gemini_response(self, response_text: str) -> Tuple[str, float, str]:
        """
        Parses safe JSON output structural format validated by SDK.
        """
        data = json.loads(response_text)
        label = data.get("label", "")
        confidence = float(data.get("confidence", 0.0))
        reason = data.get("reason", "")

        if label not in LABELS:
            raise ValueError(f"Returned invalid label: {label}")

        return label, confidence, reason
    
    def classify(self, comment: str) -> Tier3Result:
        """
        Classify a comment using Gemini Flash.
        """
        if not self._enabled:
            return Tier3Result(label="", confidence=0.0,reason="LLM disabled in settings", latency_ms=0, failed=True)
        
        if not comment.strip():
            logger.warning("Received empty comment for classification")
            return Tier3Result(label="", confidence=0.0, reason="Empty comment", latency_ms=0, failed=True)

        
        prompt = self._build_prompt(comment)
        t0 = monotonic() 

        try:
            # FIX: Correct google-genai SDK runtime calling pattern
            response = self._client.models.generate_content(
                model=self._model_name,
                contents=prompt,
                config=self._config
            )
            latency_ms = int((monotonic() - t0) * 1000)

            label, confidence, reason = self._parse_gemini_response(response.text)

        except (ValueError, json.JSONDecodeError) as exc:
            latency_ms = int((monotonic() - t0) * 1000)
            logger.error("Tier 3 parse error | latency_ms=%d error=%s", latency_ms, exc)
            return Tier3Result(label="", confidence=0.0, reason=str(exc), latency_ms=latency_ms, failed=True)

        except Exception as exc:
            latency_ms = int((monotonic() - t0) * 1000)
            logger.error("Tier 3 API error | latency_ms=%d error=%s", latency_ms, exc)
            return Tier3Result(label="", confidence=0.0, reason=str(exc), latency_ms=latency_ms, failed=True)

        logger.info(
            "Tier 3 complete | label=%s confidence=%.2f reason=%s latency_ms=%d",
            label, confidence, reason, latency_ms,
        )

        return Tier3Result(
            label=label,
            confidence=confidence,
            reason=reason,
            latency_ms=latency_ms,
            failed=False,
        )
