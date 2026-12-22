// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Services;

/// <summary>Groups one coherent set of feature view models for a validated CLI path.</summary>
public sealed record CompanionRuntime(
    PagesViewModel Pages,
    SyncViewModel Sync,
    SchedulingViewModel Scheduling,
    CliHandshakeResult Handshake,
    string? CliPath)
{
    /// <summary>Gets the optional search screen for this validated runtime.</summary>
    public SearchViewModel Search { get; init; } = new(null);

    /// <summary>Gets the status of the documents, absent without a usable Cortex.</summary>
    public CompanionRuntimeStatus? Status { get; init; }

    /// <summary>Gets the reads started by <see cref="LoadAsync"/>, completed when none were started.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    /// <summary>Reads the status beside the screens, once the runtime is visible.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default) => Loading = Task.WhenAll(
        Status is null || Handshake.IsReadOnly ? Task.CompletedTask : Status.ReadAsync(cancellationToken),
        InitializeScreensAsync(cancellationToken));

    // One after the other, so that at most one of them runs a process at a time.
    private async Task InitializeScreensAsync(CancellationToken cancellationToken)
    {
        // The documents screen starts no process: it goes first so that an update can start at once.
        await CompanionRuntimeFactory.InitializeScreenAsync("sync",
            () => Sync.InitializeAsync(Handshake.IsReadOnly, cancellationToken));
        await CompanionRuntimeFactory.InitializeScreenAsync("pages",
            () => Pages.InitializeAsync(Handshake.IsReadOnly));
        await CompanionRuntimeFactory.InitializeScreenAsync("scheduling",
            () => Scheduling.InitializeAsync(Handshake.IsReadOnly, cancellationToken));
    }
}

/// <summary>Carries a newly applied runtime to the visible shell.</summary>
public sealed class CompanionRuntimeChangedEventArgs : EventArgs
{
    /// <summary>Initializes an event for one coherent runtime.</summary>
    public CompanionRuntimeChangedEventArgs(CompanionRuntime runtime)
    {
        Runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
    }

    /// <summary>Gets the newly active runtime.</summary>
    public CompanionRuntime Runtime { get; }
}
