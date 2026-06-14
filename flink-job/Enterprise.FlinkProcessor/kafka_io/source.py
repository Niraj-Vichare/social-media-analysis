import logging

from pyflink.common import WatermarkStrategy
from pyflink.common.serialization import SimpleStringSchema
from pyflink.datastream import StreamExecutionEnvironment
from pyflink.datastream.connectors.kafka import KafkaOffsetsInitializer, KafkaSource

from config.settings import (
    KAFKA_BOOTSTRAP_SERVERS,
    KAFKA_CONSUMER_GROUP_ID,
    KAFKA_RAW_COMMENTS_TOPIC,
)

logger = logging.getLogger(__name__)


def build_raw_comments_source() -> KafkaSource:
    """
    Create and configure a Kafka source for reading raw comments.

    - Connects to the configured Kafka cluster.
    - Subscribes to the raw comments topic.
    - Uses the configured consumer group.
    - Starts reading from the earliest available offset.
    - Deserializes Kafka message values as strings.

    Returns:
        KafkaSource: Configured Kafka source instance.
    """
    return (
        KafkaSource.builder()
        # Kafka broker(s) to connect to
        .set_bootstrap_servers(KAFKA_BOOTSTRAP_SERVERS)
        # Kafka topic containing raw comments
        .set_topics(KAFKA_RAW_COMMENTS_TOPIC)
        # Consumer group used for offset tracking
        .set_group_id(KAFKA_CONSUMER_GROUP_ID)
        # Start consuming from the earliest available offset
        .set_starting_offsets(KafkaOffsetsInitializer.earliest())
        # Deserialize Kafka message values into Python strings
        .set_value_only_deserializer(SimpleStringSchema())
        # Build and return the Kafka source
        .build()
    )


def add_raw_comments_source(env: StreamExecutionEnvironment, name: str = "raw-comments"):
    """
    Add the raw comments Kafka source to the Flink pipeline.

    This creates a DataStream from the configured Kafka source and
    registers it in the execution environment.

    Args:
        env: Flink StreamExecutionEnvironment.
        name: Human-readable source name shown in the Flink UI.

    Returns:
        DataStream: Stream of raw comment messages read from Kafka.
    """
    logger.info(
        "Adding Kafka source | bootstrap_servers=%s topic=%s group_id=%s",
        KAFKA_BOOTSTRAP_SERVERS,
        KAFKA_RAW_COMMENTS_TOPIC,
        KAFKA_CONSUMER_GROUP_ID,
    )


    return env.from_source(
        # Kafka source definition
        source=build_raw_comments_source(),
        # No event-time processing or watermarks required
        watermark_strategy=WatermarkStrategy.no_watermarks(),
        # Name displayed in Flink UI, logs, and metrics
        source_name=name,
    )