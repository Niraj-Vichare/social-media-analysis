#!/usr/bin/env python3
"""Run every test suite of the repository and print one summary (regression run).

Suites: ``dotnet`` (every tests/*.Tests project), ``python`` (tests/python), ``frontend`` (lint + vitest).
The .NET projects are always rebuilt from scratch first: an incremental build can keep a stale DLL and report results
for code that no longer exists. Integration tests start their own Postgres/Redis/Kafka containers and need Docker;
``--unit-only`` leaves them out. All suites run even when one fails.

Not included: tests/e2e/run_flows.py (needs the running compose stack) and tests/python/test_flink_glue.py outside the
Flink image (skipped; see tests/python/README.md).

Python packages: tests/python/requirements-test.txt. Frontend packages: ``npm ci`` in social-media-frontend.
Exit code 0 when everything passed, otherwise 1.

Usage:
    python scripts/run_tests.py [--unit-only] [--suite dotnet|python|frontend]
"""

from __future__ import annotations

import argparse
import shutil
import subprocess
import sys
import time
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
FRONTEND = REPO_ROOT / "social-media-frontend"
SUITES = ("dotnet", "python", "frontend")


def steps(suite: str, unit_only: bool) -> list[tuple[str, list[str], Path]]:
    """Return ``(name, command, working directory)`` for one suite."""
    if suite == "python":
        return [("python", [sys.executable, "-m", "pytest", "tests/python", "-q"], REPO_ROOT)]
    if suite == "frontend":
        npm = shutil.which("npm") or "npm"  # resolves npm.cmd on Windows
        return [("frontend lint", [npm, "run", "lint"], FRONTEND), ("frontend tests", [npm, "run", "test"], FRONTEND)]

    result = []
    for project in sorted((REPO_ROOT / "tests").glob("*.Tests/*.csproj")):
        result.append((f"build {project.stem}", ["dotnet", "build", str(project), "--no-incremental", "--nologo", "-v", "q"], REPO_ROOT))
        command = ["dotnet", "test", str(project), "--no-build", "--nologo"]
        result.append((project.stem, command + (["--filter", "Category!=Integration"] if unit_only else []), REPO_ROOT))
    return result


def run(command: list[str], cwd: Path) -> int:
    """Run one command with its output visible; a missing program counts as a failure."""
    try:
        return subprocess.run(command, cwd=cwd, check=False).returncode
    except FileNotFoundError:
        print(f"ERROR: {command[0]} is not installed or not on PATH", file=sys.stderr)
        return 127


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--unit-only", action="store_true", help="skip tests that need Docker")
    parser.add_argument("--suite", choices=SUITES, action="append", help="run only this suite (repeatable)")
    args = parser.parse_args(argv)

    results = []
    for suite in args.suite or SUITES:
        for name, command, cwd in steps(suite, args.unit_only):
            print(f"\n== {name}", flush=True)
            started = time.monotonic()
            results.append((name, run(command, cwd), time.monotonic() - started))

    print("\nSummary")
    for name, code, seconds in results:
        print(f"  {'PASS' if code == 0 else 'FAIL'}  {name} ({seconds:.0f} s)")
    return 1 if any(code for _, code, _ in results) else 0


if __name__ == "__main__":
    sys.exit(main())
