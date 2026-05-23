# Must match apache-flink pip version below exactly
FROM flink:1.18.1

# Install Python 3 and pip
RUN apt-get update -y && \
    apt-get install -y python3 python3-pip python3-dev && \
    rm -rf /var/lib/apt/lists/*

# Set python3 as default
RUN ln -s /usr/bin/python3 /usr/bin/python

# Version MUST match the FROM image version above
RUN pip3 install apache-flink==1.18.1 \
                 grpcio==1.71.0 \
                 "protobuf>=3.20.3,<4.24.0" \
    --no-cache-dir

# Copy your job code so all three containers have it
COPY Enterprise.FlinkProcessor/ /opt/flink-job/

WORKDIR /opt/flink-job