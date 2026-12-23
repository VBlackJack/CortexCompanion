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
    private PendingRead? _waiting;
    private long _readAt;
    private int _requestedReads;
    private int _failures;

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

    /// <summary>Raised when <see cref="IsReading"/> changes.</summary>
    public event EventHandler? IsReadingChanged;

    /// <summary>Gets whether the latest read gave no report.</summary>
    public bool LastReadFailed { get; private set; }

    /// <summary>Gets whether a read that the user asked for is queued or running.</summary>
    public bool IsReading => _requestedReads > 0;

    /// <summary>Gets whether the report shown is older than a check that did not succeed.</summary>
    public bool IsReportOutdated { get; private set; }

    /// <summary>Gets when the latest good report was received.</summary>
    public DateTimeOffset? LastGoodReadAt { get; private set; }

    /// <summary>Gets or sets the clock that dates the good reports.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Forgets the report, when it can no longer be relied on.</summary>
    public void DropReport() => Snapshot = null;

    /// <summary>Reads unless a read is running or the latest one is recent enough.</summary>
    public Task ReadIfStaleAsync(CancellationToken cancellationToken = default) =>
        !_latest.IsCompleted || HasRead && TimeProvider.System.GetElapsedTime(_readAt) < AppConstants.ReadMaximumAge
            ? _latest
            : ReadRequestedAsync(cancellationToken);

    /// <summary>Reads again, after the read in progress if there is one.</summary>
    public Task ReadAsync(CancellationToken cancellationToken = default) =>
        Request(afterChange: false, requested: false, background: false, cancellationToken);

    /// <summary>Reads again because the user asked for it, which <see cref="IsReading"/> shows.</summary>
    public Task ReadRequestedAsync(CancellationToken cancellationToken = default) =>
        Request(afterChange: false, requested: true, background: false, cancellationToken);

    /// <summary>Reads again without anyone waiting: one failure of such a read is not reported.</summary>
    public Task ReadInBackgroundAsync(CancellationToken cancellationToken = default) =>
        Request(afterChange: false, requested: false, background: true, cancellationToken);

    /// <summary>Reads again because an update or a saved setting made the latest report obsolete.</summary>
    public Task ReadAfterChangeAsync(CancellationToken cancellationToken = default) =>
        Request(afterChange: true, requested: false, background: false, cancellationToken);

    // At most one read waits for its turn: a new request joins it, never one that has started.
    private Task Request(bool afterChange, bool requested, bool background, CancellationToken cancellationToken)
    {
        if (_waiting is { } waiting)
        {
            waiting.AfterChange |= afterChange;
            waiting.IsBackground &= background;
            if (requested) { Ask(waiting); }
            return waiting.Task;
        }

        PendingRead read = new() { AfterChange = afterChange, IsBackground = background };
        if (requested) { Ask(read); }
        _waiting = read;
        read.Task = ReadAfterAsync(_latest, read, cancellationToken);
        return _latest = read.Task;
    }

    private void Ask(PendingRead read)
    {
        if (read.IsRequested) { return; }
        read.IsRequested = true;
        if (++_requestedReads == 1) { IsReadingChanged?.Invoke(this, EventArgs.Empty); }
    }

    private async Task ReadAfterAsync(Task previous, PendingRead read, CancellationToken cancellationToken)
    {
        try
        {
            // A cancelled earlier read must not cancel this one.
            await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
                ConfigureAwaitOptions.SuppressThrowing);
            if (ReferenceEquals(_waiting, read)) { _waiting = null; }

            CortexStatusReading reading = await _client.GetAsync(
                _cliPath, AppConstants.CortexStatusTimeout, cancellationToken);
            LastReadFailed = reading.Outcome != CortexStatusOutcome.Available;
            // A failed read keeps the latest report, except one that a change has made obsolete.
            if (reading.Outcome == CortexStatusOutcome.Available || read.AfterChange)
            {
                Snapshot = reading.Snapshot;
            }

            Judge(read.IsBackground);
            _readAt = TimeProvider.System.GetTimestamp();
            HasRead = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            if (read.IsRequested && --_requestedReads == 0) { IsReadingChanged?.Invoke(this, EventArgs.Empty); }
        }
    }

    private void Judge(bool background)
    {
        if (!LastReadFailed)
        {
            _failures = 0;
            IsReportOutdated = false;
            LastGoodReadAt = Clock();
            return;
        }

        _failures++;
        IsReportOutdated = Snapshot is not null && (IsReportOutdated || !background || _failures > 1);
    }

    private sealed class PendingRead
    {
        public bool AfterChange { get; set; }

        public bool IsBackground { get; set; }

        public bool IsRequested { get; set; }

        public Task Task { get; set; } = Task.CompletedTask;
    }
}
