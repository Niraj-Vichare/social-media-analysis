from utils.exceptions import CommentValidationError

REQUIRED_FIELDS = ("comment_id", "comment_text", "username", "user_id")


def validate_comment_payload(payload: dict) -> None:
    missing = [field for field in REQUIRED_FIELDS if field not in payload]
    if missing:
        raise CommentValidationError(
            f"Missing required fields: {', '.join(missing)}"
        )

    comment_text = str(payload.get("comment_text", "")).strip()
    if not comment_text:
        raise CommentValidationError("comment_text cannot be empty")