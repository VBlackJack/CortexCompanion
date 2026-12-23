# Copyright 2026 Julien Bombled
# Licensed under the Apache License, Version 2.0.
"""Prove C# Named Pipe authentication, search contract, cancellation, and fallback against Cortex."""

import asyncio
import json
import os
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from pathlib import Path
from typing import Any

COMPANION = Path(__file__).resolve().parents[2]
CORTEX = Path(os.environ.get("CORTEX_CHECKOUT", COMPANION.parent / "Cortex")).resolve()
sys.path.insert(0, str(CORTEX))

from daemon_client import (  # noqa: E402
    DaemonPaths,
    configuration_fingerprint,
    daemon_address,
    write_token,
)
from daemon_contract import (  # noqa: E402
    ENDPOINT_SUFFIX_ENV,
    PROTOCOL_VERSION,
    REJECT_TOKEN,
    environment_fingerprint,
)
from daemon_server import DaemonRuntime  # noqa: E402
from search_command import CONTRACT_VERSION, present_hit  # noqa: E402
from user_config import user_config_path  # noqa: E402

PROBE = (
    COMPANION
    / "tests/CortexCompanion.LockProbe/bin/Debug/net10.0-windows/CortexCompanion.LockProbe.exe"
)


WARM_UP_LIMIT_SECONDS = 30.0


def _search(env: dict[str, str], *configuration: str) -> subprocess.CompletedProcess[str]:
    """Search through the pipe only: the probe fails when the client falls back to the command."""
    return subprocess.run(
        [str(PROBE), "daemon-search", "architecture", "docs", "doc", *configuration],
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        timeout=15,
        check=False,
    )


def _fail(message: str) -> int:
    print(f"PROOF RESULT=FAIL {message}")
    return 1


def _build_env(root: Path) -> dict[str, str]:
    appdata = root / "appdata"
    localappdata = root / "localappdata"
    kb = root / "kb"
    appdata.mkdir(parents=True, exist_ok=True)
    localappdata.mkdir(parents=True, exist_ok=True)
    kb.mkdir(parents=True, exist_ok=True)

    env = {
        key: value
        for key, value in os.environ.items()
        if not key.upper().startswith("CORTEX_")
    }
    env.update(
        {
            "APPDATA": str(appdata),
            "LOCALAPPDATA": str(localappdata),
            "XDG_DATA_HOME": str(localappdata),
            ENDPOINT_SUFFIX_ENV: f"proof_{uuid.uuid4().hex[:10]}",
        }
    )
    cfg = user_config_path(env)
    cfg.parent.mkdir(parents=True, exist_ok=True)
    cfg.write_text(
        f'schema_version = 1\nkb_path = {json.dumps(str(kb))}\n\n[server]\nmode = "shared"\n',
        encoding="utf-8",
    )
    return env


def _start_daemon_thread(
    env: dict[str, str],
    cancel_seen: threading.Event,
    warm_up_gate: threading.Event,
) -> tuple[DaemonRuntime, threading.Thread, list[int | str]]:
    paths = DaemonPaths.from_environ(env)
    token = write_token(paths)
    runtime = DaemonRuntime(
        environ=env,
        address=daemon_address(env),
        token=token,
        idle_timeout_seconds=0,
        config_path=user_config_path(env),
    )

    def deterministic_search(**kwargs: Any) -> dict[str, Any]:
        query = str(kwargs["query"])
        if query == "__slow_cancel__":
            time.sleep(2.5)
            cancel_seen.set()
            return {
                "contract_version": CONTRACT_VERSION,
                "operation": "search",
                "status": "succeeded",
                "mode": "vector-only",
                "degraded": False,
                "results": [],
            }
        hit = present_hit(
            {
                "id": "pipe-unicode",
                "text": "Reponse equipe Tokyo",
                "metadata": {
                    "path": "equipe/document.md",
                    "section": kwargs.get("section") or "docs",
                    "source_kind": kwargs.get("source_kind") or "doc",
                    "canonical_uri": "https://example.test/wiki/pipe",
                },
            },
            None,
        )
        return {
            "contract_version": CONTRACT_VERSION,
            "operation": "search",
            "status": "succeeded",
            "mode": "hybrid",
            "degraded": False,
            "results": [hit],
        }

    runtime._server = object()  # type: ignore[assignment]
    runtime._desktop_search = deterministic_search
    runtime._ready.set()
    # The model "loads" until the proof releases it, so the reply says the service is not ready.
    runtime._warm_up = lambda: warm_up_gate.wait(timeout=WARM_UP_LIMIT_SECONDS)

    def _no_prepare(_self: DaemonRuntime) -> Any:
        return runtime._server

    DaemonRuntime._prepare = _no_prepare  # type: ignore[method-assign]

    started = threading.Event()
    result_holder: list[int | str] = []

    def runner() -> None:
        async def run_loop() -> int:
            task = asyncio.create_task(runtime.main())
            started.set()
            return await task

        try:
            result_holder.append(asyncio.run(run_loop()))
        except Exception as exc:  # noqa: BLE001 -- surfaced by main diagnostic.
            result_holder.append(f"EXC:{type(exc).__name__}:{exc}")
            started.set()

    thread = threading.Thread(target=runner, daemon=True)
    thread.start()
    started.wait(timeout=10.0)
    return runtime, thread, result_holder


def main() -> int:
    if not PROBE.is_file():
        return _fail(f"missing probe {PROBE}")

    with tempfile.TemporaryDirectory(prefix="cortex-daemon-pipe-proof-") as directory:
        root = Path(directory)
        env = _build_env(root)

        # 1. Differential environment_fingerprint parity with accented + mixed-case Windows vars.
        tricky_env = {
            **env,
            "LOCALAPPDATA": str(root / "Équipe&+<>'🔒"),
            "cortex_MixEd": 'v1\t"quote"',
        }
        # Python's os.environ uppercases keys on Windows; pass mixed-case to C# to verify
        # PEB key normalization matches Python os.environ's uppercase keys.
        expected_fp = environment_fingerprint(
            {key.upper(): value for key, value in tricky_env.items()}
        )
        fp_proc = subprocess.run(
            [str(PROBE), "daemon-fingerprint"],
            env=tricky_env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=30,
            check=False,
        )
        if fp_proc.returncode != 0 or fp_proc.stdout.strip() != expected_fp:
            return _fail(
                f"environment_fingerprint mismatch: py={expected_fp!r}, cs={fp_proc.stdout.strip()!r}"
            )
        print("PASS daemon environment_fingerprint parity")

        cancel_seen = threading.Event()
        warm_up_gate = threading.Event()
        runtime, thread, result_holder = _start_daemon_thread(env, cancel_seen, warm_up_gate)
        try:
            # 2. Wait for C# daemon-status handshake to succeed.
            status_payload: dict[str, Any] | None = None
            last_diag = ""
            deadline = time.monotonic() + 15.0
            while time.monotonic() < deadline:
                status_proc = subprocess.run(
                    [str(PROBE), "daemon-status"],
                    env=env,
                    capture_output=True,
                    text=True,
                    encoding="utf-8",
                    timeout=10,
                    check=False,
                )
                if status_proc.returncode == 0 and status_proc.stdout.strip():
                    status_payload = json.loads(status_proc.stdout)
                    break
                last_diag = (
                    f"rc={status_proc.returncode} err={status_proc.stderr.strip()} "
                    f"thread_alive={thread.is_alive()} daemon_res={result_holder}"
                )
                time.sleep(0.05)
            if status_payload is None:
                return _fail(
                    f"C# client could not connect to Python daemon status pipe ({last_diag})"
                )
            assert status_payload["Protocol"] == PROTOCOL_VERSION
            assert status_payload["EnvironmentFingerprint"] == runtime.environment
            assert status_payload["Pid"] == os.getpid()
            print("PASS daemon pipe status opening exchange")

            # 3. Bad token is rejected before any search message.
            bad_proc = subprocess.run(
                [str(PROBE), "daemon-bad-token"],
                env=env,
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=10,
                check=True,
            )
            bad_result = json.loads(bad_proc.stdout)
            if bad_result["Connected"] is not True or bad_result["Accepted"] is not False:
                return _fail(f"expected bad token rejection, got {bad_result}")
            if bad_result["RejectionReason"] != REJECT_TOKEN:
                return _fail(f"expected reason {REJECT_TOKEN!r}, got {bad_result['RejectionReason']!r}")
            print("PASS daemon rejects bad token from C#")

            # 4. A service that still loads receives no search.
            early_proc = _search(env)
            if early_proc.returncode == 0 or "ProcessRunner should not be invoked" not in early_proc.stderr:
                return _fail(f"a service that is not ready was searched: {early_proc.stdout}")
            print("PASS daemon not ready is left to the command")
            warm_up_gate.set()
            deadline = time.monotonic() + 15.0
            while not runtime._warmed and time.monotonic() < deadline:
                time.sleep(0.05)
            if not runtime._warmed:
                return _fail("daemon never became ready")

            # 5. Search over Named Pipe returns exact desktop SearchResponse without ProcessRunner.
            search_proc = _search(env)
            if search_proc.returncode != 0:
                return _fail(f"daemon search failed: {search_proc.stderr.strip()}")
            search_result = json.loads(search_proc.stdout)
            if search_result["contract_version"] != CONTRACT_VERSION or search_result["mode"] != "hybrid":
                return _fail(f"unexpected daemon search payload: {search_result}")
            if len(search_result["results"]) != 1 or search_result["results"][0]["id"] != "pipe-unicode":
                return _fail(f"unexpected search hits: {search_result}")
            print("PASS daemon desktop/search validated by C# SearchClient")

            # 6. Another environment is served when it resolves the same settings, and only then.
            same_settings = {**env, "CORTEX_KB_PATH": str(root / "kb")}
            if environment_fingerprint(same_settings) == runtime.environment:
                return _fail("the two environments of the configuration proof are the same")
            matching = configuration_fingerprint(same_settings)
            if matching is None or matching != runtime.configuration:
                return _fail(f"expected equal settings: {matching!r} and {runtime.configuration!r}")
            matching_proc = _search(same_settings, matching)
            if matching_proc.returncode != 0:
                return _fail(f"same settings refused: {matching_proc.stderr.strip()}")
            (root / "other-kb").mkdir()
            other_settings = {**env, "CORTEX_KB_PATH": str(root / "other-kb")}
            other = configuration_fingerprint(other_settings)
            if other is None or other == runtime.configuration:
                return _fail(f"expected other settings, got {other!r}")
            other_proc = _search(other_settings, other)
            if other_proc.returncode == 0 or "ProcessRunner should not be invoked" not in other_proc.stderr:
                return _fail(f"other settings were served: {other_proc.stdout}")
            print("PASS daemon accepts the same settings and refuses other ones")

            # 7. Client cancellation fires OperationCanceledException promptly without waiting 2.5s.
            t0 = time.monotonic()
            cancel_proc = subprocess.run(
                [str(PROBE), "daemon-cancel", "__slow_cancel__", "150"],
                env=env,
                capture_output=True,
                text=True,
                encoding="utf-8",
                timeout=15,
                check=True,
            )
            elapsed = time.monotonic() - t0
            if cancel_proc.stdout.strip() != "CANCELLED" or elapsed > 2.0:
                return _fail(f"cancellation took too long or failed: out={cancel_proc.stdout!r} elapsed={elapsed:.2f}s")
            print("PASS daemon search cancellation")
        finally:
            warm_up_gate.set()
            runtime.request_drain("proof_done")
            thread.join(timeout=10.0)

        # 8. Stopped daemon falls back transparently to ProcessRunner.
        paths = DaemonPaths.from_environ(env)
        if paths.token.exists():
            paths.token.unlink()
        fallback_fixture = root / "fallback.json"
        fallback_fixture.write_text(
            json.dumps(
                {
                    "contract_version": CONTRACT_VERSION,
                    "operation": "search",
                    "status": "succeeded",
                    "mode": "vector-only",
                    "degraded": False,
                    "results": [],
                }
            ),
            encoding="utf-8",
        )
        fb_proc = subprocess.run(
            [str(PROBE), "daemon-fallback", "fallback", str(fallback_fixture)],
            env=env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            timeout=10,
            check=True,
        )
        fb_result = json.loads(fb_proc.stdout)
        if fb_result["mode"] != "vector-only":
            return _fail(f"unexpected fallback result: {fb_result}")
        print("PASS daemon stopped fallback to ProcessRunner")

    print("PROOF RESULT=PASS")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
