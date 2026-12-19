# scripts

Python 3.10+ scripts. Everything except `validate_contracts.py` uses the standard library only. None of them print secret values.

| Script | Purpose |
|---|---|
| `generate_dev_secrets.py [--env-file PATH]` | Creates the root `.env` with random 256-bit hex secrets (`POSTGRES_PASSWORD`, `REDIS_PASSWORD`, `META_APP_SECRET`, `META_VERIFY_TOKEN`). `GEMINI_API_KEY` stays empty and `LLM_ENABLED=False`. If `.env` already exists, it only appends missing keys and never changes existing values. It warns if a required secret is empty. |
| `demo_seed.py [--base-url URL]` | Waits for the gateway and creator-service. Registers `creator.a/b/c@demo.local` through `/api/auth/register` and asserts ids **1001/1002/1003**. Logs each creator in and connects a synthetic Instagram account (`17841400000001001..3`). Passwords are saved to `.demo-credentials.json` (gitignored, mode 0600). Safe to re-run. Creator data comes from `db/seed/demo_creators.json`. |
| `demo_reset.py --yes [--produce]` | Ensures `.env`, then runs `docker compose down --volumes` for project `social-media-analysis` only. Rebuilds and starts the stack (the migrator runs first), then seeds. `--produce` replays the demo CSV once. It refuses to run without `--yes`. |
| `validate_contracts.py` | Checks that `contracts/fixtures` pass or fail against `contracts/kafka` schemas as expected, including formats. Needs `pip install -r scripts/requirements-ci.txt`. Used by CI. |
| `run_tests.py [--unit-only] [--suite NAME]` | Regression run: rebuilds and tests every .NET project, then the Python and frontend suites, and prints one summary. Integration tests need Docker; `--unit-only` skips them. Needs `pip install -r tests/python/requirements-test.txt` and `npm ci`. |

If seeding reports a creator id other than 1001–1003, the database isn't fresh. Run `python scripts/demo_reset.py --yes`.
