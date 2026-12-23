// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Names what asks whether the shared service should be started.</summary>
public enum SearchServiceTrigger
{
    /// <summary>The Search page is visible, which starts the service in shared mode only.</summary>
    PageShown,

    /// <summary>A search has just answered.</summary>
    SearchAnswered,
}

/// <summary>What one runtime knows about the service it would use.</summary>
public sealed record SearchServiceTarget(
    string CliPath,
    ICortexDaemonClient Daemon,
    Func<CortexStatusSnapshot?> Status,
    bool IsReadOnly);

/// <summary>
/// Starts the shared service, hidden and without waiting for it, so that the next search is quick.
/// </summary>
/// <remarks>
/// One instance serves the whole window. The service stops by itself after its idle time, so
/// nothing here stops it. Used from the UI thread only.
/// </remarks>
public sealed class SearchServiceStarter
{
    private Process? _service;
    private bool _isDeciding;
    private bool _hasFailed;
    private int _shortRuns;

    /// <summary>Gets or sets the launcher (seam for tests: no test starts a program).</summary>
    internal Func<ProcessStartInfo, Process?> ProcessStarter { get; set; } = Process.Start;

    /// <summary>Gets or sets how long an ended program ran, null while it runs (seam for tests).</summary>
    internal Func<Process, TimeSpan?> Lifetime { get; set; } =
        static process => process.HasExited ? process.ExitTime - process.StartTime : null;

    /// <summary>Gets or sets how an ended program ended (seam for tests).</summary>
    internal Func<Process, int> ExitCode { get; set; } = static process => process.ExitCode;

    /// <summary>Starts the service when it is an advantage and nothing already answers. Never throws.</summary>
    public async Task EnsureStartedAsync(
        SearchServiceTarget target,
        ServerConfigValues? configuration,
        SearchServiceTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (_isDeciding || _hasFailed || !IsWorthStarting(target, configuration, trigger))
        {
            return;
        }

        _isDeciding = true;
        try
        {
            if (!HasNoServiceOfItsOwn())
            {
                return;
            }

            if (await target.Daemon.TryGetStatusAsync(AppConstants.DaemonHandshakeTimeout) is not null)
            {
                return;
            }

            Start(target.CliPath);
        }
        catch (Exception exception)
        {
            // A convenience: whatever goes wrong, the search runs the command as before.
            FileLogger.Error("The shared search service could not be started", exception);
            _hasFailed = true;
        }
        finally
        {
            _isDeciding = false;
        }
    }

    private static bool IsWorthStarting(
        SearchServiceTarget target,
        ServerConfigValues? configuration,
        SearchServiceTrigger trigger)
    {
        if (target.IsReadOnly)
        {
            return false;
        }

        if (configuration is null)
        {
            return false;
        }

        // Without an idle time the service would never stop.
        if (configuration.IdleTimeoutSeconds == 0)
        {
            return false;
        }

        if (trigger == SearchServiceTrigger.PageShown &&
            !string.Equals(configuration.Mode, ServerModeNames.Shared, StringComparison.Ordinal))
        {
            return false;
        }

        CortexStatusSnapshot? status = target.Status();
        if (status is null)
        {
            return false;
        }

        // Without the fingerprint the service might never be accepted.
        if (string.IsNullOrEmpty(status.ServiceConfiguration))
        {
            return false;
        }

        // Warming up without an index would create an empty one.
        return status.IndexPresent;
    }

    private bool HasNoServiceOfItsOwn()
    {
        if (_service is null)
        {
            return true;
        }

        if (Lifetime(_service) is not { } lifetime)
        {
            return false;
        }

        bool isShortRun = lifetime < AppConstants.DaemonMinimumLifetime;
        // Read before Dispose: a disposed process no longer tells how it ended.
        int exitCode = isShortRun ? ExitCode(_service) : AppConstants.CliExitSuccess;
        _service.Dispose();
        _service = null;
        if (!isShortRun)
        {
            return true;
        }

        // Ending with success is no failure: the service was asked to stop, or another one holds its place.
        if (exitCode == AppConstants.CliExitSuccess && ++_shortRuns < AppConstants.DaemonMaximumShortRuns)
        {
            return true;
        }

        FileLogger.Warn(
            $"The shared search service stopped right after its start (exit code {exitCode}); " +
            "no other start in this window.");
        _hasFailed = true;
        return false;
    }

    private void Start(string cliPath)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = cliPath,
            WorkingDirectory = Path.GetDirectoryName(cliPath) ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in AppConstants.DaemonRunArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        _service = ProcessStarter(startInfo);
        if (_service is null)
        {
            FileLogger.Warn("The shared search service did not start.");
            _hasFailed = true;
        }
    }
}
