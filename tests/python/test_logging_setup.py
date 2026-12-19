"""Regression: logging inside the PyFlink Python worker must not feed back into itself.

The Beam SDK harness that runs PyFlink UDFs (a) forwards every logging record to the TaskManager and (b) replaces
``sys.stdout`` with a wrapper that turns each printed line into a new logging record. A stdout handler installed
in the worker therefore re-logs its own output without end; in the real stack this flooded the Beam logging
channel ("OutOfMemoryError: Direct buffer memory") and the job restart-looped without processing a record.
"""
from __future__ import annotations

import io
import json
import logging
import sys

import pytest

from flink_processor.logging_setup import JsonFormatter, configure_logging


class _RecordingHandler(logging.Handler):
    """Stands in for Beam's FnApiLogRecordHandler (forwards records to the TaskManager log)."""

    def __init__(self) -> None:
        super().__init__()
        self.lines: list[str] = []

    def emit(self, record: logging.LogRecord) -> None:
        self.lines.append(self.format(record))


class _StdoutToLogging(io.TextIOBase):
    """Like the harness's stdout redirect: every written line becomes a logging record."""

    def __init__(self) -> None:
        self.writes = 0

    def write(self, text: str) -> int:
        self.writes += 1
        # The bug recurses forever (and logging swallows exceptions raised in emit), so stop feeding back after a
        # bound: the test then fails on its assertions instead of hanging the suite.
        if text.strip() and self.writes <= 50:
            logging.getLogger("print").info(text.rstrip("\n"))
        return len(text)


@pytest.fixture
def clean_root(monkeypatch):
    root = logging.getLogger()
    saved_handlers, saved_level = root.handlers[:], root.level
    root.handlers = []
    yield root
    root.handlers, root.level = saved_handlers, saved_level


def test_worker_mode_adds_no_stdout_handler_and_logs_each_record_once(clean_root, monkeypatch):
    forwarder = _RecordingHandler()
    clean_root.addHandler(forwarder)
    redirected = _StdoutToLogging()
    monkeypatch.setattr(sys, "stdout", redirected)

    before = clean_root.handlers[:]  # pytest's own capture handlers are attached too
    configure_logging(worker=True)
    logging.getLogger("flink_processor.enricher").info("enriched", extra={"comment_id": "c-1"})

    assert clean_root.handlers == before  # no handler added in the worker
    assert redirected.writes == 0
    assert len(forwarder.lines) == 1
    entry = json.loads(forwarder.lines[0])
    assert entry["message"] == "enriched" and entry["comment_id"] == "c-1"


def test_worker_mode_is_idempotent(clean_root):
    forwarder = _RecordingHandler()
    clean_root.addHandler(forwarder)
    before = clean_root.handlers[:]
    configure_logging(worker=True)
    configure_logging(worker=True)
    assert clean_root.handlers == before
    assert isinstance(forwarder.formatter, JsonFormatter)


def test_driver_mode_writes_to_the_real_stdout_never_a_redirected_one(clean_root, monkeypatch):
    real = io.StringIO()
    redirected = _StdoutToLogging()
    monkeypatch.setattr(sys, "__stdout__", real)
    monkeypatch.setattr(sys, "stdout", redirected)

    before = clean_root.handlers[:]
    configure_logging()
    configure_logging()  # second call must not add a second handler
    assert len(clean_root.handlers) == len(before) + 1
    logging.getLogger("flink_processor.job").info("starting job")

    assert redirected.writes == 0
    lines = real.getvalue().splitlines()
    assert len(lines) == 1 and json.loads(lines[0])["message"] == "starting job"
