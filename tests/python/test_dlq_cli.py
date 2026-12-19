"""DLQ replay command line with a fake ``confluent_kafka``: when offsets may be committed, and the exit codes."""
from __future__ import annotations

import json
import sys
import types

import pytest

from dlq_replay import cli
from test_dlq_replay import RAW, dlq


class FakeMessage:
    def __init__(self, value, error=None):
        self._value, self._error = value, error

    def value(self):
        return self._value

    def error(self):
        return self._error


class FakeError:
    def code(self):
        return "MSG_TIMED_OUT"


@pytest.fixture
def kafka(monkeypatch):
    """Install the fake module; ``state.messages`` is what the DLQ topic holds."""
    state = types.SimpleNamespace(messages=[], produced=[], commits=0, closed=False, delivery_error=None, unflushed=0, config=None)

    class Consumer:
        def __init__(self, config):
            state.config = config

        def subscribe(self, topics):
            state.topics = topics

        def poll(self, _timeout):
            return state.messages.pop(0) if state.messages else None

        def commit(self, asynchronous):
            assert asynchronous is False
            state.commits += 1

        def close(self):
            state.closed = True

    class Producer:
        def __init__(self, config):
            assert config["enable.idempotence"] is True and config["acks"] == "all"

        def produce(self, topic, key, value, on_delivery):
            state.produced.append((topic, key, value))
            on_delivery(state.delivery_error, None)

        def poll(self, _timeout):
            return 0

        def flush(self, _timeout):
            return state.unflushed

    class KafkaException(Exception):
        pass

    state.KafkaException = KafkaException
    monkeypatch.setitem(sys.modules, "confluent_kafka",
                        types.SimpleNamespace(Consumer=Consumer, Producer=Producer, KafkaException=KafkaException))
    return state


def run(capsys, *args):
    code = cli.main(["--idle-timeout", "0.05", *args])
    output = capsys.readouterr().out
    return code, json.loads(output), output


def test_replayed_messages_are_committed_after_delivery(kafka, capsys):
    kafka.messages = [FakeMessage(dlq()), FakeMessage(dlq(stage="parse", payload="{bad"))]
    code, summary, output = run(capsys)
    assert code == 0
    assert kafka.produced == [("comments.raw", b"17841400455970147", RAW.encode("utf-8")), ("comments.raw", None, b"{bad")]
    assert (kafka.commits, kafka.closed, summary["replayed"], summary["offsets_committed"]) == (1, True, 2, True)
    assert "{bad" not in output  # counters only, never payloads
    assert kafka.config["enable.auto.commit"] is False


def test_dry_run_publishes_and_commits_nothing(kafka, capsys):
    kafka.messages = [FakeMessage(dlq())]
    code, summary, _ = run(capsys, "--dry-run")
    assert (code, kafka.produced, kafka.commits, summary["would_replay"]) == (0, [], 0, 1)


@pytest.mark.parametrize("problem", [{"delivery_error": FakeError()}, {"unflushed": 1}])
def test_delivery_failure_exits_2_and_keeps_the_offsets(kafka, capsys, problem):
    vars(kafka).update(problem, messages=[FakeMessage(dlq())])
    code, summary, _ = run(capsys)
    assert (code, kafka.commits, summary["offsets_committed"], summary["delivery_failures"]) == (2, 0, False, 1)


def test_limit_leaves_later_messages_unread(kafka, capsys):
    kafka.messages = [FakeMessage(dlq()), FakeMessage(dlq())]
    assert run(capsys, "--limit", "1")[0] == 0
    assert (len(kafka.produced), len(kafka.messages)) == (1, 1)


def test_stage_filter_keeps_its_own_progress(kafka, capsys):
    """Skipped records are committed past, so sharing one group would hide them from a later run for their stage."""
    groups = []
    for args in ([], ["--stage", "validate"], ["--stage", "parse"], ["--stage", "validate", "--stage", "parse"]):
        kafka.messages = [FakeMessage(dlq(stage="parse"))]
        _, summary, _ = run(capsys, *args)
        assert summary["group_id"] == kafka.config["group.id"]
        groups.append(summary["group_id"])
    assert groups == ["dlq-replay", "dlq-replay.validate", "dlq-replay.parse", "dlq-replay.parse.validate"]


def test_empty_topic_commits_nothing(kafka, capsys):
    assert run(capsys)[0] == 0
    assert kafka.commits == 0


def test_consumer_error_is_raised_and_the_consumer_closed(kafka):
    kafka.messages = [FakeMessage(None, error="broker")]
    with pytest.raises(kafka.KafkaException):
        cli.main(["--idle-timeout", "0.05"])
    assert kafka.closed and kafka.commits == 0


@pytest.mark.parametrize("args", [["--limit", "0"], ["--stage", "weird"]])
def test_invalid_arguments_exit_2(args):
    with pytest.raises(SystemExit) as info:
        cli.main(args)
    assert info.value.code == 2
