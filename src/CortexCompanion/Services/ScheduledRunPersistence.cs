// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Persists and retains only scheduled-worker runs below their isolated root.</summary>
public sealed class ScheduledRunPersistence
{
    internal const string StateFileName = "scheduled-run.json";
    internal const string ResultFileName = "result.json";
    internal const string SyncStandardOutputFileName = "sync.stdout.txt";
    internal const string SyncStandardErrorFileName = "sync.stderr.txt";
    // The leading part of a run identifier, which is when the run started.
    private const string RunIdTimeFormat = "yyyyMMdd'T'HHmmssfff'Z'";
    private const int RunIdTimeLength = 19;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly UTF8Encoding Utf8WithoutBom = new(false);
    private readonly string _runsRoot;

    /// <summary>Initializes persistence below one application-owned scheduled-runs root.</summary>
    public ScheduledRunPersistence(string runsRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runsRoot);
        _runsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(runsRoot));
    }

    /// <summary>Creates one unique direct child and durably records its start timestamp.</summary>
    public async Task<ScheduledRunHandle> CreateAsync()
    {
        Directory.CreateDirectory(_runsRoot);
        DateTimeOffset startedAt = DateTimeOffset.UtcNow;
        string runId = $"{startedAt.ToString(RunIdTimeFormat, CultureInfo.InvariantCulture)}-{Guid.NewGuid():N}";
        string runDirectory = ConfineDirectChild(runId);
        Directory.CreateDirectory(runDirectory);
        ScheduledRunState state = new(runId, startedAt);
        await WriteJsonAtomicAsync(Path.Combine(runDirectory, StateFileName), state);
        await PruneCompletedAsync(runDirectory);
        return new ScheduledRunHandle(runId, runDirectory, startedAt);
    }

    /// <summary>Durably links one scheduled run to the document indexing run it started.</summary>
    public Task RecordIndexRunAsync(ScheduledRunHandle handle, string indexRunId)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentException.ThrowIfNullOrWhiteSpace(indexRunId);
        return WriteJsonAtomicAsync(
            Path.Combine(ConfineDirectChild(handle.RunId), StateFileName),
            new ScheduledRunState(handle.RunId, handle.StartedAt, indexRunId));
    }

    /// <summary>Durably records the terminal worker result.</summary>
    public Task CompleteAsync(ScheduledRunHandle handle, ScheduledWorkerResult result)
    {
        ArgumentNullException.ThrowIfNull(handle);
        ArgumentNullException.ThrowIfNull(result);
        string expected = ConfineDirectChild(handle.RunId);
        if (!string.Equals(expected, Path.GetFullPath(handle.RunDirectory), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The scheduled run escaped the application-owned root.");
        }

        return WriteJsonAtomicAsync(Path.Combine(expected, ResultFileName), result);
    }

    /// <summary>Reads the newest worker-controlled start timestamp for the running-state fallback.</summary>
    public async Task<DateTimeOffset?> ReadLatestStartedAtAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_runsRoot))
        {
            return null;
        }

        foreach (string directory in Directory.EnumerateDirectories(_runsRoot)
                     .OrderByDescending(Path.GetFileName, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string statePath = Path.Combine(directory, StateFileName);
            if (!File.Exists(statePath))
            {
                continue;
            }

            try
            {
                await using FileStream stream = new(
                    statePath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    bufferSize: 4_096,
                    FileOptions.Asynchronous);
                ScheduledRunState? state = await JsonSerializer.DeserializeAsync<ScheduledRunState>(
                    stream,
                    JsonOptions,
                    cancellationToken);
                if (state is not null &&
                    string.Equals(state.RunId, Path.GetFileName(directory), StringComparison.Ordinal))
                {
                    return state.StartedAt;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                FileLogger.Error("Scheduled run start timestamp could not be read", exception);
            }
        }

        return null;
    }

    /// <summary>
    /// Reads the newest scheduled run with its result, or null when there is none or it cannot be
    /// read: an older run never speaks for the newest one.
    /// </summary>
    internal async Task<(ScheduledRunState State, ScheduledWorkerResult Result)?> ReadLatestCompletedAsync(
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_runsRoot))
        {
            return null;
        }

        string? directory = Directory.EnumerateDirectories(_runsRoot)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .FirstOrDefault();
        if (directory is null)
        {
            return null;
        }

        try
        {
            ScheduledRunState? state = await SyncRunPersistence.ReadJsonAsync<ScheduledRunState>(
                Path.Combine(directory, StateFileName),
                cancellationToken);
            ScheduledWorkerResult? result = await SyncRunPersistence.ReadJsonAsync<ScheduledWorkerResult>(
                Path.Combine(directory, ResultFileName),
                cancellationToken);
            return state is not null && result is not null &&
                string.Equals(state.RunId, Path.GetFileName(directory), StringComparison.Ordinal)
                    ? (state, result)
                    : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            FileLogger.Error("The latest scheduled run could not be read", exception);
            return null;
        }
    }

    private string ConfineDirectChild(string runId)
    {
        if (string.IsNullOrWhiteSpace(runId) ||
            runId.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
        {
            throw new InvalidOperationException("The scheduled run identifier is invalid.");
        }

        string candidate = Path.GetFullPath(Path.Combine(_runsRoot, runId));
        string prefix = _runsRoot + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Path.GetDirectoryName(candidate), _runsRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The scheduled run escaped the application-owned root.");
        }

        return candidate;
    }

    private async Task PruneCompletedAsync(string currentRunDirectory)
    {
        string[] completed = Directory.EnumerateDirectories(_runsRoot)
            .Where(path => !string.Equals(Path.GetFullPath(path), currentRunDirectory, StringComparison.OrdinalIgnoreCase))
            .Where(path => File.Exists(Path.Combine(path, ResultFileName)))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .Skip(Math.Max(0, AppConstants.ScheduledRunRetentionCount - 1))
            .ToArray();
        // A run cut by a shutdown never gets a result. It records no process, so only its age tells.
        DateTimeOffset oldest = DateTimeOffset.UtcNow - AppConstants.ScheduledRunAbandonedAge;
        string[] abandoned = Directory.EnumerateDirectories(_runsRoot)
            .Where(path => !string.Equals(Path.GetFullPath(path), currentRunDirectory, StringComparison.OrdinalIgnoreCase))
            .Where(path => !File.Exists(Path.Combine(path, ResultFileName)))
            .Where(path => StartedBefore(Path.GetFileName(path), oldest))
            .ToArray();
        foreach (string directory in completed.Concat(abandoned))
        {
            string confined = ConfineDirectChild(Path.GetFileName(directory));
            try
            {
                Directory.Delete(confined, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Error("A scheduled run could not be pruned", exception);
            }
        }

        await Task.CompletedTask;
    }

    // A name that does not tell when the run started is never pruned on age.
    private static bool StartedBefore(string runId, DateTimeOffset limit) =>
        runId.Length > RunIdTimeLength &&
        DateTimeOffset.TryParseExact(
            runId[..RunIdTimeLength],
            RunIdTimeFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out DateTimeOffset startedAt) &&
        startedAt < limit;

    private static async Task WriteJsonAtomicAsync<T>(string path, T value)
    {
        string directory = Path.GetDirectoryName(path)
            ?? throw new InvalidOperationException("A scheduled run file must have a parent directory.");
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        byte[] bytes = Utf8WithoutBom.GetBytes(JsonSerializer.Serialize(value, JsonOptions) + Environment.NewLine);
        try
        {
            await using (FileStream stream = new(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4_096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await stream.WriteAsync(bytes, CancellationToken.None);
                await stream.FlushAsync(CancellationToken.None);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            BestEffortFile.Delete(temporaryPath);
        }
    }
}
