from dataclasses import dataclass


@dataclass
class RawComment:
    comment_id: str
    comment_text: str
    username: str
    user_id: str