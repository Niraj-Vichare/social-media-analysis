# db-migrator

One-shot .NET 8 console that applies `db/migrations/V###__description.sql` with DbUp (ADR-0003, TARGET_SPEC §5).

- Scripts run in ordinal file-name order, **one transaction per script**. They are journaled in `public.schema_versions`, so each script runs at most once.
- A file that doesn't match `V###__description.sql`, or a duplicate version number, fails the run before anything is applied.
- DbUp `$variable$` substitution is **disabled**, so `$$`-quoted function bodies are safe.
- Because every script runs in a transaction, statements that can't run in one (`CREATE INDEX CONCURRENTLY`, `ALTER TYPE … ADD VALUE` on PG < 12) are not supported.
- Migrations are forward-only. Never edit a migration that has been applied; add a new one in your number range (§12).

## Configuration

| Input | Required | Notes |
|---|---|---|
| env `ConnectionStrings__Default` | yes | Npgsql connection string. It's secret and never logged. |
| `--scripts <dir>` or env `Migrator__ScriptsPath` | no | Defaults to `<app dir>/migrations`. The Docker image sets `/app/migrations`. |

## Exit codes

| Code | Meaning |
|---|---|
| 0 | applied, or already up to date |
| 1 | a script failed (its transaction was rolled back) |
| 2 | configuration error (missing connection string, bad file names, duplicate versions) |
| 3 | database unreachable after 10 attempts with backoff |

In compose, the app services wait on `db-migrator: condition: service_completed_successfully`.

## Run

```bash
docker compose run --rm db-migrator          # inside the stack
# or locally (scripts are copied to the build output):
ConnectionStrings__Default="Host=localhost;Port=5432;Database=…;Username=…;Password=…" \
  dotnet run --project db/migrator
```
