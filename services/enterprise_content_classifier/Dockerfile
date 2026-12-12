# Content classifier gRPC service (CPU torch + zero-shot BART). Build context = repo root.
FROM python:3.11-slim AS builder
RUN python -m venv /opt/venv
ENV PATH=/opt/venv/bin:$PATH \
    HF_HOME=/opt/hf
COPY services/enterprise_content_classifier/requirements.txt /tmp/requirements.txt
RUN pip install --no-cache-dir -r /tmp/requirements.txt
# Bake the model into the image (no download at start-up; the runtime runs offline).
ARG TIER2_MODEL=facebook/bart-large-mnli
RUN python -c "from huggingface_hub import snapshot_download; snapshot_download('${TIER2_MODEL}', allow_patterns=['*.json', '*.safetensors', '*.txt'])"

FROM python:3.11-slim
ENV PATH=/opt/venv/bin:$PATH \
    PYTHONPATH=/app \
    PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    HF_HOME=/opt/hf \
    HF_HUB_OFFLINE=1 \
    GRPC_PORT=50053
RUN groupadd --system app && useradd --system --gid app --no-create-home app
COPY --from=builder /opt/venv /opt/venv
COPY --from=builder --chown=app:app /opt/hf /opt/hf
WORKDIR /app
# Only the service package and the generated gRPC modules (never `COPY . .`; no .env -- secrets arrive as env vars).
COPY protos/__init__.py /app/protos/__init__.py
COPY protos/generated/ /app/protos/generated/
COPY services/enterprise_content_classifier/ /app/enterprise_content_classifier/
COPY services/enterprise_content_classifier/healthcheck.py /app/healthcheck.py
USER app
EXPOSE 50053
HEALTHCHECK --interval=15s --timeout=5s --start-period=120s --retries=5 CMD ["python", "/app/healthcheck.py"]
CMD ["python", "-m", "enterprise_content_classifier.main"]
