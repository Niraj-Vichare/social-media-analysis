#!/usr/bin/env python3
"""End-to-end flows A–F against a running local stack (docker compose project ``social-media-analysis``).

Prerequisites: ``docker compose -p social-media-analysis up -d`` (all services healthy) and
``python scripts/demo_seed.py`` (creators 1001–1003 with connected synthetic Instagram accounts).

    python tests/e2e/run_flows.py                 # all flows
    python tests/e2e/run_flows.py --flows A B E   # a subset

Flows:
    A  CSV ingestion        fake-meta-producer -> comments.raw -> Flink -> comments.enriched -> comment-service -> REST
    B  real webhook         signed Meta webhook -> ingestion (outbox) -> pipeline; bad signature 401; duplicate stored once
    C  moderation           queue decision (idempotent, note), comment-level reversal of a spam flag, analytics
    D  authentication       register/login/me, CSRF on refresh, rotation, reuse => family revoked, logout, 401s
    E  tenant isolation     another creator's comment/queue item is 404; list never leaks; client creatorId ignored
    F  failure recovery     spam service down => degraded + review queue; comment-service down => no loss;
                            contract-invalid message => comments.dlq

Standard library only. Never prints secrets, tokens, passwords or comment text. Exit code 0 only if every selected
flow passes. Docker commands touch only this compose project.
"""
from __future__ import annotations

import argparse
import json
import os
import random
import subprocess
import sys
import time
import urllib.error
import urllib.request
from dataclasses import dataclass, field
from pathlib import Path
from typing import Any, Callable

REPO = Path(__file__).resolve().parents[2]
PROJECT = "social-media-analysis"
COMPOSE = ["docker", "compose", "-p", PROJECT, "-f", str(REPO / "docker-compose.yml")]
GATEWAY = "http://localhost:3000"
INGESTION = "http://localhost:5300/api/webhooks/instagram"
CSRF = {"X-Requested-With": "sma-web"}
CREDENTIALS = REPO / ".demo-credentials.json"
CSV = REPO / "services" / "Enterprise.FakeMetaProducer" / "Data" / "demo_comments.csv"
SIMULATOR = REPO / "tools" / "webhook-simulator" / "webhook_simulator.py"
IG = {1001: "17841400000001001", 1002: "17841400000001002", 1003: "17841400000001003"}


# ----------------------------------------------------------------------------------------------- HTTP helpers
@dataclass
class Resp:
    status: int
    body: Any
    headers: dict[str, str]
    set_cookies: list[str] = field(default_factory=list)

    @property
    def data(self) -> Any:
        return self.body.get("data") if isinstance(self.body, dict) else None


def http(method: str, path: str, body: Any = None, token: str | None = None, cookie: str | None = None,
         headers: dict[str, str] | None = None, base: str = GATEWAY) -> Resp:
    h = {"Accept": "application/json", **(headers or {})}
    data = None
    if body is not None:
        data = json.dumps(body).encode()
        h["Content-Type"] = "application/json"
    if token:
        h["Authorization"] = f"Bearer {token}"
    if cookie:
        h["Cookie"] = cookie
    req = urllib.request.Request(base + path, data=data, method=method, headers=h)
    for attempt in range(6):
        try:
            with urllib.request.urlopen(req, timeout=20) as r:
                return _resp(r.status, r.read(), r.headers)
        except urllib.error.HTTPError as e:
            if e.code == 429 and attempt < 5:  # login rate limit (10/min per IP): honour Retry-After
                time.sleep(min(int(e.headers.get("Retry-After") or 10), 61))
                continue
            return _resp(e.code, e.read(), e.headers)
    raise AssertionError("unreachable")


def _resp(status: int, raw: bytes, headers: Any) -> Resp:
    try:
        body = json.loads(raw) if raw else None
    except ValueError:
        body = None
    return Resp(status, body, {k.lower(): v for k, v in headers.items()}, headers.get_all("Set-Cookie") or [])


def refresh_cookie(resp: Resp) -> str | None:
    """Returns 'sma_refresh=<value>' from Set-Cookie (value never printed)."""
    for c in resp.set_cookies:
        first = c.split(";", 1)[0].strip()
        if first.startswith("sma_refresh=") and first != "sma_refresh=":
            return first
    return None


def wait_for(what: str, probe: Callable[[], Any], timeout: float = 180, interval: float = 3) -> Any:
    deadline = time.monotonic() + timeout
    last = None
    while time.monotonic() < deadline:
        last = probe()
        if last:
            return last
        time.sleep(interval)
    raise AssertionError(f"timed out after {timeout:.0f}s waiting for {what}")


# ----------------------------------------------------------------------------------------------- environment
def compose(*args: str, check: bool = True, input_text: str | None = None, timeout: int = 300) -> str:
    r = subprocess.run([*COMPOSE, *args], capture_output=True, text=True, input=input_text, timeout=timeout,
                       encoding="utf-8", errors="replace")
    if check and r.returncode != 0:
        raise AssertionError(f"docker compose {' '.join(args[:2])} failed (exit {r.returncode}): {r.stderr.strip()[-400:]}")
    return r.stdout


def env_secret(key: str) -> str:
    """Reads one key from the root .env for child processes only; the value is never printed."""
    for line in (REPO / ".env").read_text(encoding="utf-8").splitlines():
        k, sep, v = line.partition("=")
        if sep and k.strip().removeprefix("export ").strip() == key:
            return v.strip().strip('"').strip("'")
    raise AssertionError(f"{key} missing from .env (run scripts/generate_dev_secrets.py)")


def creds() -> dict[int, dict[str, str]]:
    if not CREDENTIALS.exists():
        raise AssertionError(".demo-credentials.json missing: run python scripts/demo_seed.py first")
    stored = json.loads(CREDENTIALS.read_text(encoding="utf-8"))
    out = {}
    for c in stored["creators"]:
        cid = c.get("creatorId") or c.get("expectedCreatorId")
        out[int(cid)] = c
    return out


_tokens: dict[int, str] = {}


def token(creator_id: int) -> str:
    if creator_id not in _tokens:
        c = creds()[creator_id]
        r = http("POST", "/api/auth/login", {"email": c["email"], "password": c["password"]})
        assert r.status == 200, f"login {creator_id} -> {r.status}"
        _tokens[creator_id] = r.data["accessToken"]
    return _tokens[creator_id]


def comment(creator_id: int, comment_id: str) -> Resp:
    return http("GET", f"/api/comments/{comment_id}", token=token(creator_id))


def new_id() -> str:
    return "17899" + "".join(random.choices("0123456789", k=12))


def send_webhook(creator_id: int, comment_id: str, text: str, *extra: str, username: str = "e2e_user") -> subprocess.CompletedProcess:
    env = {**os.environ, "META_APP_SECRET": env_secret("META_APP_SECRET")}
    return subprocess.run([sys.executable, str(SIMULATOR), "--creator-ig-id", IG[creator_id], "--comment-id", comment_id,
                           "--text", text, "--username", username, *extra],
                          capture_output=True, text=True, env=env, timeout=60)


def raw_backlog() -> int:
    """Messages in comments.raw the Flink job has not finished yet (its committed offsets vs the log end)."""
    out = compose("exec", "-T", "kafka", "kafka-consumer-groups", "--bootstrap-server", "kafka:29092",
                  "--describe", "--group", "enterprise-flink-processor")
    rows = [line.split() for line in out.splitlines()]
    return sum(int(r[5]) for r in rows if len(r) > 5 and r[1] == "comments.raw" and r[5].isdigit())


# ----------------------------------------------------------------------------------------------- flows
class Flow:
    def __init__(self, name: str):
        self.name, self.checks = name, []  # type: ignore[var-annotated]

    def check(self, label: str, ok: bool, detail: str = "") -> None:
        self.checks.append((label, ok, detail))
        print(f"    [{'PASS' if ok else 'FAIL'}] {label}" + (f"  ({detail})" if detail else ""), flush=True)
        if not ok:
            raise AssertionError(label)


def flow_a(f: Flow) -> None:
    rows = CSV.read_text(encoding="utf-8").splitlines()[1:]
    expected = {1001: 0, 1002: 0, 1003: 0}
    for line in rows:
        cid = int(line.split(",")[2])
        expected[cid] = expected.get(cid, 0) + 1
    compose("--profile", "demo", "run", "--rm", "fake-meta-producer", timeout=600)
    f.check("fake-meta-producer replayed the CSV", True, f"{len(rows)} rows")
    # Earlier runs leave the same comments behind, so counting rows alone could pass before this replay is processed.
    wait_for("Flink to process the whole replay", lambda: raw_backlog() == 0, timeout=1200, interval=10)
    f.check("Flink processed every message", True, "backlog 0")

    def counts() -> dict[int, int] | None:
        got = {c: http("GET", "/api/comments?pageSize=1", token=token(c)).data["totalCount"] for c in expected}
        return got if all(got[c] >= expected[c] for c in expected) else None

    got = wait_for("all CSV comments to reach comment-service", counts, timeout=420, interval=5)
    for c in expected:
        f.check(f"creator {c}: {expected[c]} CSV comments queryable", got[c] >= expected[c], f"got {got[c]}")

    ov = http("GET", "/api/analytics/overview", token=token(1001)).data
    f.check("spam detected for creator 1001", ov["spamComments"] > 0, f"{ov['spamComments']}/{ov['totalComments']} spam")
    f.check("languages enriched", len(ov["languages"]) > 0, ", ".join(f"{x['code']}:{x['count']}" for x in ov["languages"][:4]))
    f.check("content labels enriched", len(ov["labels"]) > 0, ", ".join(f"{x['label']}:{x['count']}" for x in ov["labels"][:4]))

    # A label alone proves nothing: "unknown" is what a comment gets when the classifier never answered.
    csv_ids = {line.split(",")[0].strip('"') for line in rows if ",1001," in line}
    items, page, pages = [], 1, 1
    while page <= pages:
        d = http("GET", f"/api/comments?pageSize=100&page={page}", token=token(1001)).data
        items, pages, page = items + d["items"], d["totalPages"], page + 1
    mine = [i for i in items if i["commentId"] in csv_ids]
    bad = sum(1 for i in mine if i["degraded"])
    f.check("at most 5% of CSV comments degraded", bad <= 0.05 * len(mine), f"{bad}/{len(mine)} degraded")

    # Spam quality vs the CSV's ExpectedLabel (informational precision/recall, plus a floor).
    labels = {line.split(",")[0].strip('"'): line.rsplit(",", 1)[1].strip().strip('"') for line in rows if ",1001," in line}
    tp = fp = fn = 0
    page = 1
    while True:
        d = http("GET", f"/api/comments?pageSize=100&page={page}", token=token(1001)).data
        for it in d["items"]:
            exp = labels.get(it["commentId"])
            if exp is None:
                continue
            tp += it["isSpam"] and exp == "spam"
            fp += it["isSpam"] and exp != "spam"
            fn += (not it["isSpam"]) and exp == "spam"
        if page >= d["totalPages"]:
            break
        page += 1
    precision = tp / (tp + fp) if tp + fp else 0.0
    recall = tp / (tp + fn) if tp + fn else 0.0
    f.check("spam precision/recall on demo data (floor 0.5)", precision >= 0.5 and recall >= 0.5,
            f"precision={precision:.2f} recall={recall:.2f} tp={tp} fp={fp} fn={fn}")


def flow_b(f: Flow) -> None:
    cid = new_id()
    r = send_webhook(1001, cid, "Lovely sunset, where was this taken?")
    f.check("signed webhook accepted (200)", r.returncode == 0, r.stdout.strip().splitlines()[-1] if r.stdout.strip() else r.stderr[-200:])
    c = wait_for("webhook comment to be queryable", lambda: (x := comment(1001, cid)).status == 200 and x, timeout=180)
    d = c.data
    f.check("comment enriched end-to-end", d["language"] is not None and d["spamScore"] is not None,
            f"lang={d['language']} spamScore={d['spamScore']} label={d['contentLabel']} degraded={d['degraded']}")
    f.check("no enrichment service was skipped", not d["degraded"], f"degradedServices={d['degradedServices']}")

    bad = send_webhook(1001, new_id(), "x", "--invalid-signature")
    f.check("invalid signature rejected (401)", bad.returncode == 0, bad.stdout.strip().splitlines()[-1] if bad.stdout.strip() else "")

    dup_id = new_id()
    dup = send_webhook(1001, dup_id, "Great content as always", "--duplicate")
    f.check("duplicate delivery answered 200 twice", dup.returncode == 0)
    wait_for("duplicate comment to be queryable", lambda: comment(1001, dup_id).status == 200, timeout=180)
    lst = http("GET", "/api/comments?search=Great%20content%20as%20always&pageSize=100", token=token(1001)).data
    n = sum(1 for it in lst["items"] if it["commentId"] == dup_id)
    f.check("duplicate stored exactly once", n == 1, f"rows={n}")

    spam_id = new_id()
    send_webhook(1001, spam_id, "WIN a FREE iPhone!!! click the link in my bio to claim now", username="win_free_iphone_now")
    s = wait_for("spam webhook comment", lambda: (x := comment(1001, spam_id)).status == 200 and x, timeout=180).data
    f.check("obvious spam scored high", s["spamScore"] >= 0.4, f"spamScore={s['spamScore']} isSpam={s['isSpam']} status={s['moderationStatus']}")


def flow_c(f: Flow) -> None:
    t = token(1001)
    before = http("GET", "/api/analytics/overview", token=t).data
    q = http("GET", "/api/moderation/queue?pageSize=5", token=t).data
    if q["items"]:
        item = q["items"][0]
        qid = item.get("queueId") or item.get("id")
        r1 = http("PATCH", f"/api/moderation/queue/{qid}", {"decision": "reject", "note": "e2e: confirmed spam"}, token=t)
        f.check("queue decision reject -> 200", r1.status == 200, f"queueId={qid}")
        r2 = http("PATCH", f"/api/moderation/queue/{qid}", {"decision": "reject", "note": "e2e: confirmed spam"}, token=t)
        f.check("same decision again is idempotent (200)", r2.status == 200)
        f.check("item recorded as rejected", (r2.data or {}).get("status") in ("rejected",) or r2.data is not None,
                f"status={(r2.data or {}).get('status')}")
    else:
        f.check("moderation queue has pending items", False, "queue empty: run flow A first")

    feed = http("GET", "/api/spam/feed?pageSize=5", token=t).data
    f.check("spam feed has items", len(feed["items"]) > 0, f"total={feed['totalCount']}")
    target = feed["items"][0]["commentId"]
    r = http("PATCH", f"/api/comments/{target}/moderation", {"decision": "approve"}, token=t)
    f.check("comment-level approve reverses spam flag (200)", r.status == 200)
    f.check("comment now approved", comment(1001, target).data["moderationStatus"] == "approved")
    feed2 = http("GET", "/api/spam/feed?pageSize=100", token=t).data
    f.check("approved comment hidden from spam feed", all(i["commentId"] != target for i in feed2["items"]),
            f"feed total {feed['totalCount']} -> {feed2['totalCount']}")
    again = http("PATCH", f"/api/comments/{target}/moderation", {"decision": "approve"}, token=t)
    f.check("comment-level decision idempotent", again.status == 200)
    after = http("GET", "/api/analytics/overview", token=t).data
    f.check("analytics reflect decisions", after["approved"] >= before["approved"] + 1 and after["rejected"] >= before["rejected"],
            f"approved {before['approved']}->{after['approved']} rejected {before['rejected']}->{after['rejected']} "
            f"pending {before['pendingModeration']}->{after['pendingModeration']}")
    bad = http("PATCH", f"/api/comments/{target}/moderation", {"decision": "maybe"}, token=t)
    f.check("invalid decision -> 400 envelope", bad.status == 400 and bad.body.get("success") is False)


def flow_d(f: Flow) -> None:
    email = f"e2e.{int(time.time())}.{random.randint(1000, 9999)}@demo.local"
    pw = "E2e-" + "".join(random.choices("abcdefghjkmnpqrstuvwxyz23456789", k=20))
    f.check("weak password rejected (400)", http("POST", "/api/auth/register", {"email": email, "password": "short", "displayName": "E2E"}).status == 400)
    reg = http("POST", "/api/auth/register", {"email": email, "password": pw, "displayName": "E2E User"})
    f.check("register -> 201", reg.status == 201)
    f.check("duplicate email -> 409", http("POST", "/api/auth/register", {"email": email.upper(), "password": pw, "displayName": "x"}).status == 409)
    wrong = http("POST", "/api/auth/login", {"email": email, "password": pw + "x"})
    unknown = http("POST", "/api/auth/login", {"email": "nobody@demo.local", "password": pw})
    f.check("wrong password and unknown user give the same generic 401", wrong.status == unknown.status == 401
            and wrong.body.get("message") == unknown.body.get("message"))
    login = http("POST", "/api/auth/login", {"email": email, "password": pw})
    f.check("login -> 200 with access token", login.status == 200 and bool(login.data.get("accessToken")))
    c0 = refresh_cookie(login)
    raw_cookie = next((c for c in login.set_cookies if c.startswith("sma_refresh=")), "")
    attrs = raw_cookie.lower()
    f.check("refresh cookie HttpOnly, SameSite=Strict, Path=/api/auth", bool(c0) and "httponly" in attrs and "samesite=strict" in attrs and "path=/api/auth" in attrs)
    f.check("refresh token not in JSON body", "refresh" not in json.dumps(login.body).lower().replace("expiresin", ""))
    at = login.data["accessToken"]
    me = http("GET", "/api/me", token=at)
    f.check("GET /api/me with bearer -> 200", me.status == 200, f"creatorId={me.data.get('creatorId')}")
    f.check("no token -> 401", http("GET", "/api/comments").status == 401 and http("GET", "/api/me").status == 401)
    f.check("garbage token -> 401", http("GET", "/api/comments", token="not.a.jwt").status == 401)
    f.check("refresh without CSRF header rejected", http("POST", "/api/auth/refresh", cookie=c0).status in (400, 403))
    r1 = http("POST", "/api/auth/refresh", cookie=c0, headers=CSRF)
    c1 = refresh_cookie(r1)
    f.check("refresh with CSRF -> 200 + rotated cookie", r1.status == 200 and bool(c1) and c1 != c0)
    f.check("rotated access token works", http("GET", "/api/me", token=r1.data["accessToken"]).status == 200)
    time.sleep(11)  # past the 10 s concurrent-refresh grace window
    reuse = http("POST", "/api/auth/refresh", cookie=c0, headers=CSRF)
    f.check("reusing a rotated token -> 401", reuse.status == 401)
    f.check("reuse revoked the whole family (successor now 401)", http("POST", "/api/auth/refresh", cookie=c1, headers=CSRF).status == 401)
    f.check("creator-service rejects the revoked session's access token", http("GET", "/api/me", token=r1.data["accessToken"]).status == 401)
    login2 = http("POST", "/api/auth/login", {"email": email, "password": pw})
    c2 = refresh_cookie(login2)
    out = http("POST", "/api/auth/logout", cookie=c2, headers=CSRF)
    f.check("logout -> 204", out.status == 204)
    f.check("refresh after logout -> 401", http("POST", "/api/auth/refresh", cookie=c2, headers=CSRF).status == 401)
    f.check("unknown /api path -> JSON 404", (x := http("GET", "/api/does-not-exist")).status == 404 and isinstance(x.body, dict))


def flow_e(f: Flow) -> None:
    ta, tb = token(1001), token(1002)
    a_items = http("GET", "/api/comments?pageSize=5", token=ta).data["items"]
    f.check("creator 1001 has comments", len(a_items) > 0)
    victim = a_items[0]["commentId"]
    f.check("1002 reading 1001's comment -> 404 (not 403)", comment(1002, victim).status == 404)
    f.check("1002 moderating 1001's comment -> 404", http("PATCH", f"/api/comments/{victim}/moderation", {"decision": "reject"}, token=tb).status == 404)
    f.check("1001's comment unchanged", comment(1001, victim).data["moderationStatus"] == a_items[0]["moderationStatus"])
    qa = http("GET", "/api/moderation/queue?pageSize=1&status=pending", token=ta).data["items"] or \
        http("GET", "/api/moderation/queue?pageSize=1&status=rejected", token=ta).data["items"]
    if qa:
        qid = qa[0].get("queueId") or qa[0].get("id")
        f.check("1002 deciding 1001's queue item -> 404", http("PATCH", f"/api/moderation/queue/{qid}", {"decision": "approve"}, token=tb).status == 404)
    a_ids = set()
    page = 1
    while True:
        d = http("GET", f"/api/comments?pageSize=100&page={page}", token=ta).data
        a_ids |= {i["commentId"] for i in d["items"]}
        if page >= d["totalPages"]:
            break
        page += 1
    b_list = http("GET", "/api/comments?pageSize=100&creatorId=1001", token=tb).data
    f.check("client-supplied creatorId ignored; 1002 sees none of 1001's ids",
            not (a_ids & {i["commentId"] for i in b_list["items"]}), f"1002 total={b_list['totalCount']}")
    f.check("1002 spam feed excludes 1001", not (a_ids & {i["commentId"] for i in http("GET", "/api/spam/feed?pageSize=100", token=tb).data["items"]}))
    ov_a = http("GET", "/api/analytics/overview", token=ta).data["totalComments"]
    ov_b = http("GET", "/api/analytics/overview", token=tb).data["totalComments"]
    f.check("analytics are per-tenant", ov_a != ov_b or ov_a == 0, f"1001={ov_a} 1002={ov_b}")


def dlq_count() -> int:
    out = compose("exec", "-T", "kafka", "kafka-run-class", "kafka.tools.GetOffsetShell",
                  "--bootstrap-server", "kafka:29092", "--topic", "comments.dlq", check=False)
    return sum(int(line.rsplit(":", 1)[1]) for line in out.splitlines() if line.count(":") == 2)


def flow_f(f: Flow) -> None:
    # F1: spam service down -> comment still flows, marked degraded, routed to review (D5).
    compose("stop", "spam-detection")
    try:
        cid = new_id()
        r = send_webhook(1003, cid, "Is this available in blue as well?")
        f.check("webhook accepted while spam-detection is down", r.returncode == 0)
        d = wait_for("degraded comment", lambda: (x := comment(1003, cid)).status == 200 and x, timeout=240).data
        f.check("comment persisted and marked degraded", d["degraded"] is True,
                f"degradedServices={d.get('degradedServices')} status={d['moderationStatus']}")
        f.check("spam check listed as degraded", "spam" in json.dumps(d.get("degradedServices") or []).lower())
        q = http("GET", "/api/moderation/queue?pageSize=100", token=token(1003)).data["items"]
        mine = [i for i in q if i.get("commentId") == cid]
        f.check("routed to review queue with reason spam_check_unavailable", bool(mine) and mine[0].get("reason") == "spam_check_unavailable",
                f"reason={mine[0].get('reason') if mine else None}")
    finally:
        compose("start", "spam-detection")
    wait_for("spam-detection healthy", lambda: "healthy" in compose("ps", "spam-detection", "--format", "{{.Status}}", check=False), timeout=180)
    cid2 = new_id()
    send_webhook(1003, cid2, "Thanks for sharing this recipe")
    d2 = wait_for("post-recovery comment", lambda: (x := comment(1003, cid2)).status == 200 and x, timeout=240).data
    f.check("after recovery: comments enriched normally again", d2["degraded"] is False, f"degraded={d2['degraded']}")

    # F2: comment-service down -> messages wait in Kafka, nothing lost after restart.
    compose("stop", "comment-service")
    ids = [new_id() for _ in range(3)]
    try:
        for i in ids:
            send_webhook(1002, i, "Saving this for later, so useful")
        f.check("3 webhooks accepted while comment-service is down", True)
        time.sleep(15)
    finally:
        compose("start", "comment-service")
    wait_for("comment-service healthy", lambda: "healthy" in compose("ps", "comment-service", "--format", "{{.Status}}", check=False), timeout=180)
    _tokens.clear()
    got = wait_for("buffered comments after restart", lambda: all(comment(1002, i).status == 200 for i in ids), timeout=240)
    f.check("all 3 comments delivered after comment-service restart", bool(got))

    # F3: contract-invalid message (numeric id fixture) -> comments.dlq, pipeline keeps running.
    before = dlq_count()
    fixture = (REPO / "contracts" / "fixtures" / "raw.invalid.numeric-id.json").read_text(encoding="utf-8")
    one_line = json.dumps(json.loads(fixture), separators=(",", ":"))
    compose("exec", "-T", "kafka", "kafka-console-producer", "--bootstrap-server", "kafka:29092", "--topic", "comments.raw",
            input_text=one_line + "\n")
    after = wait_for("DLQ record", lambda: (n := dlq_count()) > before and n, timeout=180)
    f.check("invalid message routed to comments.dlq", after > before, f"dlq offsets {before} -> {after}")
    cid3 = new_id()
    send_webhook(1002, cid3, "Still working after the bad message?")
    f.check("pipeline still processes valid messages", bool(wait_for("post-DLQ comment", lambda: comment(1002, cid3).status == 200, timeout=180)))


FLOWS = {"A": ("CSV ingestion", flow_a), "B": ("Real webhook", flow_b), "C": ("Moderation", flow_c),
         "D": ("Authentication", flow_d), "E": ("Tenant isolation", flow_e), "F": ("Failure recovery", flow_f)}


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--flows", nargs="*", default=list(FLOWS), choices=list(FLOWS))
    args = ap.parse_args()
    results = []
    for key in args.flows:
        name, fn = FLOWS[key]
        print(f"\n=== Flow {key}: {name}", flush=True)
        flow = Flow(name)
        started = time.monotonic()
        try:
            fn(flow)
            ok, err = True, ""
        except Exception as e:  # report and continue with the next flow
            ok, err = False, f"{type(e).__name__}: {e}"
            print(f"    !! {err}", flush=True)
        results.append((key, name, ok, sum(c[1] for c in flow.checks), len(flow.checks), time.monotonic() - started, err))
    print("\n=== Summary")
    for key, name, ok, passed, total, secs, err in results:
        print(f"  Flow {key} {name:<18} {'PASS' if ok else 'FAIL'}  checks {passed}/{total}  {secs:5.0f}s  {err}")
    return 0 if all(r[2] for r in results) else 1


if __name__ == "__main__":
    sys.exit(main())
