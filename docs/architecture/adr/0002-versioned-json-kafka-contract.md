# ADR-0002: Versioned JSON contracts with string identifiers on Kafka

- Status: **Accepted** (user decision D2, 2026-12-12)
- Context: Three hand-written payloads had drifted (audit X-01, X-02, CT-05). Numeric ids were truncated (`(int)` casts) and lost precision (`3.41E+16`).

## Decision
JSON Schema 2020-12 files under `contracts/kafka/`, with a `schema_version` field and golden fixtures under `contracts/fixtures/`. All external ids are strings. `comment_id` is the message key. A DLQ envelope is defined.

## Alternatives
- **Protobuf on Kafka:** stronger typing, but binary payloads hurt debuggability in Kafka UI and need extra serializer work in PyFlink.
- **Numeric 64-bit ids:** smallest change, but unsafe in JavaScript and CSV tooling.

## Consequences
- Breaking change for both topics. Pre-existing messages must be drained or the topics reset (dev data only).
- A future v2 must be additive, or published to a new topic name.
