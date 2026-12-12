"""Shared pytest setup: import paths for the Flink job, Python services and tools, plus contract helpers.

Run from the repository root:  ``python -m pytest tests/python``  (see tests/python/README.md).
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator, FormatChecker

REPO = Path(__file__).resolve().parents[2]
for path in (REPO, REPO / "flink-job" / "Enterprise.FlinkProcessor", REPO / "services", REPO / "tools" / "dlq-replay"):
    if str(path) not in sys.path:
        sys.path.insert(0, str(path))

CONTRACTS = REPO / "contracts"
FIXTURES = CONTRACTS / "fixtures"


def schema_validator(topic: str) -> Draft202012Validator:
    """Draft 2020-12 validator for ``contracts/kafka/<topic>.v1.schema.json`` with format assertions (uuid, date-time)."""
    schema = json.loads((CONTRACTS / "kafka" / f"{topic}.v1.schema.json").read_text(encoding="utf-8"))
    return Draft202012Validator(schema, format_checker=FormatChecker())


def assert_schema_valid(topic: str, message: dict) -> None:
    """Fail with every schema error listed."""
    errors = [f"{list(e.path)}: {e.message}" for e in schema_validator(topic).iter_errors(message)]
    assert not errors, errors


@pytest.fixture
def raw_fixture_text():
    """Return the raw text of a fixture file by name."""
    return lambda name: (FIXTURES / name).read_text(encoding="utf-8").strip()
