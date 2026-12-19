"""PyFlink operator: thin adapter from the DataStream API to :class:`~flink_processor.enricher.Enricher`.

Main output: ``Row(comment_id, payload)`` for ``comments.enriched`` (keyed sink). Side output
:data:`DLQ_TAG`: ``comments.dlq`` v1 JSON strings. Partition/offset are not exposed by PyFlink's
value-only Kafka deserializer, so DLQ records carry ``source_partition``/``source_offset`` = null.
"""
from __future__ import annotations

from pyflink.common import Row, Types
from pyflink.datastream import OutputTag, ProcessFunction

from flink_processor.enricher import ENRICHED, Enricher
from flink_processor.logging_setup import configure_logging
from flink_processor.settings import JobSettings

DLQ_TAG = OutputTag("comments-dlq", Types.STRING())
ENRICHED_ROW_TYPE = Types.ROW_NAMED(["comment_id", "payload"], [Types.STRING(), Types.STRING()])


class EnrichmentProcessFunction(ProcessFunction):
    """Creates clients/channels in ``open`` and closes them in ``close``; one routed record per input."""

    def __init__(self, settings: JobSettings):
        self._settings = settings
        self._enricher = None

    def open(self, runtime_context) -> None:
        """Build the enricher on the task manager (channels are never created per record)."""
        configure_logging(worker=True)
        self._enricher = Enricher.from_settings(self._settings)
        self._enricher.open()

    def close(self) -> None:
        """Release gRPC channels and the worker pool."""
        if self._enricher is not None:
            self._enricher.close()
            self._enricher = None

    def process_element(self, value, ctx):
        """Emit to the main output (enriched) or the DLQ side output; never both, never neither."""
        record = self._enricher.process(value)
        if record.kind == ENRICHED:
            yield Row(record.key, record.value)
        else:
            yield DLQ_TAG, record.value
