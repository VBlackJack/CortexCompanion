// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Services;

namespace CortexCompanion.Interfaces;

/// <summary>Captures the validated status reply returned by the local Cortex daemon.</summary>
public sealed record DaemonStatusSnapshot(
    int Protocol,
    string ProductVersion,
    string EnvironmentFingerprint,
    int Pid,
    int Sessions,
    bool Draining);

/// <summary>Captures the outcome of a single opening-frame exchange on the daemon pipe.</summary>
public sealed record DaemonOpeningProbeResult(
    bool Connected,
    bool Accepted,
    string? RejectionReason,
    string? ProductVersion,
    string? EnvironmentFingerprint,
    int? Pid);

/// <summary>Reaches the shared per-user Cortex daemon over its local authenticated endpoint.</summary>
public interface ICortexDaemonClient
{
    /// <summary>
    /// Attempts one bounded search over the local daemon pipe; returns <c>null</c> when the
    /// daemon is absent or incompatible so the caller can fall back to the process runner.
    /// </summary>
    Task<SearchResponse?> TrySearchAsync(
        string query,
        string section,
        string sourceKind,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Attempts one bounded search with an explicit retrieval mode over the local daemon pipe.
    /// </summary>
    Task<SearchResponse?> TrySearchAsync(
        string query,
        string section,
        string sourceKind,
        string retrievalMode,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Queries the running daemon status over the opening handshake, or returns <c>null</c>.</summary>
    Task<DaemonStatusSnapshot?> TryGetStatusAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
