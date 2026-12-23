// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Keeps reads apart from changes and says what is not known yet.</summary>
public sealed partial class SettingsViewModel
{
    private readonly CompanionRuntimeGate _reads = new();
    private CompanionRuntimeStatus? _observedStatus;
    private long? _readAt;
    private bool _hasCheckedCli;
    private bool _hasFailedToRead;

    private enum ReadOutcome
    {
        Refreshed,
        Failed,
        Replaced,
    }

    /// <summary>Gets the section of the page that a link asked for.</summary>
    public SectionRequest SectionRequest { get; } = new();

    /// <summary>Gets whether the latest read of the settings is too old to be shown without a new one.</summary>
    public bool IsReadStale => _readAt is not long readAt ||
        TimeProvider.System.GetElapsedTime(readAt) >= AppConstants.ReadMaximumAge;

    /// <summary>Gets whether the saved settings say that there is no documents folder.</summary>
    public bool HasNoSavedFolder => _configSnapshot is { IsValid: true } snapshot &&
        string.IsNullOrWhiteSpace(snapshot.KnowledgeBasePath);

    /// <summary>Gets whether the first read of the settings has not ended yet.</summary>
    public bool IsFolderPending => IsCliReady && _configSnapshot is null && !_hasFailedToRead;

    /// <summary>Gets whether the settings could not be read, or are invalid.</summary>
    public bool IsFolderUnreadable => _configSnapshot is null ? _hasFailedToRead : !_configSnapshot.IsValid;

    // Cortex not checked, or its settings not read yet.
    private bool IsStillChecking => !_hasCheckedCli || IsCliReady && _readAt is null && !_hasFailedToRead;

    // The folder Cortex reports, used only while no settings were ever read.
    private string? StatusFolder => _runtimeCoordinator.Current.Status?.Snapshot is
    { State: not (CortexIndexState.NoFolder or CortexIndexState.ConfigurationInvalid) } snapshot
            ? snapshot.KnowledgeBasePath
            : null;

    private void ObserveRuntime(object? sender, CompanionRuntimeChangedEventArgs eventArgs)
    {
        if (_observedStatus is not null) { _observedStatus.Changed -= OnStatusRead; }
        _observedStatus = eventArgs.Runtime.Status;
        if (_observedStatus is not null) { _observedStatus.Changed += OnStatusRead; }
        NotifyPresentation();
    }

    private void OnStatusRead(object? sender, EventArgs eventArgs)
    {
        // The folder card reads the status whether or not the settings were read.
        NotifyPresentation();
        if (_configSnapshot is not null)
        {
            return;
        }

        bool hasDraft = KnowledgeBasePath != _knowledgeBaseBaseline;
        _knowledgeBaseBaseline = StatusFolder ?? string.Empty;
        if (!hasDraft) { KnowledgeBasePath = _knowledgeBaseBaseline; }
        OnPropertyChanged(nameof(HasUnsavedKnowledgeBase));
        RaiseCommandStates();
    }

    // An update or a saved setting makes the latest status obsolete.
    private void ReadStatusAfterChange() => _ = _runtimeCoordinator.Current.Status?.ReadAfterChangeAsync();

    // A change takes the content hash only once the read in progress has ended.
    private Task WaitForReadAsync() => _reads.Idle;

    // Runs one read at a time and shows it as a refresh, never as an operation in progress.
    private Task<T> ReadAloneAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken) =>
        _reads.RunAsync(async () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                IsRefreshing = true;
                return await read();
            }
            finally
            {
                IsRefreshing = false;
            }
        });

    private void MarkCliChecked()
    {
        _hasCheckedCli = true;
        OnPropertyChanged(nameof(NeedsCliSetup));
        RaiseCommandStates();
    }

    // Used when Cortex was replaced: the old values are gone and the new ones are not read yet.
    private void ResetToChecking()
    {
        ClearConfigProjection();
        ConfigStateText = UiStrings.StatusChecking;
        ConfluenceCredentialStateText = UiStrings.StatusChecking;
        SectionRootsStateText = UiStrings.StatusChecking;
        ServerConfigStateText = UiStrings.StatusChecking;
        DaemonStateText = UiStrings.StatusChecking;
    }
}
