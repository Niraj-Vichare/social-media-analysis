from pyflink.datastream import StreamExecutionEnvironment
from config.settings import FLINK_PARALLELISM
from pyflink.common import RestartStrategies, Time, Types
from kafka.source import add_raw_comments_source
from kafka.sink import add_enriched_comments_sink
from operators.enrichment_operator import EnrichmentOperator
from pyflink.datastream.checkpointing_mode import CheckpointingMode
import logging


logger = logging.getLogger(__name__)

JOB_NAME = "enterprise-social-media-analysis"

def build_pipeline(env: StreamExecutionEnvironment)->None:
    raw_comments_stream = add_raw_comments_source(env)
    # Here you would typically add transformations to enrich the comments
    enriched_comments = raw_comments_stream.map(EnrichmentOperator(),output_type=Types.STRING()).name("enrich-comments")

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

    # Exactly-once guarantees
    env.enable_checkpointing(60000)  # Checkpoint every 60 seconds
    checkpoint_config.set_checkpointing_mode(CheckpointingMode.EXACTLY_ONCE)
    checkpoint_config.set_min_pause_between_checkpoints(Time.seconds(30))  # 30 seconds
    checkpoint_config.set_checkpoint_timeout(Time.seconds(120))  # 120 seconds
    # Retain checkpoints on cancellation
    checkpoint_config.enable_externalized_checkpoints(True)

    # Retry strategy for transient errors
    env.set_restart_strategy(
        RestartStrategies.fixed_delay_restart(
            attempts=3,
            delay_between_attempts=Time.seconds(10),
        )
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