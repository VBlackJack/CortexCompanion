// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Projects the Home page and keeps looking while another program updates the documents.</summary>
public sealed partial class MainViewModel
{
    private const int ShownAttention = 3;
    private const int MaximumFailedReadings = 3;
    private static readonly TimeSpan OtherUpdateInterval = TimeSpan.FromSeconds(30);

    private AttentionCommands _attentionCommands = null!;
    private IReadOnlyList<AttentionItem> _attention = [];
    private IReadOnlyList<AttentionItem> _visibleAttention = [];
    private bool _showsAllAttention;
    private string _bannerTitle = string.Empty;
    private string _bannerAnnouncement = string.Empty;
    private string _attentionAnnouncement = string.Empty;
    private int _announcedAttention;
    private string _homeQuery = string.Empty;
    private bool _isGuideFinished;
    private bool _isVersionsExpanded;
    private bool _initializationFailed;
    private Action? _stopWatch;
    private bool _isMinimized;
    private bool _isClosed;
    private bool _wasUpdatingElsewhere;
    private int _failedReadings;
    private UpdateStage _observedStage;
    private DateTimeOffset _stageSetAt;
    private DateTimeOffset _lastReadingAt;

    /// <summary>Raised when the Versions box must be brought into view.</summary>
    public event EventHandler? VersionsRequested;

    /// <summary>Gets or sets how the pause between two readings is waited for.</summary>
    internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    /// <summary>Gets or sets the clock of the readings and of the dates shown.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Gets or sets how one file is shown to the user.</summary>
    internal Action<string> ShowFile { get; set; } = SelectInExplorer;

    /// <summary>Gets the one sentence of Home, its facts and its action.</summary>
    public HomeBanner Banner => HomeBannerRules.Build(CurrentBannerFacts);

    private BannerFacts CurrentBannerFacts => new()
    {
        State = DocumentsState,
        Report = Report,
        Items = BuildAttention(),
        Commands = _attentionCommands,
        CortexProblem = _initializationFailed
            ? UiStrings.StartupInitializationError
            : CliHandshakePresenter.Format(_runtimeCoordinator.Current.Handshake),
        Activity = Activity,
        Progress = Sync.HasProgress && !Sync.IsProgressIndeterminate
            ? UiStrings.FormatHomeProgress(Sync.ProgressCurrent, Sync.ProgressMaximum)
            : string.Empty,
        LastUpdate = Report?.LastUsableUpdateAt ?? Sync.Freshness.LastIndexAt,
        Schedule = ScheduleLine,
        HasSourcesToCollect = HasSourcesToCollect,
        Now = Clock(),
    };

    /// <summary>Gets everything that deserves a look and that the banner does not already show.</summary>
    public IReadOnlyList<AttentionItem> Attention => _attention;

    /// <summary>Gets the lines shown: three, or all of them once asked.</summary>
    public IReadOnlyList<AttentionItem> VisibleAttention => _visibleAttention;

    /// <summary>Gets whether the "To look at" section exists.</summary>
    public bool HasAttention => _attention.Count > 0;

    /// <summary>Gets whether some lines are not shown yet.</summary>
    public bool HasMoreAttention => _visibleAttention.Count < _attention.Count;

    /// <summary>Gets the label of the link that shows every line.</summary>
    public string ShowAllAttentionText => UiStrings.FormatHomeShowAll(_attention.Count);

    /// <summary>Gets the title of the banner once it changed while Home was visible.</summary>
    public string BannerAnnouncement
    {
        get => _bannerAnnouncement;
        private set => SetProperty(ref _bannerAnnouncement, value);
    }

    /// <summary>Gets the number of lines to look at, once it changed while Home was visible.</summary>
    public string AttentionAnnouncement
    {
        get => _attentionAnnouncement;
        private set => SetProperty(ref _attentionAnnouncement, value);
    }

    /// <summary>Gets the command that runs the action of one line.</summary>
    public ICommand RunAttentionCommand { get; private set; } = null!;

    /// <summary>Gets the command that shows every line.</summary>
    public ICommand ShowAllAttentionCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the page of a section.</summary>
    public ICommand OpenSectionCommand { get; private set; } = null!;

    /// <summary>Gets or sets the text typed in the search box of Home.</summary>
    public string HomeQuery
    {
        get => _homeQuery;
        set => SetProperty(ref _homeQuery, value);
    }

    /// <summary>Gets the command that opens Search with the typed text.</summary>
    public ICommand SearchFromHomeCommand { get; private set; } = null!;

    /// <summary>Gets whether there is something to search.</summary>
    public bool ShowsSearchBox =>
        Settings.IsCliReady && DocumentsState != DocumentsState.Checking && !AttentionItems.NeedsNewIndex(Report) &&
        (Report is { } report
            ? report.IndexPresent && (report.Documents ?? report.Passages) > 0
            : Sync.Freshness.LastIndexAt is not null);

    /// <summary>Gets whether the two first steps are still to be done.</summary>
    public bool ShowsGuide => !_isGuideFinished && DocumentsState != DocumentsState.Checking;

    /// <summary>Gets whether a documents folder is chosen.</summary>
    public bool HasSetupFolder => !string.IsNullOrWhiteSpace(Report?.KnowledgeBasePath) ||
        Report is null && Settings.HasSavedKnowledgeBase;

    /// <summary>Gets whether the documents were prepared once.</summary>
    public bool HasSetupIndex => Report is { } report
        ? report.IndexPresent && report.State != CortexIndexState.Never
        : LocalIndexReady;

    /// <summary>Gets whether the shared mode is configured.</summary>
    public bool IsSharedModeConfigured =>
        string.Equals(Settings.SelectedServerMode.WireValue, ServerModeNames.Shared, StringComparison.Ordinal);

    /// <summary>Gets or sets whether the Versions box is open.</summary>
    public bool IsVersionsExpanded
    {
        get => _isVersionsExpanded;
        set => SetProperty(ref _isVersionsExpanded, value);
    }

    private bool IsUpdatingElsewhere => !_updateFlow.IsRunning && Report is { UpdateInProgress: true };

    private string Activity => _updateFlow.IsRunning
        ? DocumentsStateRules.Describe(_updateFlow.Stage)
        : Sync.IsSyncRunning
            ? Sync.LastRun?.Handle.RunKind == SyncRunKind.Confluence
                ? UiStrings.FlowCollecting
                : UiStrings.FlowIndexing
            : UiStrings.HomeOtherProgram;

    // Nothing is said of a schedule that collides, cannot be read or was not read yet.
    private string ScheduleLine => Scheduling.TaskSnapshot switch
    {
        { DisplayState: ScheduledTaskDisplayState.Collision or ScheduledTaskDisplayState.ReadError } => string.Empty,
        { DisplayState: ScheduledTaskDisplayState.Absent or ScheduledTaskDisplayState.Disabled } =>
            UiStrings.HomeAutomaticOff,
        { IsEnabled: false } => UiStrings.HomeAutomaticOff,
        { NextRunTime: { } next } => UiStrings.FormatHomeNextUpdate(UiStrings.FormatHomeDate(next, Clock())),
        _ => string.Empty,
    };

    private void InitializeHome()
    {
        AsyncRelayCommand showFile = CreateReportedCommand(() =>
        {
            if (Report?.Notices.FirstOrDefault(notice => notice.Code == "private_config_copy")?.Detail is { } path)
            {
                ShowFile(path);
            }

            return Task.CompletedTask;
        });
        AsyncRelayCommand checkUpdates = CreateReportedCommand(async () =>
        {
            IsVersionsExpanded = true;
            VersionsRequested?.Invoke(this, EventArgs.Empty);
            if (Updates.CheckCommand is AsyncRelayCommand check) { await check.ExecuteAsync(null); }
        });
        _attentionCommands = new(_updateDocuments, RefreshOverviewCommand, showFile, checkUpdates);
        RunAttentionCommand = new RelayCommand<AttentionCause>(RunAttention);
        ShowAllAttentionCommand = CreateReportedCommand(() =>
        {
            _showsAllAttention = true;
            ProjectAttention();
            return Task.CompletedTask;
        });
        OpenSectionCommand = new RelayCommand<PageSection>(section => OpenPageSection(
            section is PageSection.AddConfluencePages or PageSection.ReconnectConfluence
                ? NavigationPage.ConfluencePages
                : NavigationPage.Settings,
            section));
        SearchFromHomeCommand = CreateReportedCommand(() =>
        {
            string text = HomeQuery.Trim();
            Navigate(NavigationPage.Search);
            // Not awaited: the box stays usable while a search runs, and the search reports its own failures.
            if (text.Length > 0) { _ = Search.OpenWithAsync(text); }
            return Task.CompletedTask;
        });
        Updates.PropertyChanged += OnUpdatesChanged;
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CurrentPage)) { AnnounceHome(announce: false); }
        };
    }

    private void OnUpdatesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UpdatesViewModel.HasUpdateAvailable) && Updates.HasUpdateAvailable)
        {
            IsVersionsExpanded = true;
        }
    }

    private IReadOnlyList<AttentionItem> BuildAttention()
    {
        CliVersionPolicy versions = new();
        return AttentionItems.Build(new AttentionFacts
        {
            Report = Report,
            SettingsUnreadable = Settings.IsFolderUnreadable,
            UpdateRunning = _updateFlow.IsRunning || Sync.IsSyncRunning || Report is { UpdateInProgress: true } ||
                _updateFlow.Stage == UpdateStage.OtherUpdateRunning,
            Stage = _updateFlow.Stage,
            LastRun = Sync.LastRun,
            LastRunSucceeded = Sync.LastRunSucceeded,
            RunResult = Sync.RunResult,
            Health = Sync.LastHealth,
            Pat = Sync.LastPat,
            ConfluenceConfigPath = Pages.ConfigPath,
            Schedule = Scheduling.TaskSnapshot,
            ScheduleLastRunFailed = Scheduling.HasLastRunFailed,
            MissingSections = Report?.MissingSections ?? (HasMissingSectionRoots
                ? [.. Settings.SectionRoots.Where(item => item.IsMissing).Select(item => item.Section)]
                : []),
            CortexVersion = _runtimeCoordinator.Current.Handshake.DetectedVersion,
            CompanionVersion = versions.TryParse(Updates.CompanionVersion, out CliVersion companion)
                ? companion
                : null,
            SharedServiceUnavailable = Settings.HasDaemonAttention && IsSharedModeConfigured,
            SharedServiceReason = Settings.DaemonAttentionNotice,
            Now = Clock(),
        }, _attentionCommands);
    }

    private void RunAttention(AttentionCause cause)
    {
        AttentionItem? item = BuildAttention().FirstOrDefault(entry => entry.Cause == cause);
        if (item?.Command is { } command)
        {
            if (command.CanExecute(null)) { command.Execute(null); }
        }
        else if (item?.Destination is { } page)
        {
            OpenPageSection(page, item.Section);
        }
    }

    // The same list object is kept while its lines are equal, so that the focus is not lost.
    private void ProjectAttention()
    {
        AttentionCause? shown = Banner.Cause;
        IReadOnlyList<AttentionItem> next = DocumentsState is DocumentsState.Checking or DocumentsState.CortexUnavailable
            ? []
            : [.. BuildAttention().Where(item => item.Cause != shown)];
        if (!next.SequenceEqual(_attention))
        {
            _attention = next;
            OnPropertyChanged(nameof(Attention));
            OnPropertyChanged(nameof(HasAttention));
            OnPropertyChanged(nameof(ShowAllAttentionText));
        }

        IReadOnlyList<AttentionItem> visible = _showsAllAttention ? _attention : [.. _attention.Take(ShownAttention)];
        if (!visible.SequenceEqual(_visibleAttention))
        {
            _visibleAttention = visible;
            OnPropertyChanged(nameof(VisibleAttention));
        }

        OnPropertyChanged(nameof(HasMoreAttention));
    }

    // A change is announced once, and only when it happens in front of the user.
    private void AnnounceHome(bool announce)
    {
        string title = Banner.Title;
        if (title != _bannerTitle)
        {
            _bannerTitle = title;
            if (announce && IsHomeVisible) { BannerAnnouncement = title; }
        }

        if (_attention.Count != _announcedAttention)
        {
            _announcedAttention = _attention.Count;
            if (announce && IsHomeVisible)
            {
                AttentionAnnouncement = _attention.Count > 0
                    ? UiStrings.FormatHomeAttentionCount(_attention.Count)
                    : string.Empty;
            }
        }
    }

    private void RefreshHome()
    {
        _isGuideFinished |= DocumentsState != DocumentsState.Checking && HasSetupFolder &&
            (Report is null ? Sync.Freshness.LastIndexAt is not null : HasSetupIndex);
        ProjectAttention();
        OnPropertyChanged(nameof(Banner));
        OnPropertyChanged(nameof(ShowsSearchBox));
        OnPropertyChanged(nameof(ShowsGuide));
        OnPropertyChanged(nameof(HasSetupFolder));
        OnPropertyChanged(nameof(HasSetupIndex));
        OnPropertyChanged(nameof(IsSharedModeConfigured));
        AnnounceHome(announce: true);
    }

    private void TrackStage()
    {
        if (_updateFlow.Stage != _observedStage)
        {
            _observedStage = _updateFlow.Stage;
            _stageSetAt = Clock();
        }
    }

    // A failure ends when something later shows that its step works again.
    private void ForgetEndedFailure()
    {
        if (_updateFlow.IsRunning)
        {
            return;
        }

        bool ended = _updateFlow.Stage switch
        {
            UpdateStage.IndexFailed => HasSucceededSince(SyncRunKind.LocalDocuments) ||
                _lastReadingAt > _stageSetAt && Report?.State == CortexIndexState.Current,
            UpdateStage.DownloadFailed or UpdateStage.DownloadUnavailable =>
                HasSucceededSince(SyncRunKind.Confluence) || Sync.LastHealth?.LastSuccessAt > _stageSetAt,
            UpdateStage.OtherUpdateRunning => !Sync.IsSyncRunning && _failedReadings == 0 &&
                _lastReadingAt >= _stageSetAt + OtherUpdateInterval && Report is { UpdateInProgress: false },
            _ => false,
        };
        if (ended) { ForgetStage(); }
    }

    private bool HasSucceededSince(SyncRunKind kind) =>
        Sync.LastRunSucceeded && Sync.LastRun is { IsCompleted: true } run && run.Handle.RunKind == kind &&
        run.Handle.WorkerStartedAt > _stageSetAt;

    private void ForgetStage()
    {
        _updateFlow.Reset();
        Pages.ForgetUpdateFailure();
    }

    private void ObserveReading()
    {
        _lastReadingAt = Clock();
        _failedReadings = _status?.LastReadFailed == true ? _failedReadings + 1 : 0;
        if (_failedReadings >= MaximumFailedReadings &&
            (Report is { UpdateInProgress: true } || _updateFlow.Stage == UpdateStage.OtherUpdateRunning))
        {
            _status!.DropReport();
            if (_updateFlow.Stage == UpdateStage.OtherUpdateRunning) { ForgetStage(); }
        }

        bool elsewhere = Report is { UpdateInProgress: true };
        if (elsewhere != _wasUpdatingElsewhere)
        {
            _wasUpdatingElsewhere = elsewhere;
            // The run of the other program may be one that this window can follow.
            if (!_updateFlow.IsRunning && Sync.RefreshCommand.CanExecute(null)) { Sync.RefreshCommand.Execute(null); }
        }
    }

    private bool NeedsWatch => !_isClosed && !_isMinimized && !_updateFlow.IsRunning && _status is not null &&
        (_updateFlow.Stage == UpdateStage.OtherUpdateRunning || Report is { UpdateInProgress: true });

    private void EvaluateWatch()
    {
        if (!NeedsWatch)
        {
            _stopWatch?.Invoke();
            _stopWatch = null;
        }
        else if (_stopWatch is null)
        {
            CancellationTokenSource source = new();
            _stopWatch = source.Cancel;
            _ = WatchAsync(source);
        }
    }

    // One reading at a time, each one a pause after the end of the previous one.
    private async Task WatchAsync(CancellationTokenSource source)
    {
        CancellationToken cancellationToken = source.Token;
        Action stop = source.Cancel;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Delay(OtherUpdateInterval, cancellationToken);
                if (cancellationToken.IsCancellationRequested || _status is null) { return; }
                await _status.ReadAsync(CancellationToken.None);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Nothing is left to watch.
        }
        catch (Exception exception)
        {
            Logging.FileLogger.Error("The documents could not be watched", exception);
        }
        finally
        {
            // A source that was stopped from outside was forgotten there.
            if (_stopWatch == stop) { _stopWatch = null; }
            source.Dispose();
        }
    }

    /// <summary>Pauses the readings while the window is minimized.</summary>
    public void SetMinimized(bool minimized)
    {
        _isMinimized = minimized;
        EvaluateWatch();
    }

    /// <summary>Stops the readings for good when the window closes.</summary>
    public void StopWatching()
    {
        _isClosed = true;
        EvaluateWatch();
    }

    private static void SelectInExplorer(string path) => Process.Start(new ProcessStartInfo
    {
        FileName = "explorer.exe",
        Arguments = $"/select,\"{path}\"",
        WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    })?.Dispose();
}
