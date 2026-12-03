# Copyright 2026 Julien Bombled
# Licensed under the Apache License, Version 2.0.
"""Pass Python-produced server-config and daemon-control JSON documents through C#."""

import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

COMPANION = Path(__file__).resolve().parents[2]
CORTEX = Path(os.environ.get("CORTEX_CHECKOUT", COMPANION.parent / "Cortex")).resolve()
sys.path.insert(0, str(CORTEX))

from config_contract import (  # noqa: E402
    ConfigError,
    ServerConfigReport,
    ServerConfigValues,
    ServerModeSetReport,
)
from daemon_command import DaemonStatusReport, DaemonStopReport  # noqa: E402

PROBE = (
    COMPANION
    / "tests/CortexCompanion.LockProbe/bin/Debug/net10.0-windows/CortexCompanion.LockProbe.exe"
)
HASH_A = "a" * 64
HASH_B = "b" * 64
CONTRACT_REFUSED_EXIT = 65


def _run_probe(kind: str, payload: str, exit_code: int = 0) -> subprocess.CompletedProcess[str]:
    with tempfile.NamedTemporaryFile(
        mode="w", encoding="utf-8", suffix=".json", delete=False
    ) as handle:
        handle.write(payload)
        path = Path(handle.name)
    try:
        return subprocess.run(
            [str(PROBE), "validate-server-daemon", kind, str(path), str(exit_code)],
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=30,
            check=False,
        )
    finally:
        path.unlink(missing_ok=True)


def _assert_accepts(name: str, kind: str, payload: str, exit_code: int = 0) -> dict[str, object]:
    result = _run_probe(kind, payload, exit_code)
    if result.returncode != 0:
        raise AssertionError(
            f"{name}: C# refused valid Python {kind} document "
            f"(exit {result.returncode}): {result.stderr.strip()}"
        )
    return dict(json.loads(result.stdout))


def _assert_refuses(name: str, kind: str, payload: str, exit_code: int = 0) -> None:
    result = _run_probe(kind, payload, exit_code)
    if result.returncode != CONTRACT_REFUSED_EXIT:
        raise AssertionError(
            f"{name}: expected contract refusal exit {CONTRACT_REFUSED_EXIT}, got {result.returncode}"
        )


def main() -> int:
    if not PROBE.is_file():
        print(f"PROOF RESULT=FAIL missing probe {PROBE}")
        return 1

    server_present = ServerConfigReport(
        present=True,
        content_hash=HASH_A,
        valid=True,
        error=None,
        values=ServerConfigValues(mode="shared", idle_timeout_seconds=300),
    )
    projected = _assert_accepts("server.present", "config-server", server_present.model_dump_json())
    assert projected["Present"] is True and projected["Values"]["Mode"] == "shared"

    server_absent = ServerConfigReport(
        present=False,
        content_hash=None,
        valid=True,
        error=None,
        values=ServerConfigValues(mode="per-client", idle_timeout_seconds=0),
    )
    projected_absent = _assert_accepts(
        "server.absent", "config-server", server_absent.model_dump_json()
    )
    assert projected_absent["Present"] is False and projected_absent["Values"]["IdleTimeoutSeconds"] == 0

    server_invalid = ServerConfigReport(
        present=True,
        content_hash=HASH_A,
        valid=False,
        error=ConfigError(code="invalid_configuration", phase="validate"),
        values=None,
    )
    projected_invalid = _assert_accepts(
        "server.invalid", "config-server", server_invalid.model_dump_json()
    )
    assert projected_invalid["IsValid"] is False and projected_invalid["Error"]["Code"] == "invalid_configuration"

    mode_succeeded = ServerModeSetReport(
        status="succeeded",
        changed=True,
        previous_content_hash=HASH_A,
        content_hash=HASH_B,
        backup_written=True,
        restart_required=True,
        error=None,
        values=ServerConfigValues(mode="shared", idle_timeout_seconds=300),
    )
    projected_mode = _assert_accepts(
        "set_mode.succeeded", "set-server-mode", mode_succeeded.model_dump_json(), exit_code=0
    )
    assert projected_mode["Changed"] is True and projected_mode["RestartRequired"] is True

    mode_conflict = ServerModeSetReport(
        status="conflict",
        changed=False,
        previous_content_hash=HASH_B,
        content_hash=HASH_B,
        backup_written=False,
        restart_required=False,
        error=ConfigError(code="hash_mismatch", phase="compare"),
        values=ServerConfigValues(mode="per-client", idle_timeout_seconds=300),
    )
    projected_conflict = _assert_accepts(
        "set_mode.conflict", "set-server-mode", mode_conflict.model_dump_json(), exit_code=9
    )
    assert projected_conflict["Changed"] is False

    daemon_running = DaemonStatusReport(
        state="running",
        reason=None,
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
        configured_mode="shared",
        protocol_version=1,
        pid=4242,
        product_version="2026.1202.01",
        started_at="2026-12-03T12:00:00Z",
        uptime_seconds=12.5,
        sessions=2,
        in_flight=1,
        sync_running=False,
        draining=False,
        idle_timeout_seconds=300,
    )
    projected_running = _assert_accepts(
        "daemon.running", "daemon-status", daemon_running.model_dump_json()
    )
    assert projected_running["Pid"] == 4242 and projected_running["Sessions"] == 2

    daemon_stopped = DaemonStatusReport(
        state="stopped",
        reason=None,
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
        configured_mode=None,
        protocol_version=1,
        pid=None,
        product_version=None,
        started_at=None,
        uptime_seconds=None,
        sessions=None,
        in_flight=None,
        sync_running=None,
        draining=None,
        idle_timeout_seconds=None,
    )
    projected_stopped = _assert_accepts(
        "daemon.stopped", "daemon-status", daemon_stopped.model_dump_json()
    )
    assert projected_stopped["Pid"] is None

    daemon_unavailable = DaemonStatusReport(
        state="unavailable",
        reason="endpoint_foreign",
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
        configured_mode="shared",
        protocol_version=1,
        pid=None,
        product_version=None,
        started_at=None,
        uptime_seconds=None,
        sessions=None,
        in_flight=None,
        sync_running=None,
        draining=None,
        idle_timeout_seconds=None,
    )
    projected_unavailable = _assert_accepts(
        "daemon.unavailable", "daemon-status", daemon_unavailable.model_dump_json()
    )
    assert projected_unavailable["Reason"] == "endpoint_foreign"

    stop_stopped = DaemonStopReport(
        outcome="stopped",
        reason=None,
        waited=True,
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
    )
    _assert_accepts("stop.stopped", "daemon-stop", stop_stopped.model_dump_json(), exit_code=0)

    stop_nowait = DaemonStopReport(
        outcome="stopping",
        reason=None,
        waited=False,
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
    )
    _assert_accepts("stop.nowait", "daemon-stop-nowait", stop_nowait.model_dump_json(), exit_code=0)

    stop_timeout = DaemonStopReport(
        outcome="timeout",
        reason="drain_timeout",
        waited=True,
        endpoint="\\\\.\\pipe\\cortex-daemon-test",
    )
    _assert_accepts("stop.timeout", "daemon-stop", stop_timeout.model_dump_json(), exit_code=1)

    mutated = json.loads(daemon_running.model_dump_json())
    mutated["unexpected_field"] = True
    _assert_refuses("daemon.unmapped", "daemon-status", json.dumps(mutated))
    _assert_refuses("stop.bad_exit", "daemon-stop", stop_timeout.model_dump_json(), exit_code=0)

    print("11 server-config & daemon-control contract cases + 2 refusals verified")
    print("PROOF RESULT=PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
