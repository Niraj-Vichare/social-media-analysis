"""Structured JSON logging for the job (TARGET_SPEC §6). Callers pass ids via ``extra``; never comment text."""
from __future__ import annotations

import json
import logging
import os
import sys

_OWN_HANDLER_MARK = "_sma_json_stdout"  # identifies the driver handler this module installed

_STANDARD_ATTRS = frozenset(logging.LogRecord("", 0, "", 0, "", (), None).__dict__) | {"message", "asctime"}


class JsonFormatter(logging.Formatter):
    """One JSON object per line: timestamp, level, logger, message and any ``extra`` fields."""

    def format(self, record: logging.LogRecord) -> str:
        entry = {
            "timestamp": self.formatTime(record, "%Y-%m-%dT%H:%M:%S%z"),
            "level": record.levelname,
            "logger": record.name,
            "message": record.getMessage(),
        }
        entry.update({k: v for k, v in record.__dict__.items() if k not in _STANDARD_ATTRS})
        if record.exc_info and record.exc_info[0] is not None:
            entry["exception_type"] = record.exc_info[0].__name__
        return json.dumps(entry, default=str, ensure_ascii=False)


def configure_logging(*, worker: bool = False) -> None:
    """Structured JSON logging on the root logger, once; level from ``LOG_LEVEL`` (default INFO).

    ``worker=True`` is for code running inside the PyFlink Python worker (operator ``open``). There the Beam SDK
    harness already forwards every logging record to the TaskManager log, and it replaces ``sys.stdout`` with a
    wrapper that turns each printed line back into a logging record. A stdout handler in the worker therefore
    feeds itself (each line re-logged and re-escaped without end), floods the Beam logging channel and crashes the
    job. So the worker only applies the JSON formatter to the existing forwarding handlers. The driver writes to
    the real process stdout (``sys.__stdout__``), never to a redirected ``sys.stdout``.
    """
    root = logging.getLogger()
    root.setLevel(os.environ.get("LOG_LEVEL", "INFO").upper())
    if worker:
        for existing in root.handlers:
            if not isinstance(existing.formatter, JsonFormatter):
                existing.setFormatter(JsonFormatter())
        return
    if any(getattr(h, _OWN_HANDLER_MARK, False) for h in root.handlers):
        return
    handler = logging.StreamHandler(sys.__stdout__ or sys.stdout)
    handler.setFormatter(JsonFormatter())
    setattr(handler, _OWN_HANDLER_MARK, True)
    root.addHandler(handler)
