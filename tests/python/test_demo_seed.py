"""Demo seeding against a scripted local HTTP API: re-runs are safe, ids are checked, secrets are never printed."""
from __future__ import annotations

import json

import pytest

import demo_seed

SPEC = {"email": "a@example.com", "displayName": "A", "expectedCreatorId": 1001,
        "instagramUserId": "178414", "instagramUsername": "a_ig"}


def envelope(data):
    return {"success": True, "data": data}


@pytest.fixture
def api(http_stub, monkeypatch):
    monkeypatch.setattr(demo_seed.time, "sleep", lambda _s: None)
    http_stub.on("POST", "/api/auth/login", 200, envelope({"accessToken": "tok-123", "creator": {"creatorId": "1001"}}))
    http_stub.on("GET", "/api/me", 200, envelope({"instagram": {"connected": False}}))
    http_stub.on("POST", "/api/creator/instagram", 200, envelope({}))
    return http_stub


@pytest.fixture
def store(tmp_path, api):
    return demo_seed.CredentialStore(tmp_path / "creds.json", api.url)


def test_new_creator_is_registered_connected_and_its_password_saved(api, store, capsys):
    api.on("POST", "/api/auth/register", 201, envelope({"creator": {"creatorId": "1001"}}))

    demo_seed.seed_creator(api.url, SPEC, store)

    password = api.sent("POST", "/api/auth/register")[0]["password"]
    assert json.loads(store.path.read_text(encoding="utf-8"))["creators"][0]["password"] == password
    connect = api.sent("POST", "/api/creator/instagram")[0]
    assert connect["instagramUserId"] == "178414"
    assert all(h["X-Requested-With"] == "sma-web" for m, _, h, _ in api.requests if m == "POST")  # CSRF header
    output = "".join(capsys.readouterr())
    assert password not in output and "tok-123" not in output and connect["accessToken"] not in output


def test_rerun_reuses_the_stored_password_and_leaves_the_connection_alone(api, store):
    store.records["a@example.com"] = {"email": "a@example.com", "password": "stored-pw"}
    api.on("POST", "/api/auth/register", 409, {"success": False})
    api.replies[("GET", "/api/me")] = [(200, envelope({"instagram": {"connected": True}}), {})]

    demo_seed.seed_creator(api.url, SPEC, store)

    assert api.sent("POST", "/api/auth/login") == [{"email": "a@example.com", "password": "stored-pw"}]
    assert api.sent("POST", "/api/creator/instagram") == []


def test_existing_creator_without_a_stored_password_explains_the_reset(api, store):
    api.on("POST", "/api/auth/register", 409, {"success": False})
    with pytest.raises(demo_seed.SeedError, match="demo_reset.py"):
        demo_seed.seed_creator(api.url, SPEC, store)


def test_unexpected_creator_id_fails_but_keeps_the_password(api, store):
    api.on("POST", "/api/auth/register", 201, envelope({"creator": {"creatorId": "7"}}))
    with pytest.raises(demo_seed.SeedError, match="got creator id 7, expected 1001"):
        demo_seed.seed_creator(api.url, SPEC, store)
    assert store.path.exists()  # the account exists, so losing its password would lock it


@pytest.mark.parametrize("route, message", [(("POST", "/api/auth/login"), "login"), (("POST", "/api/creator/instagram"), "connect Instagram")])
def test_failed_login_or_connect_is_reported(api, store, route, message):
    api.on("POST", "/api/auth/register", 201, envelope({"creatorId": 1001}))
    api.replies[route] = [(500, {"message": "boom"}, {})]
    with pytest.raises(demo_seed.SeedError, match=f"{message}.*HTTP 500 boom"):
        demo_seed.seed_creator(api.url, SPEC, store)


def test_rate_limit_is_waited_out_once_then_reported(http_stub, monkeypatch):
    waits = []
    monkeypatch.setattr(demo_seed.time, "sleep", waits.append)
    http_stub.on("GET", "/x", 429, None, {"Retry-After": "600"})
    http_stub.on("GET", "/x", 200, {"data": 1})
    assert demo_seed.request(http_stub.url, "GET", "/x").data == 1
    assert waits == [demo_seed.MAX_RATE_LIMIT_WAIT_S]  # capped

    http_stub.on("GET", "/y", 429, None, {"Retry-After": "1"})
    with pytest.raises(demo_seed.SeedError, match="still rate limited"):
        demo_seed.request(http_stub.url, "GET", "/y")


@pytest.mark.parametrize("header, seconds", [("7", 7), ("600", 65), (None, 65), ("Fri, 19 Dec 2026 10:00:00 GMT", 65), ("-5", 65)])
def test_retry_after_is_never_a_crash(header, seconds):
    assert demo_seed._retry_after_s(header) == seconds


def test_corrupt_credentials_file_is_an_explained_error(store):
    store.path.write_text("{oops", encoding="utf-8")
    with pytest.raises(demo_seed.SeedError, match="unreadable"):
        store.load()


def test_readiness_times_out_with_a_hint(http_stub, monkeypatch):
    monkeypatch.setattr(demo_seed.time, "sleep", lambda _s: None)
    http_stub.on("GET", "/healthz", 503)
    with pytest.raises(demo_seed.SeedError, match="gateway not ready"):
        demo_seed.wait_until_ready(http_stub.url, 0)


def test_main_seeds_every_creator_of_the_seed_file(api, tmp_path):
    specs = json.loads(demo_seed.SEED_FILE.read_text(encoding="utf-8"))["creators"]
    api.on("GET", "/healthz")
    api.on("GET", "/.well-known/openid-configuration")
    api.replies[("POST", "/api/auth/login")] = [(200, envelope({"accessToken": "t"}), {})]
    for spec in specs:
        api.on("POST", "/api/auth/register", 201, envelope({"creatorId": spec["expectedCreatorId"]}))
    path = tmp_path / "creds.json"

    assert demo_seed.main(["--base-url", api.url + "/", "--credentials-file", str(path)]) == 0

    assert [c["creatorId"] for c in json.loads(path.read_text(encoding="utf-8"))["creators"]] == [1001, 1002, 1003]


def test_main_exits_1_on_a_seed_error(api, tmp_path, capsys):
    api.on("GET", "/healthz")
    api.on("GET", "/.well-known/openid-configuration")
    api.on("POST", "/api/auth/register", 400, {"message": "bad email"})
    assert demo_seed.main(["--base-url", api.url, "--credentials-file", str(tmp_path / "c.json")]) == 1
    assert "HTTP 400 bad email" in capsys.readouterr().err
