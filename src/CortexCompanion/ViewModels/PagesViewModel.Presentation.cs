// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>What the banner of My sources reports.</summary>
public enum SourceNotice
{
    /// <summary>Nothing waits for an update.</summary>
    None,

    /// <summary>The latest update failed or was stopped.</summary>
    UpdateFailed,

    /// <summary>The sources changed since the latest update.</summary>
    SourcesChanged,

    /// <summary>The access to Confluence was saved and nothing else was waiting.</summary>
    AccessSaved,
}

/// <summary>The one main action My sources puts forward.</summary>
public enum SourcesMainAction
{
    /// <summary>The sources are still being read.</summary>
    None,

    /// <summary>Save the access token.</summary>
    SaveToken,

    /// <summary>Read the pasted link.</summary>
    Inspect,

    /// <summary>Update the documents.</summary>
    Update,

    /// <summary>Connect Cortex in Settings.</summary>
    OpenSettings,

    /// <summary>Add pages.</summary>
    AddPages,
}

public sealed partial class PagesViewModel
{
    private bool _isStateQuiet;
    private bool _sourcesRead;
    private bool _needsCortex;
    private bool _tokenRefused;
    private bool _accessSaved;
    private IngestionHealthSnapshot? _lastDownload;
    private DateTimeOffset? _settingsWrittenAt;
    private string _linkError = string.Empty;
    private AsyncRelayCommand? _closeSourceFormCommand;
    private AsyncRelayCommand? _escapeCommand;

    /// <summary>Gets whether Cortex is missing or too old for this page to change anything.</summary>
    public bool NeedsCortex => _needsCortex;

    /// <summary>Gets whether the sources have not been read yet.</summary>
    public bool IsFirstRead => !NeedsCortex && !_sourcesRead && !HasSourceError && Spaces.Count == 0;

    /// <summary>Gets what the banner reports, never while an update runs.</summary>
    public SourceNotice Notice
    {
        get
        {
            if (IsApplyingSources)
            {
                return SourceNotice.None;
            }

            // A failure stays until it is over; a stop or a wait only while nothing has succeeded since.
            if (_updateProblem is { } problem &&
                (problem.Kind == UpdateProblemKind.Failed || _indexEvidence?.LatestLocalRunSucceeded != true))
            {
                return SourceNotice.UpdateFailed;
            }

            bool indexedElsewhere = _sourceStatus?.GenerationId is { } published &&
                _indexEvidence is { State: not IndexFreshnessState.Unknown } evidence &&
                evidence.Indexed != published;
            // Pages that cannot be read keep the selection unconfirmed after every download.
            if (HasUncollectedSources && !IsDownloadedAsFarAsPossible || indexedElsewhere)
            {
                return SourceNotice.SourcesChanged;
            }

            return _accessSaved ? SourceNotice.AccessSaved : SourceNotice.None;
        }
    }

    // The rule of Home, on the settings as this page last read them: a change saved here is seen at once.
    private bool IsDownloadedAsFarAsPossible =>
        MainViewModel.IsDownloadedAsFarAsPossible(_lastDownload, _settingsWrittenAt);

    /// <summary>Takes the health record of the latest download, observed by the shell.</summary>
    /// <param name="health">The record, null when there is none or it cannot be read.</param>
    public void SetLastDownload(IngestionHealthSnapshot? health)
    {
        bool before = IsDownloadedAsFarAsPossible;
        _lastDownload = health;
        if (before != IsDownloadedAsFarAsPossible) { NotifyPresentation(); }
    }

    // A file that cannot be dated proves nothing: the notice then stays.
    private DateTimeOffset? ReadSettingsWriteTime()
    {
        try
        {
            return _configurationPath is not null && File.Exists(_configurationPath)
                ? File.GetLastWriteTimeUtc(_configurationPath)
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("The write time of the Confluence settings could not be read", exception);
            return null;
        }
    }

    /// <summary>Gets the sentence of the banner.</summary>
    public string NoticeText => Notice switch
    {
        SourceNotice.UpdateFailed => _updateProblem!.Sentence,
        SourceNotice.SourcesChanged => UiStrings.SourcesChangedNotice,
        SourceNotice.AccessSaved => UiStrings.SourcesAccessSavedNotice,
        _ => string.Empty,
    };

    /// <summary>Gets whether the banner is shown.</summary>
    public bool HasNotice => Notice != SourceNotice.None;

    /// <summary>Gets the one main action of the page.</summary>
    public SourcesMainAction MainAction
    {
        get
        {
            if (ShowAddSource)
            {
                return NeedsCredential ? SourcesMainAction.SaveToken : SourcesMainAction.Inspect;
            }

            if (HasNotice)
            {
                return SourcesMainAction.Update;
            }

            if (NeedsCortex)
            {
                return SourcesMainAction.OpenSettings;
            }

            return IsFirstRead ? SourcesMainAction.None : SourcesMainAction.AddPages;
        }
    }

    /// <summary>Gets whether saving the token is the main action.</summary>
    public bool IsSaveTokenMain => MainAction == SourcesMainAction.SaveToken;

    /// <summary>Gets whether reading the link is the main action.</summary>
    public bool IsInspectMain => MainAction == SourcesMainAction.Inspect;

    /// <summary>Gets whether updating is the main action.</summary>
    public bool IsUpdateMain => MainAction == SourcesMainAction.Update;

    /// <summary>Gets whether opening Settings is the main action.</summary>
    public bool IsOpenSettingsMain => MainAction == SourcesMainAction.OpenSettings;

    /// <summary>Gets whether adding pages is the main action.</summary>
    public bool IsAddMain => MainAction == SourcesMainAction.AddPages;

    /// <summary>Gets whether the form can be opened: without Cortex it would not work.</summary>
    public bool ShowAddButton => !NeedsCortex;

    /// <summary>Gets the label of the button that opens the form.</summary>
    public string AddButtonText => HasNoSources ? UiStrings.SourcesAddFirst : UiStrings.SourcesAdd;

    /// <summary>Gets whether the state of the sources is worth showing above their list.</summary>
    public bool ShowReadiness => HasConfiguredSources &&
        (ReadinessState != SourceReadinessState.Pending || HasNotice);

    /// <summary>Gets the message line under the header; empty when it would only repeat the page.</summary>
    public string ShownStateMessage => _isStateQuiet ? string.Empty : StateMessage;

    /// <summary>Gets whether the message line has something to say.</summary>
    public bool HasShownStateMessage => ShownStateMessage.Length > 0;

    /// <summary>Gets whether the source of the current failure is named.</summary>
    public bool ShowErrorContext => _hasOwnError && ErrorContext.Length > 0;

    /// <summary>Gets whether the failed action can be tried again from here.</summary>
    public bool CanOfferRetry => _hasOwnError && _retryAction is not null && !_tokenRefused;

    /// <summary>Gets whether a new access token may be what the failure needs.</summary>
    public bool CanOfferReconnect => _hasOwnError && _tokenRefused ||
        HasFailedUpdate && HasConfluenceConfiguration;

    /// <summary>Gets why the pasted link cannot be used, shown under its field.</summary>
    public string LinkError
    {
        get => _linkError;
        private set
        {
            if (SetProperty(ref _linkError, value))
            {
                OnPropertyChanged(nameof(HasLinkError));
            }
        }
    }

    /// <summary>Gets whether the pasted link was refused.</summary>
    public bool HasLinkError => LinkError.Length > 0;

    /// <summary>Closes the form and keeps the pasted link; does nothing while the source cannot be edited.</summary>
    public ICommand CloseSourceFormCommand => _closeSourceFormCommand ??= CreateReportedCommand(
        () =>
        {
            if (CanEditSource)
            {
                ShowAddSource = false;
            }

            return Task.CompletedTask;
        },
        () => true);

    /// <summary>Stops the preparation of a selection, or else closes the form.</summary>
    public ICommand EscapeCommand => _escapeCommand ??= CreateReportedCommand(
        () =>
        {
            if (IsPreparingSelection)
            {
                CancelSelectionPreparationCommand.Execute(null);
            }
            else
            {
                CloseSourceFormCommand.Execute(null);
            }

            return Task.CompletedTask;
        },
        () => true);

    /// <summary>
    /// Stores the token typed in the form, then saves its expiry date and restarts what failed.
    /// </summary>
    /// <param name="token">The token as typed, possibly empty.</param>
    /// <param name="canStore">Whether a place to store the token is known.</param>
    /// <param name="storeAsync">Stores the token and tells whether it was accepted.</param>
    /// <param name="whyNot">Says why no place to store the token is known; Cortex not connected by default.</param>
    /// <returns>Whether the access of an existing source was saved.</returns>
    public async Task<bool> SubmitSourceCredentialAsync(
        SecureString token,
        bool canStore,
        Func<SecureString, Task<bool>> storeAsync,
        Func<string>? whyNot = null)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(storeAsync);
        if (!CanEditSource)
        {
            return false;
        }

        StateMessage = string.Empty;
        if (!PrepareSourceCredential())
        {
            return false;
        }

        bool reconnecting = _reconnectingExisting;
        // An empty box on an existing source corrects the date alone.
        if (token.Length > 0 || !reconnecting)
        {
            if (token.Length == 0)
            {
                StateMessage = UiStrings.SettingsConfluenceCredentialEmpty;
                return false;
            }

            if (!canStore)
            {
                StateMessage = whyNot?.Invoke() ?? UiStrings.SettingsConfluenceCredentialUnavailable;
                return false;
            }

            if (!await storeAsync(token))
            {
                _retryAction = null;
                SetSourceError(UiStrings.SettingsConfluenceCredentialSaveFailed);
                return false;
            }
        }

        await CompleteSourceCredentialAsync();
        return reconnecting && !_reconnectingExisting;
    }

    /// <summary>Says why Settings cannot take a token right now, from what it shows publicly.</summary>
    internal static string DescribeStoreRefusal(SettingsViewModel settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.IsBusy || settings.IsRefreshing || settings.IsFolderPending)
        {
            return UiStrings.PagesCortexBusy;
        }

        // Cortex answers and nothing runs: the place of the token could not be read from the settings.
        return settings.IsCliReady ? UiStrings.PagesConfigInvalid : UiStrings.SettingsConfluenceCredentialUnavailable;
    }

    private Task RefreshFromButtonAsync()
    {
        ErrorContext = string.Empty;
        return RefreshAsync();
    }

    private void SetQuietState(string message)
    {
        StateMessage = message;
        _isStateQuiet = true;
        NotifyPresentation();
    }

    private void MarkSourcesRead()
    {
        _sourcesRead = true;
        NotifySourceList();
    }

    private void MarkTokenRefused(bool refused)
    {
        _tokenRefused = refused;
        NotifyPresentation();
    }

    private void OnSourceFormToggled(bool open)
    {
        if (!open)
        {
            _reconnectingExisting = false;
            _retryAfterReconnect = null;
            NeedsCredential = false;
            NotifyReconnect();
        }

        NotifyPresentation();
    }

    private void NotifyPresentation()
    {
        string[] names =
        [
            nameof(NeedsCortex), nameof(IsFirstRead), nameof(Notice), nameof(NoticeText), nameof(HasNotice),
            nameof(MainAction), nameof(IsSaveTokenMain), nameof(IsInspectMain), nameof(IsUpdateMain),
            nameof(IsOpenSettingsMain), nameof(IsAddMain), nameof(AddButtonText), nameof(ShowReadiness),
            nameof(HasShownStateMessage), nameof(ShownStateMessage), nameof(ShowErrorContext),
            nameof(CanOfferRetry), nameof(CanOfferReconnect), nameof(ShowAddButton),
        ];
        foreach (string name in names)
        {
            OnPropertyChanged(name);
        }
    }
}
