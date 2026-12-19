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

- Scripts and tools (`scripts/`, `tools/`) run against temporary files and a local HTTP stub. No test reads the real
  `.env` or starts docker.

Run the PyFlink tests in the built Flink image (from the repository root, in bash; on Git Bash first run `export MSYS_NO_PATHCONV=1`):

```bash
docker run --rm --entrypoint sh -v "$PWD/tests/python:/repo/tests/python:ro" -v "$PWD/flink-job:/repo/flink-job:ro" \
  -v "$PWD/protos:/repo/protos:ro" -v "$PWD/contracts:/repo/contracts:ro" -v "$PWD/tools:/repo/tools:ro" \
  social-media-analysis-flink-jobmanager:latest -c 'pip install -q --target /tmp/t pytest==9.2.0 jsonschema==4.26.0 \
  rfc3339-validator==0.1.4 && cd /repo && PYTHONPATH=/tmp/t python -m pytest -p no:cacheprovider -q tests/python/test_flink_glue.py'
```
