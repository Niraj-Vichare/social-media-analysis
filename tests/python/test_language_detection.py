"""Language service: deterministic detection, status mapping, and a real in-process gRPC server + health probe."""
from __future__ import annotations

import importlib.util
from pathlib import Path

import grpc
import pytest

from conftest import REPO
from enterprise_language_detection import detector
from enterprise_language_detection.config import load_settings
from enterprise_language_detection.main import build_server
from enterprise_language_detection.servicer import LanguageDetectorServicer
from grpc_health.v1 import health_pb2
from protos.generated.language.detector.v1 import language_detector_pb2 as pb2
from protos.generated.language.detector.v1 import language_detector_pb2_grpc as pb2_grpc


class AbortCalled(Exception):
    pass


class FakeContext:
    """Records ``abort`` like grpc does (abort raises)."""

    def __init__(self):
        self.code = None

    def abort(self, code, details):
        self.code, self.details = code, details
        raise AbortCalled(details)


@pytest.mark.parametrize("text,expected", [
    ("This is a lovely photo of the mountains at sunrise, thank you for sharing", "en"),
    ("¡Qué bonito! ¿Dónde está este lugar tan hermoso? Me encanta la foto", "es"),
    ("बहुत सुंदर तस्वीर है, आपका काम हमेशा प्रेरणा देता है", "hi"),
])
def test_detects_languages_deterministically(text, expected):
    results = {detector.detect(text) for _ in range(25)}
    assert len(results) == 1  # seeded: identical label AND confidence every time (ST-22)
    result = results.pop()
    assert result.language == expected and 0.0 < result.confidence <= 1.0


@pytest.mark.parametrize("text", ["", "   ", "😍😍🔥", "12345 !!!"])
def test_undetectable_text_is_unknown_not_error(text):
    assert detector.detect(text) == detector.Detection("unknown", 0.0)


def test_servicer_rejects_oversized_text_with_invalid_argument():
    context = FakeContext()
    with pytest.raises(AbortCalled):
        LanguageDetectorServicer().DetectLanguage(pb2.DetectLanguageRequest(comment_id="1", comment="x" * 5001), context)
    assert context.code == grpc.StatusCode.INVALID_ARGUMENT


def test_servicer_maps_unexpected_errors_to_internal(monkeypatch):
    monkeypatch.setattr(detector, "detect", lambda text: (_ for _ in ()).throw(RuntimeError("secret text")))
    context = FakeContext()
    with pytest.raises(AbortCalled):
        LanguageDetectorServicer().DetectLanguage(pb2.DetectLanguageRequest(comment_id="1", comment="hello"), context)
    assert context.code == grpc.StatusCode.INTERNAL and "secret" not in context.details


def test_settings_from_env():
    s = load_settings({"GRPC_PORT": "6000", "GRPC_MAX_WORKERS": "2"})
    assert (s.grpc_port, s.max_workers) == (6000, 2)
    with pytest.raises(ValueError):
        load_settings({"GRPC_PORT": "0"})


def _load_probe(path: Path):
    spec = importlib.util.spec_from_file_location("probe_" + path.parent.name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def test_real_server_health_and_rpc():
    import socket
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    server, health_servicer = build_server(load_settings({"GRPC_PORT": str(port)}))
    server.start()
    try:
        probe = _load_probe(REPO / "services" / "enterprise_language_detection" / "healthcheck.py")
        assert probe.probe(f"127.0.0.1:{port}") is False  # NOT_SERVING until initialised
        detector.initialise()
        health_servicer.set("", health_pb2.HealthCheckResponse.SERVING)
        assert probe.probe(f"127.0.0.1:{port}") is True
        with grpc.insecure_channel(f"127.0.0.1:{port}") as channel:
            stub = pb2_grpc.LanguageDetectionServiceStub(channel)
            response = stub.DetectLanguage(pb2.DetectLanguageRequest(comment_id="1", comment="Where was this photo taken? It looks amazing"), timeout=5)
            assert response.language == "en"
            with pytest.raises(grpc.RpcError) as info:
                stub.DetectLanguage(pb2.DetectLanguageRequest(comment_id="2", comment="x" * 5001), timeout=5)
            assert info.value.code() == grpc.StatusCode.INVALID_ARGUMENT
        health_servicer.enter_graceful_shutdown()
        assert probe.probe(f"127.0.0.1:{port}") is False
    finally:
        server.stop(0)
    assert probe.probe("127.0.0.1:1", timeout=0.5) is False  # nothing listening
