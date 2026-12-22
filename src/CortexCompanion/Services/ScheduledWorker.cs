// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Owns the scheduled update: new Confluence pages first, then the documents folder.</summary>
public sealed class ScheduledWorker
{
    // Exit code of the Confluence guard when nothing is due.
    private const int ExitNotDue = 3;

    // Exit code of this worker when the update did not run to its end for a normal reason.
    private const int ExitSkipped = 3;
    private readonly ICliHandshakeService _handshakeService;
    private readonly IScheduledProcessRunner _processRunner;
    private readonly ISyncRunCoordinator _indexCoordinator;
    private readonly ScheduledRunPersistence _persistence;
    private readonly int? _cliTimeoutSeconds;

    /// <summary>Initializes the isolated scheduled worker with its process boundaries.</summary>
    /// <param name="handshakeService">Evaluates CLI compatibility before any run.</param>
    /// <param name="processRunner">Runs the Confluence guard and sync, which have no timeout.</param>
    /// <param name="indexCoordinator">Starts and observes the indexing of the documents folder.</param>
    /// <param name="persistence">Owns the scheduled run directory and its result.</param>
    /// <param name="cliTimeoutSeconds">The saved CLI timeout, normalized like the interface does.</param>
    public ScheduledWorker(
        ICliHandshakeService handshakeService,
        IScheduledProcessRunner processRunner,
        ISyncRunCoordinator indexCoordinator,
        ScheduledRunPersistence persistence,
        int? cliTimeoutSeconds = null)
    {
        _handshakeService = handshakeService ?? throw new ArgumentNullException(nameof(handshakeService));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _indexCoordinator = indexCoordinator ?? throw new ArgumentNullException(nameof(indexCoordinator));
        _persistence = persistence ?? throw new ArgumentNullException(nameof(persistence));
        _cliTimeoutSeconds = cliTimeoutSeconds;
    }

    /// <summary>Gets or sets the wait between two looks at the indexing run (seam for tests).</summary>
    internal Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

    /// <summary>Executes the complete scheduled sequence and emits only exit codes 0, 1, or 3.</summary>
    public async Task<int> ExecuteAsync(ScheduledWorkerArguments arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ScheduledRunHandle? handle = null;
        int exitCode = AppConstants.CliExitError;
        string? failureKind = null;
        try
        {
            handle = await _persistence.CreateAsync();
            FileLogger.Info($"Scheduled worker started run_id={handle.RunId}");
            (exitCode, failureKind) = await ExecuteSequenceAsync(arguments, handle);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidOperationException or JsonException)
        {
            failureKind = exception.GetType().Name;
            FileLogger.Error("Scheduled worker failed", exception);
            exitCode = AppConstants.CliExitError;
        }

        if (handle is not null)
        {
            try
            {
                await _persistence.CompleteAsync(
                    handle,
                    new ScheduledWorkerResult(exitCode, DateTimeOffset.UtcNow, failureKind));
                FileLogger.Info($"Scheduled worker completed run_id={handle.RunId} exit_code={exitCode}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                exitCode = AppConstants.CliExitError;
                FileLogger.Error("Scheduled worker result could not be persisted", exception);
            }
        }

        return exitCode;
    }

    private async Task<(int ExitCode, string? FailureKind)> ExecuteSequenceAsync(
        ScheduledWorkerArguments arguments,
        ScheduledRunHandle handle)
    {
        CliHandshakeResult handshake = await _handshakeService.EvaluateAsync(
            new AppSettings(arguments.CliPath, _cliTimeoutSeconds),
            CancellationToken.None);
        if (handshake.IsReadOnly)
        {
            FileLogger.Warn($"Scheduled worker handshake failed status={handshake.Status}");
            return (AppConstants.CliExitError, $"Handshake{handshake.Status}");
        }

        string? downloadFailure = await DownloadConfluenceAsync(arguments, handle);
        if (downloadFailure is not null)
        {
            FileLogger.Warn($"Scheduled Confluence download failed kind={downloadFailure}");
        }

        (int exitCode, string? indexFailure) = await IndexDocumentsAsync(arguments.CliPath, handle);

        // A failed download stays a failure, even when the documents step was only skipped.
        return downloadFailure is null
            ? (exitCode, indexFailure)
            : (AppConstants.CliExitError, indexFailure ?? downloadFailure);
    }

    /// <summary>Downloads new Confluence pages and names the failure, or returns null.</summary>
    private async Task<string?> DownloadConfluenceAsync(
        ScheduledWorkerArguments arguments,
        ScheduledRunHandle handle)
    {
        if (!File.Exists(arguments.ConfluenceConfigPath))
        {
            return null;
        }

        ScheduledProcessResult guard = await _processRunner.RunAsync(
            arguments.CliPath,
            ScheduledWorkerArguments.BuildGuardArguments(
                arguments.IngestionConfigPath,
                arguments.SourceKind),
            Path.Combine(handle.RunDirectory, ScheduledRunPersistence.GuardStandardOutputFileName),
            Path.Combine(handle.RunDirectory, ScheduledRunPersistence.GuardStandardErrorFileName));
        if (guard.LaunchError is null && guard.ExitCode == ExitNotDue)
        {
            return null;
        }

        if (guard.LaunchError is not null || guard.ExitCode != AppConstants.CliExitSuccess)
        {
            return guard.LaunchError ?? $"GuardExit{guard.ExitCode}";
        }

        ScheduledProcessResult sync = await _processRunner.RunAsync(
            arguments.CliPath,
            ScheduledWorkerArguments.BuildSyncArguments(
                arguments.ConfluenceConfigPath,
                arguments.IngestionConfigPath),
            Path.Combine(handle.RunDirectory, ScheduledRunPersistence.SyncStandardOutputFileName),
            Path.Combine(handle.RunDirectory, ScheduledRunPersistence.SyncStandardErrorFileName));
        if (sync.LaunchError is not null)
        {
            return sync.LaunchError;
        }

        // A held lock means another program is downloading: nothing failed.
        return sync.ExitCode is AppConstants.CliExitSuccess or AppConstants.CliExitLocked or ExitNotDue
            ? null
            : $"SyncExit{sync.ExitCode}";
    }

    private async Task<(int ExitCode, string? FailureKind)> IndexDocumentsAsync(
        string cliPath,
        ScheduledRunHandle handle)
    {
        SyncRunHandle run;
        try
        {
            run = await _indexCoordinator.StartLocalDocumentsAsync(cliPath, CancellationToken.None);
        }
        catch (SyncRunAlreadyActiveException)
        {
            FileLogger.Info("Scheduled indexing skipped: another run is active");
            return (ExitSkipped, "IndexAlreadyActive");
        }
        catch (SyncWorkerLaunchException exception)
        {
            FileLogger.Error("Scheduled indexing could not be started", exception);
            return (AppConstants.CliExitError, "IndexLaunch");
        }

        try
        {
            await _persistence.RecordIndexRunAsync(handle, run.RunId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The indexing is running: waiting for its result matters more than the link to it.
            FileLogger.Error("The scheduled run could not record its indexing run", exception);
        }

        return await WaitForIndexAsync(run);
    }

    private async Task<(int ExitCode, string? FailureKind)> WaitForIndexAsync(SyncRunHandle run)
    {
        int consecutiveReadFailures = 0;
        while (true)
        {
            try
            {
                SyncRunSnapshot snapshot = await _indexCoordinator.ObserveAsync(run, CancellationToken.None);
                consecutiveReadFailures = 0;
                if (snapshot.IsCompleted)
                {
                    return ClassifyIndex(snapshot);
                }

                if (snapshot.IsUnknown)
                {
                    return (AppConstants.CliExitError, "IndexVanished");
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              JsonException or InvalidDataException)
            {
                if (++consecutiveReadFailures >= AppConstants.SyncRunMaximumConsecutiveReadFailures)
                {
                    FileLogger.Error("The scheduled indexing run could not be read", exception);
                    return (AppConstants.CliExitError, "IndexUnreadable");
                }
            }

            await Delay(AppConstants.ScheduledIndexPollingInterval);
        }
    }

    private static (int ExitCode, string? FailureKind) ClassifyIndex(SyncRunSnapshot snapshot)
    {
        if (snapshot.IsCancelled)
        {
            return (ExitSkipped, "IndexCancelled");
        }

        if (snapshot.LaunchError is not null)
        {
            return (AppConstants.CliExitError, $"Index{snapshot.LaunchError}");
        }

        if (snapshot.ExitCode == AppConstants.CliExitSuccess ||
            SyncReportOutcome.TryReadUsable(snapshot.StandardOutput, snapshot.ExitCode, out _))
        {
            return (AppConstants.CliExitSuccess, null);
        }

        return snapshot.ExitCode == AppConstants.CliExitLocked
            ? (ExitSkipped, "IndexLocked")
            : (AppConstants.CliExitError, $"IndexExit{snapshot.ExitCode}");
    }
}
