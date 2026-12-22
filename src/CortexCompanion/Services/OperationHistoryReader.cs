// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Reads retained worker evidence without reconstructing missing outcomes or following links.</summary>
public sealed class OperationHistoryReader(AppPaths paths)
{
    private const int ReadLimit = 100;
    private const long FileLimit = 1_048_576;

    // Exit code of a scheduled update that did not run to its end for a normal reason.
    private const int ExitSkipped = 3;

    private enum HistoryOutcome
    {
        Succeeded,
        Partial,
        Locked,
        Skipped,
        Cancelled,
        Unconfirmed,
        Failed,
    }

    private sealed record ReportEvidence(HistoryOutcome? Outcome, string Counters, string Details, string? Recommendation)
    {
        public static ReportEvidence None => new(null, UiStrings.HistoryNoCounters, string.Empty, null);
    }

    private sealed record RunEvidence(
        DateTimeOffset StartedAt,
        string Kind,
        HistoryOutcome Outcome,
        ReportEvidence Report,
        bool IndexUsable);

    /// <summary>Loads both worker stores so one corrupt record cannot hide the remaining records.</summary>
    /// <remarks>
    /// A scheduled update and the indexing run it started are one operation: the scheduled entry
    /// takes the report of that run, which is then not listed on its own.
    /// </remarks>
    public async Task<IReadOnlyList<OperationHistoryEntry>> ReadAsync(CancellationToken cancellationToken)
    {
        // An unreadable run keeps its entry but offers no evidence to a scheduled update.
        Dictionary<string, (OperationHistoryEntry Entry, RunEvidence? Evidence)> runs = new(StringComparer.Ordinal);
        foreach (string directory in EnumerateRuns(paths.SyncRunsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string id = Path.GetFileName(directory);
            try
            {
                RunEvidence evidence = await ReadRunAsync(directory, cancellationToken);
                runs[id] = (Describe(id, evidence), evidence);
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                runs[id] = (Unreadable(id, UiStrings.HistoryManual, exception), null);
            }
        }

        List<OperationHistoryEntry> entries = [];
        HashSet<string> reported = new(StringComparer.Ordinal);
        foreach (string directory in EnumerateRuns(paths.ScheduledRunsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                entries.Add(await ReadScheduledAsync(directory, runs, reported, cancellationToken));
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                entries.Add(Unreadable(Path.GetFileName(directory), UiStrings.HistoryScheduled, exception));
            }
        }

        entries.AddRange(runs.Where(run => !reported.Contains(run.Key)).Select(run => run.Value.Entry));
        return entries.OrderByDescending(entry => entry.StartedAt).ToArray();
    }

    private static IEnumerable<string> EnumerateRuns(string root)
    {
        if (!Directory.Exists(root)) { return []; }
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) { throw new IOException("History root is a link."); }
        return Directory.EnumerateDirectories(root)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Take(ReadLimit);
    }

    private static bool IsUnreadable(Exception exception) => exception is IOException or InvalidDataException or
        UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

    private static OperationHistoryEntry Unreadable(string id, string kind, Exception exception)
    {
        FileLogger.Error("A retained operation could not be read", exception);
        return new(id, null, kind, UiStrings.HistoryUnreadable, UiStrings.HistoryNoCounters, UiStrings.HistoryInspect,
            string.Empty, NavigationPage.LocalKnowledgeBase);
    }

    private static void RejectLinkedRun(string directory)
    {
        if (File.GetAttributes(directory).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new IOException("History directory is a link.");
        }
    }

    private static async Task<RunEvidence> ReadRunAsync(string directory, CancellationToken token)
    {
        RejectLinkedRun(directory);
        SyncWorkerState state = await ReadAsync<SyncWorkerState>(directory, SyncRunPersistence.WorkerStateFileName, token)
            ?? throw new InvalidDataException("Missing worker state.");
        if (state.RunId != Path.GetFileName(directory)) { throw new InvalidDataException("Mismatched worker identity."); }
        if (!Enum.IsDefined(state.RunKind)) { throw new InvalidDataException("Invalid worker kind."); }
        SyncWorkerResult? result = await ReadAsync<SyncWorkerResult>(directory, SyncRunPersistence.ResultFileName, token);
        bool success = result is { ExitCode: 0, LaunchError: null, Cancelled: false };
        HistoryOutcome outcome = result?.Cancelled == true ? HistoryOutcome.Cancelled :
            result is null ? HistoryOutcome.Unconfirmed :
            success ? HistoryOutcome.Succeeded : HistoryOutcome.Failed;
        string output = await ReadTextAsync(directory, SyncRunPersistence.StandardOutputFileName, token);
        ReportEvidence report = result is { Cancelled: false }
            ? ReadReport(output, success, state.RunId)
            : ReportEvidence.None;
        bool usable = result is { LaunchError: null, Cancelled: false } &&
            (success || SyncReportOutcome.TryReadUsable(output, result.ExitCode, out _));
        return new(
            state.WorkerStartedAt,
            state.RunKind == SyncRunKind.LocalDocuments ? UiStrings.HistoryLocal : UiStrings.HistoryConfluence,
            report.Outcome ?? outcome,
            report,
            usable);
    }

    private static OperationHistoryEntry Describe(string id, RunEvidence run) => new(
        id,
        run.StartedAt,
        run.Kind,
        DescribeOutcome(run.Outcome),
        run.Report.Counters,
        DescribeAction(run.Outcome, run.Report.Recommendation),
        run.Report.Details,
        NavigationPage.LocalKnowledgeBase);

    private static async Task<OperationHistoryEntry> ReadScheduledAsync(
        string directory,
        Dictionary<string, (OperationHistoryEntry Entry, RunEvidence? Evidence)> runs,
        HashSet<string> reported,
        CancellationToken token)
    {
        RejectLinkedRun(directory);
        string id = Path.GetFileName(directory);
        ScheduledRunState state = await ReadAsync<ScheduledRunState>(directory, ScheduledRunPersistence.StateFileName, token)
            ?? throw new InvalidDataException("Missing scheduled state.");
        if (state.RunId != id) { throw new InvalidDataException("Mismatched scheduled identity."); }
        ScheduledWorkerResult? result = await ReadAsync<ScheduledWorkerResult>(directory, ScheduledRunPersistence.ResultFileName, token);
        if (state.StartedAt == default || result?.CompletedAt == default(DateTimeOffset))
        {
            throw new InvalidDataException("Missing scheduled timestamp.");
        }

        bool success = result is { ExitCode: 0, FailureKind: null };
        HistoryOutcome outcome = result is null ? HistoryOutcome.Unconfirmed :
            result.ExitCode == ExitSkipped ? HistoryOutcome.Skipped :
            success ? HistoryOutcome.Succeeded : HistoryOutcome.Failed;
        ReportEvidence report = ReportEvidence.None;
        if (state.IndexRunId is null)
        {
            // An older run, or one that never started indexing: its Confluence report is all there is.
            if (result is not null)
            {
                report = ReadReport(
                    await ReadTextAsync(directory, ScheduledRunPersistence.SyncStandardOutputFileName, token),
                    success,
                    id);
                if (result.ExitCode != ExitSkipped) { outcome = report.Outcome ?? outcome; }
            }
        }
        else if (runs.TryGetValue(state.IndexRunId, out (OperationHistoryEntry Entry, RunEvidence? Evidence) run))
        {
            reported.Add(state.IndexRunId);
            if (run.Evidence is not null)
            {
                report = run.Evidence.Report;
                if (result is not null && result.ExitCode != ExitSkipped)
                {
                    outcome = success ? run.Evidence.Outcome :
                        result.ExitCode != AppConstants.CliExitError ? HistoryOutcome.Failed :
                        run.Evidence.IndexUsable ? HistoryOutcome.Partial :
                        run.Evidence.Outcome == HistoryOutcome.Locked ? HistoryOutcome.Locked : HistoryOutcome.Failed;
                }
            }
        }

        return new(id, state.StartedAt, UiStrings.HistoryScheduled, DescribeOutcome(outcome), report.Counters,
            DescribeAction(outcome, outcome == HistoryOutcome.Skipped ? null : report.Recommendation),
            report.Details, NavigationPage.ConfluenceScheduling);
    }

    private static ReportEvidence ReadReport(string output, bool success, string id)
    {
        if (!output.TrimStart().StartsWith('{')) { return ReportEvidence.None; }
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement report = document.RootElement;
        if (!report.TryGetProperty("contract_version", out JsonElement version) || version.GetInt32() != 1 ||
            !report.TryGetProperty("operation", out JsonElement operation) || operation.GetString() != "sync")
        {
            return ReportEvidence.None;
        }

        HistoryOutcome outcome = report.GetProperty("status").GetString() switch
        {
            "partial" => HistoryOutcome.Partial,
            "locked" => HistoryOutcome.Locked,
            "succeeded" => success ? HistoryOutcome.Succeeded : HistoryOutcome.Failed,
            "failed" => HistoryOutcome.Failed,
            _ => throw new InvalidDataException("Unsupported sync status."),
        };
        string counters = DescribeCounters(report, id);
        string details = string.Join(Environment.NewLine, report.GetProperty("errors").EnumerateArray().Select(error =>
            string.Join(" \u00b7 ", new[] { error.GetProperty("path").GetString(), error.GetProperty("code").GetString(),
                error.GetProperty("phase").GetString() }.Where(value => !string.IsNullOrWhiteSpace(value)))));
        if (report.GetProperty("errors_truncated").GetBoolean()) { details += Environment.NewLine + UiStrings.HistoryErrorsTruncated; }
        return new(outcome, counters, details, report.GetProperty("recommendation").GetString());
    }

    private static string DescribeOutcome(HistoryOutcome outcome) => outcome switch
    {
        HistoryOutcome.Succeeded => UiStrings.HistorySucceeded,
        HistoryOutcome.Partial => UiStrings.HistoryPartial,
        HistoryOutcome.Locked => UiStrings.HistoryLocked,
        HistoryOutcome.Skipped => UiStrings.HistorySkipped,
        HistoryOutcome.Cancelled => UiStrings.HistoryCancelled,
        HistoryOutcome.Unconfirmed => UiStrings.HistoryUnconfirmed,
        _ => UiStrings.HistoryFailed,
    };

    private static string DescribeAction(HistoryOutcome outcome, string? recommendation) => recommendation switch
    {
        "retry_sync" => UiStrings.HistoryRetry,
        "repair_lexical" => UiStrings.HistoryRepair,
        SyncReportOutcome.CheckSourcesRecommendation => UiStrings.HistoryCheckSources,
        SyncReportOutcome.FixConfigurationRecommendation => UiStrings.HistoryFixConfiguration,
        _ => outcome is HistoryOutcome.Succeeded or HistoryOutcome.Skipped
            ? UiStrings.HistoryNoAction
            : UiStrings.HistoryInspect,
    };

    /// <summary>
    /// Formats the five counters, or says they are unavailable when the report lacks one.
    /// A report written by an older Cortex may omit a counter; that must not hide the run
    /// behind an unreadable entry, because its status and errors are still trustworthy.
    /// </summary>
    private static string DescribeCounters(JsonElement report, string id)
    {
        if (!report.TryGetProperty("counters", out JsonElement counts) || counts.ValueKind != JsonValueKind.Object)
        {
            FileLogger.Warn($"Run {id} carries no counters block; listed without counters");
            return UiStrings.HistoryNoCounters;
        }
        int? published = Counter(counts, "published_files");
        int? removed = Counter(counts, "removed_files");
        int? skipped = Counter(counts, "skipped_files");
        int? empty = Counter(counts, "empty_files");
        int? errors = Counter(counts, "errors");
        if (published is null || removed is null || skipped is null || empty is null || errors is null)
        {
            FileLogger.Warn($"Run {id} carries an incomplete counters block; listed without counters");
            return UiStrings.HistoryNoCounters;
        }
        return UiStrings.FormatHistoryCounters(published.Value, removed.Value, skipped.Value, empty.Value, errors.Value);
    }

    /// <summary>Reads one counter, null when the report does not carry it.</summary>
    private static int? Counter(JsonElement counts, string name)
    {
        if (!counts.TryGetProperty(name, out JsonElement element)) { return null; }
        int value = element.GetInt32();
        return value >= 0 ? value : throw new InvalidDataException("A history counter is negative.");
    }

    private static async Task<T?> ReadAsync<T>(string directory, string name, CancellationToken token) where T : class
    {
        string text = await ReadTextAsync(directory, name, token);
        return string.IsNullOrEmpty(text) ? null : JsonSerializer.Deserialize<T>(text);
    }

    private static Task<string> ReadTextAsync(string directory, string name, CancellationToken token)
    {
        string path = Path.Combine(directory, name);
        FileInfo info = new(path);
        if (info.Exists && (info.Length > FileLimit || info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            throw new InvalidDataException("A history file exceeds its read boundary.");
        }
        return SyncRunPersistence.ReadTextAsync(path, token);
    }
}

/// <summary>Contains only one operation's own durable observations.</summary>
public sealed record OperationHistoryEntry(string Id, DateTimeOffset? StartedAt, string Kind, string Status,
    string Counters, string Action, string Details, NavigationPage Destination)
{
    /// <summary>Gets the accessible name of the action that opens the status page of this entry.</summary>
    public string OpenAccessibleName => UiStrings.FormatHistoryOpenAccessibleName(Kind, StartedText);

    /// <summary>Gets a local timestamp, explicitly unknown when evidence is corrupt.</summary>
    public string StartedText => StartedAt?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? UiStrings.ValueUnknown;
}
