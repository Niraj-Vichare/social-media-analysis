"""Shared pytest setup: import paths for the Flink job, Python services and tools, plus contract helpers.

Run from the repository root:  ``python -m pytest tests/python``  (see tests/python/README.md).
"""
from __future__ import annotations

import json
import sys
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator, FormatChecker

REPO = Path(__file__).resolve().parents[2]
for path in (REPO, REPO / "flink-job" / "Enterprise.FlinkProcessor", REPO / "services", REPO / "scripts",
             REPO / "tools" / "dlq-replay", REPO / "tools" / "webhook-simulator"):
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


class HttpStub:
    """A real local HTTP server with scripted answers.

    ``replies[(method, path)]`` is a list of ``(status, body, headers)``; the last one repeats. ``requests`` records
    ``(method, path, headers, raw body)``. Unknown routes answer 404.
    """

    def __init__(self) -> None:
        self.replies: dict[tuple[str, str], list[tuple]] = {}
        self.requests: list[tuple[str, str, dict, bytes]] = []
        stub = self

        class Handler(BaseHTTPRequestHandler):
            def _answer(self) -> None:
                body = self.rfile.read(int(self.headers.get("Content-Length") or 0))
                stub.requests.append((self.command, self.path, dict(self.headers), body))
                queue = stub.replies.get((self.command, self.path), [(404, None, {})])
                status, payload, headers = queue.pop(0) if len(queue) > 1 else queue[0]
                data = b"" if payload is None else json.dumps(payload).encode("utf-8")
                self.send_response(status)
                for name, value in headers.items():
                    self.send_header(name, value)
                self.send_header("Content-Length", str(len(data)))
                self.end_headers()
                self.wfile.write(data)

            do_GET = do_POST = _answer

            def log_message(self, *_args) -> None:
                """Keep the test output clean."""

        self.server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        self.url = f"http://127.0.0.1:{self.server.server_port}"
        threading.Thread(target=self.server.serve_forever, daemon=True).start()

    def on(self, method: str, path: str, status: int = 200, body=None, headers=None) -> None:
        """Queue one answer for a route."""
        self.replies.setdefault((method, path), []).append((status, body, headers or {}))

    def sent(self, method: str, path: str) -> list[dict]:
        """JSON bodies received on a route."""
        return [json.loads(b or b"null") for m, p, _, b in self.requests if (m, p) == (method, path)]


@pytest.fixture
def http_stub():
    """A running :class:`HttpStub`, stopped after the test."""
    stub = HttpStub()
    yield stub
    stub.server.shutdown()
    stub.server.server_close()
