import json
from typing import Any, Dict

from utils.exceptions import CommentParseError


def parse_raw_comment(raw: str) -> Dict[str, Any]:
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise CommentParseError("Invalid JSON payload") from exc

    if not isinstance(payload, dict):
        raise CommentParseError("Payload must be a JSON object")

    return payload