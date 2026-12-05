// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class CortexDoctorClientTests
{
    private const string CliPath = @"C:\Cortex\cortex.exe";
    private static readonly string[] DoctorArguments = ["doctor", "--json"];
    private static readonly string[] RegisterArguments = ["register", "--yes", "--clients", "all", "--json"];
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task RunDoctorAcceptsExitZeroAndOneAndMinimumTimeout()
    {
        const string Json = """
            {
              "schema_version": 1,
              "tool": "cortex doctor",
              "version": "2026.1202.1",
              "read_only": true,
              "generated_at_utc": "2026-12-03T12:00:00+00:00",
              "summary": {
                "counts": { "OK": 2, "WARN": 0, "FAIL": 1, "SKIP": 1, "UNKNOWN": 0, "INFO": 0 },
                "failures": 1,
                "exit_code": 1
              },
              "sections": [
                {
                  "id": "clients",
                  "title": "Client layers",
                  "checks": [
                    { "id": "client.claude-desktop.binary", "status": "OK", "message": "present" },
                    { "id": "client.claude-desktop.entry", "status": "OK", "message": "present" },
                    { "id": "client.claude-desktop.paths", "status": "OK", "message": "valid" },
                    { "id": "client.vscode.binary", "status": "OK", "message": "present" },
                    { "id": "client.vscode.entry", "status": "FAIL", "message": "missing" },
                    { "id": "client.vscode.paths", "status": "SKIP", "message": "missing" },
                    { "id": "client.cursor.binary", "status": "SKIP", "message": "absent" },
                    { "id": "client.cursor.entry", "status": "SKIP", "message": "absent" },
                    { "id": "client.cursor.paths", "status": "SKIP", "message": "absent" }
                  ]
                },
                {
                  "id": "operations",
                  "title": "Write lock and recent errors",
                  "checks": [
                    { "id": "write_lock.state", "status": "WARN", "message": "Held by pid 42" }
                  ]
                },
                {
                  "id": "index",
                  "title": "Index and freshness",
                  "checks": [
                    { "id": "lexical.index", "status": "FAIL", "message": "Out of sync" }
                  ]
                },
                {
                  "id": "mcp",
                  "title": "MCP handshake",
                  "checks": [
                    { "id": "mcp.handshake", "status": "FAIL", "message": "Handshake timed out" }
                  ]
                }
              ]
            }
            """;

        StubProcessRunner runner = new(ProcessRunResult.Completed(1, Json, string.Empty));
        DoctorReport report = await new CortexDoctorClient(runner).RunDoctorAsync(CliPath, ShortTimeout);

        Assert.AreEqual(1, report.SchemaVersion);
        Assert.AreEqual(1, report.Summary.Failures);
        Assert.AreEqual(1, report.ConnectedClientCount);
        Assert.IsNotNull(runner.LastRequest);
        CollectionAssert.AreEqual(DoctorArguments, runner.LastRequest.Arguments.ToArray());
        Assert.IsGreaterThanOrEqualTo(TimeSpan.FromSeconds(30), runner.LastRequest.Timeout);
        Assert.AreEqual(AppConstants.MaxDoctorOutputCharacters, runner.LastRequest.MaxOutputCharacters);
        Assert.IsGreaterThan(AppConstants.MaxProcessOutputCharacters, runner.LastRequest.MaxOutputCharacters);

        IReadOnlyList<AiClientHealthItem> clients = report.GetAiClients();
        Assert.HasCount(3, clients);
        Assert.AreEqual(AiClientHealthState.Connected, clients[0].State);
        Assert.AreEqual("Claude Desktop", clients[0].DisplayName);
        Assert.AreEqual(AiClientHealthState.NeedsRepair, clients[1].State);
        Assert.AreEqual("VS Code", clients[1].DisplayName);
        Assert.AreEqual(AiClientHealthState.NotInstalled, clients[2].State);

        IReadOnlyList<string> tips = report.GetRemediationTips();
        Assert.HasCount(4, tips);

        string supportText = report.RenderSupportText();
        Assert.Contains("Cortex Doctor v2026.1202.1", supportText, StringComparison.Ordinal);
        Assert.Contains("[FAIL] lexical.index: Out of sync", supportText, StringComparison.Ordinal);
        Assert.Contains("Exit code: 1", supportText, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RegisterAllClientsParsesMixedSuccessAndFailureOnExitOne()
    {
        const string Json = """
            {
              "schema_version": 1,
              "action": "register",
              "all_successful": false,
              "registered_count": 1,
              "failed_count": 1,
              "skipped_count": 1,
              "clients": [
                { "name": "claude-desktop", "status": "OK", "message": "updated", "successful": true },
                { "name": "vscode", "status": "FAIL", "message": "locked", "successful": false },
                { "name": "cursor", "status": "SKIP", "message": "not installed", "successful": true }
              ]
            }
            """;

        StubProcessRunner runner = new(ProcessRunResult.Completed(1, Json, string.Empty));
        ClientRegistrationReport report = await new CortexDoctorClient(runner)
            .RegisterAllClientsAsync(CliPath, TimeSpan.FromSeconds(30));

        Assert.IsFalse(report.AllSuccessful);
        Assert.AreEqual(1, report.RegisteredCount);
        Assert.AreEqual(1, report.FailedCount);
        Assert.AreEqual(1, report.SkippedCount);
        Assert.HasCount(3, report.Clients);
        Assert.AreEqual("Claude Desktop", report.Clients[0].DisplayName);
        Assert.IsNotNull(runner.LastRequest);
        CollectionAssert.AreEqual(RegisterArguments, runner.LastRequest.Arguments.ToArray());
        Assert.AreEqual(AppConstants.MaxProcessOutputCharacters, runner.LastRequest.MaxOutputCharacters);
    }

    [TestMethod]
    public async Task RunDoctorRefusesUnexpectedExitCodesAndMalformedJson()
    {
        StubProcessRunner exitTwoRunner = new(ProcessRunResult.Completed(2, "{}", "bad args"));
        await Assert.ThrowsExactlyAsync<CortexCliContractException>(() =>
            new CortexDoctorClient(exitTwoRunner).RunDoctorAsync(CliPath, ShortTimeout));

        StubProcessRunner malformedRunner = new(ProcessRunResult.Completed(0, "{broken", string.Empty));
        await Assert.ThrowsExactlyAsync<CortexCliContractException>(() =>
            new CortexDoctorClient(malformedRunner).RunDoctorAsync(CliPath, ShortTimeout));
    }
}
