// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Runs bounded read-only Cortex diagnostics and non-interactive AI client registration.</summary>
public interface ICortexDoctorClient
{
    /// <summary>Runs `cortex doctor --json` and parses the read-only health report.</summary>
    Task<DoctorReport> RunDoctorAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Runs `cortex register --yes --clients all --json` to connect installed AI tools.</summary>
    Task<ClientRegistrationReport> RegisterAllClientsAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
