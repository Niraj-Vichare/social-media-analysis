# Engineering Standards (binding for every contributor and agent)

Derived from the project's Engineering Excellence Mandate. Where this document and the code disagree, the code is wrong, unless an ADR says otherwise.

## 1. Before changing anything
Read, in order:
1. `docs/engineering/TARGET_SPEC.md` — contracts, ports, config keys, auth, DB rules
2. `docs/architecture/adr/`
3. `audit-reports/08-consolidated-findings.md` — finding IDs you are fixing
4. the existing code in your area

Reuse existing abstractions (`Enterprise.Shared` contracts, `Enterprise.Shared.Web` envelope/auth/middleware) instead of creating parallel ones.
Never change a shared interface, DB schema, Kafka contract, REST contract or service boundary on your own. Propose the change to the lead, and update the spec and ADR in the same change.

## 2. Code
- SOLID, KISS, DRY without speculative abstractions. Small, cohesive classes and methods. No god classes.
- Interfaces only where there is more than one implementation, a test seam, or a boundary. No interface-per-class by reflex.
- Patterns only where they solve a real problem: Strategy (spam signals), Repository/Unit of Work (transactional persistence), Outbox, Decorator (retry/circuit breaker), Adapter (external APIs).
- Strong typing; nullable reference types on; no `!` suppression without a comment explaining why.
- No magic values: name constants, or put them in configuration if operators may tune them.
- Async all the way: no `.Result`/`.Wait()`, no fire-and-forget without an owner (hosted service + error handling). Propagate `CancellationToken`.
- Error handling: never swallow. Each catch either handles with a defined outcome (retry, DLQ, typed error response) or rethrows. Clients never see exception messages or stack traces.

## 3. Remove, don't accumulate
In every area you touch, delete dead code, duplicate implementations, unused packages, stale comments and commented-out code. Record each removal in your workstream summary (what, where, why).

**Leaks are defects.** All of these are forbidden:
- secrets, tokens, passwords, connection strings or full comment text (PII) in logs;
- exception text in API responses;
- credentials in images, bundles, URLs or query strings.

## 4. Documentation in code (summaries)
- `/// <summary>` on every public type and every non-obvious public member in C#. Docstrings on Python modules, classes and public functions. JSDoc on exported frontend API/service functions and hooks.
- A summary states **responsibility and contract** (inputs, outputs, failure behaviour), not a restatement of the name.
- Comments explain *why*, not *what*.

## 5. Security
Follow TARGET_SPEC §2:
- The tenant comes only from the JWT `sub` claim. Another tenant's resource returns 404.
- Validate all input at the boundary, with length limits and allow-lists.
- Parameterised SQL only. Dynamic ORDER BY only through an allow-list.
- Least privilege. Use established libraries for cryptography; never hand-roll it.

## 6. Reliability
Follow TARGET_SPEC §6:
- bounded retries with jitter, DLQ, idempotency, explicit transaction boundaries;
- deadlines on every remote call;
- health endpoints, graceful shutdown, structured logs with correlation ids.

## 7. Testing (Definition of Done)
- Tests ship with the change, at the right level: unit for logic; contract tests against `contracts/fixtures`; integration tests (Testcontainers) for SQL and Kafka; API tests (`WebApplicationFactory`) for auth and tenancy.
- Cover failure paths: invalid input, duplicates, timeouts, dependency down, retry exhaustion, concurrency.
- **Report only tests that actually ran**, with their output summary. Anything not executed is labelled **NOT VERIFIED**, with the reason.
- Test projects live in `tests/<Project>.Tests`. Integration tests carry `[Trait("Category","Integration")]`.

## 8. Review
Every workstream gets an independent review (a different agent from the author) covering: requirements, architecture consistency, security, performance, error handling, tests, backward compatibility, operability and documentation. Reviewers must look for problems, not rubber-stamp.

## 9. Governance
These need explicit user approval: destructive or irreversible migrations, data deletion, breaking API or protobuf changes beyond the approved D2, auth changes beyond the approved D1, major rewrites, production configuration, expensive infrastructure, git push.
Routine reversible work proceeds within scope.

## 10. Workstream summary (required deliverable)
At the end of each workstream, append to `docs/engineering/summaries/<milestone>-<workstream>.md`:
- findings fixed (IDs);
- files changed;
- code removed and why;
- tests added, with the actual run results;
- items NOT VERIFIED, with the reason;
- risks and follow-ups.
