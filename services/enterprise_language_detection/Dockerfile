FROM python:3.11-slim
WORKDIR /app
COPY . .
ENV PYTHONPATH=/app:/app/protos/generated
 
RUN pip install --no-cache-dir -r services/enterprise_language_detection/requirements.txt
EXPOSE 50051
CMD ["python", "services/enterprise_language_detection/main.py"]
