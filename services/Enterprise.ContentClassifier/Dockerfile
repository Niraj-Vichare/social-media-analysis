FROM python:3.11-slim
WORKDIR /app
COPY . .
ENV PYTHONPATH=/app/protos/generated
RUN pip install --no-cache-dir -r services/Enterprise.ContentClassifier/requirements.txt
EXPOSE 50053
CMD ["python", "services/Enterprise.ContentClassifier/main.py"]