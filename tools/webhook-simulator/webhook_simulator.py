#!/usr/bin/env python3
"""Send a realistic, signed Instagram ``comments`` webhook to the ingestion service.

The payload mirrors Meta's Graph API webhook shape: ``entry.id`` is the creator's
Instagram account id (what ingestion validates against creator-service) and
``value.from`` is the commenter. The body is signed with HMAC-SHA256 using the
``META_APP_SECRET`` environment variable and sent as ``X-Hub-Signature-256``.
The secret is never printed.

Standard library only (Python 3.9+). Exit code 0 when the HTTP status matches
the expectation for the chosen mode, 1 otherwise, 2 on usage errors.
"""
from __future__ import annotations

import argparse
import hashlib
import hmac
import json
import os
import random
import sys
import time
import urllib.error
import urllib.request

DEFAULT_URL = "http://localhost:5300/api/webhooks/instagram"
SIGNATURE_HEADER = "X-Hub-Signature-256"


def build_payload(creator_ig_id: str, text: str, username: str, user_id: str,
                  media_id: str, comment_id: str, parent_id: str | None) -> dict:
    """Return a Meta-style ``instagram`` webhook body with one ``comments`` change."""
    value = {
        "from": {"id": user_id, "username": username},
        "media": {"id": media_id, "media_product_type": "FEED"},
        "id": comment_id,
        "text": text,
    }
    if parent_id:
        value["parent_id"] = parent_id
    return {
        "object": "instagram",
        "entry": [{
            "id": creator_ig_id,
            "time": int(time.time()),
            "changes": [{"field": "comments", "value": value}],
        }],
    }


def sign(body: bytes, secret: str) -> str:
    """Return the ``sha256=<hex>`` header value Meta would send for ``body``."""
    return "sha256=" + hmac.new(secret.encode("utf-8"), body, hashlib.sha256).hexdigest()


def post(url: str, body: bytes, signature: str | None, timeout: float) -> tuple[int, str]:
    """POST ``body`` and return ``(status, response_text)``; HTTP errors are returned, not raised."""
    request = urllib.request.Request(url, data=body, method="POST",
                                     headers={"Content-Type": "application/json"})
    if signature is not None:
        request.add_header(SIGNATURE_HEADER, signature)
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return response.status, response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as error:
        return error.code, error.read().decode("utf-8", "replace")


def random_id(digits: int = 17) -> str:
    """Return a numeric string id shaped like an Instagram id."""
    return str(random.randint(10 ** (digits - 1), 10 ** digits - 1))


def parse_args(argv: list[str]) -> argparse.Namespace:
    """Parse command-line options."""
    p = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    p.add_argument("--creator-ig-id", required=True,
                   help="Instagram account id of a connected creator (becomes entry.id)")
    p.add_argument("--text", default="Absolutely stunning view! Where is this?")
    p.add_argument("--username", default="travel_vibes")
    p.add_argument("--user-id", default=None, help="commenter id (random if omitted)")
    p.add_argument("--media-id", default=None, help="post id (random if omitted)")
    p.add_argument("--comment-id", default=None, help="comment id (random if omitted)")
    p.add_argument("--parent-id", default=None, help="parent comment id for replies")
    p.add_argument("--url", default=DEFAULT_URL)
    p.add_argument("--timeout", type=float, default=10.0)
    mode = p.add_mutually_exclusive_group()
    mode.add_argument("--invalid-signature", action="store_true",
                      help="sign with a wrong key; expects 401")
    mode.add_argument("--duplicate", action="store_true",
                      help="send the identical signed body twice; expects 200 twice (second is deduplicated)")
    return p.parse_args(argv)


def main(argv: list[str]) -> int:
    """Build, sign and send the webhook; report statuses without revealing the secret."""
    args = parse_args(argv)
    secret = os.environ.get("META_APP_SECRET", "")
    if not secret:
        print("META_APP_SECRET is not set in the environment.", file=sys.stderr)
        return 2

    payload = build_payload(args.creator_ig_id, args.text, args.username,
                            args.user_id or random_id(11), args.media_id or random_id(),
                            args.comment_id or random_id(), args.parent_id)
    body = json.dumps(payload, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    signature = sign(body, secret + "-wrong" if args.invalid_signature else secret)

    sends = 2 if args.duplicate else 1
    expected = 401 if args.invalid_signature else 200
    ok = True
    for attempt in range(1, sends + 1):
        status, text = post(args.url, body, signature, args.timeout)
        print(f"attempt {attempt}: HTTP {status} {text[:300]}")
        ok = ok and status == expected
    print(f"comment_id={payload['entry'][0]['changes'][0]['value']['id']} expected HTTP {expected}: "
          f"{'OK' if ok else 'MISMATCH'}")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
