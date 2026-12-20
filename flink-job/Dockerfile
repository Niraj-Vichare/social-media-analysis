# syntax=docker/dockerfile:1.6
# PyFlink enrichment job image (JobManager, TaskManager and job submitter). Build context = repo root.
# Python 3.10 = Ubuntu jammy system Python in the official flink image; apache-flink 1.18.1 ships wheels
# up to cp310 only.

# ── Stage 1: build the Python virtualenv. A JDK is needed only here: pemja has no aarch64 wheel and builds
#    against the JDK headers. JAVA_HOME is set by the base image for every architecture.
FROM eclipse-temurin:11-jdk-jammy AS builder
RUN apt-get update \
 && apt-get install -y --no-install-recommends python3 python3-venv python3-dev build-essential \
 && rm -rf /var/lib/apt/lists/*
RUN python3 -m venv /opt/venv
# apache-flink-libraries is a single ~231 MB sdist: tolerate slow links (hash pinning still rejects corrupt downloads).
ENV PATH=/opt/venv/bin:$PATH \
    PIP_DEFAULT_TIMEOUT=120 \
    PIP_RETRIES=10
COPY flink-job/requirements.txt /tmp/requirements.txt
# --no-deps: the lock is complete and deliberately exceeds caps of apache-beam (see requirements.in). The import
# check fails the build if a package the Python workers need is missing.
RUN pip install --no-cache-dir --upgrade pip==24.3.1 \
 && pip install --no-cache-dir --no-deps -r /tmp/requirements.txt \
 && python -c "import grpc, pyflink.datastream, pyflink.fn_execution.beam.beam_sdk_worker_main"

# ── Stage 2: runtime on the official Flink image (Java 11 JRE, jammy).
FROM flink:1.18.1-java11
RUN apt-get update \
 && apt-get install -y --no-install-recommends python3 \
 && rm -rf /var/lib/apt/lists/*

# Kafka connector matching Flink 1.18 (sha256 verified; matches the Maven Central sha1).
ADD --chown=flink:flink --checksum=sha256:ad001ada5a43aca44341790a1e28135c808034be2e6b6b47e0394ad8d4d2bf0b \
    https://repo1.maven.org/maven2/org/apache/flink/flink-sql-connector-kafka/3.1.0-1.18/flink-sql-connector-kafka-3.1.0-1.18.jar \
    /opt/flink/lib/flink-sql-connector-kafka-3.1.0-1.18.jar

COPY --from=builder /opt/venv /opt/venv
ENV PATH=/opt/venv/bin:$PATH \
    PYTHONPATH=/opt/flink-job \
    PYTHONDONTWRITEBYTECODE=1

# Only what the job needs: job code and generated gRPC modules (never `COPY . .`).
COPY --chown=flink:flink flink-job/Enterprise.FlinkProcessor/main.py /opt/flink-job/main.py
COPY --chown=flink:flink flink-job/Enterprise.FlinkProcessor/flink_processor/ /opt/flink-job/flink_processor/
COPY --chown=flink:flink protos/__init__.py /opt/flink-job/protos/__init__.py
COPY --chown=flink:flink protos/generated/ /opt/flink-job/protos/generated/

# Checkpoint storage (FLINK_CHECKPOINT_DIR=file:///flink-checkpoints); mount a shared volume here on
# the JobManager and every TaskManager.
RUN mkdir -p /flink-checkpoints && chown flink:flink /flink-checkpoints
VOLUME ["/flink-checkpoints"]

WORKDIR /opt/flink-job
# The base entrypoint drops privileges to the 'flink' user for jobmanager/taskmanager; this makes
# every other command (e.g. `flink run`) non-root as well.
USER flink
EXPOSE 8081
