// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

/// <summary>Covers the tolerant reader of `cortex status --json`.</summary>
[TestClass]
public sealed class CortexStatusClientTests
{
    private const string Report =
        """
        {"contract_version": 1, "operation": "status", "state": "STATE",
         "checked_at": "2026-12-22T18:04:05Z",
         "knowledge_base": {"path": "D:\\Docs", "exists": true, "origin": "config", "mode": "whole_folder", "sections": []},
         "index": {"present": true, "documents": null, "passages": 12},
         "last_update": null, "update_in_progress": false,
         "changes": {"complete": true, "added": 2, "modified": 3, "removed": 1, "samples": ["a.md"]},
         "confluence": null,
         "notices": [{"code": "a_notice_of_tomorrow", "detail": "x"}]EXTRA}
        """;

    [TestMethod]
    [DataRow("current", CortexIndexState.Current)]
    [DataRow("outdated", CortexIndexState.Outdated)]
    [DataRow("never", CortexIndexState.Never)]
    [DataRow("rebuild_required", CortexIndexState.RebuildRequired)]
    [DataRow("unknown", CortexIndexState.Unknown)]
    [DataRow("no_folder", CortexIndexState.NoFolder)]
    [DataRow("folder_missing", CortexIndexState.FolderMissing)]
    [DataRow("configuration_invalid", CortexIndexState.ConfigurationInvalid)]
    [DataRow("a_state_of_tomorrow", CortexIndexState.Unknown)]
    public async Task EachStateIsRead(string wire, CortexIndexState expected)
    {
        CortexStatusReading reading = await ReadAsync(ProcessRunResult.Completed(0, Json(wire), string.Empty));

        Assert.AreEqual(CortexStatusOutcome.Available, reading.Outcome);
        CortexStatusSnapshot snapshot = reading.Snapshot!;
        Assert.AreEqual(expected, snapshot.State);
        Assert.AreEqual(@"D:\Docs", snapshot.KnowledgeBasePath);
        Assert.IsNull(snapshot.Documents);
        Assert.AreEqual(12, snapshot.Passages);
        Assert.AreEqual(3, snapshot.Changes!.Modified);
        Assert.AreEqual(new DateTimeOffset(2026, 12, 22, 18, 4, 5, TimeSpan.Zero), snapshot.CheckedAt);
        Assert.AreEqual("a_notice_of_tomorrow", snapshot.Notices.Single().Code);
    }

    [TestMethod]
    public async Task AnAddedFieldIsAccepted()
    {
        string json = Json("current", ", \"a_field_of_tomorrow\": {\"a\": 1}");

        CortexStatusReading reading = await ReadAsync(ProcessRunResult.Completed(0, json, string.Empty));

        Assert.AreEqual(CortexStatusOutcome.Available, reading.Outcome);
    }

    [TestMethod]
    public async Task ExitSixWithAReportIsAvailable()
    {
        CortexStatusReading reading = await ReadAsync(
            ProcessRunResult.Completed(6, Json("configuration_invalid"), string.Empty));

        Assert.AreEqual(CortexStatusOutcome.Available, reading.Outcome);
    }

    [TestMethod]
    [DataRow(6, "")]
    [DataRow(2, "usage: cortex")]
    [DataRow(0, "{\"contract_version\": 2, \"state\": \"current\"}")]
    public async Task ACortexWithoutThisContractIsUnsupported(int exitCode, string output)
    {
        CortexStatusReading reading = await ReadAsync(ProcessRunResult.Completed(exitCode, output, "no"));

        Assert.AreEqual(CortexStatusOutcome.Unsupported, reading.Outcome);
        Assert.IsNull(reading.Snapshot);
    }

    [TestMethod]
    public async Task NoAnswerOrADamagedOneIsFailed()
    {
        ProcessRunResult[] results =
        [
            ProcessRunResult.Timeout(string.Empty, string.Empty),
            ProcessRunResult.FailedToLaunch("missing"),
            ProcessRunResult.Completed(0, "{\"contract_version\": 1, ", string.Empty),
            ProcessRunResult.Completed(0, string.Empty, string.Empty),
        ];

        foreach (ProcessRunResult result in results)
        {
            Assert.AreEqual(CortexStatusOutcome.Failed, (await ReadAsync(result)).Outcome);
        }
    }

    [TestMethod]
    public async Task TheCommandIsStatusAsJsonWithinTheGivenTime()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json("current"), string.Empty));

        await new CortexStatusClient(runner).GetAsync("cortex.exe", TimeSpan.FromSeconds(20));

        Assert.AreEqual("status --json", string.Join(' ', runner.LastRequest!.Arguments));
        Assert.AreEqual(TimeSpan.FromSeconds(20), runner.LastRequest.Timeout);
    }

    private static string Json(string state, string extra = "") =>
        Report.Replace("STATE", state, StringComparison.Ordinal).Replace("EXTRA", extra, StringComparison.Ordinal);

    private static Task<CortexStatusReading> ReadAsync(ProcessRunResult result) =>
        new CortexStatusClient(new StubProcessRunner(result)).GetAsync("cortex.exe", TimeSpan.FromSeconds(20));
}
