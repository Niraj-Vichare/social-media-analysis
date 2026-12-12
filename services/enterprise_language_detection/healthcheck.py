"""Container healthcheck probe: ``python /app/healthcheck.py``.

Calls ``grpc.health.v1.Health/Check`` on ``localhost:$GRPC_PORT``; exit 0 when SERVING, 1 otherwise.
"""
from __future__ import annotations

import os
import sys

import grpc
from grpc_health.v1 import health_pb2, health_pb2_grpc

TIMEOUT_SECONDS = 3.0


def probe(target: str, service: str = "", timeout: float = TIMEOUT_SECONDS) -> bool:
    """Return True when ``service`` at ``target`` reports SERVING."""
    try:
        with grpc.insecure_channel(target) as channel:
            response = health_pb2_grpc.HealthStub(channel).Check(
                health_pb2.HealthCheckRequest(service=service), timeout=timeout)
    except grpc.RpcError:
        return False
    return response.status == health_pb2.HealthCheckResponse.SERVING


if __name__ == "__main__":
    sys.exit(0 if probe(f"localhost:{os.environ.get('GRPC_PORT', '50051')}") else 1)
