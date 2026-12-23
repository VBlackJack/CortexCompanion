// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;

namespace CortexCompanion.ViewModels;

public sealed partial class PagesViewModel
{
    private bool _reconnectingExisting;
    private Func<Task>? _retryAfterReconnect;
    /// <summary>Hides addition fields while reconnecting an existing source.</summary>
    public bool ShowSourceLink => !_reconnectingExisting;
    /// <summary>Names addition and credential recovery separately.</summary>
    public string SourceFormTitle => _reconnectingExisting ? UiStrings.SourcesReconnect : UiStrings.SourcesAdd;
    /// <summary>Explains the active form without requiring a duplicate source link.</summary>
    public string SourceFormHelp => _reconnectingExisting ? UiStrings.SourcesReconnectHelp : UiStrings.FlowIntro;

    private void BeginReconnect()
    {
        _reconnectingExisting = HasConfluenceConfiguration;
        // Only a failure that is still shown is restarted; a past success is never repeated.
        _retryAfterReconnect = HasFailedUpdate ? ApplySourcesAsync : _hasOwnError ? _retryAction : null;
        NeedsCredential = true;
        ShowAddSource = true;
        NotifyReconnect();
    }

    private void NotifyReconnect()
    {
        OnPropertyChanged(nameof(ShowSourceLink));
        OnPropertyChanged(nameof(SourceFormTitle));
        OnPropertyChanged(nameof(SourceFormHelp));
    }

    /// <summary>Shows a localized error when the credential workflow failed unexpectedly.</summary>
    public void ReportSourceCredentialFailure()
    {
        _retryAction = null;
        SetSourceError(UiStrings.SourcesTokenFailed);
    }

    /// <summary>Validates the expiry before replacing the Windows credential.</summary>
    public bool PrepareSourceCredential()
    {
        if (!_reconnectingExisting || SetupExpiryDate is DateTime date && ToEndOfLocalDay(date) > DateTimeOffset.UtcNow) { return true; }
        StateMessage = UiStrings.FlowConnectFirst;
        return false;
    }

    /// <summary>Resumes the failed workflow after saving expiry, without adding the source again.</summary>
    public async Task CompleteSourceCredentialAsync()
    {
        if (!_reconnectingExisting) { await InspectSourceAsync(); return; }
        if (SetupExpiryDate is not DateTime date || _mutations is null) { StateMessage = UiStrings.FlowConnectFirst; return; }
        Func<Task>? resume = _retryAfterReconnect;
        MutationOutcome outcome = await RunMutationAsync(
            () => _mutations.UpdateCredentialExpiryAsync(ToEndOfLocalDay(date), IsReadOnly, CancellationToken.None),
            changesSources: false);
        if (outcome == MutationOutcome.Failed) { return; }
        bool readFailed = _hasOwnError;
        _reconnectingExisting = false;
        NeedsCredential = false;
        ShowAddSource = false;
        NotifyReconnect();
        // The date is saved, but the sources could not be read: nothing long is started on that access.
        if (readFailed) { return; }
        if (resume is not null) { await resume(); return; }
        _accessSaved = true;
        NotifySourceState();
    }
}
