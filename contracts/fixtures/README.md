# Contract fixtures

Golden messages for `contracts/kafka/*.schema.json`. `*.valid.*` must validate; `*.invalid.*` must be rejected.
Every producer test must emit a message that validates, and every consumer test must accept all `valid` fixtures of its topic.
Synthetic data only — no real users.
