// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Projects live feature state into a navigable overview and a resumable setup guide.</summary>
public sealed partial class MainViewModel
{
    private AsyncRelayCommand _updateDocuments = null!;
    private DocumentsUpdateFlow _updateFlow = null!;

    /// <summary>Updates optional Confluence sources before indexing local documents.</summary>
    public ICommand UpdateDocumentsCommand => _updateDocuments;

    /// <summary>Gets the observed state of the documents, recovery taking priority over indexing.</summary>
    public DocumentsState DocumentsState
    {
        get
        {
            DocumentsState state = EvaluateDocumentsState();
            // Sources that were not read yet may still ask for a download: nothing is promised meanwhile.
            return state == DocumentsState.Ready && Pages.IsFirstSourceReadPending ? DocumentsState.Checking : state;
        }
    }

    private DocumentsState EvaluateDocumentsState() => DocumentsStateRules.Evaluate(
        IsChecking,
        Settings.IsCliReady,
        _updateFlow.IsRunning || IsReadingEndedRun || IsSeenRunning,
        Report?.State,
        Settings.HasNoSavedFolder,
        BuildAttention().Any(item => item.IsBlocking),
        Report is null ? NeedsIndexing : HasSourcesToCollect);

    private CortexStatusSnapshot? Report => _status?.Snapshot;

    private bool IsReadingEndedRun => _endedRunRead is not null;

    // Not known yet is not the same as missing.
    private bool IsChecking => !Settings.IsCliReady
        ? IsInitializing
        : _status is { HasRead: false } ||
            Report is null && (Settings.IsFolderPending || Pages.IsFirstSourceReadPending);

    /// <summary>Reports <see cref="DocumentsState"/> in words.</summary>
    public string DocumentsStatus => Banner.Title;

    /// <summary>Gets whether documents are verified ready for search.</summary>
    public bool IsDocumentsReady => DocumentsState == DocumentsState.Ready;

    /// <summary>Gets whether the overview requires user attention before continuing.</summary>
    public bool NeedsDocumentsAttention =>
        DocumentsState is DocumentsState.CortexUnavailable or DocumentsState.NeedsAttention;

    /// <summary>Shows the configured local source or an explicit empty state.</summary>
    public string LocalSourcePath => Settings.HasSavedKnowledgeBase ? Settings.SavedKnowledgeBasePath :
        IsChecking ? UiStrings.StatusChecking : UiStrings.ExperienceLocalEmpty;

    /// <summary>Gets whether any stage of a documents update, or the gap between two, is under way.</summary>
    public bool IsUpdateInProgress => _updateFlow.IsRunning || Sync.IsSyncRunning || Pages.IsApplyingSources;

    /// <summary>Gets the retained operation history.</summary>
    public HistoryViewModel History { get; }

    /// <summary>Gets the explicitly requested release checks.</summary>
    public UpdatesViewModel Updates { get; }

    /// <summary>Gets whether the overview is visible.</summary>
    public bool IsHomeVisible => CurrentPage == NavigationPage.Home;

    /// <summary>Gets the overview navigation marker.</summary>
    public bool IsHomeSelected { get => IsHomeVisible; set => SelectFromBinding(value, NavigationPage.Home); }

    /// <summary>Gets whether the history is visible.</summary>
    public bool IsHistoryVisible => CurrentPage == NavigationPage.History;

    /// <summary>Gets the history navigation marker.</summary>
    public bool IsHistorySelected { get => IsHistoryVisible; set => SelectFromBinding(value, NavigationPage.History); }

    /// <summary>Gets the contextual next step without executing a mutation.</summary>
    public ICommand ContinueSetupCommand { get; private set; } = null!;

    /// <summary>Refreshes the overview using existing guarded feature commands.</summary>
    public ICommand RefreshOverviewCommand { get; private set; } = null!;

    /// <summary>Gets the label of the main button, empty when there is none.</summary>
    public string RecommendedAction => Banner.ActionLabel;

    private bool NeedsConfluenceEvidence => Pages.HasConfluenceConfiguration || Sync.CanRunConfluenceActions;
    private bool LocalIndexReady => _updateFlow.IsLocalIndexReady;
    private bool HasSourcesToCollect => Pages.HasConfluenceConfiguration && Pages.HasUncollectedSources &&
        !IsDownloadedAsFarAsPossible(Sync.LastHealth, Sync.ConfluenceConfigWrittenAt);

    // A partial download keeps the old selection fingerprint: asking again would never end.
    internal static bool IsDownloadedAsFarAsPossible(IngestionHealthSnapshot? health, DateTimeOffset? settingsWritten) =>
        health is { ErrorCode: "partial_failure" } && settingsWritten is { } written && health.LastAttemptAt > written;
    private bool NeedsIndexing => Report is { } report
        ? report.State is not (CortexIndexState.Current or CortexIndexState.Unknown) || HasSourcesToCollect
        : !LocalIndexReady || NeedsConfluenceEvidence &&
            (Sync.Freshness.State != IndexFreshnessState.Current || Pages.ReadinessState != SourceReadinessState.Available);

    /// <summary>Gets the observed completion of the persisted configuration step.</summary>
    public string SetupConfigurationState => HasSetupFolder ? UiStrings.GuideDone : UiStrings.GuidePending;

    /// <summary>Gets the observed completion of indexing, without inferring success from a click.</summary>
    public string SetupIndexState => HasSetupIndex ? UiStrings.GuideDone : UiStrings.GuidePending;

    /// <summary>Gets whether a configured section resolves to a folder that no longer exists.</summary>
    public bool HasMissingSectionRoots => Settings.IsCliReady && Settings.HasMissingSectionRoots;

    /// <summary>Names the sections that are no longer indexed because their folder is missing.</summary>
    public string MissingSectionRootsNotice => HasMissingSectionRoots ? Settings.MissingSectionRootsNotice : string.Empty;

    /// <summary>Gets whether the shared daemon endpoint reported an unavailable failure.</summary>
    public bool HasDaemonAttention => Settings.HasDaemonAttention;

    /// <summary>Names the shared daemon endpoint problem when unavailable, or empty otherwise.</summary>
    public string DaemonAttentionNotice => Settings.DaemonAttentionNotice;

    /// <summary>Gets the compact saved server mode text for the Home details expander.</summary>
    public string ServerModeSummary => Settings.HomeServerModeText;

    /// <summary>Gets the compact shared daemon runtime summary for the Home details expander.</summary>
    public string DaemonStatusSummary => Settings.HomeDaemonStatusText;

    private void InitializeOverview()
    {
        _updateFlow = new DocumentsUpdateFlow(
            () => Sync, () => Pages, () => Settings.SavedIndexContext, ShowUpdateProgress, () => _status);
        _updateFlow.Changed += OnUpdateFlowChanged;
        _updateDocuments = CreateReportedCommand(() => _updateFlow.RunAsync(requireDownload: false),
            () => (Settings.HasSavedKnowledgeBase || Report is { KnowledgeBaseExists: true }) &&
                !Settings.IsBusy && !Sync.IsSyncRunning &&
                !Pages.IsApplyingSources && !Pages.IsBusy && !_updateFlow.IsRunning && !IsReadingEndedRun);
        _updateDocuments.ExecutionFailed += (_, _) => _updateFlow.ReportFailure(UpdateStage.IndexFailed);
        InitializeUpdateSteps();
        ConfigureSourceExperience();
        AsyncRelayCommand collect = CreateReportedCommand(() => _updateFlow.RunAsync(requireDownload: true));
        collect.ExecutionFailed += (_, _) => _updateFlow.ReportFailure(UpdateStage.DownloadFailed);
        CollectSourceCommand = collect;
        Settings.PropertyChanged += OnOverviewChanged;
        Sync.PropertyChanged += OnOverviewChanged;
        Sync.StartRefused += OnStartRefused;
        ContinueSetupCommand = CreateReportedCommand(ContinueAsync, () =>
            Banner.Action != HomeAction.Update || _updateDocuments.CanExecute(null));
        // The last change of an update is raised while its command still runs: only the command says when it ended.
        _updateDocuments.CanExecuteChanged += (_, _) => ((AsyncRelayCommand)ContinueSetupCommand).RaiseCanExecuteChanged();
        RefreshOverviewCommand = CreateReportedCommand(() =>
        {
            // The one explicit request to look again, however recent the latest reads are.
            _ = _status?.ReadRequestedAsync();
            RefreshDestination(NavigationPage.Home);
            if (Settings.RefreshCommand.CanExecute(null)) { Settings.RefreshCommand.Execute(null); }
            return Task.CompletedTask;
        });
    }

    // Runs or opens what the banner says, nothing else.
    private Task ContinueAsync()
    {
        HomeBanner banner = Banner;
        switch (banner.Action)
        {
            case HomeAction.Update:
                // Not awaited: the update lasts minutes and reports its own failures.
                _updateDocuments.Execute(null);
                break;
            case HomeAction.Refresh:
                RefreshOverviewCommand.Execute(null);
                break;
            case HomeAction.Open:
                OpenPageSection(banner.Destination, banner.Section);
                break;
            default:
                // The button is collapsed, but the shortcut to the settings stays while nothing is known.
                if (DocumentsState == DocumentsState.Checking && !Settings.IsCliReady)
                {
                    Navigate(NavigationPage.Settings);
                }

                break;
        }

        return Task.CompletedTask;
    }

    /// <summary>Collects configured sources and indexes only after an observed successful collection.</summary>
    public ICommand CollectSourceCommand { get; private set; } = null!;

    private bool _sourceNavigation;

    /// <summary>Reports collection and indexing as separate observed stages.</summary>
    public string SourceProgress => IsUpdatingElsewhere && !Sync.IsSyncRunning
        ? DocumentsStateRules.Describe(UpdateStage.OtherUpdateRunning)
        : DocumentsStateRules.Describe(_updateFlow.Stage);

    /// <summary>Offers search after the shared workflow confirms indexing.</summary>
    public bool ShowSearchAfterUpdate => _updateFlow.Stage == UpdateStage.Done && !NeedsIndexing;

    private void ConfigureSourceExperience()
    {
        PagesViewModel owner = Pages;
        owner.ApplySourcesAsync = async () =>
        {
            // Without Confluence there is nothing to download: requiring it could never succeed.
            if (ReferenceEquals(owner, Pages)) { await _updateFlow.RunAsync(owner.HasConfluenceConfiguration); }
        };
        owner.SetIndexEvidence(_updateFlow.Evidence);
        owner.PropertyChanged += OnSourceOverviewChanged;
    }

    private void ShowUpdateProgress()
    {
        // The update refreshes the page itself, so opening it must not refresh it a second time.
        _sourceNavigation = true;
        try { Navigate(NavigationPage.LocalKnowledgeBase); }
        finally { _sourceNavigation = false; }
    }

    private void OnUpdateFlowChanged(object? sender, EventArgs eventArgs)
    {
        TrackStage();
        OnPropertyChanged(nameof(SourceProgress));
        RefreshOverview();
        EvaluateWatch();
    }

    private void OnSourceOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PagesViewModel.HasSourceError) or nameof(PagesViewModel.SourceReadiness)
            or nameof(PagesViewModel.IsApplyingSources) or nameof(PagesViewModel.HasConfluenceConfiguration)
            or nameof(PagesViewModel.IsFirstSourceReadPending))
        { RaiseDocumentsState(); }
        else if (e.PropertyName == nameof(PagesViewModel.IsBusy))
        { _updateDocuments.RaiseCanExecuteChanged(); }
    }

    private void OnOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The shell wrote this line itself: nothing else changed.
        if (ReferenceEquals(sender, Settings) && e.PropertyName
            is nameof(SettingsViewModel.LastUpdateText) or nameof(SettingsViewModel.HasLastUpdateText))
        { return; }
        // Test the values: the same names are also raised before Cortex was checked.
        if (ReferenceEquals(sender, Settings) && IsInitializing && (Settings.IsCliReady || Settings.NeedsCliSetup))
        { IsInitializing = false; }
        if (ReferenceEquals(sender, Scheduling) && e.PropertyName == nameof(SchedulingViewModel.TaskSnapshot))
        { EvaluateFollow(); }
        if (ReferenceEquals(sender, Settings) && e.PropertyName == nameof(SettingsViewModel.HomeServerModeText))
        { GiveSearchItsServiceSettings(); }
        if (e.PropertyName == nameof(SettingsViewModel.SavedIndexContext) &&
            (Report is null ? !LocalIndexReady : NeedsIndexing) && _updateFlow.Stage == UpdateStage.Done)
        { _updateFlow.Reset(); }
        // An update started from another page ends here; the flow reads for its own.
        if (e.PropertyName == nameof(SyncViewModel.IsSyncRunning) && ReferenceEquals(sender, Sync) &&
            !Sync.IsSyncRunning && !_updateFlow.IsRunning)
        { ReadEndedRun(); }
        // The health file is read with this screen, and a run may end without the screen seeing it run.
        if (ReferenceEquals(sender, Sync)) { ForgetEndedFailure(); }
        RefreshOverview();
    }

    private void ObserveStatus(CompanionRuntimeStatus? status)
    {
        if (_status is not null)
        {
            _status.Changed -= OnStatusRead;
            _status.IsReadingChanged -= OnIsReadingChanged;
        }

        _status = status;
        _endedRunRead = null;
        if (_status is not null)
        {
            _status.Changed += OnStatusRead;
            _status.IsReadingChanged += OnIsReadingChanged;
        }

        OnPropertyChanged(nameof(IsReading));
        _failedReadings = 0;
        _wasUpdatingElsewhere = false;
        EvaluateWatch();
    }

    private void OnIsReadingChanged(object? sender, EventArgs eventArgs) => OnPropertyChanged(nameof(IsReading));

    private void OnStatusRead(object? sender, EventArgs eventArgs)
    {
        if (Report is not null && NeedsIndexing && !_updateFlow.IsRunning && _updateFlow.Stage == UpdateStage.Done)
        { _updateFlow.Reset(); }
        ObserveReading();
        ForgetEndedFailure();
        OnPropertyChanged(nameof(SourceProgress));
        RefreshOverview();
        EvaluateWatch();
    }

    private void RaiseDocumentsState()
    {
        OnPropertyChanged(nameof(DocumentsState));
        OnPropertyChanged(nameof(DocumentsStatus));
        OnPropertyChanged(nameof(IsDocumentsReady));
        OnPropertyChanged(nameof(NeedsDocumentsAttention));
        OnPropertyChanged(nameof(RecommendedAction));
        OnPropertyChanged(nameof(ShowSearchAfterUpdate));
        OnPropertyChanged(nameof(IsUpdateInProgress));
        _updateDocuments?.RaiseCanExecuteChanged();
        // Raised while the screens are built, before the commands of Home exist.
        if (_attentionCommands is not null)
        {
            RefreshHome();
            Search.DocumentsState = DocumentsState;
            RaiseUpdateSteps();
            (ContinueSetupCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        }
    }

    private void RefreshOverview()
    {
        Pages.SetIndexEvidence(_updateFlow.Evidence);
        Pages.SetLastDownload(Sync.LastHealth);
        Pages.SetRuntimeBusy(Sync.IsSyncRunning);
        RaiseDocumentsState();
        OnPropertyChanged(nameof(LocalSourcePath));
        OnPropertyChanged(nameof(SetupConfigurationState));
        OnPropertyChanged(nameof(SetupIndexState));
        OnPropertyChanged(nameof(HasMissingSectionRoots));
        OnPropertyChanged(nameof(MissingSectionRootsNotice));
        OnPropertyChanged(nameof(HasDaemonAttention));
        OnPropertyChanged(nameof(DaemonAttentionNotice));
        OnPropertyChanged(nameof(ServerModeSummary));
        OnPropertyChanged(nameof(DaemonStatusSummary));
    }
}
