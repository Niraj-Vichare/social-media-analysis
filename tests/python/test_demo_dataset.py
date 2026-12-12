"""The synthetic demo CSV (TARGET_SPEC §11): every row maps to a raw v1 message that the JSON Schema and the
Flink parser both accept, and the dataset has the intended shape."""
from __future__ import annotations

import csv
import json
import uuid
from collections import Counter

from conftest import REPO, assert_schema_valid
from flink_processor.contracts import parse_raw_comment

CSV_PATH = REPO / "services" / "Enterprise.FakeMetaProducer" / "Data" / "demo_comments.csv"


def rows():
    with CSV_PATH.open(encoding="utf-8", newline="") as handle:
        return list(csv.DictReader(handle))


def to_raw(row) -> dict:
    """Same mapping as the C# producer (source=csv, empty ParentId -> null)."""
    return {
        "schema_version": 1, "event_id": str(uuid.uuid4()), "source": "csv",
        "comment_id": row["CommentId"], "post_id": row["PostId"], "creator_id": int(row["CreatorId"]),
        "user_id": row["UserId"], "username": row["Username"], "text": row["Text"],
        "parent_comment_id": row["ParentId"] or None, "created_at": row["Timestamp"],
        "ingested_at": "2026-12-12T10:00:00Z",
    }


def test_every_row_is_a_valid_raw_message():
    data = rows()
    assert len(data) >= 300
    for row in data:
        message = to_raw(row)
        assert_schema_valid("comments.raw", message)
        parse_raw_comment(json.dumps(message))


def test_dataset_shape():
    data = rows()
    labels = Counter(r["ExpectedLabel"] for r in data)
    assert set(labels) == {"spam", "ham"} and 0.25 <= labels["spam"] / len(data) <= 0.35
    assert {r["CreatorId"] for r in data} == {"1001", "1002", "1003"}
    for creator in ("1001", "1002", "1003"):
        assert len({r["PostId"] for r in data if r["CreatorId"] == creator}) >= 3
    assert len({r["CommentId"] for r in data}) == len(data)
    ids = {r["CommentId"]: r for r in data}
    replies = [r for r in data if r["ParentId"]]
    assert replies and all(ids[r["ParentId"]]["PostId"] == r["PostId"] for r in replies)
    texts = Counter(r["Text"] for r in data if r["ExpectedLabel"] == "spam")
    assert texts.most_common(1)[0][1] >= 5  # duplicated spam text present
    assert any(any("ऀ" <= ch <= "ॿ" for ch in r["Text"]) for r in data)  # Hindi (Devanagari)
    assert any("¿" in r["Text"] or "¡" in r["Text"] for r in data)                 # Spanish


def test_usernames_are_obviously_synthetic():
    for row in rows():
        assert row["Username"].startswith(("demo_", "user")), row["Username"]
