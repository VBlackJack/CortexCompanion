// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class CortexConfigClientServerModeTests
{
    private const string CliPath = @"C:\Cortex\cortex.exe";
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private static readonly string[] ServerArguments = ["config", "server", "--json"];
    private static readonly string[] SetServerModeArguments =
        ["config", "set-server-mode", "shared", "--json", "--expected-hash", HashA];
    private static readonly TimeSpan ConfiguredTimeout = TimeSpan.FromSeconds(60);

    [TestMethod]
    public async Task GetServerConfigProjectsValidPresentConfiguration()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "config_server",
              "status": "succeeded",
              "present": true,
              "content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "valid": true,
              "error": null,
              "values": {
                "mode": "shared",
                "idle_timeout_seconds": 300
              }
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        ServerConfigSnapshot snapshot = await new CortexConfigClient(runner)
            .GetServerConfigAsync(CliPath, ConfiguredTimeout);

        Assert.IsTrue(snapshot.Present);
        Assert.IsTrue(snapshot.IsValid);
        Assert.AreEqual(HashA, snapshot.ContentHash);
        Assert.AreEqual(new ServerConfigValues(ServerModeNames.Shared, 300), snapshot.Values);
        Assert.IsNull(snapshot.Error);
        Assert.IsNotNull(runner.LastRequest);
        CollectionAssert.AreEqual(ServerArguments, runner.LastRequest.Arguments.ToArray());
    }

    [TestMethod]
    public async Task GetServerConfigAcceptsAbsentFileWithDefaultValuesAndZeroIdleTimeout()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "config_server",
              "status": "succeeded",
              "present": false,
              "content_hash": null,
              "valid": true,
              "error": null,
              "values": {
                "mode": "per-client",
                "idle_timeout_seconds": 0
              }
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        ServerConfigSnapshot snapshot = await new CortexConfigClient(runner)
            .GetServerConfigAsync(CliPath, ConfiguredTimeout);

        Assert.IsFalse(snapshot.Present);
        Assert.IsTrue(snapshot.IsValid);
        Assert.IsNull(snapshot.ContentHash);
        Assert.AreEqual(new ServerConfigValues(ServerModeNames.PerClient, 0), snapshot.Values);
    }

    [TestMethod]
    public async Task GetServerConfigProjectsInvalidConfigurationError()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "config_server",
              "status": "succeeded",
              "present": true,
              "content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "valid": false,
              "error": {
                "code": "invalid_configuration",
                "phase": "validate",
                "path": null
              },
              "values": null
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        ServerConfigSnapshot snapshot = await new CortexConfigClient(runner)
            .GetServerConfigAsync(CliPath, ConfiguredTimeout);

        Assert.IsFalse(snapshot.IsValid);
        Assert.IsNull(snapshot.Values);
        Assert.AreEqual(new CortexCliError("invalid_configuration", "validate"), snapshot.Error);
    }

    [TestMethod]
    [DataRow("\"mode\": \"shared\"", "\"mode\": \"shared\", \"extra\": 1")]
    [DataRow("\"contract_version\": 1", "\"contract_version\": 2")]
    [DataRow("\"operation\": \"config_server\"", "\"operation\": \"config_get\"")]
    [DataRow("\"mode\": \"shared\"", "\"mode\": \"cluster\"")]
    [DataRow("\"idle_timeout_seconds\": 300", "\"idle_timeout_seconds\": -1")]
    public async Task GetServerConfigRefusesContractViolations(string original, string replacement)
    {
        const string BaseJson = """
            {
              "contract_version": 1,
              "operation": "config_server",
              "status": "succeeded",
              "present": true,
              "content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "valid": true,
              "error": null,
              "values": {
                "mode": "shared",
                "idle_timeout_seconds": 300
              }
            }
            """;
        CortexConfigClient client = new(new StubProcessRunner(
            ProcessRunResult.Completed(0, BaseJson.Replace(original, replacement, StringComparison.Ordinal), string.Empty)));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => client.GetServerConfigAsync(CliPath, ConfiguredTimeout));
    }

    [TestMethod]
    public async Task SetServerModeSendsCasArgumentsAndProjectsSuccess()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "config_set_server_mode",
              "status": "succeeded",
              "changed": true,
              "previous_content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "content_hash": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
              "backup_written": true,
              "restart_required": true,
              "error": null,
              "values": {
                "mode": "shared",
                "idle_timeout_seconds": 300
              }
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        ServerModeMutationResult result = await new CortexConfigClient(runner)
            .SetServerModeAsync(CliPath, ServerModeNames.Shared, HashA, ConfiguredTimeout);

        Assert.AreEqual(CortexConfigMutationStatus.Succeeded, result.Status);
        Assert.IsTrue(result.Changed);
        Assert.IsTrue(result.RestartRequired);
        Assert.AreEqual(HashB, result.ContentHash);
        Assert.AreEqual(ServerModeNames.Shared, result.Values?.Mode);
        Assert.IsNotNull(runner.LastRequest);
        CollectionAssert.AreEqual(
            SetServerModeArguments,
            runner.LastRequest.Arguments.ToArray());
    }

    [TestMethod]
    public async Task SetServerModeProjectsConflictAndLockedOutcomes()
    {
        const string ConflictJson = """
            {
              "contract_version": 1,
              "operation": "config_set_server_mode",
              "status": "conflict",
              "changed": false,
              "previous_content_hash": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
              "content_hash": "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb",
              "backup_written": false,
              "restart_required": false,
              "error": {
                "code": "hash_mismatch",
                "phase": "compare",
                "path": null
              },
              "values": {
                "mode": "per-client",
                "idle_timeout_seconds": 300
              }
            }
            """;
        ServerModeMutationResult conflict = await new CortexConfigClient(
            new StubProcessRunner(ProcessRunResult.Completed(AppConstants.CliExitConflict, ConflictJson, string.Empty)))
            .SetServerModeAsync(CliPath, ServerModeNames.Shared, HashA, ConfiguredTimeout);

        Assert.AreEqual(CortexConfigMutationStatus.Conflict, conflict.Status);
        Assert.IsFalse(conflict.Changed);
        Assert.AreEqual("hash_mismatch", conflict.Error?.Code);

        const string LockedJson = """
            {
              "contract_version": 1,
              "operation": "config_set_server_mode",
              "status": "locked",
              "changed": false,
              "previous_content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "content_hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "backup_written": false,
              "restart_required": false,
              "error": {
                "code": "locked",
                "phase": "lock",
                "path": null
              },
              "values": null
            }
            """;
        ServerModeMutationResult locked = await new CortexConfigClient(
            new StubProcessRunner(ProcessRunResult.Completed(AppConstants.CliExitLocked, LockedJson, string.Empty)))
            .SetServerModeAsync(CliPath, ServerModeNames.Shared, HashA, ConfiguredTimeout);

        Assert.AreEqual(CortexConfigMutationStatus.Locked, locked.Status);
        Assert.AreEqual("locked", locked.Error?.Code);
    }
}
