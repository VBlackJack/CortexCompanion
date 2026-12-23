// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates the exact Companion task while keeping scheduler reads available in every mode.</summary>
public sealed class SchedulingViewModel : ViewModelBase
{
    private const int TaskSucceeded = 0;
    private const int TaskFailed = 1;
    private const int TaskSkipped = 3;
    private const int TaskIsRunning = 0x00041301;
    private const int TaskHasNotRun = 0x00041303;
    private const string TimeFormat = "HH:mm";
    private readonly ITaskSchedulerService _taskScheduler;
    private readonly ISchedulingConfirmationService _confirmation;
    private readonly ScheduledRunPersistence _runPersistence;
    private readonly ScheduledTaskContract? _contract;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _createOrUpdateCommand;
    private readonly AsyncRelayCommand _deleteCommand;
    private CancellationToken _applicationCancellation;
    private ScheduledTaskSnapshot _snapshot = ScheduledTaskSnapshot.Absent;
    private ScheduledTaskSnapshot? _taskSnapshot;
    private ScheduledRunFailure _lastRunFailure;
    private int _work;
    private SchedulingPresetOption _selectedPreset;
    private string _startTimeText = AppConstants.ScheduledTaskDefaultStartTime;
    private string _startTimeBaseline = AppConstants.ScheduledTaskDefaultStartTime;
    private SchedulingPreset? _presetBaseline;
    private string _stateText = UiStrings.SchedulingLoading;
    private string _nextRunText = UiStrings.ValueUnknown;
    private string _lastRunText = UiStrings.ValueUnknown;
    private string _lastResultText = UiStrings.ValueUnknown;
    private string _executionText = UiStrings.ValueNone;
    private StatusSeverity _bannerSeverity = StatusSeverity.Info;
    private string _bannerTitle = UiStrings.SchedulingLoading;
    private string _bannerDetail = string.Empty;
    private string _primaryActionText = UiStrings.SchedulingCreateOrUpdate;
    private bool _hasOwnedTask;
    private string _operationMessage = string.Empty;
    private bool _isOperationMessageError;
    private bool _isBusy;
    private bool _isReadOnly = true;
    private bool _isChecked;
    private bool _targetAllowsMutation;
    private bool _isLastResultUnconfirmed;

    /// <summary>Initializes the scheduling projection with an exact task boundary and optional mutation contract.</summary>
    public SchedulingViewModel(
        ITaskSchedulerService taskScheduler,
        ISchedulingConfirmationService confirmation,
        ScheduledRunPersistence runPersistence,
        ScheduledTaskContract? contract,
        IReadOnlyList<string> blockedEnvironmentNames,
        IReadOnlyList<string>? differingEnvironmentNames = null)
    {
        _taskScheduler = taskScheduler ?? throw new ArgumentNullException(nameof(taskScheduler));
        _confirmation = confirmation ?? throw new ArgumentNullException(nameof(confirmation));
        _runPersistence = runPersistence ?? throw new ArgumentNullException(nameof(runPersistence));
        _contract = contract;
        ArgumentNullException.ThrowIfNull(blockedEnvironmentNames);
        Presets = new ReadOnlyCollection<SchedulingPresetOption>(
        [
            new SchedulingPresetOption(SchedulingPreset.Daily, UiStrings.SchedulingPresetDaily),
            new SchedulingPresetOption(SchedulingPreset.Hourly, UiStrings.SchedulingPresetHourly),
        ]);
        _selectedPreset = Presets[0];
        _presetBaseline = _selectedPreset.Value;
        BlockedEnvironmentNames = new ReadOnlyCollection<string>(blockedEnvironmentNames.ToArray());
        List<string> refusals = [];
        if (BlockedEnvironmentNames.Count > 0)
        {
            refusals.Add(UiStrings.FormatSchedulingEnvironmentBlocked(string.Join(", ", BlockedEnvironmentNames)));
        }

        if (differingEnvironmentNames is { Count: > 0 })
        {
            refusals.Add(UiStrings.FormatSchedulingEnvironmentDiffers(string.Join(", ", differingEnvironmentNames)));
        }

        EnvironmentBlockMessage = string.Join(Environment.NewLine, refusals);
        _refreshCommand = CreateReportedCommand(RefreshAsync, () => !IsBusy);
        _createOrUpdateCommand = CreateReportedCommand(
            CreateOrUpdateAsync,
            () => CanCreateOrUpdate);
        _deleteCommand = CreateReportedCommand(DeleteAsync, () => CanDelete);
        SelectStartTimeCommand = CreateReportedCommand<string>(time =>
        {
            if (!string.IsNullOrWhiteSpace(time))
            {
                StartTimeText = time;
            }

            return Task.CompletedTask;
        });
    }

    /// <summary>Gets common daily start-time presets shown as quick buttons.</summary>
    public IReadOnlyList<string> QuickStartTimes { get; } = ["02:00", "08:00", "12:30", "18:00"];

    /// <summary>Selects one of the quick start-time presets.</summary>
    public ICommand SelectStartTimeCommand { get; }

    /// <summary>Gets the latest read task, null before the first read.</summary>
    public ScheduledTaskSnapshot? TaskSnapshot
    {
        get => _taskSnapshot;
        private set => SetProperty(ref _taskSnapshot, value);
    }

    /// <summary>Gets how the latest run of the task failed, when it did.</summary>
    public ScheduledRunFailure LastRunFailure
    {
        get => _lastRunFailure;
        private set => SetProperty(ref _lastRunFailure, value);
    }

    /// <summary>Gets the two supported localized presets.</summary>
    public IReadOnlyList<SchedulingPresetOption> Presets { get; }

    /// <summary>Gets active blocked environment names without exposing their values.</summary>
    public IReadOnlyList<string> BlockedEnvironmentNames { get; }

    /// <summary>Gets whether the broad environment fail-closed gate is active.</summary>
    public bool HasEnvironmentBlock => EnvironmentBlockMessage.Length > 0;

    /// <summary>Gets the actionable environment refusal without any variable value.</summary>
    public string EnvironmentBlockMessage { get; }

    /// <summary>Gets whether required CLI and configuration paths are available for mutations.</summary>
    public bool IsConfigured => _contract is not null;

    /// <summary>Gets whether required mutation paths are unavailable.</summary>
    public bool IsNotConfigured => _isChecked && !IsConfigured;

    /// <summary>Gets the missing-configuration banner text, empty when the paths are available.</summary>
    public string NotConfiguredMessage => IsNotConfigured ? UiStrings.SchedulingNotConfigured : string.Empty;

    /// <summary>Gets the selected supported preset.</summary>
    public SchedulingPresetOption SelectedPreset
    {
        get => _selectedPreset;
        set => SetProperty(ref _selectedPreset, value);
    }

    /// <summary>Gets or sets the selected local start time in strict 24-hour form.</summary>
    public string StartTimeText
    {
        get => _startTimeText;
        set => SetProperty(ref _startTimeText, value);
    }

    /// <summary>Gets the current closed-set task state label.</summary>
    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    /// <summary>Gets the state of the task as Home shows it, empty when there is nothing to tell.</summary>
    /// <remarks>
    /// No task and an active task are not worth a line: a last run that failed is said under "To look at".
    /// </remarks>
    public string HomeStateText => TaskSnapshot is
    { DisplayState: not (ScheduledTaskDisplayState.Absent or ScheduledTaskDisplayState.Active) }
            ? StateText
            : string.Empty;

    /// <summary>Gets whether Home has a line about the state of the task.</summary>
    public bool HasHomeStateText => HomeStateText.Length > 0;

    /// <summary>Gets the qualified next-run label.</summary>
    public string NextRunText
    {
        get => _nextRunText;
        private set => SetProperty(ref _nextRunText, value);
    }

    /// <summary>Gets the honest last-run label.</summary>
    public string LastRunText
    {
        get => _lastRunText;
        private set => SetProperty(ref _lastRunText, value);
    }

    /// <summary>Gets the stable last-result mapping.</summary>
    public string LastResultText
    {
        get => _lastResultText;
        private set => SetProperty(ref _lastResultText, value);
    }

    /// <summary>Gets the running detail without replacing the closed-set ownership state.</summary>
    public string ExecutionText
    {
        get => _executionText;
        private set => SetProperty(ref _executionText, value);
    }

    /// <summary>Gets how the answer to "is the automatic update on, and does it work?" must be read.</summary>
    public StatusSeverity BannerSeverity
    {
        get => _bannerSeverity;
        private set => SetProperty(ref _bannerSeverity, value);
    }

    /// <summary>Gets whether the automatic update is on, or why that cannot be told.</summary>
    public string BannerTitle
    {
        get => _bannerTitle;
        private set => SetProperty(ref _bannerTitle, value);
    }

    /// <summary>Gets when the next update runs and how the last one ended.</summary>
    public string BannerDetail
    {
        get => _bannerDetail;
        private set => SetProperty(ref _bannerDetail, value);
    }

    /// <summary>Gets the label of the button that turns the schedule on or saves it.</summary>
    public string PrimaryActionText
    {
        get => _primaryActionText;
        private set => SetProperty(ref _primaryActionText, value);
    }

    /// <summary>Gets whether there is a Companion task that could be turned off.</summary>
    public bool HasOwnedTask
    {
        get => _hasOwnedTask;
        private set => SetProperty(ref _hasOwnedTask, value);
    }

    /// <summary>Gets the latest actionable operation or validation message.</summary>
    public string OperationMessage
    {
        get => _operationMessage;
        private set => SetProperty(ref _operationMessage, value);
    }

    /// <summary>Gets whether the operation message reports a failure rather than an outcome.</summary>
    public bool IsOperationMessageError
    {
        get => _isOperationMessageError;
        private set => SetProperty(ref _isOperationMessageError, value);
    }

    /// <summary>Gets whether one scheduler operation is active.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                if (value) { _work++; }
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether the startup handshake has disabled all mutations.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set
        {
            if (SetProperty(ref _isReadOnly, value))
            {
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether the current state allows safe create or update.</summary>
    public bool CanCreateOrUpdate => !IsReadOnly &&
        IsConfigured &&
        !HasEnvironmentBlock &&
        _targetAllowsMutation &&
        !IsBusy;

    /// <summary>
    /// Gets whether the current owned task can be safely deleted. Turning it off needs no Cortex:
    /// a task must stay removable when Cortex is missing or refused.
    /// </summary>
    public bool CanDelete => _targetAllowsMutation &&
        _snapshot.Exists &&
        _snapshot.IsOwned &&
        !IsBusy;

    /// <summary>Gets the read-only refresh command.</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>Gets the idempotent create-or-update command.</summary>
    public ICommand CreateOrUpdateCommand => _createOrUpdateCommand;

    /// <summary>Gets the guarded deletion command.</summary>
    public ICommand DeleteCommand => _deleteCommand;

    /// <summary>Gets whether the read-only banner is true: the handshake ended and refused changes.</summary>
    public bool ShowsReadOnlyNotice => _isChecked && IsReadOnly;

    /// <summary>Applies the handshake mode and reads the exact target task in every mode.</summary>
    public async Task InitializeAsync(bool isReadOnly, CancellationToken cancellationToken)
    {
        _applicationCancellation = cancellationToken;
        IsReadOnly = isReadOnly;
        _isChecked = true;
        OnPropertyChanged(nameof(ShowsReadOnlyNotice));
        OnPropertyChanged(nameof(IsNotConfigured));
        OnPropertyChanged(nameof(NotConfiguredMessage));
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        await RefreshCoreAsync(clearOperationMessage: true);
    }

    private async Task RefreshCoreAsync(bool clearOperationMessage)
    {
        IsBusy = true;
        try
        {
            ScheduledTaskSnapshot snapshot = await _taskScheduler.ReadAsync(
                _contract,
                _applicationCancellation);
            Apply(snapshot, await ObserveRunAsync(snapshot));

            if (clearOperationMessage)
            {
                SetOperationMessage(string.Empty, isError: false);
            }
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is TaskSchedulerServiceException or TaskSchedulerCollisionException)
        {
            FileLogger.Error("Scheduling task state could not be read", exception);
            _snapshot = ScheduledTaskSnapshot.Absent with { DisplayState = ScheduledTaskDisplayState.ReadError };
            _targetAllowsMutation = false;
            StateText = UiStrings.SchedulingStateReadError;
            NextRunText = UiStrings.ValueUnknown;
            LastRunText = UiStrings.ValueUnknown;
            LastResultText = UiStrings.ValueUnknown;
            ExecutionText = UiStrings.ValueNone;
            ApplyBanner(_snapshot, ScheduledRunFailure.None);
            SetOperationMessage(
                exception is TaskSchedulerCollisionException
                    ? UiStrings.SchedulingStateCollision
                    : TaskSchedulerErrorFormatter.Format(exception),
                isError: true);
        }
        finally
        {
            IsBusy = false;
            NotifyCommandAvailability();
        }
    }

    /// <summary>Reads the task again without the user asking: no message, no draft and no button changes.</summary>
    /// <returns>Whether the answer was applied; a failure is only logged.</returns>
    public async Task<bool> ReadQuietlyAsync()
    {
        if (IsBusy)
        {
            return false;
        }

        int work = _work;
        try
        {
            ScheduledTaskSnapshot snapshot = await _taskScheduler.ReadAsync(_contract, _applicationCancellation);
            RunObservation run = await ObserveRunAsync(snapshot);
            // A save or a removal that started meanwhile knows better than this answer.
            if (IsBusy || work != _work)
            {
                return false;
            }

            Apply(snapshot, run);
            NotifyCommandAvailability();
            return true;
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception exception) when (exception is TaskSchedulerServiceException or
                                          TaskSchedulerCollisionException or IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("Scheduling task state could not be read again", exception);
            return false;
        }
    }

    private void Apply(ScheduledTaskSnapshot snapshot, RunObservation run)
    {
        _snapshot = snapshot;
        _targetAllowsMutation = !snapshot.Exists || snapshot.IsOwned;
        ApplySnapshot(snapshot, run);
        if (snapshot.Preset is not null)
        {
            bool hasDraft = _presetBaseline is not null && SelectedPreset.Value != _presetBaseline;
            _presetBaseline = snapshot.Preset;
            if (!hasDraft) { SelectedPreset = Presets.Single(option => option.Value == snapshot.Preset.Value); }
        }

        if (snapshot.StartTime is not null)
        {
            bool hasDraft = StartTimeText != _startTimeBaseline;
            _startTimeBaseline = snapshot.StartTime.Value.ToString(TimeFormat, CultureInfo.InvariantCulture);
            if (!hasDraft) { StartTimeText = _startTimeBaseline; }
        }
    }

    private async Task CreateOrUpdateAsync()
    {
        if (_contract is null ||
            !TimeOnly.TryParseExact(
                StartTimeText,
                TimeFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out TimeOnly startTime))
        {
            SetOperationMessage(UiStrings.SchedulingInvalidTime, isError: true);
            return;
        }

        IsBusy = true;
        try
        {
            ScheduledTaskRegistration registration = ScheduledTaskDefinitionFactory.Create(
                _contract,
                SelectedPreset.Value,
                startTime);
            await _taskScheduler.CreateOrUpdateAsync(registration, _applicationCancellation);
            _startTimeBaseline = startTime.ToString(TimeFormat, CultureInfo.InvariantCulture);
            _presetBaseline = registration.Preset;
            SetOperationMessage(UiStrings.SchedulingSaved, isError: false);
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is TaskSchedulerServiceException or TaskSchedulerCollisionException)
        {
            FileLogger.Error("Scheduling task could not be created or updated", exception);
            SetOperationMessage(
                exception is TaskSchedulerCollisionException
                    ? UiStrings.SchedulingStateCollision
                    : TaskSchedulerErrorFormatter.Format(exception),
                isError: true);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshCoreAsync(clearOperationMessage: false);
    }

    private async Task DeleteAsync()
    {
        if (!_confirmation.ConfirmDelete())
        {
            SetOperationMessage(UiStrings.SchedulingDeleteCancelled, isError: false);
            return;
        }

        IsBusy = true;
        try
        {
            await _taskScheduler.DeleteAsync(_applicationCancellation);
            SetOperationMessage(UiStrings.SchedulingDeleted, isError: false);
        }
        catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception) when (exception is TaskSchedulerServiceException or TaskSchedulerCollisionException)
        {
            FileLogger.Error("Scheduling task could not be deleted", exception);
            SetOperationMessage(
                exception is TaskSchedulerCollisionException
                    ? UiStrings.SchedulingStateCollision
                    : TaskSchedulerErrorFormatter.Format(exception),
                isError: true);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshCoreAsync(clearOperationMessage: false);
    }

    // Everything that needs a file is read before anything is published.
    private async Task<RunObservation> ObserveRunAsync(ScheduledTaskSnapshot snapshot)
    {
        string execution = snapshot.IsRunning ? await DescribeRunningAsync(snapshot) : UiStrings.ValueNone;
        bool unconfirmed = await IsFromPreviousVersionAsync(snapshot);
        return new(execution, unconfirmed, await ClassifyFailureAsync(snapshot, unconfirmed));
    }

    private void ApplySnapshot(ScheduledTaskSnapshot snapshot, RunObservation run)
    {
        StateText = snapshot.DisplayState switch
        {
            ScheduledTaskDisplayState.Absent => UiStrings.SchedulingStateAbsent,
            ScheduledTaskDisplayState.Active => UiStrings.SchedulingStateActive,
            ScheduledTaskDisplayState.Disabled => UiStrings.SchedulingStateDisabled,
            ScheduledTaskDisplayState.NeedsReconfiguration => UiStrings.SchedulingStateNeedsReconfiguration,
            ScheduledTaskDisplayState.Collision => UiStrings.SchedulingStateCollision,
            ScheduledTaskDisplayState.ReadError => UiStrings.SchedulingStateReadError,
            _ => UiStrings.SchedulingStateReadError,
        };
        ExecutionText = run.ExecutionText;

        NextRunText = snapshot.NextRunTime is null
            ? UiStrings.ValueNone
            : snapshot.DisplayState == ScheduledTaskDisplayState.Disabled
                ? UiStrings.FormatSchedulingNextRunDisabled(snapshot.NextRunTime.Value)
                : UiStrings.FormatSchedulingDateTime(snapshot.NextRunTime.Value);
        bool neverRun = snapshot.LastTaskResult == TaskHasNotRun;
        LastRunText = neverRun
            ? UiStrings.SchedulingNeverRun
            : snapshot.LastRunTime is null
                ? UiStrings.ValueUnknown
                : UiStrings.FormatSchedulingDateTime(snapshot.LastRunTime.Value);
        _isLastResultUnconfirmed = run.IsUnconfirmed;
        LastResultText = _isLastResultUnconfirmed
            ? UiStrings.ValueUnknown
            : FormatLastResult(snapshot.LastTaskResult);
        ApplyBanner(snapshot, run.Failure);
    }

    private async Task<ScheduledRunFailure> ClassifyFailureAsync(ScheduledTaskSnapshot snapshot, bool unconfirmed)
    {
        if (snapshot.DisplayState is ScheduledTaskDisplayState.Absent or ScheduledTaskDisplayState.Collision
                or ScheduledTaskDisplayState.ReadError ||
            snapshot.IsRunning || unconfirmed || !IsFailure(snapshot.LastTaskResult))
        {
            return ScheduledRunFailure.None;
        }

        if (snapshot.LastRunTime is not { } lastRunTime)
        {
            return ScheduledRunFailure.DocumentsFailed;
        }

        bool Matches(DateTimeOffset startedAt) =>
            (startedAt - lastRunTime).Duration() <= AppConstants.ScheduledRunMatchWindow;

        (ScheduledRunState State, ScheduledWorkerResult Result)? record =
            await _runPersistence.ReadLatestCompletedAsync(_applicationCancellation);
        if (record is { } run && Matches(run.State.StartedAt))
        {
            return IsDownloadFailure(run.Result.FailureKind)
                ? ScheduledRunFailure.DownloadFailed
                : ScheduledRunFailure.DocumentsFailed;
        }

        // Result 1 is an answer of Companion itself: without any record it still did start.
        DateTimeOffset? started = await _runPersistence.ReadLatestStartedAtAsync(_applicationCancellation);
        if (snapshot.LastTaskResult == TaskFailed)
        {
            return ScheduledRunFailure.DocumentsFailed;
        }

        // A start without a result: the run was cut off, by a shutdown for example.
        return started is { } at && Matches(at)
            ? ScheduledRunFailure.Interrupted
            : ScheduledRunFailure.NotStarted;
    }

    // What the worker writes when the download itself could not be run or did not succeed.
    private static bool IsDownloadFailure(string? kind) =>
        kind is "ProcessStartReturnedFalse" or "Win32Exception" or "OutputPersistenceFailed" ||
        kind?.StartsWith("SyncExit", StringComparison.Ordinal) == true;

    // A previous version wrote "success" or "skipped" without saying what it indexed: the number
    // Windows kept for that run must not be read with the words of this version.
    private async Task<bool> IsFromPreviousVersionAsync(ScheduledTaskSnapshot snapshot)
    {
        if (snapshot.IsRunning || snapshot.LastRunTime is not { } lastRunTime ||
            snapshot.LastTaskResult is null or TaskHasNotRun)
        {
            return false;
        }

        (ScheduledRunState State, ScheduledWorkerResult Result)? record =
            await _runPersistence.ReadLatestCompletedAsync(_applicationCancellation);
        return record is { } run &&
            (run.State.StartedAt - lastRunTime).Duration() <= AppConstants.ScheduledRunMatchWindow &&
            run.Result.ExitCode is TaskSucceeded or TaskSkipped &&
            run.State.IndexRunId is null &&
            run.Result.FailureKind is null;
    }

    private void ApplyBanner(ScheduledTaskSnapshot snapshot, ScheduledRunFailure failure)
    {
        bool ownsTask = snapshot.Exists && snapshot.IsOwned;
        bool isOn = ownsTask && snapshot.IsEnabled && snapshot.DisplayState != ScheduledTaskDisplayState.Disabled;
        HasOwnedTask = ownsTask;
        PrimaryActionText = isOn ? UiStrings.SchedulingSaveChanges : UiStrings.SchedulingCreateOrUpdate;
        // Written once, before the task: an unchanged failure never passes through "none".
        LastRunFailure = failure;
        TaskSnapshot = snapshot;
        OnPropertyChanged(nameof(HomeStateText));
        OnPropertyChanged(nameof(HasHomeStateText));
        switch (snapshot.DisplayState)
        {
            case ScheduledTaskDisplayState.Collision:
                ShowBanner(StatusSeverity.Warning, UiStrings.SchedulingStateCollision, []);
                return;
            case ScheduledTaskDisplayState.ReadError:
                ShowBanner(StatusSeverity.Warning, UiStrings.SchedulingStateReadError, []);
                return;
            case ScheduledTaskDisplayState.Absent:
                ShowBanner(StatusSeverity.Info, UiStrings.SchedulingOffTitle, []);
                return;
        }

        bool needsSaving = snapshot.DisplayState == ScheduledTaskDisplayState.NeedsReconfiguration;
        bool unconfirmed = _isLastResultUnconfirmed;
        bool lastFailed = !snapshot.IsRunning && !unconfirmed && IsFailure(snapshot.LastTaskResult);
        List<string> detail = [];
        if (needsSaving)
        {
            detail.Add(UiStrings.SchedulingNeedsSaving);
        }

        if (isOn && snapshot.NextRunTime is not null)
        {
            detail.Add(UiStrings.FormatSchedulingNext(NextRunText));
        }

        if (snapshot.IsRunning)
        {
            detail.Add(ExecutionText);
        }
        else if (snapshot.LastRunTime is not null &&
                 snapshot.LastTaskResult is not (null or TaskHasNotRun))
        {
            detail.Add(unconfirmed
                ? UiStrings.FormatSchedulingLastRunOnly(LastRunText)
                : UiStrings.FormatSchedulingLast(LastRunText, LastResultText));
        }

        StatusSeverity severity = needsSaving || (isOn && lastFailed)
            ? StatusSeverity.Warning
            : isOn && !unconfirmed ? StatusSeverity.Success : StatusSeverity.Info;
        ShowBanner(severity, isOn ? UiStrings.SchedulingOnTitle : UiStrings.SchedulingOffTitle, detail);
    }

    private void ShowBanner(StatusSeverity severity, string title, IReadOnlyList<string> detail)
    {
        BannerSeverity = severity;
        BannerTitle = title;
        BannerDetail = string.Join(Environment.NewLine, detail);
    }

    private static bool IsFailure(int? result) =>
        result is not (null or TaskSucceeded or TaskSkipped or TaskIsRunning or TaskHasNotRun);

    private async Task<string> DescribeRunningAsync(ScheduledTaskSnapshot snapshot)
    {
        DateTimeOffset? startedAt = snapshot.LastRunTime;
        bool approximate = false;
        if (startedAt is null)
        {
            startedAt = await _runPersistence.ReadLatestStartedAtAsync(_applicationCancellation);
            approximate = startedAt is not null;
        }

        return startedAt is null
            ? UiStrings.SchedulingRunning
            : approximate
                ? UiStrings.FormatSchedulingRunningSinceApproximate(startedAt.Value)
                : UiStrings.FormatSchedulingRunningSince(startedAt.Value);
    }

    private static string FormatLastResult(int? result) => result switch
    {
        null => UiStrings.ValueUnknown,
        TaskHasNotRun => UiStrings.SchedulingNeverRun,
        TaskIsRunning => UiStrings.SchedulingRunning,
        TaskSucceeded => UiStrings.SchedulingResultSuccess,
        TaskFailed => UiStrings.SchedulingResultFailure,
        TaskSkipped => UiStrings.SchedulingResultNothingToDo,
        _ => UiStrings.FormatSchedulingResultUnexpected(unchecked((uint)result.Value)),
    };

    private readonly record struct RunObservation(string ExecutionText, bool IsUnconfirmed, ScheduledRunFailure Failure);

    private void NotifyCommandAvailability()
    {
        OnPropertyChanged(nameof(CanCreateOrUpdate));
        OnPropertyChanged(nameof(CanDelete));
        _refreshCommand.RaiseCanExecuteChanged();
        _createOrUpdateCommand.RaiseCanExecuteChanged();
        _deleteCommand.RaiseCanExecuteChanged();
    }

    private void SetOperationMessage(string message, bool isError)
    {
        // The severity drives the live-region politeness, so it must be in place before the
        // message change raises the announcement.
        IsOperationMessageError = isError;
        OperationMessage = message;
    }
}
