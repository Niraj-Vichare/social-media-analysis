# ADR-0003: Plain-SQL forward-only migrations; one schema per owning service

- Status: **Accepted** (user decision D3, 2026-12-12; no existing data to preserve)

## Decision
- One Postgres instance, with schemas `creators`, `auth` (creator-service), `comments`, `moderation` (comment-service) and `ingestion` (ingestion-service).
- Migrations live in `db/migrations/V###__*.sql` and are applied by a DbUp console app (`db/migrator`). It runs as a one-shot compose service before the apps start.
- No cross-service foreign keys. Demo seed data is separate from migrations.

## Alternatives
- **EF Core migrations:** the services use Dapper, so EF would be added only for migrations.
- **Flyway:** fine, but adds a JVM tool. DbUp keeps the toolchain .NET-only.
- **Database per service:** stronger isolation; deferred. Per-schema DB roles are the next step (tracked in REMAINING_TECHNICAL_DEBT).

## Consequences
- Reproducible bootstrap from a fresh clone.
- Moderation verdicts are protected at the schema/query level (the pipeline never writes moderation columns).
