from dataclasses import dataclass

@dataclass(frozen=True)
class GrpcServiceConfig:
    host: str
    port: int
    timeout_seconds: float