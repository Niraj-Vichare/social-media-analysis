"""Both Python gRPC servers end to end in-process: NOT_SERVING while loading, SERVING when ready, clean stop on SIGTERM
(regression: ST-16, ST-17, ST-23)."""
from __future__ import annotations

import importlib.util
import signal
import socket
import threading
import time

import grpc
import pytest

from conftest import REPO
from enterprise_content_classifier import main as classifier_main
from enterprise_content_classifier.config.setting import Settings
from enterprise_language_detection import main as language_main
from protos.generated.content.classifier.v1 import content_classifier_pb2, content_classifier_pb2_grpc
from protos.generated.language.detector.v1 import language_detector_pb2, language_detector_pb2_grpc


def free_port() -> int:
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def load_probe(service: str):
    """The healthcheck script is run by path in the container, so it is loaded by path here."""
    spec = importlib.util.spec_from_file_location(f"probe_{service}", REPO / "services" / service / "healthcheck.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.probe


def wait_for(condition, what: str) -> None:
    deadline = time.monotonic() + 15
    while not condition():
        assert time.monotonic() < deadline, f"timed out waiting for {what}"
        time.sleep(0.02)


@pytest.fixture
def handlers(monkeypatch):
    """serve() runs in a thread, where Python forbids signal.signal, so the handlers are captured and called directly."""
    captured = {}
    monkeypatch.setattr(signal, "signal", captured.__setitem__)
    return captured


def test_language_service_lifecycle(monkeypatch, handlers):
    port = free_port()
    monkeypatch.setenv("GRPC_PORT", str(port))
    monkeypatch.setenv("SHUTDOWN_GRACE_SECONDS", "1")
    monkeypatch.setattr(language_main, "configure_logging", lambda _level: None)  # would replace pytest's log handlers
    probe = load_probe("enterprise_language_detection")
    thread = threading.Thread(target=language_main.serve, daemon=True)
    thread.start()

    wait_for(lambda: signal.SIGTERM in handlers and probe(f"127.0.0.1:{port}"), "SERVING")
    with grpc.insecure_channel(f"127.0.0.1:{port}") as channel:
        reply = language_detector_pb2_grpc.LanguageDetectionServiceStub(channel).DetectLanguage(
            language_detector_pb2.DetectLanguageRequest(comment_id="1", comment="Where was this photo taken? It looks amazing"), timeout=5)
    assert reply.language == "en"

    handlers[signal.SIGTERM](signal.SIGTERM, None)
    handlers[signal.SIGTERM](signal.SIGTERM, None)  # a second signal is harmless
    thread.join(10)
    assert not thread.is_alive()


def test_classifier_reports_not_serving_until_the_model_is_loaded(monkeypatch, handlers):
    port = free_port()
    monkeypatch.setattr(classifier_main, "get_settings",
                        lambda: Settings(grpc_port=port, tier2_enabled=False, llm_enabled=False, shutdown_grace_seconds=1))
    loading, load = threading.Event(), threading.Event()
    real_build = classifier_main.build_classifier

    def slow_build(cfg):
        loading.set()
        load.wait(15)
        return real_build(cfg)

    monkeypatch.setattr(classifier_main, "build_classifier", slow_build)
    probe = load_probe("enterprise_content_classifier")
    thread = threading.Thread(target=classifier_main.serve, daemon=True)
    thread.start()

    assert loading.wait(15)
    assert probe(f"127.0.0.1:{port}") is False
    load.set()
    wait_for(lambda: signal.SIGTERM in handlers and probe(f"127.0.0.1:{port}"), "SERVING")

    with grpc.insecure_channel(f"127.0.0.1:{port}") as channel:
        stub = content_classifier_pb2_grpc.ContentClassifierServiceStub(channel)
        reply = stub.Classify(content_classifier_pb2.ClassifyRequest(comment_id="1", text="Where was this taken?"), timeout=5)
        assert reply.comment_id == "1" and reply.label
        with pytest.raises(grpc.RpcError) as info:
            stub.Classify(content_classifier_pb2.ClassifyRequest(comment_id="2", text="x" * 5001), timeout=5)
        assert info.value.code() == grpc.StatusCode.INVALID_ARGUMENT

    handlers[signal.SIGTERM](signal.SIGTERM, None)
    thread.join(10)
    assert not thread.is_alive()
    assert probe(f"127.0.0.1:{port}", timeout=1) is False
