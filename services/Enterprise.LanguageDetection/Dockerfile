FROM python:3.11-slim
WORKDIR /app
COPY . .
ENV PYTHONPATH=/app/protos/generated
RUN pip install --no-cache-dir -r services/Enterprise.LanguageDetection/requirements.txt
EXPOSE 50051
CMD ["python", "services/Enterprise.LanguageDetection/main.py"]