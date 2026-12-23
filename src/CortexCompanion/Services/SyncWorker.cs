// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CortexCompanion.Constants;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Owns Cortex pipes until completion independently from the WPF window lifetime.</summary>
public static class SyncWorker
{
    private static readonly UTF8Encoding Utf8WithoutBom = new(false);

    /// <summary>Executes one detached run and persists both streams plus its terminal result.</summary>
    /// <param name="arguments">The parsed worker invocation.</param>
    /// <param name="cliTimeout">The user's configured timeout for the bounded configuration reads.</param>
    public static async Task<int> ExecuteAsync(SyncWorkerArguments arguments, TimeSpan cliTimeout)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        Directory.CreateDirectory(arguments.RunDirectory);
        await PruneCompletedRunsAsync(arguments.RunDirectory);
        string standardErrorPath = Path.Combine(
            arguments.RunDirectory,
            SyncRunPersistence.StandardErrorFileName);
        string standardOutputPath = Path.Combine(
            arguments.RunDirectory,
            SyncRunPersistence.StandardOutputFileName);
        SyncWorkerResult terminal;
        CortexConfigClient configClient = new(new ProcessRunner());
        LocalIndexContext? localContext = arguments.RunKind == SyncRunKind.LocalDocuments
            ? await LocalIndexContext.ReadAsync(arguments.CliPath, configClient, cliTimeout) : null;

        ProcessStartInfo startInfo = new()
        {
            FileName = arguments.CliPath,
            WorkingDirectory = Path.GetDirectoryName(arguments.CliPath) ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Utf8WithoutBom,
            StandardOutputEncoding = Utf8WithoutBom,
        };
        foreach (string argument in SyncWorkerArguments.BuildCliArguments(
                     arguments.RunKind,
                     arguments.ConfigPath,
                     arguments.Force))
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = new() { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                terminal = new SyncWorkerResult
                {
                    ExitCode = null,
                    LaunchError = "ProcessStartReturnedFalse",
                    CompletedAt = DateTimeOffset.UtcNow,
                };
            }
            else
            {
                Task<bool> standardErrorTask = WorkerOutputCapture.CopyAsync(process.StandardError, standardErrorPath);
                Task<bool> standardOutputTask = WorkerOutputCapture.CopyAsync(process.StandardOutput, standardOutputPath);
                await process.WaitForExitAsync(CancellationToken.None);
                bool[] captured = await Task.WhenAll(standardErrorTask, standardOutputTask);
                terminal = new SyncWorkerResult
                {
                    ExitCode = process.ExitCode,
                    LaunchError = captured.All(success => success) ? null : WorkerOutputCapture.FailureKind,
                    CompletedAt = DateTimeOffset.UtcNow,
                };
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            FileLogger.Error("Detached Cortex sync process could not be started", exception);
            terminal = new SyncWorkerResult
            {
                ExitCode = null,
                LaunchError = exception.GetType().Name,
                CompletedAt = DateTimeOffset.UtcNow,
            };
        }

        // A source-only partial run leaves a usable index, so its provenance is kept as for a success.
        if (localContext is not null && terminal.LaunchError is null &&
            (terminal.ExitCode == AppConstants.CliExitSuccess || SyncReportOutcome.TryReadUsable(
                await SyncRunPersistence.ReadTextAsync(standardOutputPath, CancellationToken.None), terminal.ExitCode, out _)))
        {
            LocalIndexContext? after = await LocalIndexContext.ReadAsync(arguments.CliPath, configClient, cliTimeout);
            await LocalIndexContext.PersistIfUnchangedAsync(arguments.RunDirectory, localContext, after);
        }

        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(arguments.RunDirectory, SyncRunPersistence.ResultFileName),
            terminal,
            CancellationToken.None);
        return terminal.LaunchError is null ? terminal.ExitCode ?? 1 : 1;
    }

    /// <summary>Records a failed terminal result for a worker that died of an unexpected exception.</summary>
    /// <remarks>An existing result is never replaced, and a write failure is logged, not thrown.</remarks>
    /// <param name="runDirectory">The application-owned run directory.</param>
    /// <param name="exception">The exception that ended the worker.</param>
    public static async Task TryRecordFailureAsync(string runDirectory, Exception exception)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        ArgumentNullException.ThrowIfNull(exception);
        try
        {
            await SyncRunPersistence.WriteJsonCreateNewAsync(
                Path.Combine(runDirectory, SyncRunPersistence.ResultFileName),
                new SyncWorkerResult
                {
                    ExitCode = null,
                    LaunchError = exception.GetType().Name,
                    CompletedAt = DateTimeOffset.UtcNow,
                },
                CancellationToken.None);
        }
        catch (Exception writeException) when (writeException is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("The failed worker result could not be recorded", writeException);
        }
    }

    /// <summary>Records that a run was stopped before its worker could finish it.</summary>
    /// <remarks>An existing result is never replaced, and a write failure is logged, not thrown.</remarks>
    /// <param name="runDirectory">The application-owned run directory.</param>
    public static async Task TryRecordStoppedAsync(string runDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(runDirectory);
        try
        {
            await SyncRunPersistence.WriteJsonCreateNewAsync(
                Path.Combine(runDirectory, SyncRunPersistence.ResultFileName),
                new SyncWorkerResult
                {
                    ExitCode = null,
                    LaunchError = null,
                    CompletedAt = DateTimeOffset.UtcNow,
                    Cancelled = true,
                },
                CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("The stopped worker result could not be recorded", exception);
        }
    }

    /// <summary>
    /// Removes old completed runs, always keeping the last successful document update, and the
    /// older runs that will never complete because their worker is gone.
    /// </summary>
    /// <remarks>Home reads the date of the last update from that run, however many failed since.</remarks>
    internal static async Task PruneCompletedRunsAsync(string currentRunDirectory)
    {
        string current = Path.GetFullPath(currentRunDirectory);
        string root = Path.GetDirectoryName(current)
            ?? throw new InvalidOperationException("The sync run has no application-owned root.");
        if (!Directory.Exists(root))
        {
            return;
        }

        string[] completed = Directory.EnumerateDirectories(root)
            .Where(path => !string.Equals(Path.GetFullPath(path), current, StringComparison.OrdinalIgnoreCase))
            .Where(path => File.Exists(Path.Combine(path, SyncRunPersistence.ResultFileName)))
            .OrderByDescending(Path.GetFileName, StringComparer.Ordinal)
            .ToArray();
        string? lastSuccess = null;
        foreach (string path in completed)
        {
            if (await IsSuccessfulDocumentUpdateAsync(path))
            {
                lastSuccess = path;
                break;
            }
        }

        int kept = Math.Max(0, AppConstants.SyncRunRetentionCount - 1);
        List<string> pruned = completed
            .Skip(kept)
            .Where(path => !string.Equals(path, lastSuccess, StringComparison.Ordinal))
            .ToList();
        if (kept > 0 && completed.Length >= kept)
        {
            // A run cut by a shutdown never gets a result: once older than every kept run, it goes.
            string oldestKept = Path.GetFileName(completed[kept - 1]);
            foreach (string path in Directory.EnumerateDirectories(root)
                         .Where(path => !File.Exists(Path.Combine(path, SyncRunPersistence.ResultFileName)))
                         .Where(path => string.CompareOrdinal(Path.GetFileName(path), oldestKept) < 0)
                         .Where(path => !string.Equals(Path.GetFullPath(path), current, StringComparison.OrdinalIgnoreCase)))
            {
                if (!await IsWorkerAliveAsync(path))
                {
                    pruned.Add(path);
                }
            }
        }

        foreach (string path in pruned)
        {
            string absolute = Path.GetFullPath(path);
            string rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                Path.DirectorySeparatorChar;
            if (!absolute.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("A retained sync run escaped the application-owned root.");
            }

            try
            {
                Directory.Delete(absolute, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Error("A detached sync run could not be pruned", exception);
            }
        }
    }

    // A state that cannot be read keeps its run: its worker could still be there.
    private static async Task<bool> IsWorkerAliveAsync(string runDirectory)
    {
        try
        {
            SyncWorkerState? state = await SyncRunPersistence.ReadJsonAsync<SyncWorkerState>(
                Path.Combine(runDirectory, SyncRunPersistence.WorkerStateFileName),
                CancellationToken.None);
            return state is not null &&
                SyncRunCoordinator.IsProcessAlive(state.WorkerProcessId, state.WorkerStartedAt);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          System.Text.Json.JsonException)
        {
            FileLogger.Error("An unfinished detached sync run could not be read before pruning", exception);
            return true;
        }
    }

    private static async Task<bool> IsSuccessfulDocumentUpdateAsync(string runDirectory)
    {
        try
        {
            SyncWorkerState? state = await SyncRunPersistence.ReadJsonAsync<SyncWorkerState>(
                Path.Combine(runDirectory, SyncRunPersistence.WorkerStateFileName),
                CancellationToken.None);
            if (state?.RunKind != SyncRunKind.LocalDocuments)
            {
                return false;
            }

            SyncWorkerResult? result = await SyncRunPersistence.ReadJsonAsync<SyncWorkerResult>(
                Path.Combine(runDirectory, SyncRunPersistence.ResultFileName),
                CancellationToken.None);
            return result is { LaunchError: null, Cancelled: false } && SyncReportOutcome.TryReadUsable(
                await SyncRunPersistence.ReadTextAsync(
                    Path.Combine(runDirectory, SyncRunPersistence.StandardOutputFileName),
                    CancellationToken.None),
                result.ExitCode,
                out _);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          System.Text.Json.JsonException)
        {
            FileLogger.Error("A completed detached sync run could not be read before pruning", exception);
            return false;
        }
    }
}
