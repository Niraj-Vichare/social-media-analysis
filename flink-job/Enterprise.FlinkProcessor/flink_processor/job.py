"""Job assembly: execution environment (checkpointing, restart strategy) and the pipeline graph.

Delivery semantics: at-least-once end to end (ADR-0005). After a failure the job restores the last
checkpoint and re-reads from its offsets, so records processed since that checkpoint are enriched and
emitted again (duplicates with a newer ``enriched_at``); consumers upsert by ``comment_id``.
"""
from __future__ import annotations

import logging

from pyflink.common import Configuration, RestartStrategies
from pyflink.datastream import StreamExecutionEnvironment
from pyflink.datastream.checkpoint_config import ExternalizedCheckpointCleanup
from pyflink.datastream.checkpointing_mode import CheckpointingMode

from flink_processor.kafka_io import add_dlq_sink, add_enriched_sink, add_raw_source
from flink_processor.operators import DLQ_TAG, ENRICHED_ROW_TYPE, EnrichmentProcessFunction
from flink_processor.settings import JobSettings

logger = logging.getLogger(__name__)

JOB_NAME = "enterprise-social-media-analysis"
# Records handed to the Python worker at once. A checkpoint waits for the whole bundle, so with PyFlink's default
# (1000) a backlog of slow classifications outlives every checkpoint: the job restarts and re-reads it forever.
PYTHON_BUNDLE_SIZE = 10
CHECKPOINT_OVERHEAD_MS = 30_000
TOLERABLE_CHECKPOINT_FAILURES = 3
# Restart up to 10 times per 5 minutes, 15 s apart; beyond that the job fails visibly (ST-09).
RESTART_FAILURE_RATE = 10
RESTART_FAILURE_INTERVAL_MS = 5 * 60_000
RESTART_DELAY_MS = 15_000


def checkpoint_timeout_ms(settings: JobSettings) -> int:
    """Time for a checkpoint to outlast one bundle in which every record uses its full budget."""
    return int(PYTHON_BUNDLE_SIZE * settings.record_budget_seconds * 1000) + CHECKPOINT_OVERHEAD_MS


def configure_environment(settings: JobSettings) -> StreamExecutionEnvironment:
    """Create the environment: parallelism, AT_LEAST_ONCE checkpoints to ``FLINK_CHECKPOINT_DIR``
    retained on cancellation, and a failure-rate restart strategy."""
    config = Configuration()
    config.set_integer("python.fn-execution.bundle.size", PYTHON_BUNDLE_SIZE)
    env = StreamExecutionEnvironment.get_execution_environment(config)
    env.set_parallelism(settings.parallelism)
    env.enable_checkpointing(settings.checkpoint_interval_ms, CheckpointingMode.AT_LEAST_ONCE)
    checkpoints = env.get_checkpoint_config()
    checkpoints.set_checkpoint_storage_dir(settings.checkpoint_dir)
    checkpoints.set_externalized_checkpoint_cleanup(ExternalizedCheckpointCleanup.RETAIN_ON_CANCELLATION)
    checkpoints.set_min_pause_between_checkpoints(settings.checkpoint_interval_ms // 2)
    checkpoints.set_checkpoint_timeout(checkpoint_timeout_ms(settings))
    checkpoints.set_max_concurrent_checkpoints(1)
    checkpoints.set_tolerable_checkpoint_failure_number(TOLERABLE_CHECKPOINT_FAILURES)
    env.set_restart_strategy(
        RestartStrategies.failure_rate_restart(RESTART_FAILURE_RATE, RESTART_FAILURE_INTERVAL_MS, RESTART_DELAY_MS)
    )
    return env


def build_pipeline(env: StreamExecutionEnvironment, settings: JobSettings) -> None:
    """comments.raw -> EnrichmentProcessFunction -> comments.enriched (keyed) + comments.dlq (side output)."""
    raw = add_raw_source(env, settings)
    enriched = raw.process(EnrichmentProcessFunction(settings), output_type=ENRICHED_ROW_TYPE).name("enrich-comments")
    add_dlq_sink(enriched.get_side_output(DLQ_TAG), settings)
    add_enriched_sink(env, enriched, settings)


def run(settings: JobSettings) -> None:
    """Build and execute the job (blocks until the job ends when run attached)."""
    logger.info("starting job", extra={"job": JOB_NAME, "parallelism": settings.parallelism,
                                       "raw_topic": settings.raw_topic, "enriched_topic": settings.enriched_topic,
                                       "dlq_topic": settings.dlq_topic, "checkpoint_dir": settings.checkpoint_dir})
    env = configure_environment(settings)
    build_pipeline(env, settings)
    env.execute(JOB_NAME)
