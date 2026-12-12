#!/usr/bin/env python3
"""Reset the local demo: wipe THIS compose project's data, rebuild, migrate and seed.

Steps:
    1. Ensure ``.env`` exists (scripts/generate_dev_secrets.py, merge-only, never overwrites).
    2. ``docker compose down --volumes --remove-orphans`` for the project in this repo's
       docker-compose.yml only (project name ``social-media-analysis``). Other projects and
       unrelated Docker volumes are not touched. This DELETES the database, Kafka topics, Redis
       data, Flink checkpoints and the creator signing keys of this project.
    3. ``docker compose up -d --build``. db-migrator runs first; compose fails if it fails.
    4. Seed the demo creators (scripts/demo_seed.py), which asserts ids 1001-1003.
    5. Optional ``--produce``: replay the synthetic CSV once (fake-meta-producer, profile demo).

Nothing is deleted unless ``--yes`` is given. Exit code 0 on success, otherwise the failing
step's exit code (2 when ``--yes`` is missing).

Usage:
    python scripts/demo_reset.py --yes [--produce] [--base-url http://localhost:3000]
"""

from __future__ import annotations

import argparse
import subprocess
import sys
from collections.abc import Callable
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent
REPO_ROOT = SCRIPTS_DIR.parent
COMPOSE_FILE = REPO_ROOT / "docker-compose.yml"
PROJECT_NAME = "social-media-analysis"  # must match `name:` in docker-compose.yml
CREDENTIALS_FILE = REPO_ROOT / ".demo-credentials.json"

sys.path.insert(0, str(SCRIPTS_DIR))
import demo_seed  # noqa: E402  (sibling script, stdlib only)
import generate_dev_secrets  # noqa: E402


def compose(*args: str) -> int:
    """Run ``docker compose`` pinned to this repo's file and project; returns the exit code."""
    cmd = ["docker", "compose", "-f", str(COMPOSE_FILE), "-p", PROJECT_NAME, *args]
    print("$ " + " ".join(cmd[2:]))
    return subprocess.run(cmd, cwd=REPO_ROOT, check=False).returncode


def remove_stale_credentials() -> int:
    """Passwords in an old credentials file belong to the wiped database."""
    CREDENTIALS_FILE.unlink(missing_ok=True)
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Wipe and re-create the local demo stack.")
    parser.add_argument("--yes", action="store_true",
                        help="confirm deletion of this project's volumes (required)")
    parser.add_argument("--produce", action="store_true",
                        help="after seeding, replay the synthetic CSV once")
    parser.add_argument("--base-url", default=demo_seed.DEFAULT_BASE_URL)
    args = parser.parse_args(argv)

    if not args.yes:
        print(f"This deletes ALL data of compose project '{PROJECT_NAME}' (Postgres, Kafka, Redis, "
              "Flink checkpoints, creator signing keys) and rebuilds the stack.\n"
              "Re-run with --yes to confirm.", file=sys.stderr)
        return 2

    # --profile flags so profiled containers are stopped too (a running one would pin its volumes).
    # .env comes first: compose interpolates ${VAR:?} even for `down`.
    steps: list[tuple[str, Callable[[], int]]] = [
        ("ensure .env", lambda: generate_dev_secrets.main([])),
        ("stop stack and delete volumes",
         lambda: compose("--profile", "demo", "--profile", "tools", "down", "--volumes", "--remove-orphans")),
        ("remove stale demo credentials", remove_stale_credentials),
        ("build and start (runs db-migrator)", lambda: compose("up", "-d", "--build")),
        ("seed demo creators", lambda: demo_seed.main(["--base-url", args.base_url])),
    ]
    if args.produce:
        steps.append(("replay synthetic CSV",
                      # `run` returns the producer's exit code; `up --exit-code-from` would abort
                      # as soon as the one-shot kafka-init dependency exits.
                      lambda: compose("--profile", "demo", "run", "--rm", "--build", "fake-meta-producer")))

    for name, step in steps:
        print(f"== {name}")
        code = step()
        if code != 0:
            print(f"ERROR: step '{name}' failed with exit code {code}.", file=sys.stderr)
            return code

    print("Demo reset complete.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
