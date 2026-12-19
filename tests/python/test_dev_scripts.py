"""Local tooling that touches secrets or deletes data: generate_dev_secrets, demo_reset, validate_contracts.

Everything runs on temporary files; no test reads the real ``.env`` or starts docker.
"""
from __future__ import annotations

import json
import shutil
import subprocess

import pytest

import demo_reset
import generate_dev_secrets
import validate_contracts
from conftest import CONTRACTS


# --- generate_dev_secrets ---------------------------------------------------------------------------------------------

def _values(path):
    return dict(line.split("=", 1) for line in path.read_text(encoding="utf-8").splitlines() if "=" in line and line[0] != "#")


def test_new_env_file_has_every_key_with_strong_secrets_that_are_never_printed(tmp_path, capsys):
    path = tmp_path / ".env"
    assert generate_dev_secrets.main(["--env-file", str(path)]) == 0

    values = _values(path)
    assert list(values) == [key for key, _ in generate_dev_secrets.ROOT_KEYS]
    secrets = [values[key] for key in generate_dev_secrets.REQUIRED_SECRETS]
    assert all(len(s) == 64 and set(s) <= set("0123456789abcdef") for s in secrets)
    assert len(set(secrets)) == len(secrets)
    output = "".join(capsys.readouterr())
    assert not [key for key in generate_dev_secrets.REQUIRED_SECRETS if values[key] in output]


def test_existing_values_are_never_changed_and_missing_keys_are_appended(tmp_path, capsys):
    path = tmp_path / ".env"
    original = "# mine\nPOSTGRES_PASSWORD=keep-me\nexport CUSTOM=1"  # no trailing newline on purpose
    path.write_text(original, encoding="utf-8")

    assert generate_dev_secrets.main(["--env-file", str(path)]) == 0

    assert path.read_text(encoding="utf-8").startswith(original + "\n")
    assert _values(path)["POSTGRES_PASSWORD"] == "keep-me"
    assert len(_values(path)["REDIS_PASSWORD"]) == 64
    assert "keep-me" not in "".join(capsys.readouterr())

    completed = path.read_bytes()
    assert generate_dev_secrets.main(["--env-file", str(path)]) == 0
    assert path.read_bytes() == completed  # a second run changes nothing


def test_empty_required_secret_is_reported_but_not_filled(tmp_path, capsys):
    path = tmp_path / ".env"
    path.write_text('REDIS_PASSWORD=""\n', encoding="utf-8")
    assert generate_dev_secrets.main(["--env-file", str(path)]) == 0
    assert "REDIS_PASSWORD" in capsys.readouterr().err
    assert path.read_text(encoding="utf-8").count("REDIS_PASSWORD") == 1


def test_unwritable_target_exits_1(tmp_path):
    assert generate_dev_secrets.main(["--env-file", str(tmp_path / "missing-dir" / ".env")]) == 1


# --- demo_reset -------------------------------------------------------------------------------------------------------

@pytest.fixture
def reset(tmp_path, monkeypatch):
    """Replace every side effect of demo_reset; returns (recorded steps, exit code per docker subcommand)."""
    steps, codes = [], {}

    def run(cmd, **_kwargs):
        verb = next(c for c in cmd if c in ("down", "up", "run"))
        steps.append((verb, cmd))
        return subprocess.CompletedProcess(cmd, codes.get(verb, 0))

    credentials = tmp_path / "creds.json"
    credentials.write_text("{}", encoding="utf-8")
    monkeypatch.setattr(demo_reset.subprocess, "run", run)
    monkeypatch.setattr(demo_reset, "CREDENTIALS_FILE", credentials)
    monkeypatch.setattr(demo_reset.generate_dev_secrets, "main", lambda argv: steps.append(("env", argv)) or 0)
    monkeypatch.setattr(demo_reset.demo_seed, "main", lambda argv: steps.append(("seed", argv)) or codes.get("seed", 0))
    return steps, codes, credentials


def test_reset_without_yes_deletes_nothing(reset):
    steps, _, credentials = reset
    assert demo_reset.main([]) == 2
    assert steps == []
    assert credentials.exists()


def test_reset_runs_the_steps_in_order_for_this_project_only(reset):
    steps, _, credentials = reset
    assert demo_reset.main(["--yes", "--produce", "--base-url", "http://x"]) == 0
    assert [name for name, _ in steps] == ["env", "down", "up", "seed", "run"]
    for name, cmd in steps:
        if name in ("down", "up", "run"):
            assert cmd[cmd.index("-p") + 1] == "social-media-analysis"
    assert steps[3][1] == ["--base-url", "http://x"]
    assert not credentials.exists()  # old passwords belong to the deleted database


@pytest.mark.parametrize("failing, code, expected", [("down", 5, ["env", "down"]), ("up", 7, ["env", "down", "up"]),
                                                     ("seed", 1, ["env", "down", "up", "seed"])])
def test_reset_stops_at_the_first_failing_step_with_its_exit_code(reset, failing, code, expected):
    steps, codes, _ = reset
    codes[failing] = code
    assert demo_reset.main(["--yes", "--produce"]) == code
    assert [name for name, _ in steps] == expected


def test_reset_project_name_matches_docker_compose():
    lines = demo_reset.COMPOSE_FILE.read_text(encoding="utf-8").splitlines()
    assert f"name: {demo_reset.PROJECT_NAME}" in [line.split("#")[0].strip() for line in lines]


# --- validate_contracts -----------------------------------------------------------------------------------------------

@pytest.fixture
def fixture_dir(tmp_path, monkeypatch):
    monkeypatch.setattr(validate_contracts, "FIXTURE_DIR", tmp_path)
    return tmp_path


def test_repository_fixtures_satisfy_the_schemas():
    assert validate_contracts.main() == 0


def test_gate_fails_when_a_fixture_breaks_its_expectation(fixture_dir, capsys):
    valid = CONTRACTS / "fixtures" / "dlq.valid.json"
    shutil.copy(valid, fixture_dir / "dlq.invalid.actually-valid.json")
    broken = {**json.loads(valid.read_text(encoding="utf-8")), "source_topic": "elsewhere"}
    (fixture_dir / "dlq.valid.broken.json").write_text(json.dumps(broken), encoding="utf-8")

    assert validate_contracts.main() == 1

    output = capsys.readouterr().out
    assert "FAIL dlq.invalid.actually-valid.json" in output
    assert "FAIL dlq.valid.broken.json" in output


def test_gate_fails_on_unmapped_names_and_on_an_empty_directory(fixture_dir):
    assert validate_contracts.main() == 1  # nothing checked must not look like success
    (fixture_dir / "mystery.valid.json").write_text("{}", encoding="utf-8")
    assert validate_contracts.main() == 1
