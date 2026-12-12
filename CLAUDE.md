# social_media_analysis — agent context

Event-driven social media comment analytics.
- **Pipeline:** Ingestion/FakeMetaProducer → Kafka `comments.raw` → PyFlink enrichment, which calls spam (.NET), language and content-classifier (Python) over gRPC → `comments.enriched` → CommentService (Postgres/Redis) → REST → React frontend.
- **Identity:** CreatorService is the identity authority (JWT).

**Mandatory reading before any change:**
1. `docs/engineering/ENGINEERING_STANDARDS.md` — coding, security, testing, review rules
2. `docs/engineering/TARGET_SPEC.md` — contracts, ports, config keys, DB rules (source of truth)
3. `docs/architecture/adr/` — approved decisions D1–D3, D5 (D6 password recovery deferred)
4. `audit-reports/08-consolidated-findings.md` — finding IDs

**Hard rules:**
- Never print or log secrets. Don't read `.env` values; refer to key names only.
- Never `git push`. Pushes happen in batches and always with the user's explicit approval. Agents do not commit; the lead integrates.
- No destructive git operations (reset --hard, clean, checkout of others' files).
- Don't edit files outside your assigned ownership. Ask the lead for shared contract, schema or interface changes.
- Report only test results you actually ran. Everything else is NOT VERIFIED.

**Layout:**
- `services/` — .NET 8 and Python services
- `flink-job/`
- `protos/`
- `contracts/` — Kafka JSON Schemas and fixtures
- `db/` — migrations, migrator, seed
- `social-media-frontend/`
- `tests/`
- `docs/`
