# Language detection gRPC service. Build context = repo root. Runs with a read-only root fs (writes nothing).
FROM python:3.11-slim AS builder
RUN python -m venv /opt/venv
ENV PATH=/opt/venv/bin:$PATH
COPY services/enterprise_language_detection/requirements.txt /tmp/requirements.txt
RUN pip install --no-cache-dir -r /tmp/requirements.txt

FROM python:3.11-slim
ENV PATH=/opt/venv/bin:$PATH \
    PYTHONPATH=/app \
    PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    GRPC_PORT=50051
RUN groupadd --system app && useradd --system --gid app --no-create-home app
COPY --from=builder /opt/venv /opt/venv
WORKDIR /app
# Only the service package and the generated gRPC modules (never `COPY . .`; no .env).
COPY protos/__init__.py /app/protos/__init__.py
COPY protos/generated/ /app/protos/generated/
COPY services/enterprise_language_detection/ /app/enterprise_language_detection/
COPY services/enterprise_language_detection/healthcheck.py /app/healthcheck.py
USER app
EXPOSE 50051
HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=5 \
  CMD ["python", "/app/healthcheck.py"]
CMD ["python", "-m", "enterprise_language_detection.main"]
