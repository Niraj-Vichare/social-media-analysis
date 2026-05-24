FROM python:3.11-slim
WORKDIR /app
COPY . .
ENV PYTHONPATH=/app:/app/protos/generated

RUN pip install --no-cache-dir -r services/enterprise_content_classifier/requirements.txt

# Pre-download BART model at build time — eliminates the 5-min cold start
RUN python -c "from transformers import pipeline; pipeline('zero-shot-classification', model='facebook/bart-large-mnli')"

EXPOSE 50053
CMD ["python", "services/enterprise_content_classifier/main.py"]