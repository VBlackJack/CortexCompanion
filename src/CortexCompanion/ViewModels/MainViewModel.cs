// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates persistent navigation and atomically applied CLI-bound feature graphs.</summary>
public sealed partial class MainViewModel : ViewModelBase
{
    private readonly ICompanionRuntimeCoordinator _runtimeCoordinator;
    private PagesViewModel _pages;
    private SyncViewModel _sync;
    private SchedulingViewModel _scheduling;
    private CompanionRuntimeStatus? _status;
    private NavigationPage _currentPage = NavigationPage.Home;
    private string _handshakeStatusText = UiStrings.HandshakePending;
    private bool _isReadOnly = true;
    private bool _isInitializing = true;

    /// <summary>Initializes an immediately displayable shell around the pending runtime.</summary>
    public MainViewModel(
        ICompanionRuntimeCoordinator runtimeCoordinator,
        SettingsViewModel settings,
        HistoryViewModel? history = null,
        UpdatesViewModel? updates = null)
    {
        _runtimeCoordinator = runtimeCoordinator ?? throw new ArgumentNullException(nameof(runtimeCoordinator));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        CompanionRuntime pending = _runtimeCoordinator.Current;
        _pages = pending.Pages;
        _sync = pending.Sync;
        _scheduling = pending.Scheduling;
        Search = pending.Search;
        _runtimeCoordinator.RuntimeChanged += OnRuntimeChanged;
        NavigateCommand = new RelayCommand<NavigationPage>(Navigate);
        History = history ?? new HistoryViewModel(new OperationHistoryReader(new AppPaths()));
        Updates = updates ?? new UpdatesViewModel(new ReleaseUpdateClient());
        Settings.TeamProfileAppliedAsync += OnTeamProfileAppliedAsync;
        InitializeOverview();
        InitializeFailureNotice();
        InitializeHome();
        Scheduling.PropertyChanged += OnOverviewChanged;
        ObserveStatus(pending.Status);
    }

    private async Task OnTeamProfileAppliedAsync(bool confluenceChanged)
    {
        if (confluenceChanged && Pages.RefreshCommand.CanExecute(null))
        {
            await ((Commands.AsyncRelayCommand)Pages.RefreshCommand).ExecuteAsync(null);
        }
    }

    /// <summary>Gets the configured Confluence pages screen.</summary>
    public PagesViewModel Pages
    {
        get => _pages;
        private set => SetProperty(ref _pages, value);
    }

    /// <summary>Gets the manual synchronization screen.</summary>
    public SyncViewModel Sync
    {
        get => _sync;
        private set => SetProperty(ref _sync, value);
    }

    /// <summary>Gets the scheduling screen.</summary>
    public SchedulingViewModel Scheduling
    {
        get => _scheduling;
        private set => SetProperty(ref _scheduling, value);
    }

    /// <summary>Gets the first-run and configuration settings screen.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>Gets the read-only indexed search screen.</summary>
    public SearchViewModel Search { get; private set; }

    /// <summary>Gets whether search is the visible destination.</summary>
    public bool IsSearchVisible => CurrentPage == NavigationPage.Search;

    /// <summary>Gets the persistent search navigation marker.</summary>
    public bool IsSearchSelected
    {
        get => IsSearchVisible;
        set => SelectFromBinding(value, NavigationPage.Search);
    }

    /// <summary>Gets the navigation command for all functional destinations.</summary>
    public ICommand NavigateCommand { get; }

    /// <summary>Gets the selected destination and retains it across runtime replacement.</summary>
    public NavigationPage CurrentPage
    {
        get => _currentPage;
        private set
        {
            if (SetProperty(ref _currentPage, value))
            {
                // Cleared before the destination refreshes, so a failure raised by it stays visible.
                ClearFailureNotice();
                OnPropertyChanged(nameof(IsConfluencePagesVisible));
                OnPropertyChanged(nameof(IsLocalKnowledgeBaseVisible));
                OnPropertyChanged(nameof(IsConfluenceSchedulingVisible));
                OnPropertyChanged(nameof(IsSettingsVisible));
                OnPropertyChanged(nameof(IsSearchVisible));
                OnPropertyChanged(nameof(IsSearchSelected));
                OnPropertyChanged(nameof(IsConfluencePagesSelected));
                OnPropertyChanged(nameof(IsLocalKnowledgeBaseSelected));
                OnPropertyChanged(nameof(IsConfluenceSchedulingSelected));
                OnPropertyChanged(nameof(IsSettingsSelected));
                OnPropertyChanged(nameof(IsHomeVisible));
                OnPropertyChanged(nameof(IsHomeSelected));
                OnPropertyChanged(nameof(IsHistoryVisible));
                OnPropertyChanged(nameof(IsHistorySelected));
                // Leaving the page counts too: it must not act as visible on a later status reading.
                GiveSearchItsServiceSettings();
                if (!_sourceNavigation) { RefreshDestination(value); }
            }
        }
    }

    /// <summary>Gets whether Pages is visible.</summary>
    public bool IsConfluencePagesVisible => CurrentPage == NavigationPage.ConfluencePages;

    /// <summary>Gets whether Sync is visible.</summary>
    public bool IsLocalKnowledgeBaseVisible => CurrentPage == NavigationPage.LocalKnowledgeBase;

    /// <summary>Gets whether Scheduling is visible.</summary>
    public bool IsConfluenceSchedulingVisible => CurrentPage == NavigationPage.ConfluenceScheduling;

    /// <summary>Gets whether Settings is visible.</summary>
    public bool IsSettingsVisible => CurrentPage == NavigationPage.Settings;

    /// <summary>Gets whether Pages owns the persistent active-navigation marker.</summary>
    public bool IsConfluencePagesSelected
    {
        get => IsConfluencePagesVisible;
        set => SelectFromBinding(value, NavigationPage.ConfluencePages);
    }

    /// <summary>Gets whether Sync owns the persistent active-navigation marker.</summary>
    public bool IsLocalKnowledgeBaseSelected
    {
        get => IsLocalKnowledgeBaseVisible;
        set => SelectFromBinding(value, NavigationPage.LocalKnowledgeBase);
    }

    /// <summary>Gets whether Scheduling owns the persistent active-navigation marker.</summary>
    public bool IsConfluenceSchedulingSelected
    {
        get => IsConfluenceSchedulingVisible;
        set => SelectFromBinding(value, NavigationPage.ConfluenceScheduling);
    }

    /// <summary>Gets whether Settings owns the persistent active-navigation marker.</summary>
    public bool IsSettingsSelected
    {
        get => IsSettingsVisible;
        set => SelectFromBinding(value, NavigationPage.Settings);
    }

    /// <summary>Gets the localized status bar message.</summary>
    public string HandshakeStatusText
    {
        get => _handshakeStatusText;
        private set => SetProperty(ref _handshakeStatusText, value);
    }

    /// <summary>Gets whether mutating features remain fail-closed.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set => SetProperty(ref _isReadOnly, value);
    }

    /// <summary>Gets whether the visible shell is still loading its first runtime.</summary>
    public bool IsInitializing
    {
        get => _isInitializing;
        private set { if (SetProperty(ref _isInitializing, value)) { RaiseDocumentsState(); } }
    }

    /// <summary>Loads local settings after the shell is visible.</summary>
    public async Task InitializeAsync(
        SettingsLoadResult settingsResult,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await Settings.InitializeAsync(settingsResult, cancellationToken);
        }
        finally
        {
            IsInitializing = false;
        }
    }

    /// <summary>Keeps a failed startup recoverable by exposing the actionable Settings screen.</summary>
    public void ReportInitializationFailure()
    {
        Settings.ReportInitializationFailure();
        _initializationFailed = true;
        IsInitializing = false;
        CurrentPage = NavigationPage.Settings;
    }

    private void Navigate(NavigationPage page)
    {
        CurrentPage = page;
    }

    private void SelectFromBinding(bool isSelected, NavigationPage page)
    {
        if (isSelected)
        {
            CurrentPage = page;
        }
    }

    /// <summary>Opens a page on one of its sections.</summary>
    public void OpenPageSection(NavigationPage page, PageSection section)
    {
        // Stored first: the page view may be created by the navigation itself.
        SectionRequest? request = page switch
        {
            NavigationPage.Settings => Settings.SectionRequest,
            NavigationPage.ConfluencePages => Pages.SectionRequest,
            _ => null,
        };
        request?.Request(section);
        NavigateCommand.Execute(page);
    }

    private void RefreshDestination(NavigationPage page)
    {
        if (page is NavigationPage.Home or NavigationPage.LocalKnowledgeBase or NavigationPage.Search && Sync.RefreshCommand.CanExecute(null))
        {
            Sync.RefreshCommand.Execute(null);
        }

        if (page is NavigationPage.Home or NavigationPage.ConfluenceScheduling && Scheduling.RefreshCommand.CanExecute(null))
        {
            Scheduling.RefreshCommand.Execute(null);
        }

        // Each of these reads runs processes: a page visit repeats one only when it is old.
        if (page == NavigationPage.Home)
        {
            _ = _status?.ReadIfStaleAsync();
        }

        if (page == NavigationPage.Settings && Settings.IsCliReady && !Settings.IsRefreshing && Settings.IsReadStale &&
            Settings.RefreshCommand.CanExecute(null))
        {
            Settings.RefreshCommand.Execute(null);
        }
        if (page == NavigationPage.History && History.RefreshCommand.CanExecute(null))
        {
            History.RefreshCommand.Execute(null);
        }
    }

    private void GiveSearchItsServiceSettings() =>
        Search.UseServerConfig(Settings.ServerConfig, IsSearchVisible);

    private void OnRuntimeChanged(object? sender, CompanionRuntimeChangedEventArgs eventArgs)
    {
        CompanionRuntime runtime = eventArgs.Runtime;
        // A runtime that could be applied ends the story of a start that failed.
        _initializationFailed = false;
        ForgetFollow();
        Sync.PropertyChanged -= OnOverviewChanged;
        Sync.StartRefused -= OnStartRefused;
        Scheduling.PropertyChanged -= OnOverviewChanged;
        Pages.PropertyChanged -= OnSourceOverviewChanged;
        IgnoreFailures(Pages, Sync, Scheduling, Search);
        Pages = runtime.Pages;
        Search.Stop();
        Search = runtime.Search;
        OnPropertyChanged(nameof(Search));
        GiveSearchItsServiceSettings();
        if (!ReferenceEquals(_sync, runtime.Sync))
        {
            // The replaced screen keeps observing a detached run until its monitor is stopped.
            _sync.StopBackgroundMonitor();
        }

        Sync = runtime.Sync;
        ObserveStatus(runtime.Status);
        ConfigureSourceExperience();
        Scheduling = runtime.Scheduling;
        ObserveFailures(Pages, Sync, Scheduling, Search);
        IsReadOnly = runtime.Handshake.IsReadOnly;
        HandshakeStatusText = CliHandshakePresenter.Format(runtime.Handshake);
        Updates.CortexVersion = runtime.Handshake.DetectedVersion?.ToString() ?? UiStrings.ValueUnknown;
        History.UpdateRuntime(runtime.CliPath, !IsReadOnly, TimeSpan.FromSeconds(Settings.CliTimeoutSeconds));
        Sync.PropertyChanged += OnOverviewChanged;
        Sync.StartRefused += OnStartRefused;
        Scheduling.PropertyChanged += OnOverviewChanged;
        EvaluateFollow();
        RefreshOverview();
        if (IsReadOnly)
        {
            CurrentPage = NavigationPage.Settings;
        }
    }
}
