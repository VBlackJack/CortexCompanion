// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Queries and controls the local Cortex shared daemon through its JSON CLI contract.</summary>
public interface ICortexDaemonControlClient
{
    /// <summary>Queries the live runtime state of the shared daemon.</summary>
    Task<DaemonStatusReport> GetDaemonStatusAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Asks the running shared daemon to drain and exit.</summary>
    Task<DaemonStopResult> StopDaemonAsync(
        string cliPath,
        bool wait,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
