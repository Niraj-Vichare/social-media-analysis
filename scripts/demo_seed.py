#!/usr/bin/env python3
"""Seed the three demo creators through the public API (TARGET_SPEC §3, §11, §12).

Flow, all through the gateway (default http://localhost:3000):
    1. wait for the gateway (/healthz) and creator-service (/.well-known/openid-configuration);
    2. for each creator in db/seed/demo_creators.json: register, assert the expected creator id
       (1001, 1002, 1003 on a fresh database), log in, and connect a synthetic Instagram account;
    3. write the generated passwords to .demo-credentials.json (gitignored, mode 0600).

Re-running is safe: an already-registered creator is logged in with the password stored in
.demo-credentials.json, and an already-connected Instagram account is left alone.
Only emails and the credentials file path are printed, never passwords or tokens.

Exit code 0 on success, 1 on any failure (with a reason and, for id mismatches, the reset command).

Usage:
    python scripts/demo_seed.py [--base-url http://localhost:3000] [--timeout 600] [--credentials-file PATH]
"""

from __future__ import annotations

import argparse
import json
import os
import secrets
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any

REPO_ROOT = Path(__file__).resolve().parent.parent
SEED_FILE = REPO_ROOT / "db" / "seed" / "demo_creators.json"
CREDENTIALS_FILE = REPO_ROOT / ".demo-credentials.json"
DEFAULT_BASE_URL = "http://localhost:3000"
REQUEST_TIMEOUT_S = 15
POLL_INTERVAL_S = 3
MAX_RATE_LIMIT_WAIT_S = 65          # login/register are limited to 10/min per IP
FAKE_TOKEN_LIFETIME = timedelta(days=60)
CSRF_HEADER = {"X-Requested-With": "sma-web"}
RESET_HINT = "Reset the demo database with: python scripts/demo_reset.py --yes"


class SeedError(Exception):
    """A seeding step failed; the message is safe to print (no secrets)."""


@dataclass
class ApiResult:
    """Decoded API response: HTTP status plus the parsed envelope (or None)."""

    status: int
    body: dict[str, Any] | None

    @property
    def data(self) -> Any:
        return (self.body or {}).get("data")

    @property
    def message(self) -> str:
        return str((self.body or {}).get("message") or "")


def request(base_url: str, method: str, path: str, payload: dict[str, Any] | None = None,
            token: str | None = None) -> ApiResult:
    """Send one JSON request. HTTP errors are returned as results; network errors raise."""
    headers = {"Accept": "application/json", **CSRF_HEADER}
    data = None
    if payload is not None:
        data = json.dumps(payload).encode("utf-8")
        headers["Content-Type"] = "application/json"
    if token:
        headers["Authorization"] = f"Bearer {token}"
    req = urllib.request.Request(base_url + path, data=data, method=method, headers=headers)

    for _ in range(2):  # at most one retry, only after a 429
        try:
            with urllib.request.urlopen(req, timeout=REQUEST_TIMEOUT_S) as resp:
                return ApiResult(resp.status, _decode(resp.read()))
        except urllib.error.HTTPError as err:
            if err.code == 429:
                wait = _retry_after_s(err.headers.get("Retry-After"))
                print(f"  rate limited on {path}; waiting {wait}s")
                time.sleep(wait)
                continue
            return ApiResult(err.code, _decode(err.read()))
    raise SeedError(f"{method} {path} is still rate limited after waiting")


def _retry_after_s(header: str | None) -> int:
    """Seconds to wait after a 429, capped. Anything but a whole number (the header may be a date) means the cap."""
    return min(int(header), MAX_RATE_LIMIT_WAIT_S) if header and header.isascii() and header.isdigit() else MAX_RATE_LIMIT_WAIT_S


def _decode(raw: bytes) -> dict[str, Any] | None:
    try:
        parsed = json.loads(raw) if raw else None
    except ValueError:
        return None
    return parsed if isinstance(parsed, dict) else None


def wait_until_ready(base_url: str, timeout_s: int) -> None:
    """Poll the gateway, then creator-service through it, until both answer 200."""
    deadline = time.monotonic() + timeout_s
    for label, path in (("gateway", "/healthz"), ("creator-service", "/.well-known/openid-configuration")):
        print(f"Waiting for {label} ({base_url}{path}) ...")
        while True:
            try:
                with urllib.request.urlopen(base_url + path, timeout=REQUEST_TIMEOUT_S) as resp:
                    if resp.status == 200:
                        break
            except (urllib.error.URLError, ConnectionError, TimeoutError):
                pass  # not up yet; keep polling until the deadline
            if time.monotonic() > deadline:
                raise SeedError(f"{label} not ready after {timeout_s}s. Check: docker compose ps")
            time.sleep(POLL_INTERVAL_S)


def creator_id_of(data: Any) -> int | None:
    """Extract creatorId from `{creator: {...}}` or a bare creator object."""
    if not isinstance(data, dict):
        return None
    creator = data.get("creator", data)
    value = creator.get("creatorId") if isinstance(creator, dict) else None
    try:
        return int(value) if value is not None else None
    except (TypeError, ValueError):
        return None


def new_password() -> str:
    """32 URL-safe chars (~190 bits); satisfies the 12-128 char policy (TARGET_SPEC §2)."""
    return secrets.token_urlsafe(24)


class CredentialStore:
    """Demo credential records keyed by email, persisted as JSON with owner-only permissions.

    Saved right after each registration, so a later failure never loses a password the
    database already knows.
    """

    def __init__(self, path: Path, base_url: str) -> None:
        self.path = path
        self.base_url = base_url
        self.records: dict[str, dict[str, Any]] = {}

    def load(self) -> None:
        if not self.path.exists():
            return
        try:
            stored = json.loads(self.path.read_text(encoding="utf-8"))
            self.records = {c["email"]: c for c in stored.get("creators", []) if c["password"]}
        except (ValueError, KeyError, TypeError):
            raise SeedError(f"{self.path} is unreadable; delete it or reset the demo") from None

    def save(self) -> None:
        content = json.dumps({"gatewayUrl": self.base_url,
                              "generatedAt": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
                              "creators": list(self.records.values())}, indent=2)
        tmp = self.path.with_suffix(".json.tmp")
        fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(content + "\n")
        os.replace(tmp, self.path)


def seed_creator(base_url: str, spec: dict[str, Any], store: CredentialStore) -> None:
    """Register (or reuse), verify the creator id, log in and connect Instagram for one creator.

    Raises SeedError on any failure, including an id other than ``expectedCreatorId``.
    """
    email, expected_id = spec["email"], int(spec["expectedCreatorId"])
    password = new_password()
    reg = request(base_url, "POST", "/api/auth/register",
                  {"email": email, "password": password, "displayName": spec["displayName"]})

    record = {"creatorId": None, "email": email, "password": password,
              "displayName": spec["displayName"], "instagramUserId": spec["instagramUserId"],
              "instagramUsername": spec["instagramUsername"]}
    if reg.status in (200, 201):
        actual_id = creator_id_of(reg.data)
        store.records[email] = {**record, "creatorId": actual_id}
        store.save()
        print(f"  registered {email}")
    elif reg.status == 409 and email in store.records:
        password, actual_id = store.records[email]["password"], None
        print(f"  {email} already registered; reusing stored credentials")
    elif reg.status == 409:
        raise SeedError(f"{email} already exists but its password is not in {store.path.name}. {RESET_HINT}")
    else:
        raise SeedError(f"register {email} failed: HTTP {reg.status} {reg.message}".rstrip())

    login = request(base_url, "POST", "/api/auth/login", {"email": email, "password": password})
    token = login.data.get("accessToken") if isinstance(login.data, dict) else None
    if login.status != 200 or not token:
        raise SeedError(f"login {email} failed: HTTP {login.status} {login.message}".rstrip())
    if actual_id is None:
        actual_id = creator_id_of(login.data)

    if actual_id != expected_id:
        raise SeedError(
            f"{email} got creator id {actual_id}, expected {expected_id}. Demo data (CSV, Instagram ids) "
            f"assumes ids 1001-1003, which only holds on a fresh database. {RESET_HINT}")

    me = request(base_url, "GET", "/api/me", token=token)
    instagram = me.data.get("instagram") if isinstance(me.data, dict) else None
    if isinstance(instagram, dict) and instagram.get("connected"):
        print(f"  Instagram already connected for {email}")
    else:
        expires_at = (datetime.now(timezone.utc) + FAKE_TOKEN_LIFETIME).strftime("%Y-%m-%dT%H:%M:%SZ")
        connect = request(base_url, "POST", "/api/creator/instagram", {
            "instagramUserId": spec["instagramUserId"],
            "username": spec["instagramUsername"],
            "accessToken": f"demo-fake-token-{secrets.token_hex(16)}",  # synthetic, never valid at Meta
            "expiresAt": expires_at,
        }, token=token)
        if connect.status not in (200, 201, 204):
            raise SeedError(f"connect Instagram for {email} failed: HTTP {connect.status} {connect.message}".rstrip())
        print(f"  connected synthetic Instagram account {spec['instagramUsername']}")

    store.records[email] = {**record, "creatorId": actual_id, "password": password}


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Register and connect the demo creators.")
    parser.add_argument("--base-url", default=DEFAULT_BASE_URL)
    parser.add_argument("--timeout", type=int, default=600, help="seconds to wait for readiness")
    parser.add_argument("--credentials-file", type=Path, default=CREDENTIALS_FILE)
    args = parser.parse_args(argv)
    base_url = args.base_url.rstrip("/")
    store = CredentialStore(args.credentials_file, base_url)

    try:
        specs = json.loads(SEED_FILE.read_text(encoding="utf-8"))["creators"]
        wait_until_ready(base_url, args.timeout)
        store.load()
        for spec in specs:
            print(f"Seeding {spec['email']} (expected id {spec['expectedCreatorId']})")
            seed_creator(base_url, spec, store)
        store.save()
    except SeedError as err:
        print(f"ERROR: {err}", file=sys.stderr)
        return 1
    except (urllib.error.URLError, ConnectionError, TimeoutError) as err:
        print(f"ERROR: cannot reach {base_url}: {type(err).__name__}", file=sys.stderr)
        return 1

    print("Demo creators ready: " + ", ".join(spec["email"] for spec in specs))
    print(f"Passwords written to {store.path} (private; not printed).")
    return 0


if __name__ == "__main__":
    sys.exit(main())
