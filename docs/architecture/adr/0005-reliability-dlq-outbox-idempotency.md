# ADR-0005: At-least-once delivery made safe by idempotency, a DLQ and an outbox

- Status: Accepted (routine; implements audit fixes X-08..X-11, X-15)

## Decision
- **Kafka:** at-least-once everywhere. Consumers commit after persisting or dead-lettering. Writes are idempotent upserts keyed by `comment_id`.
- **Verdicts:** pipeline writes never touch moderation columns, so redelivery or DLQ replay cannot overwrite a human verdict.
- **Flink:** sends parse/validation failures to `comments.dlq` through a side output. gRPC failures are retried with backoff, guarded by a circuit breaker, and marked in `degraded_services`; they are never silently treated as clean.
- **Ingestion:** uses a transactional outbox. The dedupe record and the outbox row commit together, then a publisher delivers them.

## Alternatives
Kafka transactions plus Flink exactly-once sinks were considered. They add operational complexity, and idempotent consumers already make duplicates harmless.

## Consequences
Duplicates are possible but harmless. A replay tool for the DLQ is required (`tools/dlq-replay`).
