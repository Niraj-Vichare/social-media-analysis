import json
from typing import Any, Dict

from utils.exceptions import CommentParseError

# Maps PascalCase keys from FakeMetaProducer → snake_case keys expected by the operator
_KEY_MAP = {
    "CommentId": "comment_id",
    "Text":      "comment_text",
    "Username":  "username",
    "UserId":    "user_id",
    "MediaId":   "media_id",
    "ParentId":  "parent_id",
    "Timestamp": "timestamp",
}


def parse_raw_comment(raw: str) -> Dict[str, Any]:
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError as exc:
        raise CommentParseError("Invalid JSON payload") from exc

    if not isinstance(payload, dict):
        raise CommentParseError("Payload must be a JSON object")

    # Normalize PascalCase → snake_case if needed
    if "CommentId" in payload:
        payload = {_KEY_MAP.get(k, k): v for k, v in payload.items()}

    return payload