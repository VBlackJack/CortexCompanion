// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Projects what the Synchronization page shows of the update and of the documents.</summary>
public sealed partial class MainViewModel
{
    // The report of an update and the date Cortex keeps of it are written at slightly different moments.
    private static readonly TimeSpan SameUpdateTolerance = TimeSpan.FromMinutes(1);

    private IReadOnlyList<UpdateStep> _updateSteps = [];
    private IReadOnlyList<AttentionItem> _confluenceAttention = [];
    private OperationHistoryEntry? _newestDocumentsRun;
    private (string?, bool, DateTimeOffset?, DateTimeOffset?)? _lastUpdateKey;

    /// <summary>Gets the command that reads the state of the documents and of the runs again.</summary>
    public ICommand RefreshUpdateCommand { get; private set; } = null!;

    /// <summary>Gets the steps of the update under way, empty when this window follows none.</summary>
    public IReadOnlyList<UpdateStep> UpdateSteps => _updateSteps;

    /// <summary>Gets whether the steps take the place of the banner.</summary>
    public bool ShowsUpdateSteps => _updateSteps.Count > 0;

    /// <summary>Gets whether the banner of the documents state is shown.</summary>
    public bool ShowsSyncBanner => !ShowsUpdateSteps;

    /// <summary>Gets the line about closing under the step in progress.</summary>
    public string ClosingLine => UpdateStepRules.ClosingLine(Facts);

    /// <summary>Gets whether closing the window now would keep a step from running.</summary>
    public bool ClosingLosesAStep => UpdateStepRules.ClosingLosesAStep(Facts);

    /// <summary>Gets the label of the main button of Synchronization, empty when there is none.</summary>
    /// <remarks>A button that would open the page already open is left out.</remarks>
    public string SyncActionLabel => IsReadyWithoutAction || UpdateReplacesRefresh
        ? UiStrings.ExperienceUpdate
        : Banner.Action == HomeAction.Open && Banner.Destination == NavigationPage.LocalKnowledgeBase
            ? string.Empty
            : Banner.ActionLabel;

    /// <summary>Gets the command of that button.</summary>
    public ICommand SyncActionCommand => IsReadyWithoutAction || UpdateReplacesRefresh
        ? UpdateDocumentsCommand
        // This refresh waits for the answer, so the button stays greyed until then.
        : Banner.Action == HomeAction.Refresh ? RefreshUpdateCommand : ContinueSetupCommand;

    /// <summary>Gets whether the banner has a button on this page.</summary>
    public bool HasSyncAction => SyncActionLabel.Length > 0;

    /// <summary>Gets whether the line saying what an update does follows the button that starts one.</summary>
    public bool ShowsUpdateHelp => IsReadyWithoutAction || Banner.Action == HomeAction.Update || OffersUpdateHere;

    /// <summary>Gets whether the link to Search follows the banner.</summary>
    public bool ShowsSearchLink => ShowsSyncBanner && IsReadyWithoutAction;

    /// <summary>Gets what an update does, with or without Confluence.</summary>
    public string UpdateHelp => Pages.HasConfluenceConfiguration
        ? UiStrings.ExperienceUpdateHelp
        : UiStrings.ExperienceUpdateHelpLocal;

    /// <summary>Gets whether the result of the latest run is shown under the card.</summary>
    /// <remarks>
    /// An older run stays in History. A refused update is worth saying while the other one is seen running,
    /// a refused step also when nothing is, and any other result says nothing while documents are being updated.
    /// </remarks>
    public bool ShowsResultLine => !IsUpdateInProgress && (IsStepRefused ||
        Sync.ShowsRunResult && Sync.IsResultOfThisWindow && !BannerSaysTheResult &&
        (Sync.LastRunWasLocked ? IsSeenRunning : DocumentsState != DocumentsState.Updating));

    /// <summary>Gets when the documents were last updated, and what that update did when known.</summary>
    public string LastUpdateLine
    {
        get
        {
            if (LastUsableUpdate is not { } moment)
            {
                return string.Empty;
            }

            string line = UiStrings.FormatHomeLastUpdate(UiStrings.FormatHomeDate(moment, Clock()));
            if (_newestDocumentsRun is not { StartedAt: { } started, CompletedAt: { } completed } run ||
                moment < started - SameUpdateTolerance || moment > completed + SameUpdateTolerance)
            {
                return line;
            }

            string counts = HistoryText.CountsSentence(run.Counts, run.Outcome == HistoryOutcome.Succeeded);
            return counts.Length == 0 ? line : UiStrings.FormatSyncLastUpdateWithCounts(line, counts);
        }
    }

    /// <summary>Gets what needs an action for Confluence.</summary>
    public IReadOnlyList<AttentionItem> ConfluenceAttention => _confluenceAttention;

    /// <summary>Gets whether the details of Confluence open by themselves, to show the pages not read.</summary>
    public bool OpensConfluenceDetails => _confluenceAttention.Any(item => item.Cause == AttentionCause.PagesNotRead) ||
        Banner.Cause == AttentionCause.PagesNotRead;

    /// <summary>Gets whether Confluence is set up, which adds a step and two sections.</summary>
    public bool ShowsConfluenceSections => Pages.HasConfluenceConfiguration;

    private bool IsReadyWithoutAction => DocumentsState == DocumentsState.Ready && !Banner.HasAction;

    private UpdateFacts Facts => new(
        _updateFlow.IsRunning,
        _updateFlow.Stage,
        _updateFlow.HasDownloadStep,
        _updateFlow.DownloadFailure,
        Sync.RunningKind,
        IsUpdateInProgress)
    {
        IsFinishing = _updateFlow.IsFinishing,
        DownloadState = _updateFlow.DownloadState,
        IndexState = _updateFlow.IndexState,
    };

    private void InitializeUpdateSteps()
    {
        RefreshUpdateCommand = CreateReportedCommand(async () =>
        {
            if (_status is not null)
            {
                await _status.ReadRequestedAsync();
            }

            // After the status: the automatic update may have started or ended since the latest look.
            // A failure here is not one of the followed readings, so only a success is counted.
            if (await Scheduling.ReadQuietlyAsync())
            {
                _taskReadFailures = 0;
            }

            _lastUpdateKey = null;
            if (Sync.RefreshCommand is AsyncRelayCommand refresh)
            {
                await refresh.ExecuteAsync(null);
            }

            RaiseUpdateSteps();
        });
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CurrentPage) && _attentionCommands is not null)
            {
                if (!IsLocalKnowledgeBaseVisible) { _refusedStep = null; }
                RaiseUpdateSteps();
            }
        };
    }

    private void RaiseUpdateSteps()
    {
        // Once something is seen running, the page follows it and the refusal has been said.
        if (_updateFlow.IsRunning || IsSeenRunning) { _refusedStep = null; }

        // The same list is kept while its steps are equal, so that the focus stays on "Stop".
        IReadOnlyList<UpdateStep> steps = UpdateStepRules.Steps(Facts);
        if (!steps.SequenceEqual(_updateSteps))
        {
            _updateSteps = steps;
            OnPropertyChanged(nameof(UpdateSteps));
        }

        IReadOnlyList<AttentionItem> attention =
            DocumentsState is DocumentsState.Checking or DocumentsState.CortexUnavailable
                ? []
                : [.. BuildAttention().Where(item => IsConfluenceCause(item.Cause) &&
                    !(IsDownloadStepOpen && IsDownloadOutcomeCause(item.Cause)) &&
                    (ShowsUpdateSteps || item.Cause != Banner.Cause))];
        if (!attention.SequenceEqual(_confluenceAttention))
        {
            _confluenceAttention = attention;
            OnPropertyChanged(nameof(ConfluenceAttention));
        }

        OnPropertyChanged(nameof(ShowsUpdateSteps));
        OnPropertyChanged(nameof(ShowsSyncBanner));
        OnPropertyChanged(nameof(ClosingLine));
        OnPropertyChanged(nameof(ClosingLosesAStep));
        OnPropertyChanged(nameof(SyncActionLabel));
        OnPropertyChanged(nameof(SyncActionCommand));
        OnPropertyChanged(nameof(HasSyncAction));
        OnPropertyChanged(nameof(ShowsSearchLink));
        OnPropertyChanged(nameof(ShowsUpdateHelp));
        OnPropertyChanged(nameof(UpdateHelp));
        OnPropertyChanged(nameof(ShowsResultLine));
        OnPropertyChanged(nameof(ResultLine));
        OnPropertyChanged(nameof(SyncBannerDetail));
        OnPropertyChanged(nameof(ShowsSecondUpdate));
        AnnounceSyncBanner();
        OnPropertyChanged(nameof(LastUpdateLine));
        OnPropertyChanged(nameof(OpensConfluenceDetails));
        OnPropertyChanged(nameof(ShowsConfluenceSections));
        ReadNewestDocumentsRunIfChanged();
    }

    private static bool IsConfluenceCause(AttentionCause cause) => cause is AttentionCause.ConfluenceAccess or
        AttentionCause.ConfluenceDownloadFailed or AttentionCause.PagesNotRead or AttentionCause.EmptySpace or
        AttentionCause.ConfluenceAccessExpiresSoon or AttentionCause.ConfluenceSettingsUnreadable;

    // Only the page that shows the counts reads the run behind them, and only when something changed.
    private void ReadNewestDocumentsRunIfChanged()
    {
        if (!IsLocalKnowledgeBaseVisible)
        {
            return;
        }

        (string?, bool, DateTimeOffset?, DateTimeOffset?) key = (Sync.LastRun?.Handle.RunId,
            Sync.LastRun?.IsRunning == true, Sync.Freshness.LastIndexAt, Report?.LastUsableUpdateAt);
        if (key == _lastUpdateKey)
        {
            return;
        }

        _lastUpdateKey = key;
        _ = ReadNewestDocumentsRunAsync();
    }

    private async Task ReadNewestDocumentsRunAsync()
    {
        try
        {
            _newestDocumentsRun = await History.ReadNewestDocumentsRunAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("The counts of the last update could not be read", exception);
            _newestDocumentsRun = null;
        }

        OnPropertyChanged(nameof(LastUpdateLine));
    }
}
