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
    return (
        KafkaSource.builder()
        .set_bootstrap_servers(KAFKA_BOOTSTRAP_SERVERS)
        .set_topics(KAFKA_RAW_COMMENTS_TOPIC)
        .set_group_id(KAFKA_CONSUMER_GROUP_ID)
        .set_starting_offsets(KafkaOffsetsInitializer.earliest())
        .set_value_only_deserializer(SimpleStringSchema())
        .build()
    )


def add_raw_comments_source(env: StreamExecutionEnvironment, name: str = "raw-comments"):
    logger.info(
        "Adding Kafka source | bootstrap_servers=%s topic=%s group_id=%s",
        KAFKA_BOOTSTRAP_SERVERS,
        KAFKA_RAW_COMMENTS_TOPIC,
        KAFKA_CONSUMER_GROUP_ID,
    )

    return env.from_source(
        source=build_raw_comments_source(),
        watermark_strategy=WatermarkStrategy.no_watermarks(),
        source_name=name,
    )
