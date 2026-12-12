"""Entry point for ``flink run --python main.py``: load settings from the environment and run the job."""
from flink_processor.job import run
from flink_processor.logging_setup import configure_logging
from flink_processor.settings import load_settings


def main() -> None:
    """Fail fast on invalid configuration, then submit the job."""
    configure_logging()
    run(load_settings())


if __name__ == "__main__":
    main()
