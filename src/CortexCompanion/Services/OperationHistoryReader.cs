// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text.Json;
using CortexCompanion.Constants;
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

    private const string DownloadFailurePrefix = "SyncExit";
    private const string IndexKindPrefix = "Index";
    private const string UnreadPagesCode = "partial_failure";
    private const string IndexFailurePrefix = "IndexExit";
    private const string IndexCancelledKind = "IndexCancelled";
    private const string IndexActiveKind = "IndexAlreadyActive";
    private const string IndexLockedKind = "IndexLocked";

    private sealed record ReportEvidence(
        HistoryOutcome? Outcome,
        HistoryCounts? Counts,
        int? ErrorCount,
        IReadOnlyList<HistoryProblem> Problems)
    {
        public static ReportEvidence None { get; } = new(null, null, null, []);
    }

    private sealed record RunEvidence(
        DateTimeOffset StartedAt,
        DateTimeOffset? CompletedAt,
        SyncRunKind Kind,
        HistoryOutcome Outcome,
        ReportEvidence Report,
        int? ExitCode,
        string? LaunchError,
        bool IndexUsable)
    {
        public int? PagesNotRead { get; init; }
    }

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
                runs[id] = (Unreadable(id, HistoryKind.Unknown, exception), null);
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
                entries.Add(Unreadable(Path.GetFileName(directory), HistoryKind.Automatic, exception));
            }
        }

        entries.AddRange(runs.Where(run => !reported.Contains(run.Key)).Select(run => run.Value.Entry));
        return entries.OrderByDescending(entry => entry.StartedAt).ToArray();
    }

    /// <summary>Reads the newest documents run started by Companion, or null without a readable one.</summary>
    public async Task<OperationHistoryEntry?> ReadNewestDocumentsRunAsync(CancellationToken cancellationToken)
    {
        foreach (string directory in EnumerateRuns(paths.SyncRunsDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                RunEvidence evidence = await ReadRunAsync(directory, cancellationToken);
                if (evidence.Kind == SyncRunKind.LocalDocuments)
                {
                    return Describe(Path.GetFileName(directory), evidence);
                }
            }
            catch (Exception exception) when (IsUnreadable(exception))
            {
                FileLogger.Error("A retained documents run could not be read", exception);
            }
        }

        return null;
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

    private static OperationHistoryEntry Unreadable(string id, HistoryKind kind, Exception exception)
    {
        FileLogger.Error("A retained operation could not be read", exception);
        return new(id, null, kind, HistoryOutcome.Unreadable);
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
            success ? HistoryOutcome.Succeeded :
            result.ExitCode == AppConstants.CliExitLocked ? HistoryOutcome.Locked : HistoryOutcome.Failed;
        string output = await ReadTextAsync(directory, SyncRunPersistence.StandardOutputFileName, token);
        ReportEvidence report = result is { Cancelled: false }
            ? ReadReport(output, success, result.LaunchError is null ? result.ExitCode : null, state.RunId)
            : ReportEvidence.None;
        bool usable = result is { LaunchError: null, Cancelled: false } &&
            (success || SyncReportOutcome.TryReadUsable(output, result.ExitCode, out _));
        outcome = report.Outcome ?? outcome;
        int? pagesNotRead = null;
        if (state.RunKind == SyncRunKind.Confluence && result is { LaunchError: null, Cancelled: false })
        {
            // Older downloads ended like this when nothing was due.
            if (ConfluenceCliClient.MapExitCode(result.ExitCode) == CortexExitCode.NotDue)
            {
                outcome = HistoryOutcome.Succeeded;
            }
            else if (result.ExitCode == AppConstants.CliExitSuccess)
            {
                pagesNotRead = ReadPagesNotRead(output);
                outcome = pagesNotRead is null ? outcome : HistoryOutcome.Partial;
            }
        }

        return new(
            state.WorkerStartedAt,
            result?.CompletedAt,
            state.RunKind,
            outcome,
            report,
            result?.ExitCode,
            result?.LaunchError,
            usable)
        {
            PagesNotRead = pagesNotRead,
        };
    }

    private static OperationHistoryEntry Describe(string id, RunEvidence run)
    {
        bool failed = run.Outcome is HistoryOutcome.Failed or HistoryOutcome.Partial;
        bool confluence = run.Kind == SyncRunKind.Confluence;
        return new(id, run.StartedAt, confluence ? HistoryKind.Confluence : HistoryKind.Documents, run.Outcome)
        {
            CompletedAt = run.CompletedAt,
            Counts = run.Report.Counts,
            ErrorCount = run.Report.ErrorCount,
            Problems = run.Report.Problems,
            PagesNotRead = run.PagesNotRead,
            // A download that ended well has no failure to explain, only its unread pages.
            DownloadExitCode = failed && confluence && run.PagesNotRead is null ? run.ExitCode : null,
            DocumentsExitCode = failed && !confluence ? run.ExitCode : null,
            LaunchError = run.LaunchError,
        };
    }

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
        HistoryOutcome outcome = result switch
        {
            null => HistoryOutcome.Unconfirmed,
            { FailureKind: IndexCancelledKind } => HistoryOutcome.Cancelled,
            { FailureKind: IndexActiveKind or IndexLockedKind } => HistoryOutcome.Skipped,
            // An older run that ended like this had nothing new to download.
            { ExitCode: ExitSkipped } => result.FailureKind is null && state.IndexRunId is null
                ? HistoryOutcome.Succeeded
                : HistoryOutcome.Skipped,
            _ => success ? HistoryOutcome.Succeeded : HistoryOutcome.Failed,
        };
        ReportEvidence report = ReportEvidence.None;
        if (state.IndexRunId is null)
        {
            // An older run, or one that never started indexing: its Confluence report is all there is.
            if (result is not null)
            {
                report = ReadReport(
                    await ReadTextAsync(directory, ScheduledRunPersistence.SyncStandardOutputFileName, token),
                    success,
                    result.ExitCode,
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
                        // A failed download stays a failure, even when indexing was refused.
                        run.Evidence.Outcome == HistoryOutcome.Locked &&
                        result.FailureKind?.StartsWith(IndexKindPrefix, StringComparison.Ordinal) == true
                            ? HistoryOutcome.Locked
                            : HistoryOutcome.Failed;
                }
            }
        }

        // After a failed download the record of the pages speaks of an older one.
        bool downloaded = result?.FailureKind is not { } failureKind ||
            failureKind.StartsWith(IndexKindPrefix, StringComparison.Ordinal);
        int? pagesNotRead = null;
        if (outcome == HistoryOutcome.Succeeded || outcome == HistoryOutcome.Partial && downloaded)
        {
            pagesNotRead = ReadPagesNotRead(await ReadDownloadOutputAsync(directory, token));
            outcome = pagesNotRead is null ? outcome : HistoryOutcome.Partial;
        }

        bool failed = outcome is HistoryOutcome.Failed or HistoryOutcome.Partial;
        string? kind = failed ? result?.FailureKind : null;
        int? download = ExitCodeOf(kind, DownloadFailurePrefix);
        int? documents = ExitCodeOf(kind, IndexFailurePrefix);
        return new(id, state.StartedAt, HistoryKind.Automatic, outcome)
        {
            CompletedAt = result?.CompletedAt,
            Counts = report.Counts,
            ErrorCount = report.ErrorCount,
            Problems = report.Problems,
            PagesNotRead = pagesNotRead,
            DownloadExitCode = download,
            DocumentsExitCode = documents,
            FailureKind = result?.FailureKind,
            HasOtherFailure = kind is not null && download is null && documents is null,
        };
    }

    private static int? ExitCodeOf(string? failureKind, string prefix) =>
        failureKind?.StartsWith(prefix, StringComparison.Ordinal) == true &&
        int.TryParse(failureKind.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int code)
            ? code
            : null;

    // The pages are a detail of a run that ended well: an output that cannot be read must not hide the run.
    private static async Task<string> ReadDownloadOutputAsync(string directory, CancellationToken token)
    {
        try
        {
            return await ReadTextAsync(directory, ScheduledRunPersistence.SyncStandardOutputFileName, token);
        }
        catch (Exception exception) when (IsUnreadable(exception))
        {
            FileLogger.Error("The output of a scheduled download could not be read", exception);
            return string.Empty;
        }
    }

    /// <summary>
    /// Reads how many pages a published download could not read, null when its output does not say so.
    /// The download prints the result of its attempt, which is not a versioned sync report.
    /// </summary>
    private static int? ReadPagesNotRead(string output)
    {
        using JsonDocument? document = SyncReportOutcome.TryParse(output);
        return document is not null && document.RootElement.ValueKind == JsonValueKind.Object &&
            document.RootElement.TryGetProperty("health", out JsonElement health) &&
            health.ValueKind == JsonValueKind.Object &&
            health.TryGetProperty("error_code", out JsonElement code) &&
            code.ValueKind == JsonValueKind.String && code.GetString() == UnreadPagesCode &&
            health.TryGetProperty("counts", out JsonElement counts) && counts.ValueKind == JsonValueKind.Object &&
            counts.TryGetProperty("failed", out JsonElement failed) && failed.ValueKind == JsonValueKind.Number &&
            failed.TryGetInt32(out int pages) && pages >= 0
                ? pages
                : null;
    }

    private static ReportEvidence ReadReport(string output, bool success, int? exitCode, string id)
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
        (HistoryCounts? counts, int? errors) = ReadCounts(report, id);

        // The rule of Synchronization, Home and the schedule: a partial run that did not leave
        // a usable search failed.
        if (outcome == HistoryOutcome.Partial && !SyncReportOutcome.TryReadUsable(output, exitCode, out _))
        {
            outcome = HistoryOutcome.Failed;
        }

        HistoryProblem[] problems = [.. report.GetProperty("errors").EnumerateArray().Select(error => new HistoryProblem(
            error.GetProperty("path").GetString(),
            error.GetProperty("code").GetString() ?? string.Empty,
            error.GetProperty("phase").GetString()))];
        return new(outcome, counts, errors, problems);
    }

    /// <summary>
    /// Reads the five counters, none of them when the report lacks one.
    /// A report written by an older Cortex may omit a counter; that must not hide the run
    /// behind an unreadable entry, because its status and errors are still trustworthy.
    /// </summary>
    private static (HistoryCounts? Counts, int? Errors) ReadCounts(JsonElement report, string id)
    {
        if (!report.TryGetProperty("counters", out JsonElement counts) || counts.ValueKind != JsonValueKind.Object)
        {
            FileLogger.Warn($"Run {id} carries no counters block; listed without counters");
            return (null, null);
        }
        int? published = Counter(counts, "published_files");
        int? removed = Counter(counts, "removed_files");
        int? skipped = Counter(counts, "skipped_files");
        int? empty = Counter(counts, "empty_files");
        int? errors = Counter(counts, "errors");
        if (published is null || removed is null || skipped is null || empty is null || errors is null)
        {
            FileLogger.Warn($"Run {id} carries an incomplete counters block; listed without counters");
            return (null, errors);
        }
        return (new(published.Value, removed.Value, skipped.Value, empty.Value, errors.Value), errors);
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

/// <summary>Names how one retained operation ended.</summary>
public enum HistoryOutcome
{
    /// <summary>The operation ended well.</summary>
    Succeeded,

    /// <summary>The operation ended, with something to check.</summary>
    Partial,

    /// <summary>The operation was refused because another one was running.</summary>
    Locked,

    /// <summary>The operation did not run to its end for a normal reason.</summary>
    Skipped,

    /// <summary>The operation was stopped.</summary>
    Cancelled,

    /// <summary>The operation has no result: it runs, or ended without one.</summary>
    Unconfirmed,

    /// <summary>The operation failed.</summary>
    Failed,

    /// <summary>The record cannot be read.</summary>
    Unreadable,
}

/// <summary>Names what one retained operation did.</summary>
public enum HistoryKind
{
    /// <summary>The documents were added to the search.</summary>
    Documents,

    /// <summary>Confluence pages were downloaded.</summary>
    Confluence,

    /// <summary>Windows started a download and an update of the documents.</summary>
    Automatic,

    /// <summary>The record cannot be read well enough to say.</summary>
    Unknown,
}

/// <summary>Holds the file counters of one documents report.</summary>
public sealed record HistoryCounts(int Published, int Removed, int Skipped, int Empty, int Errors);

/// <summary>Holds one problem of a documents report, as the report gives it.</summary>
public sealed record HistoryProblem(string? Path, string Code, string? Phase);

/// <summary>Contains only one operation's own durable observations.</summary>
public sealed record OperationHistoryEntry(string Id, DateTimeOffset? StartedAt, HistoryKind Kind, HistoryOutcome Outcome)
{
    /// <summary>Gets when the operation ended, when known.</summary>
    public DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Gets the file counters, null without a complete documents report.</summary>
    public HistoryCounts? Counts { get; init; }

    /// <summary>Gets the number of problems the report counted, which may exceed the listed ones.</summary>
    public int? ErrorCount { get; init; }

    /// <summary>Gets the problems listed by the documents report.</summary>
    public IReadOnlyList<HistoryProblem> Problems { get; init; } = [];

    /// <summary>Gets how many pages a download that ended well could not read, null when it read them all.</summary>
    public int? PagesNotRead { get; init; }

    /// <summary>Gets the exit code of a failed download.</summary>
    public int? DownloadExitCode { get; init; }

    /// <summary>Gets the exit code of a failed update of the documents.</summary>
    public int? DocumentsExitCode { get; init; }

    /// <summary>Gets the name of the launch failure of a run.</summary>
    public string? LaunchError { get; init; }

    /// <summary>Gets the failure name of an automatic update, for the technical details.</summary>
    public string? FailureKind { get; init; }

    /// <summary>Gets whether an automatic update failed outside its two steps.</summary>
    public bool HasOtherFailure { get; init; }
}
