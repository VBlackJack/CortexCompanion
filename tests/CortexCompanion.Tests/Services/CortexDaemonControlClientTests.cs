// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class CortexDaemonControlClientTests
{
    private const string CliPath = @"C:\Cortex\cortex.exe";
    private static readonly string[] StatusArguments = ["daemon", "status", "--json"];
    private static readonly string[] StopWaitArguments = ["daemon", "stop", "--wait", "--json"];
    private static readonly TimeSpan ConfiguredTimeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public async Task GetDaemonStatusProjectsRunningStoppedAndUnavailableStates()
    {
        const string RunningJson = """
            {
              "contract_version": 1,
              "operation": "daemon_status",
              "state": "running",
              "reason": null,
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test",
              "configured_mode": "shared",
              "protocol_version": 1,
              "pid": 4242,
              "product_version": "2026.1202.01",
              "started_at": "2026-12-03T12:00:00Z",
              "uptime_seconds": 12.5,
              "sessions": 2,
              "in_flight": 1,
              "sync_running": true,
              "draining": false,
              "idle_timeout_seconds": 0
            }
            """;
        StubProcessRunner runningRunner = new(ProcessRunResult.Completed(0, RunningJson, string.Empty));
        DaemonStatusReport running = await new CortexDaemonControlClient(runningRunner)
            .GetDaemonStatusAsync(CliPath, ConfiguredTimeout);

        Assert.AreEqual(DaemonStateKind.Running, running.State);
        Assert.AreEqual(4242, running.Pid);
        Assert.AreEqual(2, running.Sessions);
        Assert.AreEqual(1, running.InFlight);
        Assert.AreEqual(true, running.SyncRunning);
        Assert.AreEqual(0, running.IdleTimeoutSeconds);
        CollectionAssert.AreEqual(StatusArguments, runningRunner.LastRequest!.Arguments.ToArray());

        const string StoppedJson = """
            {
              "contract_version": 1,
              "operation": "daemon_status",
              "state": "stopped",
              "reason": null,
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test",
              "configured_mode": null,
              "protocol_version": 1,
              "pid": null,
              "product_version": null,
              "started_at": null,
              "uptime_seconds": null,
              "sessions": null,
              "in_flight": null,
              "sync_running": null,
              "draining": null,
              "idle_timeout_seconds": null
            }
            """;
        DaemonStatusReport stopped = await new CortexDaemonControlClient(
            new StubProcessRunner(ProcessRunResult.Completed(0, StoppedJson, string.Empty)))
            .GetDaemonStatusAsync(CliPath, ConfiguredTimeout);

        Assert.AreEqual(DaemonStateKind.Stopped, stopped.State);
        Assert.IsNull(stopped.Pid);

        const string UnavailableJson = """
            {
              "contract_version": 1,
              "operation": "daemon_status",
              "state": "unavailable",
              "reason": "endpoint_foreign",
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test",
              "configured_mode": "shared",
              "protocol_version": 1,
              "pid": null,
              "product_version": null,
              "started_at": null,
              "uptime_seconds": null,
              "sessions": null,
              "in_flight": null,
              "sync_running": null,
              "draining": null,
              "idle_timeout_seconds": null
            }
            """;
        DaemonStatusReport unavailable = await new CortexDaemonControlClient(
            new StubProcessRunner(ProcessRunResult.Completed(0, UnavailableJson, string.Empty)))
            .GetDaemonStatusAsync(CliPath, ConfiguredTimeout);

        Assert.AreEqual(DaemonStateKind.Unavailable, unavailable.State);
        Assert.AreEqual("endpoint_foreign", unavailable.Reason);
    }

    [TestMethod]
    public async Task StopDaemonSupportsWaitAndTimeoutOutcomes()
    {
        const string StoppedJson = """
            {
              "contract_version": 1,
              "operation": "daemon_stop",
              "outcome": "stopped",
              "reason": null,
              "waited": true,
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test"
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, StoppedJson, string.Empty));
        DaemonStopResult stopped = await new CortexDaemonControlClient(runner)
            .StopDaemonAsync(CliPath, wait: true, ConfiguredTimeout);

        Assert.AreEqual(DaemonStopOutcomeKind.Stopped, stopped.Outcome);
        Assert.IsTrue(stopped.Waited);
        CollectionAssert.AreEqual(StopWaitArguments, runner.LastRequest!.Arguments.ToArray());

        const string TimeoutJson = """
            {
              "contract_version": 1,
              "operation": "daemon_stop",
              "outcome": "timeout",
              "reason": "drain_timeout",
              "waited": true,
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test"
            }
            """;
        DaemonStopResult timeout = await new CortexDaemonControlClient(
            new StubProcessRunner(ProcessRunResult.Completed(1, TimeoutJson, string.Empty)))
            .StopDaemonAsync(CliPath, wait: true, ConfiguredTimeout);

        Assert.AreEqual(DaemonStopOutcomeKind.Timeout, timeout.Outcome);
        Assert.AreEqual("drain_timeout", timeout.Reason);
    }

    [TestMethod]
    public async Task StopDaemonRefusesMismatchedExitCodeOrWaitedFlag()
    {
        const string TimeoutJson = """
            {
              "contract_version": 1,
              "operation": "daemon_stop",
              "outcome": "timeout",
              "reason": "drain_timeout",
              "waited": true,
              "endpoint": "\\\\.\\pipe\\cortex-daemon-test"
            }
            """;
        CortexDaemonControlClient wrongExitClient = new(
            new StubProcessRunner(ProcessRunResult.Completed(0, TimeoutJson, string.Empty)));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => wrongExitClient.StopDaemonAsync(CliPath, wait: true, ConfiguredTimeout));

        CortexDaemonControlClient wrongWaitedClient = new(
            new StubProcessRunner(ProcessRunResult.Completed(1, TimeoutJson, string.Empty)));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => wrongWaitedClient.StopDaemonAsync(CliPath, wait: false, ConfiguredTimeout));
    }
}
