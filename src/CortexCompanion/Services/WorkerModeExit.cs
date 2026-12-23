// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Logging;

namespace CortexCompanion.Services;

/// <summary>
/// Gives a worker process that Windows ends before its work is done the exit code of a stopped run.
/// </summary>
/// <remarks>
/// A worker has no window: when the Windows session ends, WPF shuts the process down with code 0,
/// which Schedule would read as a successful update.
/// </remarks>
internal sealed class WorkerModeExit
{
    // Exit code of an update that did not run to its end for a normal reason.
    private const int ExitStopped = 3;
    private static readonly TimeSpan RecordTimeout = TimeSpan.FromSeconds(2);
    private bool _isWorking;
    private string? _syncRunDirectory;

    /// <summary>Marks the start of the work; a detached documents worker also names its run.</summary>
    public void Begin(string? syncRunDirectory = null)
    {
        _isWorking = true;
        _syncRunDirectory = syncRunDirectory;
    }

    /// <summary>Marks that the worker returned: its own exit code stands.</summary>
    public void Complete() => _isWorking = false;

    /// <summary>
    /// Returns the exit code of the ending process. An interrupted documents run is also recorded
    /// as stopped, unless it already has a result.
    /// </summary>
    public int Resolve(int requestedExitCode)
    {
        if (!_isWorking)
        {
            return requestedExitCode;
        }

        if (_syncRunDirectory is { } runDirectory)
        {
            // The process ends when this returns, so the record is awaited, within a bound.
            if (!Task.Run(() => SyncWorker.TryRecordStoppedAsync(runDirectory)).Wait(RecordTimeout))
            {
                FileLogger.Warn("The stopped run could not be recorded in time");
            }
        }

        return ExitStopped;
    }
}
