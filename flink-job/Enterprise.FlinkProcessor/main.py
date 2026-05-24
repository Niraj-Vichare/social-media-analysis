from pyflink.datastream import StreamExecutionEnvironment
from config.settings import FLINK_PARALLELISM
from pyflink.common import RestartStrategies, Types
from kafka_io.source import add_raw_comments_source
from kafka_io.sink import add_enriched_comments_sink
from operators.enrichment_operator import EnrichmentOperator
from pyflink.datastream.checkpointing_mode import CheckpointingMode
import logging


logger = logging.getLogger(__name__)

JOB_NAME = "enterprise-social-media-analysis"

def build_pipeline(env: StreamExecutionEnvironment)->None:
    raw_comments_stream = add_raw_comments_source(env)
    enriched_comments = raw_comments_stream.map(EnrichmentOperator(), output_type=Types.STRING()).name("enrich-comments")
    add_enriched_comments_sink(enriched_comments)
    

def configure_logging() -> None:
    logging.basicConfig(
        level=logging.INFO,
        format="%(asctime)s %(levelname)s [%(name)s] %(message)s",
    )

def configure_environment()->StreamExecutionEnvironment:
    env = StreamExecutionEnvironment.get_execution_environment()
    
    env.set_parallelism(FLINK_PARALLELISM)
    
    checkpoint_config = env.get_checkpoint_config()

    # Checkpoint every 10 seconds — short enough to see results quickly,
    # and required for AT_LEAST_ONCE sink to flush to Kafka.
    env.enable_checkpointing(10000)
    checkpoint_config.set_checkpointing_mode(CheckpointingMode.AT_LEAST_ONCE)
    checkpoint_config.set_min_pause_between_checkpoints(5000)
    checkpoint_config.set_checkpoint_timeout(30000)

    env.set_restart_strategy(
        RestartStrategies.fixed_delay_restart(3, 10000)
    )
    return env



def main()->None:
    configure_logging()
    
    try:
        logger.info("Starting Flink job: %s", JOB_NAME)
        env = configure_environment()

        build_pipeline(env)

        env.execute(JOB_NAME)
    except Exception:
        logger.exception("Pipeline execution failed")
        raise


if __name__ == "__main__":
    main()