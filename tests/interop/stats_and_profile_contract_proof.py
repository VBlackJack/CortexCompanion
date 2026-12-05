# Copyright 2026 Julien Bombled
# Licensed under the Apache License, Version 2.0.
"""Pass Python-produced stats and team-profile JSON documents through C# consumers."""

import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

COMPANION = Path(__file__).resolve().parents[2]
CORTEX = Path(os.environ.get("CORTEX_CHECKOUT", COMPANION.parent / "Cortex")).resolve()
sys.path.insert(0, str(CORTEX))

from profile_command import (  # noqa: E402
    ProfileApplyReport,
    ProfileConnectionChange,
    ProfileConnectionChanges,
    ProfileExportReport,
    ProfileValidateReport,
    _render_apply_json,
)
from stats_command import (  # noqa: E402
    LatencySummary,
    SearchStats,
    StatsReport,
    StatsResetReport,
    StorageSummary,
    SyncStats,
    WindowSummary,
)

PROBE = (
    COMPANION
    / "tests/CortexCompanion.LockProbe/bin/Debug/net10.0-windows/CortexCompanion.LockProbe.exe"
)
CONTRACT_REFUSED_EXIT = 65


def _run_probe(kind: str, payload: str, exit_code: int = 0) -> subprocess.CompletedProcess[str]:
    with tempfile.NamedTemporaryFile(
        mode="w", encoding="utf-8", suffix=".json", delete=False
    ) as handle:
        handle.write(payload)
        path = Path(handle.name)
    try:
        return subprocess.run(
            [str(PROBE), "validate-stats-profile", kind, str(path), str(exit_code)],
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

    stats_30d = StatsReport(
        window=WindowSummary(
            days=30,
            all_time=False,
            from_utc="2026-11-03T12:00:00Z",
            to_utc="2026-12-03T12:00:00Z",
        ),
        storage=StorageSummary(
            exists=True,
            bytes=2048,
            records_total=12,
            records_in_window=10,
            records_skipped_malformed=1,
        ),
        search=SearchStats(
            total=8,
            per_week=1.87,
            zero_hit_count=2,
            zero_hit_rate=0.25,
            degraded_count=1,
            degraded_rate=0.125,
            section_filtered_count=3,
            source_filtered_count=2,
            avg_hits=4.5,
            latency_ms=LatencySummary(p50=42, p95=115, max=140),
            by_surface={"companion": 5, "mcp": 3},
            by_mode={"hybrid": 6, "vector": 2},
        ),
        sync=SyncStats(
            total=2,
            by_status={"succeeded": 2},
            by_surface={"cli": 2},
            published_files_total=24,
            removed_files_total=1,
            added_chunks_total=120,
            error_total=0,
            latency_ms=LatencySummary(p50=900, p95=1200, max=1200),
        ),
    )
    projected_stats = _assert_accepts("stats.30d", "stats", stats_30d.model_dump_json())
    assert projected_stats["SearchTotal"] == 8 and projected_stats["SearchLatencyP95Ms"] == 115

    stats_all = StatsReport(
        window=WindowSummary(
            days=None,
            all_time=True,
            from_utc=None,
            to_utc="2026-12-03T12:00:00Z",
        ),
        storage=StorageSummary(
            exists=False,
            bytes=0,
            records_total=0,
            records_in_window=0,
            records_skipped_malformed=0,
        ),
        search=SearchStats(
            total=0,
            per_week=0.0,
            zero_hit_count=0,
            zero_hit_rate=None,
            degraded_count=0,
            degraded_rate=None,
            section_filtered_count=0,
            source_filtered_count=0,
            avg_hits=None,
            latency_ms=LatencySummary(p50=None, p95=None, max=None),
            by_surface={},
            by_mode={},
        ),
        sync=SyncStats(
            total=0,
            by_status={},
            by_surface={},
            published_files_total=0,
            removed_files_total=0,
            added_chunks_total=0,
            error_total=0,
            latency_ms=LatencySummary(p50=None, p95=None, max=None),
        ),
    )
    projected_all = _assert_accepts("stats.all_empty", "stats-all", stats_all.model_dump_json())
    assert projected_all["AllTime"] is True and projected_all["StorageExists"] is False

    stats_reset = StatsResetReport(removed=True)
    projected_reset = _assert_accepts("stats.reset", "stats-reset", stats_reset.model_dump_json())
    assert projected_reset["Removed"] is True

    profile_valid = ProfileValidateReport(
        valid=True,
        path="C:\\Users\\Example\\team-profile.toml",
        name="Engineering",
        sections_count=3,
        confluence_spaces_count=2,
        errors=[],
    )
    projected_pv = _assert_accepts(
        "profile.validate_ok", "profile-validate", profile_valid.model_dump_json(), exit_code=0
    )
    assert projected_pv["IsValid"] is True and projected_pv["ConfluenceSpacesCount"] == 2

    profile_invalid = ProfileValidateReport(
        valid=False,
        path="C:\\Users\\Example\\bad.toml",
        name=None,
        sections_count=0,
        confluence_spaces_count=0,
        errors=["missing sections"],
    )
    projected_pi = _assert_accepts(
        "profile.validate_invalid", "profile-validate", profile_invalid.model_dump_json(), exit_code=6
    )
    assert projected_pi["IsValid"] is False

    profile_export = ProfileExportReport(
        output_path="C:\\Users\\Example\\team-profile.toml",
        toml=None,
        name="Engineering",
        included_confluence=True,
        warnings=["Local [section_roots] mounts are machine-specific and were omitted: docs"],
    )
    projected_pe = _assert_accepts(
        "profile.export", "profile-export", profile_export.model_dump_json()
    )
    assert projected_pe["IncludedConfluence"] is True

    profile_dry = ProfileApplyReport(
        dry_run=True,
        profile_path="C:\\Users\\Example\\team-profile.toml",
        profile_name="Engineering",
        config_changed=True,
        confluence_changed=True,
        spaces_added=1,
        spaces_updated=1,
        spaces_preserved=0,
        restart_required=True,
        reindex_required=True,
        next_steps=["Run `cortex sync`"],
        connection_changes=ProfileConnectionChanges(base_url=None, credential_target=None),
    )
    # _render_apply_json is the serializer the CLI itself uses, so the key layout is Cortex's own.
    projected_dry = _assert_accepts(
        "profile.apply_dry", "profile-apply-dry-run", _render_apply_json(profile_dry)
    )
    assert projected_dry["DryRun"] is True and projected_dry["SpacesAdded"] == 1
    assert projected_dry["ChangesConnection"] is False
    assert projected_dry["ConnectionChanges"]["BaseUrl"] is None

    changed_both = profile_dry.model_copy(
        update={
            "connection_changes": ProfileConnectionChanges(
                base_url=ProfileConnectionChange(
                    old="https://wiki-a.example", new="https://wiki-b.example"
                ),
                credential_target=ProfileConnectionChange(
                    old="personal-pat", new="git:https://github.com"
                ),
            )
        }
    )
    projected_both = _assert_accepts(
        "profile.apply_dry_both_changed", "profile-apply-dry-run", _render_apply_json(changed_both)
    )
    both = projected_both["ConnectionChanges"]
    assert projected_both["ChangesConnection"] is True
    assert both["BaseUrl"] == {"Old": "https://wiki-a.example", "New": "https://wiki-b.example"}
    assert both["CredentialTarget"] == {"Old": "personal-pat", "New": "git:https://github.com"}

    fresh_config = profile_dry.model_copy(
        update={
            "connection_changes": ProfileConnectionChanges(
                base_url=ProfileConnectionChange(old=None, new="https://wiki-b.example"),
                credential_target=None,
            )
        }
    )
    projected_fresh = _assert_accepts(
        "profile.apply_dry_old_null", "profile-apply-dry-run", _render_apply_json(fresh_config)
    )
    assert projected_fresh["ConnectionChanges"]["BaseUrl"]["Old"] is None
    assert projected_fresh["ConnectionChanges"]["CredentialTarget"] is None

    profile_apply = ProfileApplyReport(
        dry_run=False,
        profile_path="C:\\Users\\Example\\team-profile.toml",
        profile_name="Engineering",
        config_changed=True,
        confluence_changed=False,
        spaces_added=0,
        spaces_updated=0,
        spaces_preserved=2,
        restart_required=False,
        reindex_required=True,
        next_steps=[],
    )
    projected_apply = _assert_accepts(
        "profile.apply", "profile-apply", _render_apply_json(profile_apply)
    )
    assert projected_apply["DryRun"] is False and projected_apply["ReindexRequired"] is True

    mutated = json.loads(stats_30d.model_dump_json())
    mutated["unexpected_field"] = 1
    _assert_refuses("stats.unmapped", "stats", json.dumps(mutated))
    _assert_refuses(
        "profile.validate_bad_exit",
        "profile-validate",
        profile_valid.model_dump_json(),
        exit_code=6,
    )

    # Without --include-connection-changes Cortex omits the key; the desktop preview always asks
    # for it, so a dry-run document lacking it is refused rather than read as "no change".
    _assert_refuses(
        "profile.apply_dry_missing_connection_changes",
        "profile-apply-dry-run",
        _render_apply_json(profile_dry.model_copy(update={"connection_changes": None})),
    )
    # A real apply never asks for the key, so a document that carries it is incoherent.
    _assert_refuses(
        "profile.apply_unrequested_connection_changes",
        "profile-apply",
        _render_apply_json(profile_apply.model_copy(update={"connection_changes": changed_both.connection_changes})),
    )

    print("10 stats & team-profile contract cases + 4 refusals verified")
    print("PROOF RESULT=PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
