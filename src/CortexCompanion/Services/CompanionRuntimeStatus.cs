// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Keeps the latest status report of one runtime and decides when to ask again.</summary>
/// <remarks>Used from the UI thread only. Two reads never run together.</remarks>
public sealed class CompanionRuntimeStatus
{
    private readonly ICortexStatusClient _client;
    private readonly string _cliPath;
    private Task _latest = Task.CompletedTask;
    private long _readAt;

    /// <summary>Initializes the holder for one Cortex executable.</summary>
    public CompanionRuntimeStatus(ICortexStatusClient client, string cliPath)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _cliPath = cliPath ?? throw new ArgumentNullException(nameof(cliPath));
    }

    /// <summary>Raised each time a read ends.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets the latest good report, or null when there is none to rely on.</summary>
    public CortexStatusSnapshot? Snapshot { get; private set; }

    /// <summary>Gets whether a first read has ended.</summary>
    public bool HasRead { get; private set; }

    /// <summary>Gets whether the latest read gave no report.</summary>
    public bool LastReadFailed { get; private set; }

    /// <summary>Forgets the report, when it can no longer be relied on.</summary>
    public void DropReport() => Snapshot = null;

    /// <summary>Reads unless a read is running or the latest one is recent enough.</summary>
    public Task ReadIfStaleAsync(CancellationToken cancellationToken = default) =>
        !_latest.IsCompleted || HasRead && TimeProvider.System.GetElapsedTime(_readAt) < AppConstants.ReadMaximumAge
            ? _latest
            : ReadAsync(cancellationToken);

    /// <summary>Reads again, after the read in progress if there is one.</summary>
    public Task ReadAsync(CancellationToken cancellationToken = default) =>
        _latest = ReadAfterAsync(_latest, afterChange: false, cancellationToken);

    /// <summary>Reads again because an update or a saved setting made the latest report obsolete.</summary>
    public Task ReadAfterChangeAsync(CancellationToken cancellationToken = default) =>
        _latest = ReadAfterAsync(_latest, afterChange: true, cancellationToken);

    private async Task ReadAfterAsync(Task previous, bool afterChange, CancellationToken cancellationToken)
    {
        // A cancelled earlier read must not cancel this one.
        await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
            ConfigureAwaitOptions.SuppressThrowing);

        CortexStatusReading reading = await _client.GetAsync(
            _cliPath, AppConstants.CortexStatusTimeout, cancellationToken);
        LastReadFailed = reading.Outcome != CortexStatusOutcome.Available;
        // A failed read keeps the latest report, except one that a change has made obsolete.
        if (reading.Outcome == CortexStatusOutcome.Available || afterChange)
        {
            Snapshot = reading.Snapshot;
        }

        _readAt = TimeProvider.System.GetTimestamp();
        HasRead = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
