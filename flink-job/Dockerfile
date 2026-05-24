FROM flink:1.18.1

# Install Python + JDK + build tools
RUN apt-get update && \
    apt-get install -y \
    python3 \
    python3-pip \
    python3-dev \
    openjdk-17-jdk \
    build-essential \
    wget && \
    rm -rf /var/lib/apt/lists/*

# python → python3 symlink required by Flink's PythonDriver (looks for 'python' not 'python3')
RUN ln -s /usr/bin/python3 /usr/bin/python

# JAVA_HOME required by pemja
ENV JAVA_HOME=/usr/lib/jvm/java-17-openjdk-amd64

# Kafka connector JAR — must match PyFlink version
RUN wget -P /opt/flink/lib/ \
    https://repo1.maven.org/maven2/org/apache/flink/flink-sql-connector-kafka/3.1.0-1.18/flink-sql-connector-kafka-3.1.0-1.18.jar

# Step 1: Install apache-flink normally — it bundles a compatible beam internally
RUN pip install --no-cache-dir apache-flink==1.18.1

# Step 2: Install all beam transitive deps that PyFlink needs at runtime
# avro is required by pyflink/fn_execution/coder_impl_slow.py
RUN pip install --no-cache-dir \
    avro-python3 \
    cloudpickle \
    cachetools \
    dill \
    fastavro \
    fasteners \
    httplib2 \
    objsize \
    proto-plus \
    python-dateutil \
    pytz \
    regex \
    requests \
    "typing-extensions>=3.7.0" \
    zstandard

# Step 3: Force-reinstall our required versions last so they win
RUN pip install --no-cache-dir --force-reinstall \
    "protobuf==6.31.1" \
    "grpcio==1.80.0" \
    "grpcio-status==1.80.0"

# Step 4: Job-specific deps
RUN pip install --no-cache-dir \
    attrs \
    py4j==0.10.9.7 \
    numpy \
    pandas

# Copy job code and protos
COPY flink-job/Enterprise.FlinkProcessor/ /opt/flink-job/
COPY protos/ /opt/flink-job/protos/

# Add protos/generated to PYTHONPATH so absolute imports like 'from language.detector.v1 import ...' resolve
ENV PYTHONPATH=/opt/flink-job:/opt/flink-job/protos/generated

WORKDIR /opt/flink-job