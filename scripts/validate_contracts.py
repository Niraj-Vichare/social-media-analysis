#!/usr/bin/env python3
"""Validate contracts/fixtures against contracts/kafka schemas (TARGET_SPEC §4; used by CI).

Fixture naming: ``<topic>.<valid|invalid>.<case>.json`` where ``<topic>`` is ``raw``,
``enriched`` or ``dlq`` (mapped to ``comments.<topic>.v1.schema.json``).
``valid`` fixtures must validate; ``invalid`` fixtures must be rejected. Formats (uuid,
date-time) are checked. Any unmapped fixture name is an error, so new fixtures can't be
silently skipped.

Requires: jsonschema, rfc3339-validator (for date-time). Exit 0 when every expectation holds.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import rfc3339_validator  # noqa: F401  - required: without it jsonschema silently skips date-time checks
from jsonschema import Draft202012Validator

REPO_ROOT = Path(__file__).resolve().parent.parent
SCHEMA_DIR = REPO_ROOT / "contracts" / "kafka"
FIXTURE_DIR = REPO_ROOT / "contracts" / "fixtures"
EXPECTATIONS = {"valid": True, "invalid": False}


def main() -> int:
    validators: dict[str, Draft202012Validator] = {}
    for schema_path in sorted(SCHEMA_DIR.glob("comments.*.v1.schema.json")):
        schema = json.loads(schema_path.read_text(encoding="utf-8"))
        Draft202012Validator.check_schema(schema)
        topic = schema_path.name.split(".")[1]
        validators[topic] = Draft202012Validator(schema, format_checker=Draft202012Validator.FORMAT_CHECKER)

    failures, checked = [], 0
    for fixture in sorted(FIXTURE_DIR.glob("*.json")):
        topic, kind, *_ = fixture.name.split(".") + ["", ""]
        if topic not in validators or kind not in EXPECTATIONS:
            failures.append(f"{fixture.name}: name does not match <raw|enriched|dlq>.<valid|invalid>.<case>.json")
            continue
        errors = list(validators[topic].iter_errors(json.loads(fixture.read_text(encoding="utf-8"))))
        checked += 1
        if EXPECTATIONS[kind] and errors:
            failures.append(f"{fixture.name}: expected valid, got: {errors[0].message}")
        elif not EXPECTATIONS[kind] and not errors:
            failures.append(f"{fixture.name}: expected invalid, but it validated")
        else:
            print(f"ok   {fixture.name}")

    for failure in failures:
        print(f"FAIL {failure}")
    print(f"{checked} fixture(s) checked against {len(validators)} schema(s); {len(failures)} failure(s).")
    return 1 if failures or not checked else 0


if __name__ == "__main__":
    sys.exit(main())
