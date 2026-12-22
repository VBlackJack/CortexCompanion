# Copyright 2026 Julien Bombled
# Licensed under the Apache License, Version 2.0.
"""Pass the status reports built by Cortex through the C# reader."""

import json
import os
import subprocess
import sys
import tempfile
from datetime import UTC, datetime
from pathlib import Path

COMPANION = Path(__file__).resolve().parents[2]
CORTEX = Path(os.environ.get("CORTEX_CHECKOUT", COMPANION.parent / "Cortex")).resolve()
sys.path.insert(0, str(CORTEX))

from index_status import _empty_report, _notice, build_status  # noqa: E402

PROBE = (
    COMPANION
    / "tests/CortexCompanion.LockProbe/bin/Debug/net10.0-windows/CortexCompanion.LockProbe.exe"
)
CONTRACT_REFUSED_EXIT = 65
CONFIGURATION_INVALID_EXIT = 6

# The names the C# reader gives to each state of the contract.
STATES = {
    "current": "Current",
    "outdated": "Outdated",
    "never": "Never",
    "rebuild_required": "RebuildRequired",
    "unknown": "Unknown",
    "no_folder": "NoFolder",
    "folder_missing": "FolderMissing",
    "configuration_invalid": "ConfigurationInvalid",
}


def _run_probe(report: dict[str, object], exit_code: int) -> subprocess.CompletedProcess[str]:
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "status.json"
        path.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
        return subprocess.run(
            [str(PROBE), "validate-status", str(path), str(exit_code)],
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=30,
            check=False,
        )


def _assert_reads(report: dict[str, object], expected: str) -> dict[str, object]:
    exit_code = CONFIGURATION_INVALID_EXIT if report["state"] == "configuration_invalid" else 0
    result = _run_probe(report, exit_code)
    if result.returncode != 0:
        raise AssertionError(
            f"C# refused the {report['state']} report "
            f"(exit {result.returncode}): {result.stderr.strip()}"
        )
    snapshot = dict(json.loads(result.stdout))
    assert snapshot["State"] == expected, f"{report['state']} read as {snapshot['State']}"
    return snapshot


def _built_reports() -> list[dict[str, object]]:
    """Reports that Cortex builds itself, over folders that exist only for this proof."""
    with tempfile.TemporaryDirectory() as folder:
        root = Path(folder)
        documents = root / "documents"
        documents.mkdir()
        (documents / "note.md").write_text("# Note\n", encoding="utf-8")
        broken = root / "broken.toml"
        broken.write_text("not = [toml", encoding="utf-8")
        isolated = {"LOCALAPPDATA": str(root), "CORTEX_CHROMA_PATH": str(root / "chroma")}
        absent = root / "absent.toml"
        cases = [
            ("no_folder", isolated, absent),
            ("folder_missing", isolated | {"CORTEX_KB_PATH": str(root / "gone")}, absent),
            ("never", isolated | {"CORTEX_KB_PATH": str(documents)}, absent),
            ("configuration_invalid", isolated, broken),
        ]
        reports = []
        for state, environ, config in cases:
            report = build_status(environ, config_path=config)
            assert report["state"] == state, f"Cortex built {report['state']}, not {state}"
            reports.append(report)
        return reports


def main() -> int:
    if not PROBE.is_file():
        print(f"PROOF RESULT=FAIL missing probe {PROBE}")
        return 1

    for state, expected in STATES.items():
        report = _empty_report(datetime.now(UTC))
        report["state"] = state
        _assert_reads(report, expected)

    for report in _built_reports():
        _assert_reads(report, STATES[str(report["state"])])

    newer = _empty_report(datetime.now(UTC))
    newer["state"] = "a_state_of_tomorrow"
    newer["a_field_of_tomorrow"] = {"value": 1}
    newer["notices"].append(_notice("a_notice_of_tomorrow", "detail"))
    snapshot = _assert_reads(newer, "Unknown")
    assert snapshot["Notices"] == [{"Code": "a_notice_of_tomorrow", "Detail": "detail"}]

    other = _empty_report(datetime.now(UTC))
    other["contract_version"] = 2
    result = _run_probe(other, 0)
    assert result.returncode == CONTRACT_REFUSED_EXIT, "another contract version must be refused"

    print("13 status contract cases + 1 refusal verified")
    print("PROOF RESULT=PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
