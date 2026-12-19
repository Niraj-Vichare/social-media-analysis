# Target Implementation Spec (single source of truth for all workstreams)

Approved decisions: D1 (auth: CreatorService issues JWTs), D2 (versioned JSON Kafka contract, string ids), D3 (fresh SQL migrations, no data to preserve). See `docs/architecture/adr/`.
If code and this spec disagree, the spec wins. If the spec is wrong, change the spec first, in the same commit.

## 1. Services, ownership, ports

| Service | Owns (data) | Container port(s) | Host port (compose) | Exposure |
|---|---|---|---|---|
| `gateway` (nginx-unprivileged, serves built frontend) | — | 8080 | **3000** | public entrypoint |
| `creator-service` | schemas `creators`, `auth` | 8080 REST (HTTP/1.1), 8081 gRPC (h2c) | none (via gateway) | REST via gateway; gRPC internal only |
| `comment-service` | schemas `comments`, `moderation` | 8080 REST | none (via gateway) | via gateway |
| `ingestion-service` | schema `ingestion` | 8080 REST | **5300** (webhook) | webhook only |
| `spam-detection` | Redis keys `spam:*` | 50052 h2c | none | internal |
| `language-detection` | — | 50051 | none | internal |
| `content-classifier` | — | 50053 | none | internal |
| `flink-jobmanager/taskmanager` | Flink checkpoints volume | 8081 UI | 127.0.0.1:8081 | dev only |
| `db-migrator` | runs `db/migrations` then exits | — | — | one-shot |
| `fake-meta-producer` | — | — | — | one-shot, `demo` profile |
| postgres / redis / kafka / kafka-ui | — | — | bound to `127.0.0.1` only | dev only |

Gateway routes (also mirrored in the Vite dev proxy):
`/api/auth/*`, `/api/me*`, `/api/creator/*`, `/.well-known/*` → creator-service:8080 ·
`/api/comments*`, `/api/moderation/*`, `/api/spam/*`, `/api/analytics/*` → comment-service:8080 · unknown `/api/*` → JSON 404; everything else → SPA. Prefix matches are segment-anchored (`^/api/me(/|$)`).

No service may read or write another service's schema. Cross-service references (`creator_id`) are plain integers, not foreign keys.

## 2. Identity and authorization (D1)

- **Passwords:** ASP.NET Core Identity `PasswordHasher<T>` (PBKDF2, v3 format). Rules: at least 12 chars, at most 128, checked against a small common-password list.
- **Access token:** JWT RS256, lifetime 15 min. `iss=social-media-analysis`, `aud=sma-api`. Claims: `sub`=creator_id (string), `email`, `name`, `sid`=session id (refresh family id), `jti`.
  Every service validates issuer, audience, lifetime (clock skew 30 s) and signature against JWKS from `http://creator-service:8080/.well-known/jwks.json`, using the OIDC discovery doc at `/.well-known/openid-configuration`. `RequireHttpsMetadata=false` is allowed only when `ASPNETCORE_ENVIRONMENT=Development` or `Demo`.
- **Signing key:** RSA 2048 PEM at `Jwt:PrivateKeyPath`. If the file is missing and the environment is Development or Demo, generate one and persist it to that path (a docker volume). In Production a missing key is fatal at startup. The key is never committed or logged.
- **Refresh token:** 256-bit random value, sent only as a cookie: `sma_refresh`, `HttpOnly; Secure` (Secure omitted only when the request is plain-http localhost in Dev/Demo); `SameSite=Strict; Path=/api/auth`; 14-day absolute lifetime.
  - Stored as SHA-256 hash in `auth.refresh_tokens`.
  - Rotation on every refresh. **Reuse of a rotated token revokes the whole family** (`family_id`) and returns 401.
  - Concurrent-refresh grace: a token rotated less than 10 s ago may be presented again once. It returns the same successor and does not count as reuse.
- **CSRF:** refresh, logout and logout-all require header `X-Requested-With: sma-web`, plus the SameSite=Strict cookie. Access tokens travel in `Authorization: Bearer` (never in a cookie), so other APIs are not CSRF-exposed.
- **Revocation:** creator-service checks that the `sid` session is still active on every bearer request (logout takes effect immediately there). Other services accept an access token until it expires (≤15 min). This is an accepted trade-off (TD-AUTH-03).
- **gRPC `ConnectCreator`:** attaches Instagram to an existing account found by email (accounts are created only via register). An unknown email returns NOT_FOUND.
- **Frontend token storage:** access token in memory only. On page load, call `/api/auth/refresh` to restore the session. Nothing auth-related goes in localStorage.
- **Login protection:** rate limiting is per IP (10/min on `/api/auth/login`, `/api/auth/register`, `/api/auth/refresh`). An account locks for 15 min after 5 consecutive failures. All login failures return the same generic message.
- **Tenant isolation:** `creator_id` comes **only** from the validated `sub` claim. No endpoint accepts `creatorId` from the query, body or headers. A resource belonging to another creator returns **404** (not 403), to avoid existence leaks.
- **Instagram tokens at rest:** encrypted with ASP.NET Data Protection (keys persisted to a volume; purpose `creators.instagram-token.v1`). Never logged, never returned by any API.

## 3. REST API

All JSON is camelCase. Success and error envelope (existing `ApiResponse<T>`, kept):
`{ "success": bool, "message": string, "data": T|null, "statusCode": int, "traceId": string, "timestamp": ISO-8601, "errors": { field: [msg] }|null }`.
Paged `data`: `{ "items": [], "page": int, "pageSize": int, "totalCount": int, "totalPages": int }`. `page` is at least 1; `pageSize` is 1–100 (default 20). Out-of-range values → 400.
Error responses never echo exception messages. 5xx returns a generic message plus `traceId`.

**creator-service**

| Method & path | Auth | Body / query | Result |
|---|---|---|---|
| POST `/api/auth/register` | anon | `{email, password, displayName}` | 201 `{creator}` (does not log in) |
| POST `/api/auth/login` | anon | `{email, password}` | 200 `{accessToken, expiresIn, creator}` + Set-Cookie |
| POST `/api/auth/refresh` | cookie + CSRF header | — | 200 `{accessToken, expiresIn, creator}` + rotated cookie |
| POST `/api/auth/logout` | cookie + CSRF header | — | 204; revokes current family, clears cookie |
| POST `/api/auth/logout-all` | bearer + CSRF header | — | 204; revokes all families of the creator |
| GET `/api/me` | bearer | — | `{creatorId, email, displayName, createdAt, instagram: {connected, username, tokenStatus}}` |
| PATCH `/api/me` | bearer | `{displayName}` | updated profile |
| POST `/api/me/password` | bearer | `{currentPassword, newPassword}` | 204; revokes all other sessions |
| GET `/api/me/sessions` | bearer | — | `[{sessionId, createdAt, lastUsedAt, userAgent, current}]` |
| DELETE `/api/me/sessions/{sessionId}` | bearer | — | 204 (own sessions only) |
| POST `/api/creator/instagram` | bearer | `{instagramUserId, username, accessToken, expiresAt}` | connects the account (manual/demo connect; real Meta OAuth is out of scope) |
| DELETE `/api/creator/instagram` | bearer | — | 204 |
| GET `/.well-known/openid-configuration`, `/.well-known/jwks.json` | anon | — | discovery / public keys |
| GET `/health/live`, `/health/ready` | anon | — | 200 / 503 |

gRPC `creator.validation.v1.CreatorService` (internal, port 8081) keeps its proto unchanged. `ValidateCreator(instagram_user_id)` returns `is_valid=false` (not an RPC error) for unknown or inactive creators. `creator_id` carries the integer as a string.

**comment-service** (every endpoint is bearer-authenticated and scoped to `sub`)

| Method & path | Query / body | Result |
|---|---|---|
| GET `/api/comments` | `page, pageSize, search, isSpam, status(pending\|approved\|rejected), language, label, from, to, sort(createdAt\|spamScore), order(asc\|desc)` | paged `CommentDto` |
| GET `/api/comments/{commentId}` | — | `CommentDto` with `signalScores`, `triggeredSignals`, `degradedServices`, `moderationNote` |
| GET `/api/moderation/queue` | `page, pageSize, status` (default `pending`) | paged `ModerationItemDto` |
| PATCH `/api/moderation/queue/{queueId}` | `{decision: "approve"\|"reject", note?: string(≤500)}` | updated item. Re-sending the same decision is idempotent (200). Changing an existing decision is allowed and recorded (`reviewed_by`, `reviewed_at`). |
| PATCH `/api/comments/{commentId}/moderation` | `{decision: "approve"\|"reject", note?}` | decides any of the creator's comments, including spam-feed items (D5: a moderator can reverse an automatic spam flag). Updates `enriched_comments.moderation_status` and, if a queue row exists, that row too, in one transaction. Idempotent. |
| GET `/api/spam/feed` | `page, pageSize` | paged spam comments (served from Postgres; comment-service has no Redis) |
| GET `/api/analytics/overview` | `from, to` (default last 30 days) | `{totalComments, spamComments, spamRate, pendingModeration, approved, rejected, languages:[{code,count}], labels:[{label,count}], degradedCount}` |
| GET `/api/analytics/timeseries` | `from, to, interval=day, timeZone` (IANA name, default `UTC`) | `[{bucket, total, spam}]`; `bucket` is the start of that day in `timeZone`. 400 for an unknown zone. |
| GET `/health/live`, `/health/ready` | — | — |

`CommentDto`: `{commentId, postId, username, text, createdAt, isSpam, spamScore, language, languageConfidence, contentLabel, contentConfidence, contentTier, moderationStatus, degraded}`.

**ingestion-service**: GET `/api/webhooks/instagram` (Meta verify handshake), POST `/api/webhooks/instagram` (signed), plus health endpoints.

## 4. Kafka contracts (D2)

Schemas live in `contracts/kafka/*.schema.json` (JSON Schema 2020-12). Golden fixtures live in `contracts/fixtures/`.
Every producer and consumer has a test that validates against the schema or round-trips the fixture.
- **Topics:** `comments.raw` (3 partitions), `comments.enriched` (3), `comments.dlq` (1).
- **Message key:** `comment_id`. All ids are **strings**. `creator_id` is an integer. Timestamps are ISO-8601 UTC with `Z`.

**`comments.raw` v1**
```json
{ "schema_version": 1, "event_id": "uuid", "source": "webhook|csv",
  "comment_id": "17841400455970147", "post_id": "17846368219941196", "creator_id": 1001,
  "user_id": "10293847561", "username": "travel_vibes", "text": "…", "parent_comment_id": null,
  "created_at": "2024-01-15T08:23:11Z", "ingested_at": "2026-12-12T10:00:00Z" }
```

**`comments.enriched` v1** = every raw field, plus:
```json
{ "is_spam": false, "spam_score": 0.12, "triggered_signals": [], "signal_scores": {"KeywordSignal": 0.0},
  "language": "en", "language_confidence": 0.99,
  "content_label": "positive", "content_confidence": 0.91, "content_tier": "tier1",
  "degraded_services": [], "enriched_at": "…Z", "processing_ms": 123.4 }
```
`degraded_services` ⊆ `["spam","language","content"]`. If a service failed after retries, its fields hold neutral defaults and the service name is listed here. A degraded spam result must never be treated as "not spam" with confidence: CommentService routes it to the moderation queue with reason `spam_check_unavailable`.

**`comments.dlq` v1**
```json
{ "schema_version": 1, "failed_at": "…Z", "stage": "parse|validate|enrich|persist", "error_type": "…",
  "error_message": "… (no PII, ≤500 chars)", "source_topic": "comments.raw", "source_partition": 0,
  "source_offset": 42, "attempts": 3, "payload": "<original message as string>" }
```
Replay: `tools/dlq-replay` reads the DLQ and re-publishes `payload` to `source_topic`. Consumers are idempotent, so replay is safe.

## 5. Database (D3)

PostgreSQL 16. Migrations: `db/migrations/V###__description.sql`, applied in order by `db/migrator` (.NET 8 console + DbUp, journal table `public.schema_versions`). Migrations are forward-only; never edit an applied migration.
Demo seed data is **not** a migration. It lives in `db/seed/` and is run by `scripts/demo_seed.py` (reset: `scripts/demo_reset.py --yes`).

Idempotency and verdict-preservation rules:
- `comments.raw_comments` and `comments.enriched_comments` are keyed by `comment_id` (text).
- Persisting an enriched message is **one transaction**: raw upsert, enriched upsert, classification upsert, queue insert-if-absent.
- On conflict, enrichment fields are updated **only if `excluded.enriched_at` > existing `enriched_at`**. `moderation_status`, `moderated_by` and `moderated_at` are **never** touched by the pipeline.
- `moderation.queue` has `UNIQUE(comment_id)`; the pipeline uses `ON CONFLICT DO NOTHING`.
- A human decision updates `moderation.queue` **and** `comments.enriched_comments.moderation_status` in the same transaction.

## 6. Reliability rules (all services)

- **No silent failures.** Every catch block either handles the error with a defined outcome or rethrows. Logs are structured (JSON in containers), with `correlation_id` / `event_id`.
- **Kafka consumers:** `EnableAutoCommit=false`. Commit only after the message is persisted **or** sent to the DLQ. Retry transient failures 3× with exponential backoff (200 ms base, ×2, ±20 % jitter). Permanent failures (deserialize/validate) go straight to the DLQ.
- **gRPC clients:** set a deadline on every call. Retry only `UNAVAILABLE` / `DEADLINE_EXCEEDED`. Apply a circuit breaker where noted (Flink clients: open after 5 consecutive failures, 30 s half-open).
- **Outbox:** the ingestion service writes `ingestion.outbox` in the same transaction as the dedupe record. A background publisher delivers the rows with idempotent producer settings (`enable.idempotence=true`, `acks=all`).
- **Health endpoints:** `/health/live` (process up) and `/health/ready` (dependencies). The Python gRPC services implement `grpc.health.v1`.
- **Graceful shutdown:** consumers close and commit on SIGTERM; Flink uses a savepoint-friendly configuration.

## 7. Configuration

- Tracked `appsettings.json` holds **non-secret** defaults only. Secrets come from env vars, using the .NET `__` convention (`ConnectionStrings__Default`, `Meta__AppSecret`, …).
- `.env.example` at the root lists every variable with placeholder values. `scripts/generate_dev_secrets.py` creates `.env` with random values; it never overwrites an existing `.env`.
- The frontend uses only `VITE_*` variables, all non-secret (the API base defaults to same-origin `/api`).

## 8. Spam scoring and moderation routing (D5, approved 2026-12-12)

- **Spam service (owner):** each signal returns `s_i` ∈ [0,1].
  - Final score = `1 − Π(1 − cap_i · s_i)` (noisy-OR).
  - Default caps: `KeywordSignal 0.85`, `DuplicateHashSignal 0.80`, `VelocitySignal 0.60`, `UsernamePatternSignal 0.50`, `AccountAgeSignal` removed (the request carries no account-age data).
  - `is_spam = score ≥ SpamScoring:SpamThreshold (0.70)`.
  - Caps and thresholds are configuration (`SpamScoring:*`). Calibration tests run on the labelled synthetic dataset.
- **CommentService routing** (exactly one route per comment):
  1. `"spam"` ∈ `degraded_services` → moderation queue, reason `spam_check_unavailable`.
  2. else `is_spam` → spam feed (status stays `pending` until a human acts; the moderator can approve, i.e. reverse it).
  3. else `spam_score ≥ Moderation:ReviewThreshold (0.40)` → moderation queue, reason `spam_score_uncertain`.
  4. else → no queue entry.
- **Decision vocabulary:** `approve` means the comment is legitimate (`moderation_status=approved`); `reject` means spam or hidden (`rejected`).

## 9. Deferred (D6, user decision 2026-12-12)
Password recovery and email delivery are **not implemented**. The UI must not show a "forgot password" link. Tracked in `REMAINING_TECHNICAL_DEBT.md`.

## 10. Configuration keys (exact names; env form uses `__`)

| Scope | Key | Default (non-secret) | Secret? |
|---|---|---|---|
| all .NET | `ConnectionStrings:Default` | — | yes (env only) |
| all .NET | `Kafka:BootstrapServers` | `kafka:29092` | |
| JWT validators (comment) | `Auth:Authority` | `http://creator-service:8080` | |
| all JWT | `Auth:Issuer` / `Auth:Audience` | `social-media-analysis` / `sma-api` | |
| all JWT | `Auth:RequireHttpsMetadata` | `true` (compose sets `false`) | |
| all REST | `Cors:AllowedOrigins` (array) | empty = CORS off | |
| creator | `Jwt:PrivateKeyPath` | `/keys/jwt-signing.pem` | file is secret |
| creator | `DataProtection:KeysPath` | `/keys/dataprotection` | dir is secret |
| creator | `Kestrel:Endpoints:Rest:Url` / `:Grpc:Url` | `http://+:8080` (Http1) / `http://+:8081` (Http2) | |
| creator | `InstagramApi:BaseUrl`, `InstagramApi:TimeoutSeconds` | `https://graph.instagram.com`, per appsettings | |
| creator | `RateLimiting:AuthPermitsPerMinute` | `10` | |
| creator | `ReverseProxy:KnownNetworks` (array, CIDR) | compose: gateway `172.28.0.10/32` | |
| creator | `TokenRefresh:*` | per appsettings | |
| comment | `Kafka:EnrichedTopic` / `Kafka:DlqTopic` / `Kafka:GroupId` | `comments.enriched` / `comments.dlq` / `comment-service` | |
| comment | `Moderation:ReviewThreshold` | `0.40` | |
| ingestion | `Meta:AppSecret` / `Meta:VerifyToken` | — | yes |
| ingestion | `Grpc:CreatorServiceUrl` | `http://creator-service:8081` | |
| ingestion | `Kafka:RawTopic` | `comments.raw` | |
| ingestion | `Webhook:MaxBodyBytes`, `Webhook:RateLimitPerMinute` | 262144, per appsettings | |
| ingestion | `Grpc:CreatorDeadlineSeconds`, `Grpc:CreatorMaxAttempts`, `Grpc:CreatorRetryBaseDelayMs` | 3, per appsettings | |
| ingestion | `Kafka:MessageTimeoutMs`, `Outbox:BatchSize`, `Outbox:PollIntervalMs`, `Outbox:BaseBackoffMs`, `Outbox:MaxBackoffMs`, `Outbox:AlertAfterAttempts` | per appsettings | |
| spam | `Redis:Configuration` | — | yes |
| spam | `SpamScoring:SpamThreshold`, `SpamScoring:Caps:<Signal>`, `SpamScoring:SignalTriggerThreshold`, `SpamScoring:SignalTimeoutMs` | see §8 | |
| producer | `Producer:CsvPath` | `Data/demo_comments.csv` | |
| producer | `Producer:RebaseTimestamps` | `false` (compose demo: `true`): shifts all CSV timestamps so the newest equals now, preserving spacing. Analytics windows filter on comment `created_at`. | |
| flink (env) | existing names + `KAFKA_DLQ_TOPIC=comments.dlq`, `FLINK_CHECKPOINT_DIR=file:///flink-checkpoints` | | |
| python | `GRPC_PORT`, `LLM_ENABLED`, `GEMINI_API_KEY` | | key is secret |
| root `.env` | `POSTGRES_DB`, `POSTGRES_USER`, `POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `META_APP_SECRET`, `META_VERIFY_TOKEN`, `GEMINI_API_KEY`, `LLM_ENABLED` | | yes |
| frontend | `VITE_API_BASE_URL` | `/api` | no |

## 11. Synthetic CSV format (demo producer)
`CommentId,PostId,CreatorId,UserId,Username,Text,ParentId,Timestamp,ExpectedLabel`. Ids are quoted strings. `Timestamp` is ISO-8601 UTC. `ExpectedLabel` ∈ `spam|ham` (ground truth for calibration and tests; the producer ignores it). Demo creators use fixed ids `1001`, `1002`, `1003`, created by the seed script.

## 12. Migration numbering & dockerfiles (parallel workstreams)
- Migration number ranges, so parallel work can't collide: lead `V001–V009`, creator-service `V010–V019`, comment-service `V020–V029`, ingestion-service `V030–V039`. Forward-only. Applied in lexical order by DbUp.
- `creators.accounts.creator_id` identity starts at **1001**. The demo seed registers the 3 demo creators through the API on a fresh DB and asserts they received 1001, 1002 and 1003.
- Every service owns `services/<svc>/Dockerfile`, built with **context = repo root**. Requirements:
  - multi-stage build;
  - explicit `COPY` of only the needed folders (never `COPY . .`);
  - non-root `USER`;
  - no secrets or `.env` copied;
  - `EXPOSE` the spec port.
- .NET services expose `/health/live` and `/health/ready`. Python gRPC services implement `grpc.health.v1` and include `grpc_health_probe` (or an equivalent Python probe script) for compose healthchecks.
