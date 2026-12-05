# Copyright 2026 Julien Bombled
# Licensed under the Apache License, Version 2.0.
"""Pass Python-produced doctor and register JSON documents through C# consumers."""

import json
import os
import re
import subprocess
import sys
import tempfile
from pathlib import Path

COMPANION = Path(__file__).resolve().parents[2]
CORTEX = Path(os.environ.get("CORTEX_CHECKOUT", COMPANION.parent / "Cortex")).resolve()
sys.path.insert(0, str(CORTEX))

import doctor  # noqa: E402
from setup_config import ClientResult, render_register_json  # noqa: E402

PROBE = (
    COMPANION
    / "tests/CortexCompanion.LockProbe/bin/Debug/net10.0-windows/CortexCompanion.LockProbe.exe"
)
CONTRACT_REFUSED_EXIT = 65
APP_CONSTANTS = COMPANION / "src/CortexCompanion/Constants/AppConstants.cs"
# The measured reference document is 16,621 characters on a real machine. The proof document
# must leave at least this factor of headroom under the cap read from AppConstants.cs.
DOCTOR_CAP_MARGIN_FACTOR = 2


def _run_probe(kind: str, payload: str, exit_code: int = 0) -> subprocess.CompletedProcess[str]:
    with tempfile.NamedTemporaryFile(
        mode="w", encoding="utf-8", suffix=".json", delete=False
    ) as handle:
        handle.write(payload)
        path = Path(handle.name)
    try:
        return subprocess.run(
            [str(PROBE), "validate-doctor-register", kind, str(path), str(exit_code)],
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


def _doctor_output_cap() -> int:
    text = APP_CONSTANTS.read_text(encoding="utf-8")
    match = re.search(r"MaxDoctorOutputCharacters\s*=\s*([0-9_]+)\s*;", text)
    if match is None:
        raise AssertionError("MaxDoctorOutputCharacters not found in AppConstants.cs")
    return int(match.group(1).replace("_", ""))


def main() -> int:
    if not PROBE.is_file():
        print(f"PROOF RESULT=FAIL missing probe {PROBE}")
        return 1

    with tempfile.TemporaryDirectory() as tmp_dir:
        root = Path(tmp_dir)
        config_path = root / "config.toml"
        ctx = doctor.DoctorContext(
            script_dir=CORTEX,
            config_path=config_path,
            environ={"LOCALAPPDATA": str(root / "localappdata"), "APPDATA": str(root / "appdata")},
            home=root / "home",
            python_exe=sys.executable,
            python_version=(sys.version_info.major, sys.version_info.minor, sys.version_info.micro),
            which=lambda _name: None,
            handshake_probe=lambda *_args: doctor.DiagnosticCheck("mcp.handshake", "OK", "ok"),
            reranker_probe=lambda: doctor.DiagnosticCheck("reranker.ready", "INFO", "disabled"),
        )
        doctor_payload = doctor.render_json(doctor.run_doctor(ctx))

    cap = _doctor_output_cap()
    size = len(doctor_payload)
    if size * DOCTOR_CAP_MARGIN_FACTOR > cap:
        print(f"PROOF RESULT=FAIL doctor document {size} chars leaves no margin under cap {cap}")
        return 1

    projected_doctor = _assert_accepts("doctor.exit_0_or_1", "doctor", doctor_payload, exit_code=1)
    assert projected_doctor["SchemaVersion"] == 1
    assert len(projected_doctor["Sections"]) > 0

    reg_ok = render_register_json(
        [
            ClientResult("claude-desktop", "OK", "registered"),
            ClientResult("vscode", "SKIP", "client not installed"),
        ]
    )
    projected_reg = _assert_accepts("register.ok", "register", reg_ok, exit_code=0)
    assert projected_reg["AllSuccessful"] is True
    assert projected_reg["RegisteredCount"] == 1
    assert projected_reg["SkippedCount"] == 1

    reg_fail = render_register_json([ClientResult("vscode", "FAIL", "denied")])
    projected_fail = _assert_accepts("register.fail_exit_1", "register", reg_fail, exit_code=1)
    assert projected_fail["AllSuccessful"] is False
    assert projected_fail["FailedCount"] == 1

    _assert_refuses("doctor.bad_schema", "doctor", '{"schema_version": 99, "tool": "cortex doctor"}')
    _assert_refuses("doctor.exit_2", "doctor", doctor_payload, exit_code=2)
    _assert_refuses("register.bad_action", "register", '{"schema_version": 1, "action": "other"}')
    _assert_refuses("register.invalid_json", "register", "{bad")

    print("doctor & register contract documents verified across Python and C#")
    print("PROOF RESULT=PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
