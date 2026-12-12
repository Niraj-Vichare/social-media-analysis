"""Regenerate the Python gRPC/protobuf modules under ``protos/generated``.

Why this script exists
----------------------
* PyFlink 1.18.1 (through apache-beam < 2.49) caps ``protobuf`` below 4.24, so the
  generated code must be produced by a protoc that emits gencode compatible with that
  runtime. ``grpcio-tools==1.62.3`` is the newest release that allows ``protobuf<5``;
  its gencode runs on protobuf 4.23.x (Flink image, Python services) and on newer
  runtimes (verified with 6.31.1 locally).
* protoc writes ``from spam.detector.v1 import spam_pb2`` into ``*_pb2_grpc.py``. That
  required ``protos/generated`` itself on ``sys.path`` and loaded every ``_pb2`` module
  twice under two names (audit CT-07). The imports are rewritten here to the single
  package prefix ``protos.generated``.

Usage (from the repository root, inside an environment with the pinned tools)::

    pip install grpcio-tools==1.62.3 protobuf==4.23.4
    python protos/generated/regenerate.py

The ``*.proto`` sources are never modified.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

from grpc_tools import protoc

PROTO_ROOT = Path(__file__).resolve().parent.parent
OUT_DIR = PROTO_ROOT / "generated"
PACKAGE_PREFIX = "protos.generated"
_BARE_IMPORT = re.compile(r"^from ((?:[a-z_]+\.)+v\d+) import (\w+_pb2)", re.MULTILINE)


def _proto_files() -> list[Path]:
    """Return every ``.proto`` source below ``protos/`` (excluding the output folder)."""
    return sorted(p for p in PROTO_ROOT.rglob("*.proto") if OUT_DIR not in p.parents)


def _compile(proto: Path) -> None:
    """Run protoc for one file; raises ``RuntimeError`` on a non-zero exit code."""
    rel = proto.relative_to(PROTO_ROOT).as_posix()
    args = [
        "grpc_tools.protoc",
        f"-I{PROTO_ROOT}",
        f"--python_out={OUT_DIR}",
        f"--grpc_python_out={OUT_DIR}",
        rel,
    ]
    if protoc.main(args) != 0:
        raise RuntimeError(f"protoc failed for {rel}")


def _rewrite_imports() -> None:
    """Prefix bare generated-module imports with ``protos.generated`` (CT-07)."""
    for grpc_file in OUT_DIR.rglob("*_pb2_grpc.py"):
        text = grpc_file.read_text(encoding="utf-8")
        fixed = _BARE_IMPORT.sub(rf"from {PACKAGE_PREFIX}.\1 import \2", text)
        grpc_file.write_text(fixed, encoding="utf-8", newline="\n")


def _ensure_packages() -> None:
    """Make every generated directory a regular package (``content/classifier/v1`` had none)."""
    for directory in [OUT_DIR, *[d for d in OUT_DIR.rglob("*") if d.is_dir() and d.name != "__pycache__"]]:
        init = directory / "__init__.py"
        if not init.exists():
            init.write_text("", encoding="utf-8")


def main() -> int:
    """Regenerate all modules; returns a process exit code."""
    for proto in _proto_files():
        _compile(proto)
    _rewrite_imports()
    _ensure_packages()
    print(f"Regenerated {len(_proto_files())} proto files into {OUT_DIR}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
