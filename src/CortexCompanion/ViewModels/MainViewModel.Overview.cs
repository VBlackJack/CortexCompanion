// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Projects live feature state into a navigable overview and a resumable setup guide.</summary>
public sealed partial class MainViewModel
{
    private bool _isGuideExpanded = true;
    private AsyncRelayCommand _updateDocuments = null!;
    private DocumentsUpdateFlow _updateFlow = null!;

    /// <summary>Updates optional Confluence sources before indexing local documents.</summary>
    public ICommand UpdateDocumentsCommand => _updateDocuments;

    /// <summary>Gets the observed state of the documents, recovery taking priority over indexing.</summary>
    public DocumentsState DocumentsState => DocumentsStateRules.Evaluate(
        Settings.IsCliReady,
        IsInitializing,
        Settings.HasSavedKnowledgeBase,
        _updateFlow.IsRunning || Sync.IsSyncRunning,
        RequiresAttention,
        NeedsIndexing);

    /// <summary>Reports <see cref="DocumentsState"/> in words.</summary>
    public string DocumentsStatus => DocumentsStateRules.Describe(DocumentsState);

    /// <summary>Gets whether documents are verified ready for search.</summary>
    public bool IsDocumentsReady => DocumentsState == DocumentsState.Ready;

    /// <summary>Gets whether the overview requires user attention before continuing.</summary>
    public bool NeedsDocumentsAttention =>
        DocumentsState is DocumentsState.CortexUnavailable or DocumentsState.NeedsAttention;

    /// <summary>Shows the configured local source or an explicit empty state.</summary>
    public string LocalSourcePath => Settings.HasSavedKnowledgeBase ? Settings.SavedKnowledgeBasePath : UiStrings.ExperienceLocalEmpty;

    /// <summary>Allows the user to reopen or collapse the guide without losing progress.</summary>
    public bool IsGuideExpanded { get => _isGuideExpanded; set => SetProperty(ref _isGuideExpanded, value); }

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

    /// <summary>Gets the recommended action based only on observed state.</summary>
    public string RecommendedAction => !Settings.IsCliReady || !Settings.HasSavedKnowledgeBase ? UiStrings.GuideConfigure :
        _updateFlow.IsRunning || Sync.IsSyncRunning ? UiStrings.GuideObserve :
        RequiresAttention ? UiStrings.ExperienceRecover :
        NeedsIndexing ? UiStrings.ExperienceUpdate : UiStrings.GuideSearch;

    private bool RequiresAttention => Sync.HasRecoveryAction || Pages.HasSourceError ||
        Pages.ReadinessState == SourceReadinessState.Attention ||
        Sync.HealthState is SyncHealthState.Error or SyncHealthState.Degraded ||
        _updateFlow.Stage is UpdateStage.DownloadFailed or UpdateStage.DownloadUnavailable;

    private bool NeedsConfluenceEvidence => Pages.HasConfluenceConfiguration || Sync.CanRunConfluenceActions;
    private bool LocalIndexReady => _updateFlow.IsLocalIndexReady;
    private bool NeedsIndexing => !LocalIndexReady ||
        NeedsConfluenceEvidence &&
        (Sync.Freshness.State != IndexFreshnessState.Current || Pages.ReadinessState != SourceReadinessState.Available);

    /// <summary>Gets the observed completion of the persisted configuration step.</summary>
    public string SetupConfigurationState => Settings.HasSavedKnowledgeBase ? UiStrings.GuideDone : UiStrings.GuidePending;

    /// <summary>Gets the observed completion of indexing, without inferring success from a click.</summary>
    public string SetupIndexState => LocalIndexReady ? UiStrings.GuideDone : UiStrings.GuidePending;

    /// <summary>Gets whether the confirmed index left some unreadable sources out.</summary>
    public bool HasSkippedSources => LocalIndexReady && Sync.Freshness.SkippedSourceCount > 0;

    /// <summary>Names how many sources the confirmed index could not read, or nothing when all were read.</summary>
    public string SkippedSourcesNotice => HasSkippedSources
        ? UiStrings.FormatExperienceSourcesSkipped(Sync.Freshness.SkippedSourceCount) : string.Empty;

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

    /// <summary>
    /// Gets whether the confirmed index could not reach a configured section. The live Settings
    /// listing names the section more precisely, so this run evidence only shows without it.
    /// </summary>
    public bool HasUnavailableSections => LocalIndexReady && Sync.Freshness.UnavailableSectionCount > 0 && !HasMissingSectionRoots;

    /// <summary>Names how many configured sections the confirmed index could not reach.</summary>
    public string UnavailableSectionsNotice => HasUnavailableSections
        ? UiStrings.FormatExperienceSectionsUnavailable(Sync.Freshness.UnavailableSectionCount) : string.Empty;

    private void InitializeOverview()
    {
        _updateFlow = new DocumentsUpdateFlow(() => Sync, () => Pages, () => Settings.SavedIndexContext, ShowUpdateProgress);
        _updateFlow.Changed += OnUpdateFlowChanged;
        _updateDocuments = CreateReportedCommand(() => _updateFlow.RunAsync(requireDownload: false),
            () => Settings.HasSavedKnowledgeBase && !Settings.IsBusy && !Sync.IsSyncRunning &&
                !Pages.IsApplyingSources && !Pages.IsBusy && !_updateFlow.IsRunning);
        _updateDocuments.ExecutionFailed += (_, _) => _updateFlow.ReportFailure(UpdateStage.IndexFailed);
        ConfigureSourceExperience();
        AsyncRelayCommand collect = CreateReportedCommand(() => _updateFlow.RunAsync(requireDownload: true));
        collect.ExecutionFailed += (_, _) => _updateFlow.ReportFailure(UpdateStage.DownloadFailed);
        CollectSourceCommand = collect;
        Settings.PropertyChanged += OnOverviewChanged;
        Sync.PropertyChanged += OnOverviewChanged;
        ContinueSetupCommand = CreateReportedCommand(() =>
        {
            // Not awaited: the update lasts minutes and reports its own failures.
            if (Settings.HasSavedKnowledgeBase && !RequiresAttention && NeedsIndexing && _updateDocuments.CanExecute(null))
            { _updateDocuments.Execute(null); return Task.CompletedTask; }
            Navigate(!Settings.IsCliReady || !Settings.HasSavedKnowledgeBase ? NavigationPage.Settings :
                Sync.IsSyncRunning || _updateFlow.IsRunning || RequiresAttention || NeedsIndexing
                    ? NavigationPage.LocalKnowledgeBase : NavigationPage.Search);
            return Task.CompletedTask;
        });
        RefreshOverviewCommand = CreateReportedCommand(() =>
        {
            RefreshDestination(NavigationPage.Home);
            return Task.CompletedTask;
        });
    }

    /// <summary>Collects configured sources and indexes only after an observed successful collection.</summary>
    public ICommand CollectSourceCommand { get; private set; } = null!;

    private bool _sourceNavigation;

    /// <summary>Reports collection and indexing as separate observed stages.</summary>
    public string SourceProgress => DocumentsStateRules.Describe(_updateFlow.Stage);

    /// <summary>Offers search after the shared workflow confirms indexing.</summary>
    public bool ShowSearchAfterUpdate => _updateFlow.Stage == UpdateStage.Done && !NeedsIndexing;

    private void ConfigureSourceExperience()
    {
        PagesViewModel owner = Pages;
        owner.ApplySourcesAsync = async () =>
        {
            if (ReferenceEquals(owner, Pages)) { await _updateFlow.RunAsync(requireDownload: true); }
        };
        owner.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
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
        OnPropertyChanged(nameof(SourceProgress));
        RefreshOverview();
    }

    private void OnSourceOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PagesViewModel.HasSourceError) or nameof(PagesViewModel.SourceReadiness)
            or nameof(PagesViewModel.IsApplyingSources) or nameof(PagesViewModel.HasConfluenceConfiguration))
        { RaiseDocumentsState(); }
        else if (e.PropertyName == nameof(PagesViewModel.IsBusy))
        { _updateDocuments.RaiseCanExecuteChanged(); }
    }

    private void OnOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SavedIndexContext) && !LocalIndexReady && _updateFlow.Stage == UpdateStage.Done)
        { _updateFlow.Reset(); }
        RefreshOverview();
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
    }

    private void RefreshOverview()
    {
        Pages.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
        Pages.SetRuntimeBusy(Sync.IsSyncRunning);
        RaiseDocumentsState();
        OnPropertyChanged(nameof(LocalSourcePath));
        OnPropertyChanged(nameof(SetupConfigurationState));
        OnPropertyChanged(nameof(SetupIndexState));
        OnPropertyChanged(nameof(HasSkippedSources));
        OnPropertyChanged(nameof(SkippedSourcesNotice));
        OnPropertyChanged(nameof(HasMissingSectionRoots));
        OnPropertyChanged(nameof(MissingSectionRootsNotice));
        OnPropertyChanged(nameof(HasUnavailableSections));
        OnPropertyChanged(nameof(UnavailableSectionsNotice));
        OnPropertyChanged(nameof(HasDaemonAttention));
        OnPropertyChanged(nameof(DaemonAttentionNotice));
        OnPropertyChanged(nameof(ServerModeSummary));
        OnPropertyChanged(nameof(DaemonStatusSummary));
    }
}
