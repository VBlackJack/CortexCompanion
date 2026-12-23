// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using CortexCompanion.Accessibility;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates direct local state reads and explicitly user-triggered sync processes.</summary>
public sealed class SyncViewModel : ViewModelBase, IAsyncDisposable
{
    private readonly ISyncRunCoordinator? _runCoordinator;
    private readonly IRunInterruptionConfirmationService? _interruptionConfirmation;
    private readonly string? _cliPath;
    private readonly string? _configPath;
    private readonly IngestionPathResolution? _ingestionPath;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _syncCommand;
    private readonly AsyncRelayCommand _confluenceSyncCommand;
    private readonly AsyncRelayCommand _openCurrentGenerationCommand;
    private readonly AsyncRelayCommand _cancelCommand;
    private SyncRunHandle? _liveRunHandle;
    private CancellationToken _applicationCancellation;
    private CancellationTokenSource? _monitorCancellation;
    private Task? _monitorTask;
    private string? _monitoredRunId;
    private string? _stopRequestedRunId;
    private string? _finishedRunId;
    private string? _followedRunId;
    private bool _isResultOfThisWindow;
    private bool _disposed;
    private string _stateMessage = UiStrings.SyncLoading;
    private SyncHealthState _healthState = SyncHealthState.NeverRun;
    private string _lastAttempt = UiStrings.ValueUnknown;
    private string _lastSuccess = UiStrings.ValueUnknown;
    private string _errorCode = UiStrings.ValueNone;
    private string? _actionRequired;
    private int _seen;
    private int _converted;
    private int _failed;
    private int _carryForward;
    private int _tombstones;
    private string _patStatus = UiStrings.PatUnknown;
    private string _patOrigin = UiStrings.ValueUnknown;
    private string _standardError = string.Empty;
    private string _standardOutput = string.Empty;
    private string _runResult = UiStrings.SyncNoRunResult;
    private string _runTitle = UiStrings.SyncRunTitle;
    private string _progressText = string.Empty;
    private string _progressAnnouncement = string.Empty;
    private readonly ProgressAnnouncementThrottle _announcementThrottle = new();
    private int _progressCurrent;
    private int _progressMaximum = 1;
    private bool _hasProgress;
    private bool _isProgressIndeterminate;
    private bool _hasHealth;
    private bool _isBusy;
    private bool _isSyncRunning;
    private bool _isReadOnly = true;
    private bool _isChecked;
    private bool _hasStateFailure;
    private bool _hasRunResult;
    private SyncRunKind? _runningKind;
    private bool _lastRunWasLocked;
    private SyncRunSnapshot? _lastRun;
    private IngestionHealthSnapshot? _lastHealth;
    private PatBadgeResult? _lastPat;
    private IndexFreshness _freshness = new(UiStrings.ValueUnknown, UiStrings.ValueUnknown,
        UiStrings.ValueUnknown, IndexFreshnessState.Unknown);

    /// <summary>Gets the optional durable observation reader for this runtime.</summary>
    public IndexFreshnessReader? FreshnessReader { get; init; }

    /// <summary>Gets separate publication and successful index observations.</summary>
    public IndexFreshness Freshness { get => _freshness; private set => SetProperty(ref _freshness, value); }

    /// <summary>Initializes a Sync projection whose read channel remains independent from the handshake.</summary>
    public SyncViewModel(
        ISyncRunCoordinator? runCoordinator,
        string? cliPath,
        string? configPath,
        IngestionPathResolution? ingestionPath,
        IReadOnlyList<ConfluenceEnvironmentOverride> overrides,
        IRunInterruptionConfirmationService? interruptionConfirmation = null)
    {
        _runCoordinator = runCoordinator;
        _interruptionConfirmation = interruptionConfirmation;
        _cliPath = cliPath;
        _configPath = configPath;
        _ingestionPath = ingestionPath;
        Overrides = new ReadOnlyCollection<EnvironmentOverrideViewModel>(overrides
            .Select(item => new EnvironmentOverrideViewModel(item.FieldName, item.EnvironmentName, item.Value))
            .ToArray());
        HealthPath = ingestionPath?.HealthPath ?? UiStrings.ConfigPathUnavailable;
        HealthPathOrigin = ingestionPath is null
            ? UiStrings.ConfigOriginUnavailable
            : UiStrings.FormatHealthPathOrigin(
                ingestionPath.DataRootOriginName,
                ingestionPath.ConfigPathOriginName);
        StorageSummary = ingestionPath is null
            ? UiStrings.ConfigPathUnavailable
            : UiStrings.FormatIngestionStorage(
                ingestionPath.DataRoot,
                ingestionPath.RetentionGenerations);
        _refreshCommand = CreateReportedCommand(RefreshAsync, () => !IsBusy);
        _syncCommand = CreateReportedCommand(
            SyncLocalDocumentsAsync,
            () => CanRunLocalDocuments && !IsSyncRunning);
        _confluenceSyncCommand = CreateReportedCommand(
            SyncConfluenceAsync,
            () => CanRunConfluenceActions && !IsSyncRunning);
        _openCurrentGenerationCommand = CreateReportedCommand(
            OpenCurrentGenerationAsync,
            () => _ingestionPath is not null && !IsBusy);
        _cancelCommand = CreateReportedCommand(CancelRunAsync, () => CanCancelRun);
    }

    /// <summary>Gets active supported Confluence environment overrides.</summary>
    public IReadOnlyList<EnvironmentOverrideViewModel> Overrides { get; }

    /// <summary>Gets whether the environment-lock section has content.</summary>
    public bool HasOverrides => Overrides.Count > 0;

    /// <summary>Gets the direct source-health path.</summary>
    public string HealthPath { get; }

    /// <summary>Gets the two path origins used to resolve source-health.</summary>
    public string HealthPathOrigin { get; }

    /// <summary>Gets the physical store and bounded retention summary.</summary>
    public string StorageSummary { get; }

    /// <summary>Gets the current screen-level state message.</summary>
    public string StateMessage
    {
        get => _stateMessage;
        private set
        {
            HasStateFailure = false;
            SetProperty(ref _stateMessage, value);
        }
    }

    /// <summary>Gets whether <see cref="StateMessage"/> reports a failure, the only case a page shows it.</summary>
    public bool HasStateFailure
    {
        get => _hasStateFailure;
        private set => SetProperty(ref _hasStateFailure, value);
    }

    /// <summary>Gets the kind of the run under way, null when none is running.</summary>
    public SyncRunKind? RunningKind
    {
        get => IsSyncRunning ? _runningKind : null;
    }

    /// <summary>Gets whether <see cref="RunResult"/> tells the outcome of a run that has ended.</summary>
    public bool ShowsRunResult => _hasRunResult && !IsSyncRunning;

    /// <summary>Gets whether <see cref="RunResult"/> is of a run started or followed to its end here.</summary>
    public bool IsResultOfThisWindow
    {
        get => _isResultOfThisWindow;
        private set => SetProperty(ref _isResultOfThisWindow, value);
    }

    /// <summary>Gets whether a download once succeeded, which leaves a folder of pages to open.</summary>
    public bool HasDownloadedPages => LastHealth?.LastSuccessAt is not null;

    /// <summary>Gets the typed outcome of the latest persisted attempt.</summary>
    public SyncHealthState HealthState
    {
        get => _healthState;
        private set { if (SetProperty(ref _healthState, value)) { OnPropertyChanged(nameof(HealthStatus)); } }
    }

    /// <summary>Gets the honest status of the latest persisted attempt.</summary>
    public string HealthStatus => DocumentsStateRules.Describe(HealthState);

    /// <summary>Gets the localized last-attempt value.</summary>
    public string LastAttempt
    {
        get => _lastAttempt;
        private set => SetProperty(ref _lastAttempt, value);
    }

    /// <summary>Gets the localized last-success value.</summary>
    public string LastSuccess
    {
        get => _lastSuccess;
        private set => SetProperty(ref _lastSuccess, value);
    }

    /// <summary>Gets the stable error code or an explicit none value.</summary>
    public string ErrorCode
    {
        get => _errorCode;
        private set => SetProperty(ref _errorCode, value);
    }

    /// <summary>Gets the persisted operator action.</summary>
    public string ActionRequired => _actionRequired ?? UiStrings.ValueNone;

    /// <summary>Shows actionable recovery independently of advanced diagnostics.</summary>
    public bool HasRecoveryAction => !string.IsNullOrWhiteSpace(_actionRequired);

    /// <summary>Gets the persisted seen count.</summary>
    public int Seen { get => _seen; private set => SetProperty(ref _seen, value); }

    /// <summary>Gets the persisted converted count.</summary>
    public int Converted { get => _converted; private set => SetProperty(ref _converted, value); }

    /// <summary>Gets the persisted failed count.</summary>
    public int Failed { get => _failed; private set => SetProperty(ref _failed, value); }

    /// <summary>Gets the persisted carry-forward count.</summary>
    public int CarryForward { get => _carryForward; private set => SetProperty(ref _carryForward, value); }

    /// <summary>Gets the persisted tombstone count.</summary>
    public int Tombstones { get => _tombstones; private set => SetProperty(ref _tombstones, value); }

    /// <summary>Gets whether a complete health snapshot is available.</summary>
    public bool HasHealth
    {
        get => _hasHealth;
        private set => SetProperty(ref _hasHealth, value);
    }

    /// <summary>Gets the effective PAT badge text.</summary>
    public string PatStatus
    {
        get => _patStatus;
        private set => SetProperty(ref _patStatus, value);
    }

    /// <summary>Gets the effective PAT expiry origin.</summary>
    public string PatOrigin
    {
        get => _patOrigin;
        private set => SetProperty(ref _patOrigin, value);
    }

    /// <summary>Gets streamed sanitized Cortex diagnostics without reformatting.</summary>
    public string StandardError
    {
        get => _standardError;
        private set => SetProperty(ref _standardError, value);
    }

    /// <summary>Gets the final Cortex stdout without reformatting.</summary>
    public string StandardOutput
    {
        get => _standardOutput;
        private set => SetProperty(ref _standardOutput, value);
    }

    /// <summary>Gets the stable terminal mapping for the latest run.</summary>
    public string RunResult
    {
        get => _runResult;
        private set
        {
            _hasRunResult = true;
            SetProperty(ref _runResult, value);
            OnPropertyChanged(nameof(ShowsRunResult));
        }
    }

    /// <summary>Gets the novice scope label for the latest detached run.</summary>
    public string RunTitle
    {
        get => _runTitle;
        private set => SetProperty(ref _runTitle, value);
    }

    /// <summary>Gets the localized phase and numeric progress.</summary>
    public string ProgressText
    {
        get => _progressText;
        private set => SetProperty(ref _progressText, value);
    }

    /// <summary>Gets the throttled progress text announced to screen readers.</summary>
    public string ProgressAnnouncement
    {
        get => _progressAnnouncement;
        private set => SetProperty(ref _progressAnnouncement, value);
    }

    /// <summary>Gets the current numeric progress.</summary>
    public int ProgressCurrent
    {
        get => _progressCurrent;
        private set => SetProperty(ref _progressCurrent, value);
    }

    /// <summary>Gets a non-zero progress-bar maximum.</summary>
    public int ProgressMaximum
    {
        get => _progressMaximum;
        private set => SetProperty(ref _progressMaximum, value);
    }

    /// <summary>Gets whether a run phase should be visible.</summary>
    public bool HasProgress
    {
        get => _hasProgress;
        private set => SetProperty(ref _hasProgress, value);
    }

    /// <summary>Gets whether the current phase has no Cortex numeric contract.</summary>
    public bool IsProgressIndeterminate
    {
        get => _isProgressIndeterminate;
        private set => SetProperty(ref _isProgressIndeterminate, value);
    }

    /// <summary>Gets whether one UI operation is active.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether a detached worker is currently alive.</summary>
    public bool IsSyncRunning
    {
        get => _isSyncRunning;
        private set
        {
            if (SetProperty(ref _isSyncRunning, value))
            {
                OnPropertyChanged(nameof(RunningKind));
                OnPropertyChanged(nameof(ShowsRunResult));
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether the handshake disables all process actions.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set
        {
            if (SetProperty(ref _isReadOnly, value))
            {
                OnPropertyChanged(nameof(CanRunActions));
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether the primary local document indexing action is handshake-compatible.</summary>
    public bool CanRunLocalDocuments => !IsReadOnly &&
        _runCoordinator is not null &&
        !string.IsNullOrWhiteSpace(_cliPath);

    /// <summary>Gets whether the optional Confluence integration is fully configured.</summary>
    public bool CanRunConfluenceActions => CanRunLocalDocuments &&
        !string.IsNullOrWhiteSpace(_configPath) &&
        File.Exists(_configPath);

    /// <summary>Gets the retained compatibility alias for the primary local action.</summary>
    public bool CanRunActions => CanRunLocalDocuments;

    /// <summary>Gets the direct-state refresh command.</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>Reports the terminal outcome of the latest observed worker, never a prior success.</summary>
    public bool LastRunSucceeded { get; private set; }

    /// <summary>Reports that the latest observed worker ended because the user stopped it.</summary>
    public bool LastRunCancelled { get; private set; }

    /// <summary>Gets whether the latest run was refused or ended because another update holds the lock.</summary>
    public bool LastRunWasLocked
    {
        get => _lastRunWasLocked;
        private set => SetProperty(ref _lastRunWasLocked, value);
    }

    /// <summary>Gets the latest applied run, null before the first one.</summary>
    public SyncRunSnapshot? LastRun
    {
        get => _lastRun;
        private set => SetProperty(ref _lastRun, value);
    }

    /// <summary>Gets the latest download health record, null before the first read.</summary>
    public IngestionHealthSnapshot? LastHealth
    {
        get => _lastHealth;
        private set
        {
            if (SetProperty(ref _lastHealth, value))
            {
                OnPropertyChanged(nameof(HasDownloadedPages));
            }
        }
    }

    /// <summary>Gets the latest reading of the access expiry, null before the first read.</summary>
    public PatBadgeResult? LastPat
    {
        get => _lastPat;
        private set => SetProperty(ref _lastPat, value);
    }

    /// <summary>Raised when a run started here was refused or ended because another update holds the lock.</summary>
    internal event EventHandler? StartRefused;

    /// <summary>Gets how many runs were asked for on this screen, whatever their outcome.</summary>
    internal int StartCount { get; private set; }

    /// <summary>Gets whether a run asked for here has given no state yet: the result shown is older.</summary>
    internal bool IsAwaitingRunState { get; private set; }

    /// <summary>Gets whether <see cref="RunResult"/> says that another update is running.</summary>
    internal bool RunResultSaysLocked { get; private set; }

    /// <summary>Gets when the Confluence settings were last written, as of the latest health read.</summary>
    public DateTimeOffset? ConfluenceConfigWrittenAt { get; private set; }

    /// <summary>Gets the detached sync launch command.</summary>
    public ICommand SyncCommand => _syncCommand;

    /// <summary>Gets the optional Confluence collection command.</summary>
    public ICommand ConfluenceSyncCommand => _confluenceSyncCommand;

    /// <summary>Gets the current immutable generation open command.</summary>
    public ICommand OpenCurrentGenerationCommand => _openCurrentGenerationCommand;

    /// <summary>Gets the command that stops the live worker after explicit confirmation.</summary>
    public ICommand CancelCommand => _cancelCommand;

    /// <summary>Gets whether a live worker identity is available to stop.</summary>
    public bool CanCancelRun => _runCoordinator is not null &&
        _interruptionConfirmation is not null &&
        _liveRunHandle is not null &&
        IsSyncRunning;

    /// <summary>Gets whether the read-only banner is true: the handshake ended and refused changes.</summary>
    public bool ShowsReadOnlyNotice => _isChecked && IsReadOnly;

    /// <summary>Applies the handshake mode and reads local state in every mode.</summary>
    public async Task InitializeAsync(bool isReadOnly, CancellationToken cancellationToken)
    {
        _applicationCancellation = cancellationToken;
        IsReadOnly = isReadOnly;
        _isChecked = true;
        OnPropertyChanged(nameof(ShowsReadOnlyNotice));
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        IsBusy = true;
        try
        {
            await RefreshHealthAndPatAsync(_applicationCancellation);
            if (_runCoordinator is not null)
            {
                SyncRunSnapshot? latest = await _runCoordinator.GetLatestAsync(_applicationCancellation);
                if (latest is not null &&
                    !string.Equals(latest.Handle.RunId, LastRun?.Handle.RunId, StringComparison.Ordinal))
                {
                    RestartAnnouncements();
                }

                if (latest is not null && ApplyRun(latest))
                {
                    if (latest.IsRunning)
                    {
                        _liveRunHandle = latest.Handle;
                        StartBackgroundMonitor(latest.Handle);
                    }
                }
            }

            StateMessage = UiStrings.SyncStateReady;
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            StateMessage = UiStrings.SyncStateCancelled;
        }
        catch (Exception exception) when (IsStateReadFailure(exception))
        {
            FileLogger.Error("The local update state could not be read", exception);
            ReportStateFailure(UiStrings.SyncStateUnreadable);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ReportStateFailure(string message)
    {
        StateMessage = message;
        HasStateFailure = true;
    }

    private async Task RefreshHealthAndPatAsync(CancellationToken cancellationToken)
    {
        if (FreshnessReader is not null)
        {
            Freshness = await FreshnessReader.ReadAsync(cancellationToken);
        }
        // Read with the health record, to tell whether it is older than the settings.
        ConfluenceConfigWrittenAt = ReadWriteTime(_configPath);
        if (_ingestionPath is null)
        {
            ClearHealth(SyncHealthState.Unreadable);
        }
        else
        {
            IngestionHealthReadResult health = await IngestionHealthReader.ReadAsync(
                _ingestionPath.HealthPath,
                cancellationToken);
            ProjectHealth(health);
        }

        PatBadgeResult pat = await PatBadgeService.ReadAsync(
            _configPath,
            DateTimeOffset.Now,
            cancellationToken: cancellationToken);
        ProjectPat(pat);
    }

    // A missing file has no write time: Windows would answer with the year 1601.
    private static DateTimeOffset? ReadWriteTime(string? path)
    {
        try
        {
            return path is not null && File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("The write time of the Confluence settings could not be read", exception);
            return null;
        }
    }

    private async Task SyncLocalDocumentsAsync()
    {
        if (_runCoordinator is null || _cliPath is null)
        {
            return;
        }

        await StartSyncAsync(() => _runCoordinator.StartLocalDocumentsAsync(
            _cliPath,
            _applicationCancellation));
    }

    private async Task SyncConfluenceAsync()
    {
        if (_runCoordinator is null || _cliPath is null || _configPath is null)
        {
            return;
        }

        await StartSyncAsync(() => _runCoordinator.StartConfluenceAsync(
            _cliPath,
            _configPath,
            force: true,
            _applicationCancellation));
    }

    private async Task StartSyncAsync(Func<Task<SyncRunHandle>> start)
    {
        StartCount++;
        IsAwaitingRunState = true;
        LastRunSucceeded = false;
        LastRunCancelled = false;
        LastRunWasLocked = false;
        // A refused or failed start is an answer of this window too, and it replaces any earlier run.
        _followedRunId = null;
        IsResultOfThisWindow = true;
        RestartAnnouncements();
        IsBusy = true;
        StateMessage = UiStrings.SyncStarting;
        try
        {
            SyncRunHandle handle = await start();
            if (_disposed)
            {
                return;
            }

            _liveRunHandle = handle;
            _runningKind = handle.RunKind;
            // The progress of the previous run says nothing of this one.
            HasProgress = false;
            ProgressText = string.Empty;
            IsSyncRunning = true;
            IsBusy = false;
            StartBackgroundMonitor(handle);
            Task? monitor = _monitorTask;
            if (monitor is not null)
            {
                await monitor;
            }
        }
        catch (SyncRunAlreadyActiveException)
        {
            // Known as refused before the sentence is told: it may have to stay unsaid.
            IsAwaitingRunState = false;
            LastRunWasLocked = true;
            RunResultSaysLocked = true;
            RunResult = UiStrings.SyncLocked;
        }
        catch (SyncWorkerLaunchException)
        {
            IsAwaitingRunState = false;
            RunResultSaysLocked = false;
            RunResult = UiStrings.SyncLaunchFailed;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidOperationException or System.Text.Json.JsonException)
        {
            FileLogger.Error("Detached sync run could not be tracked", exception);
            IsAwaitingRunState = false;
            RunResultSaysLocked = false;
            RunResult = UiStrings.SyncRunUnknown;
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            StateMessage = UiStrings.SyncContinuesAfterClose;
        }
        finally
        {
            IsAwaitingRunState = false;
            IsBusy = false;
        }

        if (LastRunWasLocked && !_disposed)
        {
            StartRefused?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task OpenCurrentGenerationAsync()
    {
        if (_ingestionPath is null)
        {
            return;
        }

        try
        {
            await CurrentGenerationFolderService.OpenAsync(
                _ingestionPath,
                _applicationCancellation);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidDataException or System.Text.Json.JsonException or
                                          InvalidOperationException)
        {
            FileLogger.Error("Current ingestion generation could not be opened", exception);
            ReportStateFailure(UiStrings.CurrentGenerationUnavailable);
        }
    }

    private async Task CancelRunAsync()
    {
        SyncRunHandle? handle = _liveRunHandle;
        if (_runCoordinator is null || _interruptionConfirmation is null || handle is null)
        {
            return;
        }

        if (!_interruptionConfirmation.ConfirmStop(handle.RunKind))
        {
            return;
        }

        // The observer can see the worker gone before its cancelled result is written.
        _stopRequestedRunId = handle.RunId;
        try
        {
            bool stopped = await _runCoordinator.CancelAsync(handle, _applicationCancellation);
            if (!stopped)
            {
                _stopRequestedRunId = null;
                ReportStateFailure(UiStrings.SyncCancelFailed);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          InvalidOperationException or System.Text.Json.JsonException)
        {
            FileLogger.Error("A detached sync run could not be stopped", exception);
            _stopRequestedRunId = null;
            ReportStateFailure(UiStrings.SyncCancelFailed);
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            StateMessage = UiStrings.SyncContinuesAfterClose;
        }
    }

    private void StartBackgroundMonitor(SyncRunHandle handle)
    {
        _followedRunId = handle.RunId;
        // A refresh during a run must keep the observer the running workflow is awaiting.
        if (_monitorTask is { IsCompleted: false } &&
            string.Equals(_monitoredRunId, handle.RunId, StringComparison.Ordinal))
        {
            return;
        }

        StopBackgroundMonitor();
        _monitoredRunId = handle.RunId;
        _monitorCancellation = CancellationTokenSource.CreateLinkedTokenSource(_applicationCancellation);
        _monitorTask = MonitorRunSafelyAsync(handle, _monitorCancellation.Token);
    }

    /// <summary>Cancels the detached run observer without waiting for it to unwind.</summary>
    public void StopBackgroundMonitor()
    {
        _monitorCancellation?.Cancel();
        _monitorCancellation?.Dispose();
        _monitorCancellation = null;
        _monitoredRunId = null;
    }

    /// <summary>Cancels the observer and waits until it has released the local state files it reads.</summary>
    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        StopBackgroundMonitor();
        Task? monitor = _monitorTask;
        _monitorTask = null;
        if (monitor is not null)
        {
            await monitor.ConfigureAwait(false);
        }
    }

    private async Task MonitorRunSafelyAsync(SyncRunHandle handle, CancellationToken cancellationToken)
    {
        try
        {
            await MonitorRunAsync(handle, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A monitor replaced by another one is cancelled while observation goes on;
            // only the application shutting down means the run goes on unobserved.
            if (_applicationCancellation.IsCancellationRequested)
            {
                StateMessage = UiStrings.SyncContinuesAfterClose;
            }
        }
        catch (Exception exception)
        {
            FileLogger.Error("Detached sync run observation failed", exception);
            IsAwaitingRunState = false;
            RunResultSaysLocked = false;
            RunResult = UiStrings.SyncRunUnknown;
            IsSyncRunning = false;
        }
    }

    private async Task MonitorRunAsync(SyncRunHandle handle, CancellationToken cancellationToken)
    {
        if (_runCoordinator is null)
        {
            return;
        }

        int consecutiveReadFailures = 0;
        while (true)
        {
            try
            {
                SyncRunSnapshot snapshot = await _runCoordinator.ObserveAsync(handle, cancellationToken);
                ApplyRun(snapshot);
                if (!snapshot.IsRunning)
                {
                    await RefreshHealthAndPatAsync(cancellationToken);
                    StateMessage = UiStrings.SyncStateReady;
                    return;
                }

                consecutiveReadFailures = 0;
            }
            catch (Exception exception) when (IsStateReadFailure(exception) &&
                consecutiveReadFailures + 1 < AppConstants.SyncRunMaximumConsecutiveReadFailures)
            {
                if (consecutiveReadFailures++ == 0)
                {
                    FileLogger.Error("A detached sync run could not be read; retrying", exception);
                }
            }

            await Task.Delay(AppConstants.SyncRunPollingInterval, cancellationToken);
        }
    }

    private static bool IsStateReadFailure(Exception exception) => exception is IOException or
        UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException;

    /// <summary>Projects one observation, unless it is older than the result already shown.</summary>
    private bool ApplyRun(SyncRunSnapshot snapshot)
    {
        // Two readers share this screen: a slow one may still report a run that has ended.
        if (snapshot.IsRunning &&
            string.Equals(_finishedRunId, snapshot.Handle.RunId, StringComparison.Ordinal))
        {
            return false;
        }

        if (snapshot.IsCompleted && !snapshot.IsRunning)
        {
            _finishedRunId = snapshot.Handle.RunId;
        }

        bool finished = snapshot.IsCompleted && !snapshot.IsRunning && !snapshot.IsUnknown &&
            !snapshot.IsCancelled && snapshot.LaunchError is null;
        int skippedSources = 0;
        int unavailableSections = 0;
        bool sourcesSkipped = finished && snapshot.Handle.RunKind == SyncRunKind.LocalDocuments &&
            snapshot.ExitCode == AppConstants.CliExitError &&
            SyncReportOutcome.TryReadUsable(
                snapshot.StandardOutput, snapshot.ExitCode, out skippedSources, out unavailableSections);
        LastRunSucceeded = (finished && snapshot.ExitCode == AppConstants.CliExitSuccess) || sourcesSkipped;
        LastRunCancelled = snapshot.IsCancelled || (!snapshot.IsRunning && !snapshot.IsCompleted &&
            string.Equals(_stopRequestedRunId, snapshot.Handle.RunId, StringComparison.Ordinal));
        RunTitle = snapshot.Handle.RunKind == SyncRunKind.LocalDocuments
            ? UiStrings.LocalSyncRunTitle
            : UiStrings.ConfluenceSyncRunTitle;
        StandardError = snapshot.StandardError;
        StandardOutput = snapshot.StandardOutput;
        _liveRunHandle = snapshot.IsRunning ? snapshot.Handle : null;
        _runningKind = snapshot.Handle.RunKind;
        IsSyncRunning = snapshot.IsRunning;
        ApplyProgress(snapshot);
        LastRunWasLocked = finished && snapshot.ExitCode == AppConstants.CliExitLocked;
        LastRun = snapshot;
        IsResultOfThisWindow = string.Equals(snapshot.Handle.RunId, _followedRunId, StringComparison.Ordinal);
        IsAwaitingRunState = false;
        RunResultSaysLocked = LastRunWasLocked && !LastRunCancelled;
        RunResult = LastRunCancelled
            ? UiStrings.SyncCancelled
            : snapshot.IsInterrupted
                ? string.Join(Environment.NewLine, UiStrings.HomeInterruptedTitle, UiStrings.HomeInterruptedDetail)
            : snapshot.IsUnknown
                ? UiStrings.SyncRunUnknown
                : snapshot.IsRunning
                    ? UiStrings.SyncRunning
                    : sourcesSkipped
                        ? unavailableSections > 0
                            ? UiStrings.FormatExperienceSectionsUnavailable(unavailableSections)
                            : UiStrings.FormatExperienceSourcesSkipped(skippedSources)
                        : DescribeReportProblem(snapshot) ?? FormatExitCode(
                            snapshot.Handle.RunKind,
                            snapshot.ExitCode,
                            snapshot.LaunchError);
        return true;
    }

    private void ApplyProgress(SyncRunSnapshot snapshot)
    {
        SyncProgressRecord? progress = SyncProgressParser.ReadLatest(snapshot.StandardError);
        if (progress is { Phase: "enumeration" })
        {
            // Cortex counts the configured spaces here, not the pages: the number would mislead.
            ProgressText = UiStrings.ProgressEnumeration;
            ShowUnmeasuredProgress(snapshot.IsRunning);
            AnnounceProgress(ProgressText, 0, 0, !snapshot.IsRunning);
            return;
        }

        if (progress is not null)
        {
            string phase = progress.Phase switch
            {
                "staging" => UiStrings.ProgressStaging,
                "conversion" => UiStrings.ProgressConversion,
                "indexation" => UiStrings.ProgressIndexation,
                _ => UiStrings.ProgressPublication,
            };
            ProgressCurrent = progress.Current;
            ProgressMaximum = Math.Max(1, progress.Total);
            ProgressText = UiStrings.FormatProgress(phase, progress.Current, progress.Total);
            IsProgressIndeterminate = progress.Total == 0;
            HasProgress = snapshot.IsRunning || progress.Current < progress.Total;
            AnnounceProgress(phase, progress.Current, progress.Total, !snapshot.IsRunning);
            return;
        }

        if (snapshot.IsRunning)
        {
            ProgressText = snapshot.Handle.RunKind == SyncRunKind.LocalDocuments
                ? UiStrings.ProgressIndexation
                : UiStrings.SyncStarting;
            ShowUnmeasuredProgress(isRunning: true);
            AnnounceProgress(ProgressText, 0, 0, completed: false);
            return;
        }

        HasProgress = false;
        IsProgressIndeterminate = false;
        _announcementThrottle.Reset();
    }

    private void ShowUnmeasuredProgress(bool isRunning)
    {
        ProgressCurrent = 0;
        ProgressMaximum = 1;
        IsProgressIndeterminate = true;
        HasProgress = isRunning;
    }

    // The next run is announced from its start, even when it says the same words as the previous one.
    private void RestartAnnouncements()
    {
        _announcementThrottle.Reset();
        ProgressAnnouncement = string.Empty;
    }

    private void AnnounceProgress(string phase, int current, int total, bool completed)
    {
        if (_announcementThrottle.ShouldAnnounce(phase, current, total, completed))
        {
            ProgressAnnouncement = ProgressText;
        }
    }

    private void ProjectHealth(IngestionHealthReadResult result)
    {
        if (result.State == IngestionHealthReadState.Missing)
        {
            ClearHealth(SyncHealthState.NeverRun);
            return;
        }

        if (result.State == IngestionHealthReadState.Unreadable || result.Snapshot is null)
        {
            ClearHealth(SyncHealthState.Unreadable);
            return;
        }

        IngestionHealthSnapshot snapshot = result.Snapshot;
        HasHealth = true;
        LastHealth = snapshot;
        HealthState = string.Equals(snapshot.ErrorCode, "sync_already_running", StringComparison.Ordinal)
            ? SyncHealthState.Busy
            : snapshot.Status switch
            {
                "ok" => SyncHealthState.Ok,
                "degraded" => SyncHealthState.Degraded,
                "error" => SyncHealthState.Error,
                _ => SyncHealthState.Unreadable,
            };
        LastAttempt = FormatDateTime(snapshot.LastAttemptAt);
        LastSuccess = snapshot.LastSuccessAt is null ? UiStrings.ValueNone : FormatDateTime(snapshot.LastSuccessAt.Value);
        ErrorCode = snapshot.ErrorCode ?? UiStrings.ValueNone;
        SetActionRequired(snapshot.ActionRequired);
        Seen = snapshot.Counts.Seen;
        Converted = snapshot.Counts.Converted;
        Failed = snapshot.Counts.Failed;
        CarryForward = snapshot.Counts.CarryForward;
        Tombstones = snapshot.Counts.Tombstones;
    }

    private void SetActionRequired(string? action)
    {
        if (SetProperty(ref _actionRequired, action, nameof(ActionRequired)))
        {
            OnPropertyChanged(nameof(HasRecoveryAction));
        }
    }

    private void ClearHealth(SyncHealthState state)
    {
        HasHealth = false;
        LastHealth = null;
        HealthState = state;
        LastAttempt = UiStrings.ValueUnknown;
        LastSuccess = UiStrings.ValueUnknown;
        ErrorCode = UiStrings.ValueNone;
        SetActionRequired(null);
        Seen = 0;
        Converted = 0;
        Failed = 0;
        CarryForward = 0;
        Tombstones = 0;
    }

    private void ProjectPat(PatBadgeResult result)
    {
        LastPat = result;
        PatOrigin = result.Origin ?? UiStrings.ValueUnknown;
        PatStatus = result.State switch
        {
            PatBadgeState.Ok => UiStrings.FormatPatOk(result.ExpiresAt),
            PatBadgeState.Warning => UiStrings.FormatPatWarning(result.ExpiresAt),
            PatBadgeState.Expired => UiStrings.FormatPatExpired(result.ExpiresAt),
            PatBadgeState.Error => UiStrings.PatInvalid,
            _ => UiStrings.PatUnknown,
        };
    }

    // Some failures of the documents have their own reason, which says more than the exit code.
    private static string? DescribeReportProblem(SyncRunSnapshot snapshot)
    {
        if (snapshot.Handle.RunKind != SyncRunKind.LocalDocuments || snapshot.IsRunning || snapshot.LaunchError is not null)
        {
            return null;
        }

        string[] explaining = snapshot.ExitCode switch
        {
            AppConstants.CliExitError => [HistoryText.VaultUnavailable, HistoryText.VaultEmpty],
            AppConstants.CliExitInvalidInput =>
                [HistoryText.IncompatibleIndex, HistoryText.InvalidConfiguration, HistoryText.InvalidSection],
            _ => [],
        };
        if (explaining.Length == 0)
        {
            return null;
        }

        using JsonDocument? report = SyncReportOutcome.TryParse(snapshot.StandardOutput);
        if (report is null || report.RootElement.ValueKind != JsonValueKind.Object ||
            !report.RootElement.TryGetProperty("errors", out JsonElement errors) || errors.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (JsonElement error in errors.EnumerateArray())
        {
            if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out JsonElement code) &&
                code.ValueKind == JsonValueKind.String && explaining.Contains(code.GetString()))
            {
                return HistoryText.Reason(code.GetString()!, ReadFileCounts(report.RootElement));
            }
        }

        return null;
    }

    // The counted files tell which settings a report is about.
    private static HistoryCounts? ReadFileCounts(JsonElement report)
    {
        if (!report.TryGetProperty("counters", out JsonElement counters) || counters.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int Count(string name) => counters.TryGetProperty(name, out JsonElement value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int count) ? count : 0;

        return new(Count("published_files"), Count("removed_files"), Count("skipped_files"),
            Count("empty_files"), Count("errors"));
    }

    /// <summary>Gives the sentence of one exit code, for a download or for the documents.</summary>
    internal static string FormatExitCode(
        SyncRunKind runKind,
        int? exitCode,
        string? launchError)
    {
        if (launchError is not null)
        {
            return launchError == WorkerOutputCapture.FailureKind
                ? UiStrings.SyncOutputPersistenceFailed
                : UiStrings.SyncLaunchFailed;
        }

        return runKind == SyncRunKind.LocalDocuments
            ? exitCode switch
            {
                AppConstants.CliExitSuccess => UiStrings.SyncSucceeded,
                AppConstants.CliExitError => UiStrings.SyncFailed,
                AppConstants.CliExitLocked => UiStrings.SyncLocked,
                AppConstants.CliExitInvalidInput => UiStrings.LocalSyncConfigurationInvalid,
                _ => UiStrings.FormatSyncUnexpectedExit(exitCode),
            }
            : ConfluenceCliClient.MapExitCode(exitCode) switch
            {
                CortexExitCode.Ok => UiStrings.SyncDownloadSucceeded,
                CortexExitCode.Locked => UiStrings.SyncLocked,
                CortexExitCode.NotDue => UiStrings.SyncNotDue,
                CortexExitCode.Auth => UiStrings.SyncAuthFailed,
                CortexExitCode.Remote => UiStrings.SyncRemoteFailed,
                CortexExitCode.InvalidInput => UiStrings.SyncDownloadSettingsUnreadable,
                CortexExitCode.NotFound or CortexExitCode.OutsideAllowlist =>
                    UiStrings.FormatSyncUnexpectedExit(exitCode),
                _ => UiStrings.SyncDownloadFailed,
            };
    }

    private static string FormatDateTime(DateTimeOffset value) =>
        value.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    private void NotifyCommandAvailability()
    {
        OnPropertyChanged(nameof(CanRunActions));
        OnPropertyChanged(nameof(CanRunLocalDocuments));
        OnPropertyChanged(nameof(CanRunConfluenceActions));
        OnPropertyChanged(nameof(CanCancelRun));
        _refreshCommand.RaiseCanExecuteChanged();
        _cancelCommand.RaiseCanExecuteChanged();
        _syncCommand.RaiseCanExecuteChanged();
        _confluenceSyncCommand.RaiseCanExecuteChanged();
        _openCurrentGenerationCommand.RaiseCanExecuteChanged();
    }
}
