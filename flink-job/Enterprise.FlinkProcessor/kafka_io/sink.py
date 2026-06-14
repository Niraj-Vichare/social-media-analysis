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
    """
    Create and configure a Kafka sink for enriched comments.

    - Writes records to the enriched comments Kafka topic.
    - Serializes records as strings.
    - Uses AT_LEAST_ONCE delivery guarantees.
    - Connects to the configured Kafka cluster.

    Returns:
        KafkaSink: Configured Kafka sink instance.
    """
    # Define how records should be converted into Kafka messages.
    serializer = (
        KafkaRecordSerializationSchema.builder()
        # Destination Kafka topic.
        .set_topic(KAFKA_ENRICHED_COMMENTS_TOPIC)
        # Serialize each record as a string before sending to Kafka.
        .set_value_serialization_schema(SimpleStringSchema())
        # Build the serializer configuration.
        .build()
    )

    return (
        KafkaSink.builder()
        # Kafka brokers to connect to.
        .set_bootstrap_servers(KAFKA_BOOTSTRAP_SERVERS)
        # Use the serializer defined above.
        .set_record_serializer(serializer)
        # Delivery guarantee:
        #
        # AT_LEAST_ONCE:
        #   - No records are lost.
        #   - Duplicate records may occur after failures/restarts.
        #   - Records are committed on checkpoints.
        #
        # EXACTLY_ONCE:
        #   - No duplicates and no loss.
        #   - Requires Kafka transactions.
        #   - Requires transactional_id_prefix configuration.
        .set_delivery_guarantee(DeliveryGuarantee.AT_LEAST_ONCE)
        .build()
    )


def add_enriched_comments_sink(
    stream: DataStream,
    name: str = "enriched-comments",
) -> None:
    """
    Attach the Kafka sink to the enriched comments stream.

    Args:
        stream: DataStream containing enriched comments.
        name: Human-readable sink name shown in Flink UI.

    Returns:
        None
    """

    logger.info(
        "Adding Kafka sink | bootstrap_servers=%s topic=%s",
        KAFKA_BOOTSTRAP_SERVERS,
        KAFKA_ENRICHED_COMMENTS_TOPIC,
    )

    stream.sink_to(build_enriched_comments_sink()).name(name)