"""Webhook simulator: signs like Meta, checks the expected status and never prints the secret."""
from __future__ import annotations

import hashlib
import hmac

import pytest

import webhook_simulator

SECRET = "test-app-secret"


@pytest.fixture(autouse=True)
def secret(monkeypatch):
    monkeypatch.setenv("META_APP_SECRET", SECRET)


def run(stub, *args):
    return webhook_simulator.main(["--creator-ig-id", "178414", "--url", stub.url + "/hook", *args])


def test_signature_is_hmac_sha256_of_the_exact_bytes_sent(http_stub, capsys):
    http_stub.on("POST", "/hook", 200, {"ok": True})
    assert run(http_stub, "--text", "नमस्ते 😍", "--parent-id", "9") == 0

    _, _, headers, body = http_stub.requests[0]
    assert headers["X-Hub-Signature-256"] == "sha256=" + hmac.new(SECRET.encode(), body, hashlib.sha256).hexdigest()
    entry = http_stub.sent("POST", "/hook")[0]["entry"][0]
    assert entry["id"] == "178414"
    assert (entry["changes"][0]["value"]["text"], entry["changes"][0]["value"]["parent_id"]) == ("नमस्ते 😍", "9")
    assert SECRET not in "".join(capsys.readouterr())


def test_invalid_signature_mode_expects_401(http_stub):
    http_stub.on("POST", "/hook", 401)
    assert run(http_stub, "--invalid-signature") == 0
    _, _, headers, body = http_stub.requests[0]
    assert headers["X-Hub-Signature-256"] != webhook_simulator.sign(body, SECRET)


def test_accepting_an_invalid_signature_is_a_mismatch(http_stub):
    http_stub.on("POST", "/hook", 200)
    assert run(http_stub, "--invalid-signature") == 1


def test_duplicate_mode_sends_the_identical_body_twice(http_stub):
    http_stub.on("POST", "/hook", 200)
    assert run(http_stub, "--duplicate") == 0
    assert len(http_stub.requests) == 2
    assert http_stub.requests[0][3] == http_stub.requests[1][3]


def test_missing_secret_exits_2_without_sending(http_stub, monkeypatch):
    monkeypatch.delenv("META_APP_SECRET")
    assert run(http_stub) == 2
    assert http_stub.requests == []
