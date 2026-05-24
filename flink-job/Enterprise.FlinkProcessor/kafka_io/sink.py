import logging

from pyflink.common.serialization import SimpleStringSchema
from pyflink.datastream import DataStream
from pyflink.datastream.connectors.kafka import (
    DeliveryGuarantee,
    KafkaRecordSerializationSchema,
    KafkaSink,
)

from config.settings import KAFKA_BOOTSTRAP_SERVERS, KAFKA_ENRICHED_COMMENTS_TOPIC

logger = logging.getLogger(__name__)


def build_enriched_comments_sink() -> KafkaSink:
    serializer = (
        KafkaRecordSerializationSchema.builder()
        .set_topic(KAFKA_ENRICHED_COMMENTS_TOPIC)
        .set_value_serialization_schema(SimpleStringSchema())
        .build()
    )

    return (
        KafkaSink.builder()
        .set_bootstrap_servers(KAFKA_BOOTSTRAP_SERVERS)
        .set_record_serializer(serializer)
        # AT_LEAST_ONCE: no Kafka transactions needed, records flush on each checkpoint.
        # EXACTLY_ONCE requires .set_transactional_id_prefix(...) and Kafka
        # transaction support — without it the sink silently never commits.
        .set_delivery_guarantee(DeliveryGuarantee.AT_LEAST_ONCE)
        .build()
    )


def add_enriched_comments_sink(
    stream: DataStream,
    name: str = "enriched-comments",
) -> None:
    logger.info(
        "Adding Kafka sink | bootstrap_servers=%s topic=%s",
        KAFKA_BOOTSTRAP_SERVERS,
        KAFKA_ENRICHED_COMMENTS_TOPIC,
    )

    stream.sink_to(build_enriched_comments_sink()).name(name)