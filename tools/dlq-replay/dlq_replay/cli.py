"""Command line: ``python -m dlq_replay --bootstrap-servers localhost:9092 [--dry-run] [--limit N] [--stage parse]``.

Reads ``comments.dlq`` with its own consumer group (offsets committed only after every replayed message
was acknowledged by Kafka; never in dry-run), stops when no message arrives for ``--idle-timeout``
seconds or the limit is reached. ``--stage`` keeps its own progress (group ``<group-id>.<stages>``), so records
it skips stay available to a run for another stage. Exit codes: 0 ok, 2 delivery failures (offsets not committed).
Producer uses ``enable.idempotence=true``/``acks=all``. Prints counters only, never payloads.
"""
from __future__ import annotations

import argparse
import json
import sys
import time
from typing import Iterator, Optional

from dlq_replay.core import STAGES, ReplayOptions, Replayer, run


def _parse_args(argv: Optional[list[str]]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(prog="dlq_replay", description="Re-publish comments.dlq payloads to their source topic.")
    parser.add_argument("--bootstrap-servers", default="localhost:9092")
    parser.add_argument("--dlq-topic", default="comments.dlq")
    parser.add_argument("--group-id", default="dlq-replay")
    parser.add_argument("--from-beginning", action="store_true", help="start at the earliest offset when the group has no committed offset")
    parser.add_argument("--dry-run", action="store_true", help="count what would be replayed; publish and commit nothing")
    parser.add_argument("--limit", type=int, default=None, help="replay at most N records")
    parser.add_argument("--stage", action="append", choices=sorted(STAGES), help="only replay these stages (repeatable)")
    parser.add_argument("--idle-timeout", type=float, default=5.0, help="stop after this many seconds without messages")
    args = parser.parse_args(argv)
    if args.limit is not None and args.limit < 1:
        parser.error("--limit must be >= 1")
    return args


def effective_group(group_id: str, stages: Optional[list[str]]) -> str:
    """Consumer group of a run. Offsets are committed past skipped records, so each stage filter needs its own group."""
    return ".".join([group_id, *sorted(set(stages or []))])


def main(argv: Optional[list[str]] = None) -> int:
    """Run a replay session against Kafka; returns the process exit code."""
    args = _parse_args(argv)
    from confluent_kafka import Consumer, KafkaException, Producer  # imported here so core stays dependency-free

    group_id = effective_group(args.group_id, args.stage)
    consumer = Consumer({
        "bootstrap.servers": args.bootstrap_servers,
        "group.id": group_id,
        "enable.auto.commit": False,
        "auto.offset.reset": "earliest" if args.from_beginning else "latest",
    })
    producer = Producer({"bootstrap.servers": args.bootstrap_servers, "enable.idempotence": True, "acks": "all"})
    failures: list[str] = []

    def on_delivery(err, _msg) -> None:
        if err is not None:
            failures.append(str(err.code()))

    def publish(topic: str, key: Optional[str], value: str) -> None:
        producer.produce(topic, key=key.encode("utf-8") if key else None, value=value.encode("utf-8"), on_delivery=on_delivery)
        producer.poll(0)

    def messages() -> Iterator[bytes]:
        idle_since = time.monotonic()
        while time.monotonic() - idle_since < args.idle_timeout:
            msg = consumer.poll(0.5)
            if msg is None:
                continue
            if msg.error():
                raise KafkaException(msg.error())
            idle_since = time.monotonic()
            yield msg.value()

    replayer = Replayer(publish, ReplayOptions(args.dry_run, args.limit, frozenset(args.stage) if args.stage else None))
    consumer.subscribe([args.dlq_topic])
    try:
        stats = run(messages(), replayer)
        if producer.flush(30) > 0:
            failures.append("flush_timeout")
        committed = False
        if not args.dry_run and not failures and stats.read:
            consumer.commit(asynchronous=False)
            committed = True
    finally:
        consumer.close()
    print(json.dumps({**vars(stats), "group_id": group_id, "dry_run": args.dry_run, "delivery_failures": len(failures), "offsets_committed": committed}))
    return 2 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
