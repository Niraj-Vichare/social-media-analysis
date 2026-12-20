"""PyFlink glue smoke test: imports against the real PyFlink 1.18.1 API and checks operator routing.

Skipped when ``apache-flink`` is not installed. No JVM is started, so the job graph itself (Kafka source,
keyed table sink, checkpoint storage) is NOT exercised here.
"""
from __future__ import annotations

import json

import pytest

pytest.importorskip("pyflink")

from conftest import FIXTURES  # noqa: E402
from fakes import make_enricher  # noqa: E402
from flink_processor import job, kafka_io  # noqa: E402,F401  (import = API compatibility check)
from flink_processor.operators import DLQ_TAG, EnrichmentProcessFunction  # noqa: E402
from flink_processor.settings import load_settings  # noqa: E402


def test_process_element_routes_to_main_output_or_dlq_side_output():
    function = EnrichmentProcessFunction(load_settings({}))
    function._enricher, _ = make_enricher()

    good = list(function.process_element((FIXTURES / "raw.valid.csv-source.json").read_text(encoding="utf-8"), None))
    bad = list(function.process_element("{not json", None))

    assert len(good) == 1 and good[0][0] == "17841400455970147" and json.loads(good[0][1])["comment_id"] == good[0][0]
    assert len(bad) == 1 and bad[0][0] is DLQ_TAG and json.loads(bad[0][1])["stage"] == "parse"


def test_job_constants_are_sane():
    assert job.RESTART_FAILURE_RATE > 0


def test_checkpoint_outlasts_a_bundle_of_the_slowest_possible_records():
    """Otherwise no checkpoint completes under backlog and the job re-reads the same records forever."""
    settings = load_settings({"ENRICHMENT_RECORD_BUDGET_SECONDS": "40"})
    assert job.checkpoint_timeout_ms(settings) > job.PYTHON_BUNDLE_SIZE * 40 * 1000
