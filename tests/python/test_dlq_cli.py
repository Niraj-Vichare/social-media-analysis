"""DLQ replay command line with a fake ``confluent_kafka``: when offsets may be committed, and the exit codes."""
from __future__ import annotations

import json
import sys
import time
import types

import pytest

from dlq_replay import cli
from test_dlq_replay import RAW, dlq


class FakeMessage:
    def __init__(self, value, error=None):
        self._value, self._error, self.position = value, error, 0

    def partition(self):
        return 0

    def offset(self):
        return self.position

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
    state = types.SimpleNamespace(messages=[], produced=[], commits=0, closed=False, delivery_error=None, unflushed=0, config=None, polls_before_assignment=0, fails_again=False)

    class Consumer:
        def __init__(self, config):
            state.config, state.assigned, state.next_offset = config, False, 0

        def subscribe(self, topics, on_assign):
            state.topics, self._on_assign = topics, on_assign

        def poll(self, _timeout):
            if state.polls_before_assignment > 0:
                state.polls_before_assignment -= 1
                time.sleep(0.01)
                return None
            if not state.assigned:
                state.assigned = True
                state.end = len(state.messages)
                self._on_assign(self, [types.SimpleNamespace(partition=0)])
            if not state.messages:
                return None
            message = state.messages.pop(0)
            message.position, state.next_offset = state.next_offset, state.next_offset + 1
            return message

        def get_watermark_offsets(self, _partition, timeout):
            return 0, state.end

        def commit(self, offsets, asynchronous):
            assert asynchronous is False
            state.commits += 1
            state.committed = offsets

        def close(self):
            state.closed = True

    class Producer:
        def __init__(self, config):
            assert config["enable.idempotence"] is True and config["acks"] == "all"

        def produce(self, topic, key, value, on_delivery):
            state.produced.append((topic, key, value))
            on_delivery(state.delivery_error, None)
            if state.fails_again:
                state.messages.append(FakeMessage(dlq()))

        def poll(self, _timeout):
            return 0

        def flush(self, _timeout):
            return state.unflushed

    class KafkaException(Exception):
        pass

    state.KafkaException = KafkaException
    monkeypatch.setitem(sys.modules, "confluent_kafka",
                        types.SimpleNamespace(Consumer=Consumer, Producer=Producer, KafkaException=KafkaException,
                                              TopicPartition=lambda *args: args))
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


def test_records_that_fail_again_are_not_replayed_in_a_loop(kafka, capsys):
    kafka.messages, kafka.fails_again = [FakeMessage(dlq()), FakeMessage(dlq())], True
    code, summary, _ = run(capsys)
    assert (code, summary["replayed"]) == (0, 2)
    assert kafka.committed == [("comments.dlq", 0, 2)]  # the two returned records stay available to the next run


def test_a_slow_connection_is_not_mistaken_for_an_empty_topic(kafka, capsys):
    kafka.messages, kafka.polls_before_assignment = [FakeMessage(dlq())], 20  # 0.2 s, longer than the idle timeout
    code, summary, _ = run(capsys)
    assert (code, summary["read"], summary["replayed"]) == (0, 1, 1)


def test_no_connection_exits_3_without_claiming_success(kafka, capsys):
    kafka.messages, kafka.polls_before_assignment = [FakeMessage(dlq())], 10**6
    assert cli.main(["--connect-timeout", "0.05"]) == 3
    captured = capsys.readouterr()
    assert captured.out == "" and "nothing was read" in captured.err and kafka.closed and kafka.commits == 0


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
