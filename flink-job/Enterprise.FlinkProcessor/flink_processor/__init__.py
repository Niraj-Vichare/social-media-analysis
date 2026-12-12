"""PyFlink enrichment job: ``comments.raw`` v1 -> gRPC enrichment -> ``comments.enriched`` v1 / ``comments.dlq`` v1.

Layout
------
* ``settings``      environment-driven configuration (TARGET_SPEC §10).
* ``contracts``     strict raw-v1 parser/validator and enriched/DLQ builders (contracts/kafka/*.schema.json).
* ``resilience``    retry policy with jittered exponential backoff and a circuit breaker.
* ``grpc_clients``  spam / language / content-classifier clients returning typed outcomes (never raise).
* ``enricher``      pure per-record pipeline logic (parse -> enrich -> route), testable without Flink.
* ``operators``, ``kafka_io``, ``job``   thin PyFlink glue (requires ``apache-flink``).
"""
