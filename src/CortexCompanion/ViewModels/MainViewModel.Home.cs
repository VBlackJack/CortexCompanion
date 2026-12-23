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

    // The automatic update seen running is looked at often, so that its end is not told late.
    private static readonly TimeSpan RunningTaskInterval = TimeSpan.FromSeconds(5);

    // The task is read a little after its time, so that Windows had the time to start it.
    private static readonly TimeSpan RunStartMargin = TimeSpan.FromSeconds(30);

    // A pause does not count the time the computer sleeps: the clock is compared again after each step.
    private static readonly TimeSpan MaximumWaitStep = TimeSpan.FromMinutes(1);

    // Windows starts a task missed during a sleep after 10 minutes by default: it is awaited a little longer.
    private static readonly TimeSpan LateStartLimit = TimeSpan.FromMinutes(15);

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
    private Action? _stopFollow;
    private DateTimeOffset? _awaitedRun;
    private DateTimeOffset? _readRun;
    private bool _followsRun;
    private Task? _endedRunRead;
    private (DateTimeOffset Due, DateTimeOffset Since)? _lateStart;
    private int _taskReadFailures;
    private bool _isReadingRefusedTask;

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
        Progress = Sync.IsSyncRunning && Sync.HasProgress && !Sync.IsProgressIndeterminate
            ? UiStrings.FormatHomeProgress(Sync.ProgressCurrent, Sync.ProgressMaximum)
            : string.Empty,
        LastUpdate = LastUsableUpdate,
        OutdatedSince = _status is { IsReportOutdated: true } ? _status.LastGoodReadAt : null,
        Schedule = ScheduleLine,
        HasSourcesToCollect = HasSourcesToCollect,
        Now = Clock(),
    };

    /// <summary>Gets whether a check of the documents that the user asked for is queued or running.</summary>
    public bool IsReading => _status?.IsReading == true;

    /// <summary>Gets when the documents were last updated, as the banner says it.</summary>
    public string LastUpdateText => LastUsableUpdate is { } at
        ? UiStrings.FormatHomeDate(at, Clock())
        : UiStrings.ValueUnknown;

    // A report that says "never" wins over the runs Companion still remembers: the index is gone.
    private DateTimeOffset? LastUsableUpdate => Report?.State == CortexIndexState.Never
        ? null
        : Report?.LastUsableUpdateAt ?? Sync.Freshness.LastIndexAt;

    // The card of the documents folder says "not updated yet" only when the report says so, and nothing
    // when no folder is chosen or the settings cannot be used: a date would not be known to be its date.
    private string CardLastUpdate =>
        Report?.State is CortexIndexState.NoFolder or CortexIndexState.ConfigurationInvalid ||
        Report is null && Settings.HasNoSavedFolder
            ? string.Empty
            : LastUsableUpdate is { } at
                ? UiStrings.FormatSourcesLastUpdate(UiStrings.FormatHomeDate(at, Clock()))
                : Report?.State == CortexIndexState.Never ? UiStrings.SourcesNotUpdatedYet : string.Empty;

    // The automatic update under way, as long as the task can still be read.
    private bool IsScheduledRunUnderWay => _taskReadFailures < MaximumFailedReadings &&
        Scheduling.TaskSnapshot is { IsOwned: true, IsRunning: true };

    // An update that is seen running, or that was said to run when this window was refused.
    private bool IsSeenRunning => Sync.IsSyncRunning || IsScheduledRunUnderWay ||
        Report is { UpdateInProgress: true } || _updateFlow.Stage == UpdateStage.OtherUpdateRunning;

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
    /// <remarks>Without Cortex or without readable settings the steps are unknown, not undone.</remarks>
    public bool ShowsGuide => !_isGuideFinished &&
        DocumentsState is not (DocumentsState.Checking or DocumentsState.CortexUnavailable) &&
        Report?.State != CortexIndexState.ConfigurationInvalid &&
        !(Report is null && Settings.IsFolderUnreadable);

    /// <summary>Gets whether a documents folder is chosen.</summary>
    public bool HasSetupFolder => !string.IsNullOrWhiteSpace(Report?.KnowledgeBasePath) ||
        Report is null && Settings.HasSavedKnowledgeBase;

    /// <summary>Gets whether the documents were prepared once.</summary>
    public bool HasSetupIndex => Report is { } report
        ? report.IndexPresent && report.State != CortexIndexState.Never
        : LocalIndexReady;

    /// <summary>Gets whether the shared mode is configured.</summary>
    public bool IsSharedModeConfigured =>
        string.Equals(Settings.ServerConfig?.Mode, ServerModeNames.Shared, StringComparison.Ordinal);

    /// <summary>Gets or sets whether the Versions box is open.</summary>
    public bool IsVersionsExpanded
    {
        get => _isVersionsExpanded;
        set => SetProperty(ref _isVersionsExpanded, value);
    }

    private bool IsUpdatingElsewhere => !_updateFlow.IsRunning && Report is { UpdateInProgress: true };

    // The stages that end an update are said by the page that shows their result, not while it closes.
    private string Activity => _updateFlow.IsRunning
        ? _updateFlow.Stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Indexing
            ? DocumentsStateRules.Describe(_updateFlow.Stage)
            : string.Empty
        : Sync.IsSyncRunning || IsReadingEndedRun
            ? Sync.LastRun?.Handle.RunKind == SyncRunKind.Confluence
                ? UiStrings.FlowCollecting
                : UiStrings.FlowIndexing
            : IsScheduledRunUnderWay ? UiStrings.HomeAutomaticRunning : UiStrings.HomeOtherProgram;

    // Nothing is said of a schedule that collides, cannot be read or was not read yet.
    private string ScheduleLine => Scheduling.TaskSnapshot switch
    {
        { DisplayState: ScheduledTaskDisplayState.Collision or ScheduledTaskDisplayState.ReadError } => string.Empty,
        { DisplayState: ScheduledTaskDisplayState.Absent or ScheduledTaskDisplayState.Disabled } =>
            UiStrings.HomeAutomaticOff,
        { IsEnabled: false } => UiStrings.HomeAutomaticOff,
        { NextRunTime: { } next } when next > Clock() => UiStrings.FormatHomeNextUpdate(UiStrings.FormatHomeDate(next, Clock())),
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
            if (e.PropertyName == nameof(CurrentPage))
            {
                // "Today" may have become "yesterday" since the latest reading.
                Settings.LastUpdateText = CardLastUpdate;
                AnnounceHome(announce: false);
            }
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
            UpdateRunning = _updateFlow.IsRunning || IsReadingEndedRun || IsSeenRunning,
            Stage = _updateFlow.Stage,
            LastRun = Sync.LastRun,
            LastRunSucceeded = Sync.LastRunSucceeded,
            RunResult = Sync.RunResult,
            Health = Sync.LastHealth,
            Pat = Sync.LastPat,
            ConfluenceConfigPath = Pages.ConfigPath,
            Schedule = Scheduling.TaskSnapshot,
            ScheduleFailure = Scheduling.LastRunFailure,
            MissingSections = Report?.MissingSections ?? (HasMissingSectionRoots
                ? [.. Settings.SectionRoots.Where(item => item.IsMissing).Select(item => item.Section)]
                : []),
            CortexVersion = _runtimeCoordinator.Current.Handshake.DetectedVersion,
            CompanionVersion = versions.TryParse(Updates.CompanionVersion, out CliVersion companion)
                ? companion
                : null,
            SharedServiceUnavailable = Settings.HasDaemonAttention && IsSharedModeConfigured,
            SharedServiceReason = Settings.DaemonAttentionNotice,
            LastUsableUpdate = LastUsableUpdate,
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
        Settings.LastUpdateText = CardLastUpdate;
        OnPropertyChanged(nameof(Banner));
        OnPropertyChanged(nameof(LastUpdateText));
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
            if (_observedStage == UpdateStage.OtherUpdateRunning) { _ = ReadRefusedTaskAsync(); }
        }
    }

    // The other update may be the automatic one: the task is read before the refusal can be forgotten.
    private async Task ReadRefusedTaskAsync()
    {
        _isReadingRefusedTask = true;
        try
        {
            await ReadTaskAsync();
        }
        catch (Exception exception)
        {
            Logging.FileLogger.Error("The automatic update could not be read after a refusal", exception);
        }
        finally
        {
            _isReadingRefusedTask = false;
        }
    }

    private async Task<bool> ReadTaskAsync()
    {
        bool read = await Scheduling.ReadQuietlyAsync();
        _taskReadFailures = read ? 0 : _taskReadFailures + 1;
        return read;
    }

    // A run that is due and did not start yet may be one that Windows missed and starts late.
    private bool MayStillStart(DateTimeOffset due)
    {
        if (Scheduling.TaskSnapshot is not { Exists: true, IsOwned: true, IsEnabled: true, IsRunning: false } task ||
            task.LastRunTime >= due)
        {
            return false;
        }

        DateTimeOffset since = _lateStart is { } late && late.Due == due ? late.Since : Clock();
        _lateStart = (due, since);
        return Clock() - since < LateStartLimit;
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
                Report?.LastUsableUpdateAt > _stageSetAt ||
                _lastReadingAt > _stageSetAt && Report?.State == CortexIndexState.Current,
            UpdateStage.DownloadFailed or UpdateStage.DownloadUnavailable =>
                HasSucceededSince(SyncRunKind.Confluence) || Sync.LastHealth?.LastSuccessAt > _stageSetAt,
            UpdateStage.OtherUpdateRunning => !Sync.IsSyncRunning && _failedReadings == 0 &&
                !IsScheduledRunUnderWay && !_isReadingRefusedTask &&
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
                await _status.ReadInBackgroundAsync(CancellationToken.None);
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

    // Until the report that follows a run is read, the old one must not ask for the work just done.
    private void ReadEndedRun()
    {
        if (_status is null) { return; }
        Task read = _status.ReadAfterChangeAsync();
        if (read.IsCompleted) { return; }
        _endedRunRead = read;
        _ = ReleaseEndedRunAsync(read);
    }

    private async Task ReleaseEndedRunAsync(Task read)
    {
        try
        {
            await read;
        }
        catch (Exception exception)
        {
            // Whatever stopped the reading, the page must not stay on "updating".
            Logging.FileLogger.Error("The documents could not be read after a run", exception);
        }

        // A replaced runtime or a later run owns the state now.
        if (_endedRunRead != read) { return; }
        _endedRunRead = null;
        RefreshOverview();
        EvaluateWatch();
    }

    // The task is followed from the time it was due until it ends, whatever page is shown.
    private void EvaluateFollow()
    {
        if (Scheduling.TaskSnapshot is { } task)
        {
            _followsRun |= task.IsRunning;
            if (task is not { Exists: true, IsOwned: true, IsEnabled: true })
            {
                _awaitedRun = null;
            }
            // A time that is due and not read yet stays, whatever the task announces next.
            else if (task.NextRunTime is { } next && next > Clock() && next != _readRun && !(_awaitedRun <= Clock()))
            {
                _awaitedRun = next;
            }
        }

        if (_isClosed || _isMinimized || !_followsRun && _awaitedRun is null)
        {
            _stopFollow?.Invoke();
            _stopFollow = null;
        }
        else if (_stopFollow is null)
        {
            CancellationTokenSource source = new();
            _stopFollow = source.Cancel;
            _ = FollowAsync(source);
        }
    }

    // What was awaited belonged to the screens that are replaced.
    private void ForgetFollow()
    {
        _stopFollow?.Invoke();
        _stopFollow = null;
        _awaitedRun = null;
        _readRun = null;
        _followsRun = false;
        _lateStart = null;
        _taskReadFailures = 0;
    }

    private async Task FollowAsync(CancellationTokenSource source)
    {
        CancellationToken cancellationToken = source.Token;
        Action stop = source.Cancel;
        try
        {
            while (!cancellationToken.IsCancellationRequested && (_followsRun || _awaitedRun is not null))
            {
                DateTimeOffset? due = _followsRun ? null : _awaitedRun;
                TimeSpan pause = due is { } time ? time + RunStartMargin - Clock()
                    : IsScheduledRunUnderWay && _taskReadFailures == 0 ? RunningTaskInterval
                    : OtherUpdateInterval;
                if (pause > TimeSpan.Zero)
                {
                    await Delay(pause < MaximumWaitStep ? pause : MaximumWaitStep, cancellationToken);
                    if (due is not null || cancellationToken.IsCancellationRequested) { continue; }
                }

                bool wasUnderWay = IsScheduledRunUnderWay;
                bool read = await ReadTaskAsync();
                if (cancellationToken.IsCancellationRequested) { return; }
                // A task that cannot be read any more is not said to run: the documents are read again.
                if (wasUnderWay && !read && !IsScheduledRunUnderWay)
                {
                    if (_status is not null) { await _status.ReadInBackgroundAsync(CancellationToken.None); }
                    if (cancellationToken.IsCancellationRequested) { return; }
                    RefreshOverview();
                }

                if (due is not null)
                {
                    // Not read, for instance while the schedule is saved: the time stays due.
                    if (!read)
                    {
                        await Delay(OtherUpdateInterval, cancellationToken);
                        continue;
                    }

                    if (MayStillStart(due.Value))
                    {
                        await Delay(OtherUpdateInterval, cancellationToken);
                        continue;
                    }

                    _readRun = due;
                    _awaitedRun = null;
                    _followsRun = true;
                }

                if (Scheduling.TaskSnapshot?.IsRunning == true) { continue; }
                _followsRun = false;
                // What the run wrote is read once, then the next time is awaited.
                if (Sync.RefreshCommand.CanExecute(null)) { Sync.RefreshCommand.Execute(null); }
                if (_status is not null) { await _status.ReadInBackgroundAsync(CancellationToken.None); }
                if (cancellationToken.IsCancellationRequested) { return; }
                RefreshOverview();
                EvaluateFollow();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Nothing is left to follow.
        }
        catch (Exception exception)
        {
            Logging.FileLogger.Error("The automatic update could not be followed", exception);
        }
        finally
        {
            if (_stopFollow == stop) { _stopFollow = null; }
            source.Dispose();
        }
    }

    /// <summary>Pauses the readings while the window is minimized.</summary>
    public void SetMinimized(bool minimized)
    {
        _isMinimized = minimized;
        // The day may have changed while the window was away.
        if (!minimized) { Settings.LastUpdateText = CardLastUpdate; }
        EvaluateWatch();
        EvaluateFollow();
    }

    /// <summary>Stops the readings for good when the window closes.</summary>
    public void StopWatching()
    {
        _isClosed = true;
        EvaluateWatch();
        EvaluateFollow();
    }

    private static void SelectInExplorer(string path) => Process.Start(new ProcessStartInfo
    {
        FileName = "explorer.exe",
        Arguments = $"/select,\"{path}\"",
        WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
    })?.Dispose();
}
