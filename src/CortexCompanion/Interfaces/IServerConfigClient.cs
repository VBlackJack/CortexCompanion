// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Reads and updates the `[server]` table exclusively through the Cortex JSON CLI contract.</summary>
public interface IServerConfigClient
{
    /// <summary>Reads the `[server]` configuration table and current CAS hash.</summary>
    Task<ServerConfigSnapshot> GetServerConfigAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Updates `[server].mode` through compare-and-swap protection.</summary>
    Task<ServerModeMutationResult> SetServerModeAsync(
        string cliPath,
        string mode,
        string expectedContentHash,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
