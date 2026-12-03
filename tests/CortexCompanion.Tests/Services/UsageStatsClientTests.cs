// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class UsageStatsClientTests
{
    private const string CliPath = @"C:\Cortex\cortex.exe";
    private static readonly string[] DaysArguments = ["stats", "--days", "30", "--json"];
    private static readonly string[] AllTimeArguments = ["stats", "--all", "--json"];
    private static readonly string[] ResetArguments = ["stats", "--reset", "--yes", "--json"];
    private static readonly TimeSpan ConfiguredTimeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public async Task GetStatsProjectsWindowedReportAndCommandArguments()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "stats",
              "privacy_guarantee": "local_only_no_content_no_pii",
              "window": {
                "days": 30,
                "all_time": false,
                "from_utc": "2026-11-03T12:00:00Z",
                "to_utc": "2026-12-03T12:00:00Z"
              },
              "storage": {
                "schema_version": 1,
                "exists": true,
                "bytes": 1024,
                "records_total": 5,
                "records_in_window": 4,
                "records_skipped_malformed": 0
              },
              "search": {
                "total": 3,
                "per_week": 0.7,
                "zero_hit_count": 1,
                "zero_hit_rate": 0.3333,
                "degraded_count": 0,
                "degraded_rate": 0.0,
                "section_filtered_count": 1,
                "source_filtered_count": 0,
                "avg_hits": 3.0,
                "latency_ms": { "p50": 25, "p95": 80, "max": 80 },
                "by_surface": { "companion": 2, "mcp": 1 },
                "by_mode": { "hybrid": 3 }
              },
              "sync": {
                "total": 1,
                "by_status": { "succeeded": 1 },
                "by_surface": { "cli": 1 },
                "published_files_total": 10,
                "removed_files_total": 0,
                "added_chunks_total": 40,
                "error_total": 0,
                "latency_ms": { "p50": 450, "p95": 450, "max": 450 }
              }
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        UsageStatsReport report = await new UsageStatsClient(runner)
            .GetStatsAsync(CliPath, 30, allTime: false, ConfiguredTimeout);

        Assert.AreEqual(30, report.WindowDays);
        Assert.IsFalse(report.AllTime);
        Assert.AreEqual(3, report.SearchTotal);
        Assert.AreEqual(1, report.ZeroHitCount);
        Assert.AreEqual(25, report.SearchLatencyP50Ms);
        Assert.AreEqual(80, report.SearchLatencyP95Ms);
        Assert.AreEqual(3, report.SearchesByMode["hybrid"]);
        Assert.IsNotNull(runner.LastRequest);
        CollectionAssert.AreEqual(DaysArguments, runner.LastRequest.Arguments.ToArray());
    }

    [TestMethod]
    public async Task GetStatsAllTimeUsesAllFlag()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "stats",
              "privacy_guarantee": "local_only_no_content_no_pii",
              "window": {
                "days": null,
                "all_time": true,
                "from_utc": null,
                "to_utc": "2026-12-03T12:00:00Z"
              },
              "storage": {
                "schema_version": 1,
                "exists": false,
                "bytes": 0,
                "records_total": 0,
                "records_in_window": 0,
                "records_skipped_malformed": 0
              },
              "search": {
                "total": 0,
                "per_week": 0.0,
                "zero_hit_count": 0,
                "zero_hit_rate": null,
                "degraded_count": 0,
                "degraded_rate": null,
                "section_filtered_count": 0,
                "source_filtered_count": 0,
                "avg_hits": null,
                "latency_ms": { "p50": null, "p95": null, "max": null },
                "by_surface": {},
                "by_mode": {}
              },
              "sync": {
                "total": 0,
                "by_status": {},
                "by_surface": {},
                "published_files_total": 0,
                "removed_files_total": 0,
                "added_chunks_total": 0,
                "error_total": 0,
                "latency_ms": { "p50": null, "p95": null, "max": null }
              }
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        UsageStatsReport report = await new UsageStatsClient(runner)
            .GetStatsAsync(CliPath, null, allTime: true, ConfiguredTimeout);

        Assert.IsTrue(report.AllTime);
        Assert.IsFalse(report.StorageExists);
        Assert.IsNull(report.SearchLatencyP50Ms);
        CollectionAssert.AreEqual(AllTimeArguments, runner.LastRequest!.Arguments.ToArray());
    }

    [TestMethod]
    public async Task NonzeroStderrExitThrowsContractExceptionWithoutJson()
    {
        UsageStatsClient client = new(new StubProcessRunner(
            ProcessRunResult.Completed(2, string.Empty, "Cortex stats blocked by active metrics lock.")));

        CortexCliContractException thrown = await Assert.ThrowsAsync<CortexCliContractException>(
            () => client.GetStatsAsync(CliPath, 30, allTime: false, ConfiguredTimeout));

        Assert.Contains("active metrics lock", thrown.Message, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task ResetStatsSendsYesAndProjectsRemovedFlag()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "stats_reset",
              "removed": true
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        UsageStatsResetResult result = await new UsageStatsClient(runner)
            .ResetStatsAsync(CliPath, ConfiguredTimeout);

        Assert.IsTrue(result.Removed);
        CollectionAssert.AreEqual(ResetArguments, runner.LastRequest!.Arguments.ToArray());
    }
}
