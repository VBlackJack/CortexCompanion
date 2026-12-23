// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>The one main action Settings puts forward.</summary>
public enum SettingsMainAction
{
    /// <summary>Nothing is waiting for the user.</summary>
    None,

    /// <summary>Connect Companion to Cortex.</summary>
    ConnectCortex,

    /// <summary>Save the chosen documents folder.</summary>
    SaveFolder,

    /// <summary>Choose a documents folder.</summary>
    ChooseFolder,

    /// <summary>Connect the AI tools of this computer.</summary>
    ConnectAiTools,
}

/// <summary>What is known about the AI tools of this computer.</summary>
public enum AiToolsState
{
    /// <summary>No check was run.</summary>
    NeverChecked,

    /// <summary>A check or a connection is running.</summary>
    Checking,

    /// <summary>Every AI tool found is connected.</summary>
    AllConnected,

    /// <summary>At least one AI tool is not connected.</summary>
    NeedsConnection,

    /// <summary>No AI tool is known to be broken, but at least one did not answer.</summary>
    Unconfirmed,

    /// <summary>No AI tool was found.</summary>
    NoneFound,

    /// <summary>The check did not finish.</summary>
    CheckFailed,

    /// <summary>The connection did not succeed: it can be asked for again.</summary>
    ConnectFailed,
}

/// <summary>Decides what Settings shows: its banner, its main action and its cards.</summary>
public sealed partial class SettingsViewModel
{
    private bool _isStatusQuiet = true;
    private bool _isStatusDismissed;
    private bool _showSections;
    private AiToolsState _aiToolsState = AiToolsState.NeverChecked;
    private AsyncRelayCommand? _cancelFolderCommand;

    /// <summary>Gets the sentence of the banner, empty when there is nothing to report.</summary>
    public string BannerText => ShowsStatusBeforeFolder || !IsFolderUnreadable
        ? IsStatusReportable ? StatusMessage : string.Empty
        : ConfigStateText;

    /// <summary>Gets how the banner must be read.</summary>
    public StatusSeverity BannerSeverity => ShowsStatusBeforeFolder || !IsFolderUnreadable
        ? StatusSeverity
        : StatusSeverity.Error;

    /// <summary>Gets whether the banner is shown.</summary>
    public bool HasBanner => BannerText.Length > 0;

    /// <summary>Gets the one main action of the page.</summary>
    public SettingsMainAction MainAction =>
        NeedsCliSetup ? SettingsMainAction.ConnectCortex :
        !IsCliReady ? SettingsMainAction.None :
        HasUnsavedKnowledgeBase ? SettingsMainAction.SaveFolder :
        HasNoSavedFolder || _configSnapshot is { IsValid: false } ? SettingsMainAction.ChooseFolder :
        ShowsConnectAiTools ? SettingsMainAction.ConnectAiTools :
        SettingsMainAction.None;

    /// <summary>Gets whether saving the folder is the main action.</summary>
    public bool IsSaveFolderMain => MainAction == SettingsMainAction.SaveFolder;

    /// <summary>Gets whether choosing a folder is the main action.</summary>
    public bool IsChooseFolderMain => MainAction == SettingsMainAction.ChooseFolder;

    /// <summary>Gets whether connecting the AI tools is the main action.</summary>
    public bool IsConnectAiToolsMain => MainAction == SettingsMainAction.ConnectAiTools;

    /// <summary>Gets what is known about the AI tools.</summary>
    public AiToolsState AiToolsState
    {
        get => _aiToolsState;
        private set
        {
            if (SetProperty(ref _aiToolsState, value))
            {
                // A tip from an earlier check says nothing while there is no answer.
                if (!HasAiToolsAnswer)
                {
                    HealthRemediationText = string.Empty;
                }

                OnPropertyChanged(nameof(IsHealthAllGood));
                NotifyPresentation();
            }
        }
    }

    /// <summary>Gets whether some AI tool may still have to be connected.</summary>
    public bool ShowsConnectAiTools =>
        AiToolsState is AiToolsState.NeverChecked or AiToolsState.NeedsConnection or AiToolsState.ConnectFailed;

    // False while a check or a connection runs, and after one that gave no answer.
    private bool HasAiToolsAnswer =>
        AiToolsState is not (AiToolsState.Checking or AiToolsState.CheckFailed or AiToolsState.ConnectFailed);

    /// <summary>Gets whether a check can be asked for.</summary>
    public bool ShowsAiToolsCheck => AiToolsState != AiToolsState.Checking;

    /// <summary>Gets the label of the check.</summary>
    public string AiToolsCheckText => AiToolsState == AiToolsState.NeverChecked
        ? UiStrings.SettingsHealthCheck
        : UiStrings.SettingsHealthCheckNow;

    /// <summary>Gets the AI tools found on this computer.</summary>
    public IReadOnlyList<AiClientHealthItem> InstalledClients =>
        [.. DetectedClients.Where(client => client.State != AiClientHealthState.NotInstalled)];

    /// <summary>Gets whether at least one AI tool was found.</summary>
    public bool HasInstalledClients => InstalledClients.Count > 0;

    /// <summary>Gets whether the diagnostic has something to show.</summary>
    public bool HasDiagnostic => HealthDetailsText.Length > 0;

    /// <summary>Gets whether the Sections card is worth showing.</summary>
    public bool ShowSections => _showSections;

    /// <summary>Gets or sets whether one Cortex is shared by every AI tool.</summary>
    public bool IsSharedModeSelected
    {
        get => IsModeSelected(ServerModeNames.Shared);
        set => SelectMode(ServerModeNames.Shared, value);
    }

    /// <summary>Gets or sets whether each AI tool runs its own Cortex.</summary>
    public bool IsPerClientModeSelected
    {
        get => IsModeSelected(ServerModeNames.PerClient);
        set => SelectMode(ServerModeNames.PerClient, value);
    }

    /// <summary>Gets whether there is no saved folder to work on.</summary>
    public bool LacksSavedFolder => !HasSavedKnowledgeBase;

    /// <summary>Gets the number of documents Cortex searches, empty when unknown.</summary>
    public string DocumentCountText => _runtimeCoordinator.Current.Status?.Snapshot is { Documents: int count }
        ? count == 1
            ? UiStrings.FormatSourcesDocumentCount(count)
            : UiStrings.FormatSourcesDocumentCountMany(count)
        : string.Empty;

    /// <summary>Gets whether the number of documents is known.</summary>
    public bool HasDocumentCount => DocumentCountText.Length > 0;

    /// <summary>Gets when the documents were last updated, empty when unknown.</summary>
    public string LastUpdateText => _runtimeCoordinator.Current.Status?.Snapshot switch
    {
        null => string.Empty,
        { LastUsableUpdateAt: DateTimeOffset updated } =>
            UiStrings.FormatSourcesLastUpdate(updated.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
        { State: CortexIndexState.NoFolder or CortexIndexState.ConfigurationInvalid } => string.Empty,
        _ => UiStrings.SourcesNotUpdatedYet,
    };

    /// <summary>Gets whether the latest update can be told.</summary>
    public bool HasLastUpdateText => LastUpdateText.Length > 0;

    /// <summary>Gets the label of the link that leads to the folder.</summary>
    public string FolderActionText => HasNoSavedFolder ? UiStrings.SourcesChooseFolder : UiStrings.SourcesChangeFolder;

    /// <summary>Puts the saved folder back in place of the choice.</summary>
    public ICommand CancelFolderCommand => _cancelFolderCommand ??= CreateReportedCommand(
        () =>
        {
            KnowledgeBasePath = _knowledgeBaseBaseline;
            _isStatusDismissed = true;
            NotifyPresentation();
            return Task.CompletedTask;
        },
        () => !IsBusy);

    // A running or failed action speaks before the state of the folder.
    private bool ShowsStatusBeforeFolder => IsStatusReportable &&
        (IsBusy || StatusSeverity is StatusSeverity.Warning or StatusSeverity.Error);

    private bool IsStatusReportable => !_isStatusQuiet && !_isStatusDismissed && StatusMessage.Length > 0;

    private bool IsModeSelected(string wireValue) =>
        string.Equals(SelectedServerMode?.WireValue, wireValue, StringComparison.Ordinal);

    private void SelectMode(string wireValue, bool selected)
    {
        if (selected)
        {
            SelectedServerMode = ServerModeOptions.First(
                option => string.Equals(option.WireValue, wireValue, StringComparison.Ordinal));
        }
    }

    private void NotifyPresentation()
    {
        string[] names =
        [
            nameof(HasBanner), nameof(BannerSeverity), nameof(BannerText), nameof(MainAction),
            nameof(IsSaveFolderMain), nameof(IsChooseFolderMain), nameof(IsConnectAiToolsMain),
            nameof(ShowsConnectAiTools), nameof(ShowsAiToolsCheck), nameof(AiToolsCheckText),
            nameof(InstalledClients), nameof(HasInstalledClients), nameof(HasDiagnostic),
            nameof(ShowSections), nameof(LacksSavedFolder), nameof(DocumentCountText),
            nameof(HasDocumentCount), nameof(LastUpdateText), nameof(HasLastUpdateText),
            nameof(FolderActionText), nameof(HasNoSavedFolder),
        ];
        foreach (string name in names)
        {
            OnPropertyChanged(name);
        }
    }
}
