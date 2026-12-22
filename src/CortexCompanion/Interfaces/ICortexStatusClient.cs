// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Asks Cortex whether the index is up to date.</summary>
public interface ICortexStatusClient
{
    /// <summary>Reads the status. Only a cancellation is thrown; every other failure is an outcome.</summary>
    Task<CortexStatusReading> GetAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
