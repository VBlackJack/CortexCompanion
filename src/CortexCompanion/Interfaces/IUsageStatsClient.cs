// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Reads and resets anonymized local Cortex usage statistics through the JSON CLI contract.</summary>
public interface IUsageStatsClient
{
    /// <summary>Reads usage metrics for either the rolling day window or all time.</summary>
    Task<UsageStatsReport> GetStatsAsync(
        string cliPath,
        int? days,
        bool allTime,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes the local metrics log after explicit confirmation (`--reset --yes --json`).</summary>
    Task<UsageStatsResetResult> ResetStatsAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
