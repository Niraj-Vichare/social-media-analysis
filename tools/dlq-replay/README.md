# dlq-replay

Re-publishes the `payload` of `comments.dlq` v1 records to their `source_topic` (TARGET_SPEC §4, ADR-0005).
Replay is safe because every consumer is idempotent (upsert by `comment_id`); the message key is the
payload's `comment_id` when it can be read.

```bash
pip install -r tools/dlq-replay/requirements.txt
cd tools/dlq-replay
# See what would be replayed (publishes nothing, commits nothing)
python -m dlq_replay --bootstrap-servers localhost:9092 --from-beginning --dry-run
# Replay at most 50 validation failures, after the producer/job bug is fixed
python -m dlq_replay --bootstrap-servers localhost:9092 --from-beginning --stage validate --limit 50
```

| Option | Default | Meaning |
|---|---|---|
| `--bootstrap-servers` | `localhost:9092` | Kafka brokers (host port; inside compose use `kafka:29092`) |
| `--dlq-topic` | `comments.dlq` | DLQ topic |
| `--group-id` | `dlq-replay` | Consumer group; progress is stored here. With `--stage` the stages are appended, e.g. `dlq-replay.validate` |
| `--from-beginning` | off | Start at the earliest offset when the group has no committed offset |
| `--dry-run` | off | Count only |
| `--limit N` | none | Replay at most N records |
| `--stage S` | all | Only replay `parse`, `validate`, `enrich` or `persist` (repeatable) |
| `--idle-timeout` | `5` s | Stop after this long without new messages |

Behaviour:
- Each `--stage` filter keeps its own progress, so replaying `validate` does not hide `parse` records from a later run.
  Use `--from-beginning` on the first run of each filter; without it a new group starts at the end of the topic.
  A run without `--stage` has separate progress too and may replay a record again, which is harmless.
- Records that are not valid DLQ v1 are counted as `invalid` and never replayed.
- Offsets are committed only when every replayed message was acknowledged (`acks=all`, idempotent producer).
  Exit code `2` = delivery failures; nothing is committed, so re-running is safe.
- Output is one JSON line of counters. Payloads (comment text = PII) are never printed or logged.
- Replaying `parse`/`validate` records only helps after the producer or contract issue is fixed; otherwise
  they return to the DLQ.
