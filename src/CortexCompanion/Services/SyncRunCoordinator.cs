// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Starts detached same-executable workers and observes their durable run files.</summary>
public sealed class SyncRunCoordinator : ISyncRunCoordinator
{
    private readonly string _runsRoot;
    private readonly string _companionExecutablePath;
    private (string RunId, string Line)? _latestProgress;

    /// <summary>Gets or sets the writer of worker.json and active-run.json (seam for failure tests).</summary>
    internal Func<string, SyncWorkerState, CancellationToken, Task> StateWriter { get; set; } =
        SyncRunPersistence.WriteJsonAtomicAsync;

    /// <summary>Gets or sets the worker launcher (seam for failure tests).</summary>
    internal Func<ProcessStartInfo, Process?> ProcessStarter { get; set; } = Process.Start;

    /// <summary>Gets or sets a hook run after the worker was stopped and before the result is written.</summary>
    internal Action<string>? AfterWorkerStopped { get; set; }

    /// <summary>Initializes an application-owned detached run coordinator.</summary>
    public SyncRunCoordinator(string runsRoot, string companionExecutablePath)
    {
        _runsRoot = Path.GetFullPath(runsRoot ?? throw new ArgumentNullException(nameof(runsRoot)));
        _companionExecutablePath = Path.GetFullPath(
            companionExecutablePath ?? throw new ArgumentNullException(nameof(companionExecutablePath)));
    }

    /// <inheritdoc />
    public Task<SyncRunHandle> StartLocalDocumentsAsync(
        string cliPath,
        CancellationToken cancellationToken) => StartAsync(
            cliPath,
            SyncRunKind.LocalDocuments,
            configPath: null,
            force: false,
            cancellationToken);

    /// <inheritdoc />
    public Task<SyncRunHandle> StartConfluenceAsync(
        string cliPath,
        string confluenceConfigPath,
        bool force,
        CancellationToken cancellationToken) => StartAsync(
            cliPath,
            SyncRunKind.Confluence,
            confluenceConfigPath,
            force,
            cancellationToken);

    private async Task<SyncRunHandle> StartAsync(
        string cliPath,
        SyncRunKind runKind,
        string? configPath,
        bool force,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_runsRoot);
        await RefuseLiveActiveRunAsync(cancellationToken);
        string runId = string.Create(
            CultureInfo.InvariantCulture,
            $"{DateTimeOffset.UtcNow:yyyyMMddTHHmmssfffZ}-{Guid.NewGuid():N}");
        string runDirectory = ConfineRunDirectory(runId);
        Directory.CreateDirectory(runDirectory);

        ProcessStartInfo startInfo = new()
        {
            FileName = _companionExecutablePath,
            WorkingDirectory = Path.GetDirectoryName(_companionExecutablePath) ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in SyncWorkerArguments.BuildWorkerArguments(
                     runDirectory,
                     cliPath,
                     runKind,
                     configPath,
                     force))
        {
            startInfo.ArgumentList.Add(argument);
        }

        Process? process = null;
        try
        {
            process = ProcessStarter(startInfo);
            if (process is null)
            {
                throw new SyncWorkerLaunchException("Process.Start returned no worker process.");
            }

            try
            {
                DateTimeOffset startedAt = process.StartTime.ToUniversalTime();
                SyncWorkerState state = new()
                {
                    RunId = runId,
                    WorkerProcessId = process.Id,
                    WorkerStartedAt = startedAt,
                    RunKind = runKind,
                };
                await StateWriter(
                    Path.Combine(runDirectory, SyncRunPersistence.WorkerStateFileName),
                    state,
                    cancellationToken);
                await StateWriter(
                    Path.Combine(_runsRoot, SyncRunPersistence.ActiveRunFileName),
                    state,
                    cancellationToken);
                FileLogger.Info($"Detached sync worker started run_id={runId} worker_pid={process.Id}");
                return new SyncRunHandle(runId, runDirectory, process.Id, startedAt, runKind);
            }
            catch (Exception exception)
            {
                // A worker that is running but not tracked can never be observed or cancelled.
                FileLogger.Error($"Detached sync worker could not be tracked run_id={runId}; stopping it", exception);
                TryKillUntrackedWorker(process);
                await SyncWorker.TryRecordFailureAsync(runDirectory, exception);
                throw;
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            throw new SyncWorkerLaunchException("The detached sync worker could not be started.", exception);
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <inheritdoc />
    public async Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken)
    {
        if (!Directory.Exists(_runsRoot))
        {
            return null;
        }

        // A run started while the clock was ahead sorts after the live one: the live one wins.
        string? liveRunDirectory = await FindLiveRunDirectoryAsync(cancellationToken);
        IEnumerable<string> newestFirst = Directory.EnumerateDirectories(_runsRoot)
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal);
        if (liveRunDirectory is not null)
        {
            newestFirst = newestFirst.Prepend(liveRunDirectory);
        }

        foreach (string runDirectory in newestFirst)
        {
            SyncWorkerState? state;
            try
            {
                state = await SyncRunPersistence.ReadJsonAsync<SyncWorkerState>(
                    Path.Combine(runDirectory, SyncRunPersistence.WorkerStateFileName),
                    cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                FileLogger.Error("A detached sync run state could not be read", exception);
                continue;
            }

            if (state is not null && string.Equals(state.RunId, Path.GetFileName(runDirectory), StringComparison.Ordinal))
            {
                SyncRunHandle handle = ToHandle(runDirectory, state);
                try
                {
                    return await ObserveAsync(handle, cancellationToken);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  System.Text.Json.JsonException or InvalidDataException)
                {
                    FileLogger.Error("The latest detached sync run could not be read", exception);
                    bool running = IsProcessAlive(handle.WorkerProcessId, handle.WorkerStartedAt);
                    return new SyncRunSnapshot(handle, string.Empty, string.Empty, running, false, true, null, null);
                }
            }
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<SyncRunSnapshot> ObserveAsync(
        SyncRunHandle handle,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);
        string runDirectory = ConfineRunDirectory(handle.RunId);
        if (!string.Equals(runDirectory, Path.GetFullPath(handle.RunDirectory), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The sync run directory escaped the application-owned root.");
        }

        // Looked at before the files: a worker found dead here has already written everything it will.
        bool alive = IsProcessAlive(handle.WorkerProcessId, handle.WorkerStartedAt);
        SyncWorkerResult? result = await SyncRunPersistence.ReadJsonAsync<SyncWorkerResult>(
            Path.Combine(runDirectory, SyncRunPersistence.ResultFileName),
            cancellationToken);
        string standardErrorPath = Path.Combine(runDirectory, SyncRunPersistence.StandardErrorFileName);
        if (result is null && alive)
        {
            // A live run is polled several times a second: only the end of its diagnostics is read.
            string tail = await SyncRunPersistence.ReadTailAsync(
                standardErrorPath,
                AppConstants.SyncRunLiveTailBytes,
                cancellationToken);
            return new SyncRunSnapshot(
                handle,
                KeepLatestProgress(handle.RunId, tail),
                string.Empty,
                true,
                false,
                false,
                null,
                null);
        }

        string standardError = await SyncRunPersistence.ReadTextAsync(standardErrorPath, cancellationToken);
        string standardOutput = await SyncRunPersistence.ReadTextAsync(
            Path.Combine(runDirectory, SyncRunPersistence.StandardOutputFileName),
            cancellationToken);
        if (result is not null)
        {
            return new SyncRunSnapshot(
                handle,
                standardError,
                standardOutput,
                false,
                true,
                false,
                result.ExitCode,
                result.LaunchError,
                result.Cancelled);
        }

        return new SyncRunSnapshot(
            handle,
            standardError,
            standardOutput,
            false,
            false,
            true,
            null,
            null,
            // The worker is gone and left no result: reading again will never say more.
            IsInterrupted: true);
    }

    /// <summary>Keeps the progress shown when later diagnostics pushed its last record out of the tail.</summary>
    private string KeepLatestProgress(string runId, string tail)
    {
        string? line = tail.Split('\n').LastOrDefault(candidate => SyncProgressParser.TryParseLine(candidate) is not null);
        if (line is not null)
        {
            _latestProgress = (runId, line);
            return tail;
        }

        return _latestProgress is { } known && string.Equals(known.RunId, runId, StringComparison.Ordinal)
            ? $"{known.Line}\n{tail}"
            : tail;
    }

    /// <inheritdoc />
    public async Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(handle);
        string runDirectory = ConfineRunDirectory(handle.RunId);
        if (!string.Equals(runDirectory, Path.GetFullPath(handle.RunDirectory), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The sync run directory escaped the application-owned root.");
        }

        string resultPath = Path.Combine(runDirectory, SyncRunPersistence.ResultFileName);
        if (File.Exists(resultPath))
        {
            return false;
        }

        bool stopped = TryStopIdentifiedWorker(handle);
        if (!stopped)
        {
            return false;
        }

        AfterWorkerStopped?.Invoke(resultPath);

        // The worker died before it could write its own terminal file, so the
        // coordinator records the cancelled outcome to keep observation honest. A
        // result that appeared meanwhile is the worker's real outcome and is kept.
        bool recorded = !File.Exists(resultPath) && await SyncRunPersistence.WriteJsonCreateNewAsync(
            resultPath,
            new SyncWorkerResult
            {
                ExitCode = null,
                LaunchError = null,
                CompletedAt = DateTimeOffset.UtcNow,
                Cancelled = true,
            },
            cancellationToken);
        if (!recorded)
        {
            FileLogger.Info($"Detached sync worker finished before cancellation was recorded run_id={handle.RunId}");
            return false;
        }

        string activePath = Path.Combine(_runsRoot, SyncRunPersistence.ActiveRunFileName);
        if (File.Exists(activePath))
        {
            File.Delete(activePath);
        }

        FileLogger.Info($"Detached sync worker stopped on request run_id={handle.RunId}");
        return true;
    }

    private static void TryKillUntrackedWorker(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit((int)AppConstants.ProcessTerminationGracePeriod.TotalMilliseconds);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or
                                          NotSupportedException or AggregateException)
        {
            FileLogger.Error("An untracked detached sync worker could not be stopped", exception);
        }
    }

    private static bool TryStopIdentifiedWorker(SyncRunHandle handle)
    {
        try
        {
            using Process process = Process.GetProcessById(handle.WorkerProcessId);
            DateTimeOffset actualStartedAt = process.StartTime.ToUniversalTime();
            if (process.HasExited ||
                Math.Abs((actualStartedAt - handle.WorkerStartedAt).TotalSeconds) >= 1)
            {
                return false;
            }

            // The Cortex child is the process doing the work, so the whole tree goes.
            process.Kill(entireProcessTree: true);
            process.WaitForExit((int)AppConstants.ProcessTerminationGracePeriod.TotalMilliseconds);
            return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
                                          Win32Exception or NotSupportedException or AggregateException)
        {
            FileLogger.Error("A detached sync worker could not be stopped", exception);
            return false;
        }
    }

    private async Task<string?> FindLiveRunDirectoryAsync(CancellationToken cancellationToken)
    {
        try
        {
            SyncWorkerState? active = await SyncRunPersistence.ReadJsonAsync<SyncWorkerState>(
                Path.Combine(_runsRoot, SyncRunPersistence.ActiveRunFileName),
                cancellationToken);
            if (active is null || !IsProcessAlive(active.WorkerProcessId, active.WorkerStartedAt))
            {
                return null;
            }

            string runDirectory = ConfineRunDirectory(active.RunId);
            return Directory.Exists(runDirectory) ? runDirectory : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          System.Text.Json.JsonException or InvalidOperationException)
        {
            FileLogger.Error("The active sync run marker could not be read", exception);
            return null;
        }
    }

    private async Task RefuseLiveActiveRunAsync(CancellationToken cancellationToken)
    {
        string activePath = Path.Combine(_runsRoot, SyncRunPersistence.ActiveRunFileName);
        SyncWorkerState? active;
        try
        {
            active = await SyncRunPersistence.ReadJsonAsync<SyncWorkerState>(activePath, cancellationToken);
        }
        catch (System.Text.Json.JsonException exception)
        {
            // Corrupt content can never name a live worker. A file that cannot be read still could.
            FileLogger.Error("The active sync run marker is corrupt and is ignored", exception);
            return;
        }

        if (active is null)
        {
            return;
        }

        string runDirectory = ConfineRunDirectory(active.RunId);
        bool completed = File.Exists(Path.Combine(runDirectory, SyncRunPersistence.ResultFileName));
        if (!completed && IsProcessAlive(active.WorkerProcessId, active.WorkerStartedAt))
        {
            throw new SyncRunAlreadyActiveException();
        }

        File.Delete(activePath);
    }

    private string ConfineRunDirectory(string runId)
    {
        if (string.IsNullOrWhiteSpace(runId) || runId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new InvalidOperationException("The sync run identifier is invalid.");
        }

        string candidate = Path.GetFullPath(Path.Combine(_runsRoot, runId));
        string rootWithSeparator = _runsRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
            Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The sync run directory escaped the application-owned root.");
        }

        return candidate;
    }

    internal static bool IsProcessAlive(int processId, DateTimeOffset expectedStartedAt)
    {
        try
        {
            using Process process = Process.GetProcessById(processId);
            DateTimeOffset actualStartedAt = process.StartTime.ToUniversalTime();
            return !process.HasExited && Math.Abs((actualStartedAt - expectedStartedAt).TotalSeconds) < 1;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or
                                          Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    private static SyncRunHandle ToHandle(string runDirectory, SyncWorkerState state) =>
        new(state.RunId, runDirectory, state.WorkerProcessId, state.WorkerStartedAt, state.RunKind);
}

/// <summary>Reports that an application-owned worker is already alive.</summary>
public sealed class SyncRunAlreadyActiveException : Exception;

/// <summary>Reports a detached worker launch failure.</summary>
public sealed class SyncWorkerLaunchException : Exception
{
    /// <summary>Initializes a worker launch failure.</summary>
    public SyncWorkerLaunchException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}
