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
    private bool _isUpdatingDocuments;

    /// <summary>Updates optional Confluence sources before indexing local documents.</summary>
    public ICommand UpdateDocumentsCommand => _updateDocuments;

    /// <summary>Reports only observed readiness, with recovery taking priority over indexing.</summary>
    public string DocumentsStatus => !Settings.IsCliReady ? (IsInitializing ? UiStrings.ExperienceInitializing : UiStrings.ExperienceAttention) :
        !Settings.HasSavedKnowledgeBase ? UiStrings.ExperienceSetup :
        _isUpdatingDocuments || Sync.IsSyncRunning ? UiStrings.ExperienceWorking :
        RequiresAttention ? UiStrings.ExperienceAttention :
        NeedsIndexing ? UiStrings.ExperiencePending : UiStrings.ExperienceReady;

    /// <summary>Gets whether documents are verified ready for search.</summary>
    public bool IsDocumentsReady => DocumentsStatus == UiStrings.ExperienceReady;

    /// <summary>Gets whether the overview requires user attention before continuing.</summary>
    public bool NeedsDocumentsAttention => DocumentsStatus == UiStrings.ExperienceAttention;

    /// <summary>Shows the configured local source or an explicit empty state.</summary>
    public string LocalSourcePath => Settings.HasSavedKnowledgeBase ? Settings.SavedKnowledgeBasePath : UiStrings.ExperienceLocalEmpty;

    /// <summary>Allows the user to reopen or collapse the guide without losing progress.</summary>
    public bool IsGuideExpanded { get => _isGuideExpanded; set => SetProperty(ref _isGuideExpanded, value); }

    /// <summary>Gets whether any stage of a documents update, or the gap between two, is under way.</summary>
    public bool IsUpdateInProgress => _isUpdatingDocuments || Sync.IsSyncRunning || Pages.IsApplyingSources;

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
        _isUpdatingDocuments || Sync.IsSyncRunning ? UiStrings.GuideObserve :
        RequiresAttention ? UiStrings.ExperienceRecover :
        NeedsIndexing ? UiStrings.ExperienceUpdate : UiStrings.GuideSearch;

    private bool RequiresAttention => Sync.HasRecoveryAction || Pages.HasSourceError || Pages.SourceReadiness == UiStrings.SourcesAttention ||
        Sync.HealthStatus == UiStrings.SyncHealthError || Sync.HealthStatus == UiStrings.SyncHealthDegraded ||
        SourceProgress == UiStrings.FlowCollectionUnconfirmed || SourceProgress == UiStrings.FlowCollectionUnavailable;

    private bool NeedsConfluenceEvidence => Pages.HasConfluenceConfiguration || Sync.CanRunConfluenceActions;
    private bool LocalIndexReady => Sync.Freshness.MatchesLocalConfiguration(Settings.SavedIndexContext);
    private bool NeedsIndexing => !LocalIndexReady ||
        NeedsConfluenceEvidence && (Sync.Freshness.Status != UiStrings.FreshnessCurrent || Pages.SourceReadiness != UiStrings.SourcesAvailable);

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
        _updateDocuments = CreateReportedCommand(UpdateDocumentsAsync, () => Settings.HasSavedKnowledgeBase &&
            !Settings.IsBusy && !Sync.IsSyncRunning && !Pages.IsApplyingSources && !Pages.IsBusy && !_isUpdatingDocuments);
        _updateDocuments.ExecutionFailed += (_, _) => SourceProgress = UiStrings.FlowIndexUnconfirmed;
        ConfigureSourceExperience();
        AsyncRelayCommand collect = CreateReportedCommand(CollectSourceAsync);
        collect.ExecutionFailed += (_, _) => SourceProgress = UiStrings.FlowCollectionUnconfirmed;
        CollectSourceCommand = collect;
        Settings.PropertyChanged += OnOverviewChanged;
        Sync.PropertyChanged += OnOverviewChanged;
        ContinueSetupCommand = CreateReportedCommand(() =>
        {
            // Not awaited: the update lasts minutes and reports its own failures.
            if (Settings.HasSavedKnowledgeBase && !RequiresAttention && NeedsIndexing && _updateDocuments.CanExecute(null))
            { _updateDocuments.Execute(null); return Task.CompletedTask; }
            Navigate(!Settings.IsCliReady || !Settings.HasSavedKnowledgeBase ? NavigationPage.Settings :
                Sync.IsSyncRunning || _isUpdatingDocuments || RequiresAttention || NeedsIndexing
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

    private string _sourceProgress = string.Empty;
    private bool _sourceNavigation;
    /// <summary>Reports collection and indexing as separate observed stages.</summary>
    public string SourceProgress
    {
        get => _sourceProgress;
        private set
        {
            if (SetProperty(ref _sourceProgress, value)) { RaiseDocumentsState(); }
        }
    }

    /// <summary>Offers search after the shared workflow confirms indexing.</summary>
    public bool ShowSearchAfterUpdate => SourceProgress == UiStrings.FlowSearchReady && !NeedsIndexing;

    private void ConfigureSourceExperience()
    {
        PagesViewModel owner = Pages;
        owner.ApplySourcesAsync = async () => { if (ReferenceEquals(owner, Pages)) { await CollectSourceAsync(); } };
        owner.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
        owner.PropertyChanged += OnSourceOverviewChanged;
    }

    private async Task UpdateDocumentsAsync()
    {
        if (_isUpdatingDocuments || Sync.IsSyncRunning || Pages.IsApplyingSources) { return; }
        _isUpdatingDocuments = true;
        SourceProgress = UiStrings.ExperienceChecking;
        RefreshOverview();
        PagesViewModel owner = Pages;
        owner.BeginSourceUpdate();
        try { await CollectSourceCoreAsync(requireConfluence: false); }
        finally
        {
            owner.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
            try { await owner.EndSourceUpdateAsync(ReferenceEquals(owner, Pages) && SourceProgress == UiStrings.FlowSearchReady); }
            finally { _isUpdatingDocuments = false; RefreshOverview(); }
        }
    }

    private async Task CollectSourceAsync()
    {
        PagesViewModel owner = Pages;
        if (owner.IsApplyingSources || Sync.IsSyncRunning) { return; }
        SourceProgress = UiStrings.FlowCollecting;
        owner.BeginSourceUpdate();
        try { await CollectSourceCoreAsync(); }
        finally
        {
            bool succeeded = ReferenceEquals(owner, Pages) && SourceProgress == UiStrings.FlowSearchReady;
            owner.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
            await owner.EndSourceUpdateAsync(succeeded);
        }
    }

    private async Task CollectSourceCoreAsync(bool requireConfluence = true)
    {
        SyncViewModel runtime = Sync;
        _sourceNavigation = true;
        try { Navigate(NavigationPage.LocalKnowledgeBase); }
        finally { _sourceNavigation = false; }
        await ((AsyncRelayCommand)runtime.RefreshCommand).ExecuteAsync(null);
        if (!ReferenceEquals(runtime, Sync)) { SourceProgress = UiStrings.FlowIndexUnconfirmed; return; }
        // A failed download is remembered: the documents already on disk are still prepared.
        string? downloadFailure = null;
        if (requireConfluence || runtime.CanRunConfluenceActions || Pages.HasConfluenceConfiguration)
        {
            if (!runtime.ConfluenceSyncCommand.CanExecute(null))
            { downloadFailure = UiStrings.FlowCollectionUnavailable; }
            else
            {
                SourceProgress = UiStrings.FlowCollecting;
                await ((AsyncRelayCommand)runtime.ConfluenceSyncCommand).ExecuteAsync(null);
                if (!ReferenceEquals(runtime, Sync)) { SourceProgress = UiStrings.FlowCollectionUnconfirmed; return; }
                if (runtime.LastRunCancelled) { SourceProgress = UiStrings.FlowStopped; return; }
                if (!runtime.LastRunSucceeded) { downloadFailure = UiStrings.FlowCollectionUnconfirmed; }
            }
        }
        SourceProgress = UiStrings.FlowIndexing;
        if (!runtime.SyncCommand.CanExecute(null))
        {
            SourceProgress = UiStrings.FlowIndexUnconfirmed;
            return;
        }
        await ((AsyncRelayCommand)runtime.SyncCommand).ExecuteAsync(null);
        if (ReferenceEquals(runtime, Sync) && runtime.LastRunCancelled) { SourceProgress = UiStrings.FlowStopped; return; }
        bool indexed = ReferenceEquals(runtime, Sync) && runtime.LastRunSucceeded;
        if (downloadFailure is not null)
        {
            SourceProgress = indexed ? downloadFailure : UiStrings.FlowIndexUnconfirmed;
            return;
        }
        SourceProgress = indexed && LocalIndexReady &&
            (!NeedsConfluenceEvidence || runtime.Freshness.Status == UiStrings.FreshnessCurrent)
            ? UiStrings.FlowSearchReady : UiStrings.FlowIndexUnconfirmed;
    }

    private void OnSourceOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PagesViewModel.HasSourceError) or nameof(PagesViewModel.SourceReadiness)
            or nameof(PagesViewModel.IsApplyingSources))
        { RaiseDocumentsState(); }
        if (e.PropertyName is nameof(PagesViewModel.IsBusy) or nameof(PagesViewModel.IsApplyingSources) or nameof(PagesViewModel.HasConfluenceConfiguration))
        { _updateDocuments?.RaiseCanExecuteChanged(); }
    }

    private void OnOverviewChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.SavedIndexContext) && !LocalIndexReady && SourceProgress == UiStrings.FlowSearchReady)
        { SourceProgress = string.Empty; }
        RefreshOverview();
    }

    private void RaiseDocumentsState()
    {
        OnPropertyChanged(nameof(DocumentsStatus));
        OnPropertyChanged(nameof(IsDocumentsReady));
        OnPropertyChanged(nameof(NeedsDocumentsAttention));
        OnPropertyChanged(nameof(RecommendedAction));
        OnPropertyChanged(nameof(ShowSearchAfterUpdate));
        OnPropertyChanged(nameof(IsUpdateInProgress));
    }

    private void RefreshOverview()
    {
        Pages.SetIndexEvidence(Sync.Freshness with { LatestLocalRunSucceeded = LocalIndexReady });
        Pages.SetRuntimeBusy(Sync.IsSyncRunning);
        RaiseDocumentsState();
        OnPropertyChanged(nameof(LocalSourcePath));
        _updateDocuments?.RaiseCanExecuteChanged();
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
