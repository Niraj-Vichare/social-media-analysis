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
    """
    Build the Flink streaming pipeline for comment processing.

    Flow:
        Kafka (raw comments)
            ↓
        EnrichmentOperator (transform/enrich)
            ↓
        Kafka (enriched comments)

    This pipeline:
    - Reads raw comments from Kafka
    - Applies enrichment logic (e.g., adding sentiment/metadata)
    - Writes enriched comments back to Kafka
    """
    # Step 1: Create a source stream from Kafka (raw comments)
    raw_comments_stream = add_raw_comments_source(env)
    # Step 2: Apply enrichment transformation on each record
    # map() processes each event individually and returns a new stream
    enriched_comments = raw_comments_stream.map(EnrichmentOperator(), output_type=Types.STRING()).name("enrich-comments")
    # Step 3: Send enriched stream to Kafka sink
    add_enriched_comments_sink(enriched_comments)
    

def configure_logging() -> None:
    logging.basicConfig(
        level=logging.INFO,
        format="%(asctime)s %(levelname)s [%(name)s] %(message)s",
    )

def configure_environment()->StreamExecutionEnvironment:
    
    # Create or get the Flink execution environment.
    env = StreamExecutionEnvironment.get_execution_environment()
    

    # Set the number of parallel task instances that Flink will run.
    # Higher values can increase throughput if sufficient resources exist.
    env.set_parallelism(FLINK_PARALLELISM)
    
    # Get the checkpoint configuration object so checkpoint settings can be customized.
    checkpoint_config = env.get_checkpoint_config()

    # Enable checkpointing every 10 seconds (10,000 ms).
    # Checkpoints periodically save application state for recovery.
    env.enable_checkpointing(10000)

    # Configure checkpoint consistency guarantees.
    # AT_LEAST_ONCE means records may be processed more than once after recovery,
    # but no records should be lost.
    checkpoint_config.set_checkpointing_mode(CheckpointingMode.AT_LEAST_ONCE)

    # Require at least 5 seconds (5,000 ms) between completed checkpoints.
    # Prevents checkpoints from running continuously and consuming resources.
    checkpoint_config.set_min_pause_between_checkpoints(5000)
    
    # Fail a checkpoint if it does not complete within 30 seconds (30,000 ms).
    # Helps detect stuck or excessively slow checkpoints.
    checkpoint_config.set_checkpoint_timeout(30000)


    # Configure automatic recovery behavior.
    # If the job fails, Flink will retry up to 3 times,
    # waiting 10 seconds between each restart attempt.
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