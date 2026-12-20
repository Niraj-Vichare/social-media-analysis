"""Kafka source and sinks for the job (PyFlink glue).

* Source ``comments.raw``: starts from the consumer group's **committed offsets**, falling back to
  earliest for a new group (X-23/ST-06). Offsets are committed to Kafka on each completed checkpoint, so a
  resubmitted job resumes where the previous one stopped instead of reprocessing the topic.
* Sink ``comments.enriched``: at-least-once, Kafka key = ``comment_id`` (ST-08). PyFlink's ``KafkaSink``
  can only serialize the whole element as the key, so the keyed sink uses the Kafka *table* connector
  with ``key.fields=comment_id`` and the ``raw`` format (value = the JSON string, unchanged).
* Sink ``comments.dlq``: at-least-once, value only (single-partition topic).
"""
from __future__ import annotations

from pyflink.common.serialization import SimpleStringSchema
from pyflink.common.watermark_strategy import WatermarkStrategy
from pyflink.datastream import DataStream, StreamExecutionEnvironment
from pyflink.datastream.connectors.kafka import (
    DeliveryGuarantee,
    KafkaOffsetResetStrategy,
    KafkaOffsetsInitializer,
    KafkaRecordSerializationSchema,
    KafkaSink,
    KafkaSource,
)
from pyflink.table import DataTypes, Schema, StreamTableEnvironment, TableDescriptor

from flink_processor.settings import JobSettings

ENRICHED_SINK_TABLE = "enriched_comments_sink"


def add_raw_source(env: StreamExecutionEnvironment, settings: JobSettings) -> DataStream:
    """Return the stream of raw message strings read from ``settings.raw_topic``."""
    source = (
        KafkaSource.builder()
        .set_bootstrap_servers(settings.kafka_bootstrap_servers)
        .set_topics(settings.raw_topic)
        .set_group_id(settings.consumer_group_id)
        .set_starting_offsets(KafkaOffsetsInitializer.committed_offsets(KafkaOffsetResetStrategy.EARLIEST))
        .set_value_only_deserializer(SimpleStringSchema())
        .set_property("commit.offsets.on.checkpoint", "true")
        # The reader commits offsets only between fetches. Small fetches keep the committed position close to the
        # checkpoint during a backlog, so a resubmitted job repeats little work.
        .set_property("max.poll.records", "20")
        .set_property("partition.discovery.interval.ms", "60000")
        .build()
    )
    return env.from_source(source, WatermarkStrategy.no_watermarks(), "comments-raw-source")


def add_dlq_sink(stream: DataStream, settings: JobSettings) -> None:
    """Write DLQ v1 JSON strings to ``settings.dlq_topic`` (at-least-once, acks=all)."""
    serializer = (
        KafkaRecordSerializationSchema.builder()
        .set_topic(settings.dlq_topic)
        .set_value_serialization_schema(SimpleStringSchema())
        .build()
    )
    sink = (
        KafkaSink.builder()
        .set_bootstrap_servers(settings.kafka_bootstrap_servers)
        .set_record_serializer(serializer)
        .set_delivery_guarantee(DeliveryGuarantee.AT_LEAST_ONCE)
        .set_property("acks", "all")
        .build()
    )
    stream.sink_to(sink).name("comments-dlq-sink")


def add_enriched_sink(env: StreamExecutionEnvironment, stream: DataStream, settings: JobSettings) -> None:
    """Write ``Row(comment_id, payload)`` to ``settings.enriched_topic`` keyed by ``comment_id``."""
    t_env = StreamTableEnvironment.create(env)
    t_env.create_temporary_table(
        ENRICHED_SINK_TABLE,
        TableDescriptor.for_connector("kafka")
        .schema(Schema.new_builder()
                .column("comment_id", DataTypes.STRING())
                .column("payload", DataTypes.STRING())
                .build())
        .option("topic", settings.enriched_topic)
        .option("properties.bootstrap.servers", settings.kafka_bootstrap_servers)
        .option("properties.acks", "all")
        .option("key.format", "raw")
        .option("key.fields", "comment_id")
        .option("value.format", "raw")
        .option("value.fields-include", "EXCEPT_KEY")
        .option("sink.delivery-guarantee", "at-least-once")
        .build(),
    )
    statements = t_env.create_statement_set()
    statements.add_insert(ENRICHED_SINK_TABLE, t_env.from_data_stream(stream))
    statements.attach_as_datastream()
