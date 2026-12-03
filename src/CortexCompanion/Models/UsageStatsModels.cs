// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace CortexCompanion.Models;

/// <summary>Represents latency percentiles inside `cortex stats --json`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LatencySummaryContract
{
    /// <summary>Gets the 50th percentile latency in milliseconds, or null when empty.</summary>
    [JsonPropertyName("p50")]
    public required int? P50 { get; init; }

    /// <summary>Gets the 95th percentile latency in milliseconds, or null when empty.</summary>
    [JsonPropertyName("p95")]
    public required int? P95 { get; init; }

    /// <summary>Gets the maximum observed latency in milliseconds, or null when empty.</summary>
    [JsonPropertyName("max")]
    public required int? Max { get; init; }
}

/// <summary>Represents the reporting time window inside `cortex stats --json`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record WindowSummaryContract
{
    /// <summary>Gets the rolling look-back day count, or null for all-time reports.</summary>
    [JsonPropertyName("days")]
    public required int? Days { get; init; }

    /// <summary>Gets whether all recorded metrics were included without a cutoff.</summary>
    [JsonPropertyName("all_time")]
    public required bool AllTime { get; init; }

    /// <summary>Gets the UTC start bound, or null for all-time reports.</summary>
    [JsonPropertyName("from_utc")]
    public required string? FromUtc { get; init; }

    /// <summary>Gets the UTC evaluation timestamp.</summary>
    [JsonPropertyName("to_utc")]
    public required string ToUtc { get; init; }
}

/// <summary>Represents storage counters without filesystem path disclosure.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StorageSummaryContract
{
    /// <summary>Gets the metrics record schema version.</summary>
    [JsonPropertyName("schema_version")]
    public required int SchemaVersion { get; init; }

    /// <summary>Gets whether the local metrics log file exists.</summary>
    [JsonPropertyName("exists")]
    public required bool Exists { get; init; }

    /// <summary>Gets the metrics log size in bytes.</summary>
    [JsonPropertyName("bytes")]
    public required long Bytes { get; init; }

    /// <summary>Gets total valid records in the metrics file.</summary>
    [JsonPropertyName("records_total")]
    public required int RecordsTotal { get; init; }

    /// <summary>Gets records within the selected reporting window.</summary>
    [JsonPropertyName("records_in_window")]
    public required int RecordsInWindow { get; init; }

    /// <summary>Gets malformed lines skipped while reading local metrics.</summary>
    [JsonPropertyName("records_skipped_malformed")]
    public required int RecordsSkippedMalformed { get; init; }
}

/// <summary>Represents aggregated search counters inside `cortex stats --json`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SearchStatsContract
{
    /// <summary>Gets the total search count in the window.</summary>
    [JsonPropertyName("total")]
    public required int Total { get; init; }

    /// <summary>Gets the normalized searches-per-week rate.</summary>
    [JsonPropertyName("per_week")]
    public required double PerWeek { get; init; }

    /// <summary>Gets the count of searches that returned zero hits.</summary>
    [JsonPropertyName("zero_hit_count")]
    public required int ZeroHitCount { get; init; }

    /// <summary>Gets the fraction of searches returning zero hits, or null when total is zero.</summary>
    [JsonPropertyName("zero_hit_rate")]
    public required double? ZeroHitRate { get; init; }

    /// <summary>Gets the count of searches that fell back due to degraded retrieval.</summary>
    [JsonPropertyName("degraded_count")]
    public required int DegradedCount { get; init; }

    /// <summary>Gets the fraction of degraded searches, or null when total is zero.</summary>
    [JsonPropertyName("degraded_rate")]
    public required double? DegradedRate { get; init; }

    /// <summary>Gets the count of searches filtered by section.</summary>
    [JsonPropertyName("section_filtered_count")]
    public required int SectionFilteredCount { get; init; }

    /// <summary>Gets the count of searches filtered by source kind.</summary>
    [JsonPropertyName("source_filtered_count")]
    public required int SourceFilteredCount { get; init; }

    /// <summary>Gets average hits per search, or null when total is zero.</summary>
    [JsonPropertyName("avg_hits")]
    public required double? AverageHits { get; init; }

    /// <summary>Gets search latency summary in milliseconds.</summary>
    [JsonPropertyName("latency_ms")]
    public required LatencySummaryContract LatencyMs { get; init; }

    /// <summary>Gets search counts grouped by surface (`cli`, `mcp`, `companion`, `daemon`).</summary>
    [JsonPropertyName("by_surface")]
    public required IReadOnlyDictionary<string, int> BySurface { get; init; }

    /// <summary>Gets search counts grouped by retrieval mode.</summary>
    [JsonPropertyName("by_mode")]
    public required IReadOnlyDictionary<string, int> ByMode { get; init; }
}

/// <summary>Represents aggregated indexing sync counters inside `cortex stats --json`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SyncStatsContract
{
    /// <summary>Gets the total sync count in the window.</summary>
    [JsonPropertyName("total")]
    public required int Total { get; init; }

    /// <summary>Gets sync counts grouped by terminal status.</summary>
    [JsonPropertyName("by_status")]
    public required IReadOnlyDictionary<string, int> ByStatus { get; init; }

    /// <summary>Gets sync counts grouped by surface.</summary>
    [JsonPropertyName("by_surface")]
    public required IReadOnlyDictionary<string, int> BySurface { get; init; }

    /// <summary>Gets cumulative published file count in the window.</summary>
    [JsonPropertyName("published_files_total")]
    public required int PublishedFilesTotal { get; init; }

    /// <summary>Gets cumulative removed file count in the window.</summary>
    [JsonPropertyName("removed_files_total")]
    public required int RemovedFilesTotal { get; init; }

    /// <summary>Gets cumulative added chunk count in the window.</summary>
    [JsonPropertyName("added_chunks_total")]
    public required int AddedChunksTotal { get; init; }

    /// <summary>Gets cumulative error count across syncs in the window.</summary>
    [JsonPropertyName("error_total")]
    public required int ErrorTotal { get; init; }

    /// <summary>Gets sync latency summary in milliseconds.</summary>
    [JsonPropertyName("latency_ms")]
    public required LatencySummaryContract LatencyMs { get; init; }
}

/// <summary>Represents the strict `cortex stats --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StatsReportContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the invariant privacy guarantee identifier.</summary>
    [JsonPropertyName("privacy_guarantee")]
    public required string PrivacyGuarantee { get; init; }

    /// <summary>Gets the reporting window summary.</summary>
    [JsonPropertyName("window")]
    public required WindowSummaryContract Window { get; init; }

    /// <summary>Gets the local storage counters.</summary>
    [JsonPropertyName("storage")]
    public required StorageSummaryContract Storage { get; init; }

    /// <summary>Gets search metrics in the window.</summary>
    [JsonPropertyName("search")]
    public required SearchStatsContract Search { get; init; }

    /// <summary>Gets sync metrics in the window.</summary>
    [JsonPropertyName("sync")]
    public required SyncStatsContract Sync { get; init; }
}

/// <summary>Represents the strict `cortex stats --reset --yes --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record StatsResetContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets whether an existing metrics file was deleted.</summary>
    [JsonPropertyName("removed")]
    public required bool Removed { get; init; }
}

/// <summary>Represents the domain projection of `cortex stats --json`.</summary>
public sealed record UsageStatsReport(
    int? WindowDays,
    bool AllTime,
    bool StorageExists,
    long StorageBytes,
    int RecordsInWindow,
    int SearchTotal,
    double SearchPerWeek,
    int ZeroHitCount,
    double? ZeroHitRate,
    int DegradedCount,
    int? SearchLatencyP50Ms,
    int? SearchLatencyP95Ms,
    int SyncTotal,
    int SyncErrorTotal,
    IReadOnlyDictionary<string, int> SearchesByMode,
    IReadOnlyDictionary<string, int> SearchesBySurface);

/// <summary>Represents the domain projection of `cortex stats --reset --yes --json`.</summary>
public sealed record UsageStatsResetResult(bool Removed);

/// <summary>Identifies one selectable reporting window in the History statistics panel.</summary>
public sealed record StatsWindowOption(bool AllTime, int? Days, string DisplayName)
{
    /// <inheritdoc />
    public override string ToString() => DisplayName;
}
