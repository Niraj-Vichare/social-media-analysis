# Python tests (Flink job, language detection, content classifier, DLQ replay, demo dataset)

```bash
python -m venv .venv && .venv/bin/pip install -r tests/python/requirements-test.txt   # Windows: .venv\Scripts\pip
python -m pytest tests/python
```

- No Kafka, Flink cluster, torch, transformers or Gemini needed: gRPC stubs, the zero-shot pipeline and the Gemini
  call are injected fakes; the language service test starts a real in-process gRPC server on a free port.
- `test_flink_glue.py` runs only where `apache-flink` is installed (Python 3.10, `flink-job/requirements.txt`).
- Contract tests validate against `contracts/kafka/*.schema.json` (Draft 2020-12, format assertions on) and every
  file in `contracts/fixtures/`.
