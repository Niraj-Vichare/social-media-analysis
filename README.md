# SocialDash — Enterprise Social Media Comment Intelligence Platform

A microservices-based backend platform that ingests Instagram comments in real time, enriches them with **spam detection**, **language detection**, and **content classification**, and exposes the results through REST APIs for a creator analytics dashboard.

The system is built around an event-driven architecture: a .NET ingestion layer captures comments from Instagram webhooks, a **PyFlink** streaming job enriches every comment by calling three independent gRPC microservices in parallel, and a persistence service writes the enriched results to PostgreSQL/Redis and serves them to the dashboard.

---

## Table of Contents

- [Architecture Overview](#architecture-overview)
- [End-to-End Data Flow](#end-to-end-data-flow)
- [Services](#services)
  - [IngestionService](#1-ingestionservice)
  - [CreatorService](#2-creatorservice)
  - [Enterprise.FlinkProcessor (flink-job)](#3-enterprisefinkprocessor-flink-job)
  - [SpamDetection](#4-spamdetection)
  - [LanguageDetection](#5-languagedetection)
  - [ContentClassifier](#6-contentclassifier)
  - [CommentService](#7-commentservice)
  - [Shared](#8-shared)
- [Data Model](#data-model)
- [Kafka Topics](#kafka-topics)
- [gRPC Contracts](#grpc-contracts)
- [Tech Stack](#tech-stack)
- [Repository Structure](#repository-structure)
- [Running Locally](#running-locally)

---

## Architecture Overview

```mermaid
graph TB
    META[("Instagram / Meta Graph API<br/>Webhook")]

    subgraph Ingestion
        IS["IngestionService<br/>.NET 8 Web API"]
    end

    subgraph CreatorMgmt["Creator Management"]
        CRS["CreatorService<br/>.NET 8 — REST + gRPC"]
        TRS["TokenRefreshService<br/>(background worker)"]
    end

    subgraph Kafka["Apache Kafka"]
        K1[["comments.raw"]]
        K2[["comments.enriched"]]
        DLQ[["comments.dlq"]]
    end

    subgraph Stream["Stream Processing"]
        FLINK["Enterprise.FlinkProcessor<br/>PyFlink Job<br/>(EnrichmentOperator)"]
    end

    subgraph Enrichment["AI Enrichment Services (gRPC)"]
        SPAM["SpamDetection<br/>.NET 8 gRPC — :50052"]
        LANG["LanguageDetection<br/>Python gRPC — :50051"]
        CLS["ContentClassifier<br/>Python gRPC — :50053<br/>Tier1 Rules → Tier2 BERT → Tier3 Gemini"]
    end

    subgraph Persistence
        CMS["CommentService<br/>.NET 8 — Kafka consumer + REST API"]
        PG[("PostgreSQL")]
        REDIS[("Redis")]
    end

    DASH["Creator Dashboard<br/>(React / Vite / shadcn)"]

    META -->|"POST /webhook"| IS
    IS -->|"gRPC: ValidateCreator"| CRS
    IS -->|"INSERT comments.raw_comments"| PG
    IS -->|"produce"| K1
    TRS -.->|"refresh access tokens"| CRS
    CRS -->|"creators.accounts / creators.tokens"| PG

    K1 --> FLINK
    FLINK -->|"gRPC: CheckComment"| SPAM
    FLINK -->|"gRPC: DetectLanguage"| LANG
    FLINK -->|"gRPC: Classify"| CLS
    SPAM -->|"velocity / pattern cache"| REDIS
    FLINK -->|"produce enriched JSON"| K2
    FLINK -.->|"on failure"| DLQ

    K2 --> CMS
    CMS -->|"raw/enriched/classification/moderation rows"| PG
    CMS -->|"spam feed (sorted set)"| REDIS

    DASH -->|"REST /api/comments, /api/spam, /api/moderation"| CMS
    DASH -->|"REST creator account mgmt"| CRS
```

---

## End-to-End Data Flow

1. **Webhook intake** — Meta sends a `comments` change event to `IngestionService` (`POST /webhook`). The request signature is verified against `X-Hub-Signature-256` using the app secret.
2. **Creator validation** — `IngestionService` calls `CreatorService` over gRPC (`ValidateCreator`) to confirm the comment belongs to a connected, active creator. Comments from unknown/inactive creators are dropped.
3. **Raw persistence** — The comment is written to `comments.raw_comments` in PostgreSQL (idempotent via `ON CONFLICT DO NOTHING` on `instagram_comment_id`).
4. **Raw event publish** — A `RawCommentMessage` is published to the Kafka topic **`comments.raw`**.
5. **Stream enrichment** — The **PyFlink** job (`Enterprise.FlinkProcessor`) consumes `comments.raw`. For each comment, its `EnrichmentOperator` fans out **3 parallel gRPC calls** (via a thread pool):
   - `SpamDetection.CheckComment` → spam score, triggered signals
   - `LanguageDetection.DetectLanguage` → language + confidence
   - `ContentClassifier.Classify` → content label, confidence, tier used
6. **Enriched event publish** — Results are merged into a single `EnrichedComment` JSON payload and published to **`comments.enriched`**.
7. **Persistence & routing** — `CommentService` consumes `comments.enriched`:
   - Ensures the raw comment row exists, then inserts rows into `comments.enriched_comments` and (when classification is confident) `comments.content_classifications`.
   - If `spam_score` is between **0.4 and 0.8** (uncertain band), the comment is queued in `moderation.queue` for human review.
   - If `is_spam = true`, the comment is pushed into a Redis sorted-set spam feed (keyed by creator) for fast retrieval.
8. **Dashboard consumption** — The frontend dashboard reads paginated, filterable data via `CommentService` REST endpoints (`/api/comments`, `/api/spam/feed`, `/api/moderation/queue`) and manages creator accounts via `CreatorService`.

---

## Services

### 1. IngestionService

**Stack:** .NET 8 Web API · Confluent Kafka · Npgsql/Dapper · gRPC client

Entry point for all Instagram webhook traffic.

| Endpoint | Description |
|---|---|
| `GET /webhook` | Meta webhook verification handshake (`hub.mode`, `hub.verify_token`, `hub.challenge`). |
| `POST /webhook` | Receives comment change events. Validates the HMAC signature, then processes asynchronously (fire-and-forget) so Meta always gets a fast `200 OK`. |

**Responsibilities**
- HMAC-SHA256 signature validation of incoming webhook payloads (`SignatureValidator`).
- gRPC call to `CreatorService` to validate the creator before any write.
- Writes the raw comment to `comments.raw_comments` and returns the generated `comment_id`.
- Publishes a `RawCommentMessage` envelope to Kafka topic `comments.raw`.

---

### 2. CreatorService

**Stack:** .NET 8 · REST (Swagger) + gRPC server · Npgsql/Dapper · `IHostedService` background worker

Owns the creator/account lifecycle and Instagram OAuth tokens. Exposed over **both** REST (for the dashboard) and gRPC (for internal service-to-service calls).

**gRPC service:** `CreatorService` (consumed by `IngestionService`)

| RPC | Purpose |
|---|---|
| `ValidateCreator` | Checks whether an Instagram user ID maps to an active, connected creator. |
| `ConnectCreator` | Registers a new creator after Instagram OAuth, storing access token & expiry. |
| `DisconnectCreator` | Revokes/disconnects a creator account. |
| `GetCreator` | Returns full creator profile + token status. |
| `GetTokenStatus` | Returns current token health (`valid`, `expiring`, `expired`). |

**Background worker:** `TokenRefreshService` runs hourly, finds tokens expiring within 24 hours, and refreshes them via the Instagram Graph API, persisting the new token and marking it invalid if refresh fails.

---

### 3. Enterprise.FlinkProcessor (`flink-job`)

**Stack:** PyFlink 1.18 (Python) · Kafka connector · gRPC clients

The real-time enrichment engine. A single `MapFunction` (`EnrichmentOperator`) ties the whole pipeline together.

| Stage | Module |
|---|---|
| Source | `kafka_io/source.py` — consumes `comments.raw` (`KafkaSource`, earliest offsets). |
| Parsing & validation | `utils/parser.py`, `utils/validation.py` — normalizes PascalCase → snake_case keys and validates required fields (`comment_id`, `comment_text`, `username`, `user_id`). |
| Enrichment | `operators/enrichment_operator.py` — calls the three gRPC clients **concurrently** via a `ThreadPoolExecutor`, with per-call timeouts and graceful fallback to safe defaults on `grpc.RpcError`. |
| Sink | `kafka_io/sink.py` — publishes the merged `EnrichedComment` JSON to `comments.enriched` (`AT_LEAST_ONCE` delivery). |

**Reliability configuration**
- Checkpointing every 10s (`AT_LEAST_ONCE`), checkpoint timeout 30s, min pause 5s.
- Fixed-delay restart strategy: 3 attempts, 10s apart.
- Each gRPC client returns a typed "default" result (e.g., `is_spam=false`, `language="unknown"`, `label="unknown"`) if its service is unreachable, so a single dependency outage never blocks the pipeline.

**gRPC clients:** `grpc_clients/spam_client.py`, `grpc_clients/language_client.py`, `grpc_clients/content_classifier_client.py` — each wraps the corresponding proto stub and translates proto messages into plain dataclasses.

`protos/` contains the `.proto` definitions and generated Python stubs shared by the job: `spam/detector/v1`, `language/detector/v1`, `content/classifier/v1`, and `creator/validation/v1`.

---

### 4. SpamDetection

**Stack:** .NET 8 gRPC server (HTTP/2) · Redis (StackExchange.Redis)

Computes a weighted spam score for each comment from multiple independent signals.

**gRPC service:** `SpamFilterDetectionService.CheckComment` — returns `spam_score`, `is_spam`, `signal_scores`, and `triggered_signals`.

**Signals** (`Signals/`), each implementing `ISpamSignal`:

| Signal | What it measures |
|---|---|
| `KeywordSignal` | Regex pattern matching against known spam phrases/patterns. Score scales with the number of matched patterns (0 / 0.3 / 0.7 / 1.0). |
| `VelocitySignal` | Comment rate per user via a Redis sorted set (60s sliding window). Higher recent comment counts → higher score. |
| `DuplicateHashSignal` | Detects repeated/duplicate comment content. |
| `UsernamePatternSignal` | Flags suspicious username patterns (e.g., random alphanumeric handles). |
| `AccountAgeSignal` | Factors in account age as a spam indicator. |

**Scoring:** `WeightedSpamScorer` combines all signal scores using configurable weights (`SignalWeights` in `appsettings.json`):

```json
"SignalWeights": {
  "KeywordSignal": 0.35,
  "VelocitySignal": 0.30,
  "DuplicateHashSignal": 0.20,
  "UsernamePatternSignal": 0.15
}
```

Runs on **port 50052** (gRPC over HTTP/2).

---

### 5. LanguageDetection

**Stack:** Python · `grpcio` · `langdetect`

A small, focused gRPC service that detects the language of a comment.

**gRPC service:** `LanguageDetectionService.DetectLanguage(comment_id, comment) → (language, confidence)`

Runs on **port 50051**.

---

### 6. ContentClassifier

**Stack:** Python · `grpcio` · Hugging Face `transformers` (zero-shot BART) · optional Gemini LLM

Classifies the *intent* of a comment (e.g., compliment, question, complaint, spam-adjacent, etc.) using a **three-tier cascade** designed to balance speed, cost, and accuracy:

| Tier | Approach | Latency | Default threshold |
|---|---|---|---|
| **Tier 1 — Rule-based** | Keyword/pattern matching across predefined categories (`config/categories.py`). 1 signal → 0.60, 2 → 0.80, 3+ → 0.95 confidence. | ~10–20ms | `0.85` |
| **Tier 2 — BERT (zero-shot)** | `facebook/bart-large-mnli` zero-shot classification when Tier 1 isn't confident. | Higher | `0.80` |
| **Tier 3 — Gemini (LLM)** | Optional LLM-based classification for the hardest cases (disabled by default via `llm_enabled`). | Highest | `0.50` |
| **Fallback** | If nothing clears its threshold, returns the highest-scoring Tier 1 label with `tier_used="rule_based_fallback"`. | — | — |

**gRPC service:** `ContentClassifierService.Classify(comment_id, creator_id, text) → (label, confidence, tier_used, all_scores, matched_signals)`

Runs on **port 50053**. The Docker image pre-downloads the BART model at build time to avoid a multi-minute cold start.

---

### 7. CommentService

**Stack:** .NET 8 Web API · Kafka consumer (Confluent.Kafka) · Npgsql/Dapper · Redis

The persistence and query layer that the dashboard talks to.

**Kafka consumer:** `EnrichCommentConsumer` (background service) subscribes to `comments.enriched`. For every message, `ICommentService.ProcessEnrichmentAsync`:

1. Inserts/ensures the row in `comments.raw_comments` (defensive — covers re-delivery and FK ordering).
2. Inserts the enrichment result into `comments.enriched_comments`.
3. If the content label/tier are valid (rejects `"unknown"` labels and `"none"` tiers from a classifier timeout), inserts into `comments.content_classifications`.
4. If `spam_score` is in the **uncertain band (0.4–0.8)**, inserts a `moderation.queue` entry with reason `spam_score_uncertain`.
5. If `is_spam = true`, pushes the comment into a Redis spam feed (sorted by spam score) and invalidates cached creator stats.

**REST API**

| Method & Route | Description |
|---|---|
| `GET /api/comments` | Paginated, filterable list of comments for a creator (joins raw + enriched + classification data). |
| `GET /api/spam/feed` | Paginated spam feed — served from Redis (hot path) with PostgreSQL fallback on cache miss. |
| `GET /api/moderation/queue` | Paginated moderation queue (comments needing human review). |
| `PATCH /api/moderation/queue/{queueId}` | Submit a moderation verdict (`ConfirmedSpam` / `FalsePositive`) for a queued item. |

All responses are wrapped in a shared `ApiResponse<T>` envelope (`success`, `message`, `data`, `statusCode`, `traceId`, `timestamp`).

---

### 8. Shared

**Stack:** .NET 8 class library

Common building blocks referenced across the .NET services:

- `ApiResponse<T>` — standard success/failure response envelope.
- `KafkaConfig`, `KafkaConsumerSettings`, `TopicConfig` — strongly typed Kafka configuration sections.
- `KafkaEnvelope<T>` / `KafkaHeaderNames` — message envelope with correlation ID, event type/version, and producer headers.
- `IKafkaProducer` / `KafkaProducer` — idempotent producer wrapper (Snappy compression, `Acks.All`, retry/backoff configured).

---

## Data Model

PostgreSQL is organized into schemas that map to service ownership:

| Schema.Table | Written by | Purpose |
|---|---|---|
| `creators.accounts` | CreatorService | Connected Instagram creator accounts. |
| `creators.tokens` | CreatorService | OAuth access tokens + expiry/refresh metadata. |
| `comments.raw_comments` | IngestionService, CommentService | Original comment text and metadata as received from Instagram. |
| `comments.enriched_comments` | CommentService | Spam score, language, and pipeline latency for each comment. |
| `comments.content_classifications` | CommentService | Content label, confidence, and tier used (rule/BERT/Gemini). |
| `moderation.queue` | CommentService | Comments flagged for human review (uncertain spam scores), with verdict tracking. |

---

## Kafka Topics

| Topic | Producer | Consumer | Payload |
|---|---|---|---|
| `comments.raw` | IngestionService | Enterprise.FlinkProcessor | `RawCommentMessage` — original comment as ingested. |
| `comments.enriched` | Enterprise.FlinkProcessor | CommentService | `EnrichedComment` JSON — spam, language, and content classification merged with the original comment. |
| `comments.dlq` | *(reserved)* | — | Dead-letter topic for messages that fail processing. |

---

## gRPC Contracts

All `.proto` definitions live under `protos/`.

| Proto | Service | Methods | Server | Client(s) |
|---|---|---|---|---|
| `spam/detector/v1/spam.proto` | `SpamFilterDetectionService` | `CheckComment` | SpamDetection (`:50052`) | Enterprise.FlinkProcessor |
| `language/detector/v1/language_detector.proto` | `LanguageDetectionService` | `DetectLanguage` | LanguageDetection (`:50051`) | Enterprise.FlinkProcessor |
| `content/classifier/v1/content_classifier.proto` | `ContentClassifierService` | `Classify` | ContentClassifier (`:50053`) | Enterprise.FlinkProcessor |
| `creator/validation/v1/creator_validator.proto` | `CreatorService` | `ValidateCreator`, `ConnectCreator`, `DisconnectCreator`, `GetCreator`, `GetTokenStatus` | CreatorService | IngestionService |

---

## Tech Stack

| Layer | Technology |
|---|---|
| API services | .NET 8 (ASP.NET Core, gRPC) |
| Stream processing | Apache Flink 1.18 (PyFlink) |
| Messaging | Apache Kafka |
| ML / NLP services | Python, `grpcio`, `langdetect`, Hugging Face Transformers (BART zero-shot), Gemini (optional) |
| Database | PostgreSQL (Dapper / Npgsql) |
| Cache | Redis (StackExchange.Redis) |
| Containerization | Docker |

---

## Repository Structure

```
.
├── Services/
│   ├── IngestionService/        # Webhook intake → Kafka (comments.raw)
│   ├── CreatorService/           # Creator accounts, tokens (REST + gRPC)
│   ├── CommentService/           # Kafka consumer + dashboard REST API
│   ├── SpamDetection/             # gRPC spam scoring service
│   ├── content_classifier/        # gRPC 3-tier content classifier
│   ├── language_detection/        # gRPC language detection service
│   └── Shared/                    # Shared .NET models & Kafka producer
│
└── flink-job/
    ├── flink-job/
    │   ├── Dockerfile
    │   └── Enterprise.FlinkProcessor/   # PyFlink enrichment job
    │       ├── kafka_io/                # Kafka source/sink
    │       ├── grpc_clients/            # gRPC clients for the 3 enrichment services
    │       ├── operators/               # EnrichmentOperator (MapFunction)
    │       ├── models/                  # RawComment / EnrichedComment dataclasses
    │       └── utils/                   # Parsing, validation, exceptions
    └── protos/                   # Shared .proto definitions + generated stubs
```

---

## Running Locally

Each service ships with its own `Dockerfile`. At minimum you'll need:

- **PostgreSQL** with the `creators`, `comments`, and `moderation` schemas created.
- **Redis**
- **Apache Kafka** with topics `comments.raw`, `comments.enriched`, and `comments.dlq` created.

### Key environment variables

| Service | Variable | Default |
|---|---|---|
| IngestionService | `Kafka:BootstrapServers`, `Grpc:CreatorServiceUrl`, `Meta:AppSecret`, `Meta:VerifyToken` | `localhost:9092`, `http://localhost:5005` |
| CommentService | `Kafka:BootstrapServers`, `ConnectionStrings:DefaultConnection`, `ConnectionStrings:Redis` | `localhost:9092`, Postgres on `127.0.0.1:5432`, Redis `localhost:6379` |
| SpamDetection | `RedisConnection:HostName`, `RedisConnection:Port`, `SignalWeights:*` | `redis:6379` |
| Enterprise.FlinkProcessor | `KAFKA_BOOTSTRAP_SERVERS`, `KAFKA_RAW_COMMENTS_TOPIC`, `KAFKA_ENRICHED_COMMENTS_TOPIC`, `SPAM_SERVICE_HOST/PORT`, `LANGUAGE_SERVICE_HOST/PORT`, `CONTENT_CLASSIFIER_HOST/PORT`, `FLINK_PARALLELISM` | `localhost:9092`, `comments.raw` / `comments.enriched`, parallelism `2` |
| ContentClassifier | `RULEBASED_THRESHOLD`, `ML_THRESHOLD`, `LLM_THRESHOLD`, `TIER2_ENABLED`, `LLM_ENABLED`, `GEMINI_API_KEY` | `0.85`, `0.80`, `0.50`, `true`, `false` |

### Suggested startup order

1. Start PostgreSQL, Redis, and Kafka (and create the required topics/schemas).
2. Start **CreatorService** (gRPC + REST).
3. Start **SpamDetection**, **LanguageDetection**, and **ContentClassifier** (gRPC services consumed by the Flink job).
4. Start **Enterprise.FlinkProcessor** (PyFlink job — submit via `flink run` or the bundled image).
5. Start **IngestionService** and **CommentService**.
6. Point the frontend dashboard at `CommentService` and `CreatorService`. (Remaining)

