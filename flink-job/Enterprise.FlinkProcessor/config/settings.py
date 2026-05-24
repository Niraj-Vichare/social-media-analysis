import os
from models.grpc_config import GrpcServiceConfig

# KAFKA
KAFKA_BOOTSTRAP_SERVERS = os.getenv("KAFKA_BOOTSTRAP_SERVERS", "localhost:9092")
KAFKA_RAW_COMMENTS_TOPIC = os.getenv("KAFKA_RAW_COMMENTS_TOPIC", "comments.raw")
KAFKA_ENRICHED_COMMENTS_TOPIC = os.getenv(
    "KAFKA_ENRICHED_COMMENTS_TOPIC",
    "comments.enriched",
)
KAFKA_CONSUMER_GROUP_ID = os.getenv(
    "KAFKA_CONSUMER_GROUP_ID",
    "enterprise-flink-processor",
)

FLINK_PARALLELISM = int(os.getenv("FLINK_PARALLELISM", 2))

# grpc service settings
SPAM_SERVICE = GrpcServiceConfig(host=os.getenv("SPAM_SERVICE_HOST", "localhost"), 
                                 port=int(os.getenv("SPAM_SERVICE_PORT", 50052)), 
                                 timeout_seconds=5.0 )

LANGUAGE_SERVICE = GrpcServiceConfig(host=os.getenv("LANGUAGE_SERVICE_HOST", "localhost"), 
                                    port=int(os.getenv("LANGUAGE_SERVICE_PORT", 50051)),
                                    timeout_seconds=5.0 )
CONTENT_CLASSIFIER_SERVICE = GrpcServiceConfig(
    host=os.getenv("CONTENT_CLASSIFIER_HOST", "content-classifier"),
    port=int(os.getenv("CONTENT_CLASSIFIER_PORT", 50053)),
    timeout_seconds=6.0,
)
# Retry