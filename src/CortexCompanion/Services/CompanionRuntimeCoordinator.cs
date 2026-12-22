// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Publishes one coherent feature graph at once, then lets it read its own state.</summary>
public sealed class CompanionRuntimeCoordinator : ICompanionRuntimeCoordinator
{
    private readonly ICompanionRuntimeFactory _factory;

    /// <summary>Initializes the coordinator with its immediate pending graph.</summary>
    public CompanionRuntimeCoordinator(ICompanionRuntimeFactory factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        Current = _factory.CreatePending();
    }

    /// <inheritdoc />
    public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;

    /// <inheritdoc />
    public CompanionRuntime Current { get; private set; }

    /// <inheritdoc />
    public async Task<CompanionRuntime> ApplyAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        CompanionRuntime runtime = await _factory.CreateAsync(settings, cancellationToken);
        Current = runtime;
        RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(runtime));
        _ = ObserveLoadingAsync(runtime.LoadAsync(cancellationToken));
        return runtime;
    }

    // Not awaited by ApplyAsync: a failure is recorded here, a cancellation ends the application.
    private static async Task ObserveLoadingAsync(Task loading)
    {
        try
        {
            await loading;
        }
        catch (OperationCanceledException)
        {
            FileLogger.Info("Reading the screens was cancelled");
        }
        catch (Exception exception)
        {
            FileLogger.Error("The screens could not be read", exception);
        }
    }
}
