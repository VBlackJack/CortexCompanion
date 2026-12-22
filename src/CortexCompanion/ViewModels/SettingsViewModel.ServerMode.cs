// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Projects Cortex `[server]` configuration and shared daemon lifecycle controls into Settings.</summary>
public sealed partial class SettingsViewModel
{
    private IServerConfigClient? _serverConfigClient;
    private ICortexDaemonControlClient? _daemonControlClient;
    private IServerModeConfirmationService? _serverModeConfirmations;
    private AsyncRelayCommand _applyServerModeCommand = null!;
    private AsyncRelayCommand _refreshDaemonStatusCommand = null!;
    private AsyncRelayCommand _stopDaemonCommand = null!;
    private ServerConfigSnapshot? _serverConfigSnapshot;
    private DaemonStatusReport? _daemonStatusSnapshot;
    private readonly IReadOnlyList<ServerModeOption> _serverModeOptions = CreateServerModeOptions();
    private ServerModeOption _selectedServerMode = null!;
    private string _serverConfigStateText = UiStrings.StatusChecking;
    private string _daemonStateText = UiStrings.StatusChecking;
    private string _daemonDetailsText = string.Empty;

    /// <summary>Gets the selectable Cortex server modes.</summary>
    public IReadOnlyList<ServerModeOption> ServerModeOptions => _serverModeOptions;

    /// <summary>Gets or sets the server mode selected by the user.</summary>
    public ServerModeOption SelectedServerMode
    {
        get => _selectedServerMode;
        set
        {
            if (SetProperty(ref _selectedServerMode, value))
            {
                _applyServerModeCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the live status summary of the persisted `[server]` table.</summary>
    public string ServerConfigStateText
    {
        get => _serverConfigStateText;
        private set => SetProperty(ref _serverConfigStateText, value);
    }

    /// <summary>Gets the live status summary of the local shared daemon.</summary>
    public string DaemonStateText
    {
        get => _daemonStateText;
        private set
        {
            if (SetProperty(ref _daemonStateText, value))
            {
                OnPropertyChanged(nameof(HomeDaemonStatusText));
            }
        }
    }

    /// <summary>Gets the optional daemon endpoint detail line.</summary>
    public string DaemonDetailsText
    {
        get => _daemonDetailsText;
        private set
        {
            if (SetProperty(ref _daemonDetailsText, value))
            {
                OnPropertyChanged(nameof(HasDaemonDetails));
            }
        }
    }

    /// <summary>Gets whether daemon endpoint details are populated for display.</summary>
    public bool HasDaemonDetails => !string.IsNullOrWhiteSpace(DaemonDetailsText);

    /// <summary>Gets whether the daemon endpoint is in an unavailable error state needing attention.</summary>
    public bool HasDaemonAttention => IsCliReady && _daemonStatusSnapshot is { State: DaemonStateKind.Unavailable };

    /// <summary>Gets the Home warning text when the daemon endpoint is unavailable.</summary>
    public string DaemonAttentionNotice => HasDaemonAttention && _daemonStatusSnapshot?.Reason is string reason
        ? UiStrings.FormatHomeDaemonAttention(UiStrings.DaemonStopReasonText(reason))
        : string.Empty;

    /// <summary>Gets a compact server mode label for the Home details expander.</summary>
    public string HomeServerModeText =>
        !IsCliReady || _serverConfigSnapshot is not { IsValid: true, Values: not null }
            ? IsStillChecking
                ? UiStrings.StatusChecking
                : UiStrings.SettingsServerConfigUnavailable
            : FormatServerModeLabel(_serverConfigSnapshot.Values.Mode);

    /// <summary>Gets a compact daemon status label for the Home details expander.</summary>
    public string HomeDaemonStatusText =>
        !IsCliReady || _daemonStatusSnapshot is null
            ? IsStillChecking
                ? UiStrings.StatusChecking
                : UiStrings.SettingsDaemonStateUnavailable
            : DaemonStateText;

    /// <summary>Gets the command that persists the selected `[server].mode` through CAS.</summary>
    public ICommand ApplyServerModeCommand => _applyServerModeCommand;

    /// <summary>Gets the command that refreshes live daemon status on demand.</summary>
    public ICommand RefreshDaemonStatusCommand => _refreshDaemonStatusCommand;

    /// <summary>Gets the command that asks the running shared daemon to drain and stop.</summary>
    public ICommand StopDaemonCommand => _stopDaemonCommand;

    private void InitializeServerModeSection(
        IServerConfigClient? serverConfigClient,
        ICortexDaemonControlClient? daemonControlClient,
        IServerModeConfirmationService? serverModeConfirmations)
    {
        _selectedServerMode = _serverModeOptions[0];
        _serverConfigClient = serverConfigClient;
        _daemonControlClient = daemonControlClient;
        _serverModeConfirmations = serverModeConfirmations ?? new ServerModeConfirmationService();
        _applyServerModeCommand = CreateReportedCommand(ApplyServerModeAsync, CanApplyServerMode);
        _refreshDaemonStatusCommand = CreateReportedCommand(RefreshDaemonStatusAsync, CanRefreshDaemonStatus);
        _stopDaemonCommand = CreateReportedCommand(StopDaemonAsync, CanStopDaemon);
    }

    private bool CanApplyServerMode() =>
        !IsBusy &&
        IsCliReady &&
        _serverConfigClient is not null &&
        HasSavedKnowledgeBase &&
        _serverConfigSnapshot is { IsValid: true, ContentHash: not null };

    private bool CanRefreshDaemonStatus() =>
        !IsBusy &&
        IsCliReady &&
        _daemonControlClient is not null;

    private bool CanStopDaemon() =>
        !IsBusy &&
        IsCliReady &&
        _daemonControlClient is not null &&
        _daemonStatusSnapshot is { State: DaemonStateKind.Running };

    private async Task RefreshServerAndDaemonCoreAsync(
        string cliPath,
        Func<bool> isReplaced,
        CancellationToken cancellationToken)
    {
        await RefreshServerConfigCoreAsync(cliPath, isReplaced, cancellationToken);
        if (isReplaced()) { return; }
        await RefreshDaemonStatusCoreAsync(cliPath, isReplaced, cancellationToken);
    }

    private async Task RefreshServerConfigCoreAsync(
        string cliPath,
        Func<bool> isReplaced,
        CancellationToken cancellationToken)
    {
        if (_serverConfigClient is null)
        {
            ApplyServerConfig(null, null);
            return;
        }

        try
        {
            ServerConfigSnapshot snapshot = await _serverConfigClient.GetServerConfigAsync(
                cliPath,
                _activeSettings.EffectiveCliTimeout,
                cancellationToken);
            if (isReplaced()) { return; }
            if (snapshot.Error is not null)
            {
                LogCliOutcome("config_server", "succeeded", snapshot.Error);
            }

            ApplyServerConfig(snapshot, null);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex server config contract could not be read", exception);
            if (isReplaced()) { return; }
            ApplyServerConfig(
                null,
                exception.TimedOut ? UiStrings.SettingsConfigTimedOut : UiStrings.SettingsServerConfigReadFailed);
        }
    }

    private async Task RefreshDaemonStatusCoreAsync(
        string cliPath,
        Func<bool> isReplaced,
        CancellationToken cancellationToken)
    {
        if (_daemonControlClient is null)
        {
            ApplyDaemonStatus(null, null);
            return;
        }

        try
        {
            DaemonStatusReport status = await _daemonControlClient.GetDaemonStatusAsync(
                cliPath,
                _activeSettings.EffectiveCliTimeout,
                cancellationToken);
            if (isReplaced()) { return; }
            ApplyDaemonStatus(status, null);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex daemon status contract could not be read", exception);
            if (isReplaced()) { return; }
            ApplyDaemonStatus(
                null,
                exception.TimedOut ? UiStrings.SettingsConfigTimedOut : UiStrings.SettingsDaemonStateReadFailed);
        }
    }

    private void ApplyServerConfig(ServerConfigSnapshot? snapshot, string? failure)
    {
        _serverConfigSnapshot = snapshot;
        if (snapshot is { IsValid: true, Values: not null })
        {
            ServerModeOption? matching = _serverModeOptions.FirstOrDefault(
                option => string.Equals(option.WireValue, snapshot.Values.Mode, StringComparison.Ordinal));
            if (matching is not null)
            {
                SelectedServerMode = matching;
            }
        }

        ServerConfigStateText = failure ?? (snapshot is null
            ? UiStrings.SettingsServerConfigUnavailable
            : !HasSavedKnowledgeBase
                ? UiStrings.SettingsServerConfigRequiresSavedFolder
                : !snapshot.IsValid || snapshot.Values is null
                    ? UiStrings.SettingsServerConfigInvalid
                    : UiStrings.FormatSettingsServerConfigReady(
                        FormatServerModeLabel(snapshot.Values.Mode),
                        snapshot.Values.IdleTimeoutSeconds));
        OnPropertyChanged(nameof(HomeServerModeText));
        _applyServerModeCommand?.RaiseCanExecuteChanged();
    }

    private void ApplyDaemonStatus(DaemonStatusReport? status, string? failure)
    {
        _daemonStatusSnapshot = status;
        if (failure is not null)
        {
            DaemonStateText = failure;
            DaemonDetailsText = string.Empty;
        }
        else if (status is null)
        {
            DaemonStateText = UiStrings.SettingsDaemonStateUnavailable;
            DaemonDetailsText = string.Empty;
        }
        else
        {
            DaemonStateText = status.State switch
            {
                DaemonStateKind.Running when status.Draining == true =>
                    UiStrings.FormatSettingsDaemonRunningDraining(status.Sessions ?? 0),
                DaemonStateKind.Running when status.SyncRunning == true =>
                    UiStrings.FormatSettingsDaemonRunningSync(status.Sessions ?? 0),
                DaemonStateKind.Running =>
                    UiStrings.FormatSettingsDaemonRunning(
                        status.Sessions ?? 0,
                        status.InFlight ?? 0),
                DaemonStateKind.Stopped => UiStrings.SettingsDaemonStopped,
                DaemonStateKind.Unavailable =>
                    UiStrings.FormatSettingsDaemonEndpointUnavailable(
                        LogAndMapUnavailableReason(status.Reason)),
                _ => UiStrings.SettingsDaemonStateUnavailable,
            };
            DaemonDetailsText = UiStrings.FormatSettingsDaemonDetails(status.Endpoint, status.Pid);
        }

        OnPropertyChanged(nameof(HasDaemonAttention));
        OnPropertyChanged(nameof(DaemonAttentionNotice));
        OnPropertyChanged(nameof(HomeDaemonStatusText));
        _stopDaemonCommand?.RaiseCanExecuteChanged();
    }

    private static string LogAndMapUnavailableReason(string? reason)
    {
        FileLogger.Warn($"daemon status unavailable with reason {reason ?? "(none)"}");
        return UiStrings.DaemonStopReasonText(reason);
    }

    private void ClearServerModeProjection()
    {
        ApplyServerConfig(null, null);
        ApplyDaemonStatus(null, null);
    }

    private void RaiseServerModeCommandStates()
    {
        _applyServerModeCommand?.RaiseCanExecuteChanged();
        _refreshDaemonStatusCommand?.RaiseCanExecuteChanged();
        _stopDaemonCommand?.RaiseCanExecuteChanged();
    }

    private async Task ApplyServerModeAsync()
    {
        if (_serverConfigClient is null)
        {
            return;
        }

        await WaitForReadAsync();
        string? contentHash = _serverConfigSnapshot is { IsValid: true } snapshot ? snapshot.ContentHash : null;
        if (!TryGetActiveCliPath(out string? cliPath) ||
            cliPath is null ||
            !HasSavedKnowledgeBase ||
            contentHash is null)
        {
            SetStatus(UiStrings.SettingsServerModeRefreshRequired, StatusSeverity.Warning);
            return;
        }

        ServerModeOption target = SelectedServerMode;
        bool daemonRunning = _daemonStatusSnapshot is { State: DaemonStateKind.Running };
        if (_serverModeConfirmations is not null &&
            !_serverModeConfirmations.ConfirmModeChange(target.DisplayName, daemonRunning))
        {
            SetStatus(UiStrings.SettingsServerModeChangeCancelled, StatusSeverity.Info);
            return;
        }

        IsBusy = true;
        SetStatus(UiStrings.SettingsServerModeSaving, StatusSeverity.Info);
        try
        {
            ServerModeMutationResult result = await _serverConfigClient.SetServerModeAsync(
                cliPath,
                target.WireValue,
                contentHash,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            LogCliOutcome("config_set_server_mode", result.Status, result.Error);
            string label = FormatServerModeLabel(result.Values?.Mode ?? target.WireValue);
            string outcome = result.Status switch
            {
                CortexConfigMutationStatus.Succeeded => result.RestartRequired
                    ? UiStrings.FormatSettingsServerModeSavedRestart(label)
                    : UiStrings.FormatSettingsServerModeSaved(label),
                CortexConfigMutationStatus.Unchanged => UiStrings.FormatSettingsServerModeUnchanged(label),
                CortexConfigMutationStatus.Conflict => UiStrings.SettingsServerModeConflict,
                CortexConfigMutationStatus.Locked => UiStrings.SettingsConfigLocked,
                _ => UiStrings.SettingsServerModeSaveFailed,
            };

            ReadStatusAfterChange();
            await RefreshConfigCoreAsync(CancellationToken.None);
            SetStatus(outcome, SeverityOf(result.Status, result.RestartRequired));
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex server mode mutation contract failed", exception);
            SetStatus(
                exception.OutcomeUnknown
                    ? UiStrings.SettingsConfigOutcomeUnknown
                    : UiStrings.SettingsServerModeSaveFailed,
                exception.OutcomeUnknown ? StatusSeverity.Warning : StatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshDaemonStatusAsync()
    {
        if (_daemonControlClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        SetStatus(UiStrings.SettingsDaemonChecking, StatusSeverity.Info);
        await ReadAloneAsync(async () =>
        {
            await RefreshDaemonStatusCoreAsync(cliPath, static () => false, CancellationToken.None);
            return true;
        }, CancellationToken.None);
        SetStatus(DaemonStateText, _daemonStatusSnapshot switch
        {
            null => StatusSeverity.Error,
            { State: DaemonStateKind.Running or DaemonStateKind.Stopped } => StatusSeverity.Info,
            _ => StatusSeverity.Warning,
        });
    }

    private async Task StopDaemonAsync()
    {
        if (_daemonControlClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        if (_serverModeConfirmations is not null &&
            !_serverModeConfirmations.ConfirmStopDaemon(
                _daemonStatusSnapshot?.Sessions,
                _daemonStatusSnapshot?.InFlight,
                _daemonStatusSnapshot?.SyncRunning))
        {
            SetStatus(UiStrings.SettingsDaemonStopCancelled, StatusSeverity.Info);
            return;
        }

        IsBusy = true;
        SetStatus(UiStrings.SettingsDaemonStopping, StatusSeverity.Info);
        try
        {
            DaemonStopResult result = await _daemonControlClient.StopDaemonAsync(
                cliPath,
                wait: true,
                MaxTimeout(_activeSettings.EffectiveCliTimeout, AppConstants.MinimumDaemonStopTimeout),
                CancellationToken.None);
            FileLogger.Info($"daemon_stop completed with outcome {result.RawOutcome}");
            if (result.Outcome == DaemonStopOutcomeKind.Unavailable)
            {
                FileLogger.Warn($"daemon_stop refused with reason {result.Reason ?? "(none)"}");
            }

            string outcome = result.Outcome switch
            {
                DaemonStopOutcomeKind.Stopped => UiStrings.SettingsDaemonStoppedOutcome,
                DaemonStopOutcomeKind.Stopping => UiStrings.SettingsDaemonStoppingOutcome,
                DaemonStopOutcomeKind.NotRunning => UiStrings.SettingsDaemonNotRunningOutcome,
                DaemonStopOutcomeKind.Timeout => UiStrings.SettingsDaemonStopTimeoutOutcome,
                DaemonStopOutcomeKind.Unavailable =>
                    UiStrings.FormatSettingsDaemonStopUnavailableOutcome(UiStrings.DaemonStopReasonText(result.Reason)),
                _ => UiStrings.SettingsDaemonStopFailed,
            };

            await RefreshDaemonStatusCoreAsync(cliPath, static () => false, CancellationToken.None);
            SetStatus(outcome, result.Outcome switch
            {
                DaemonStopOutcomeKind.Stopped => StatusSeverity.Success,
                DaemonStopOutcomeKind.Stopping or DaemonStopOutcomeKind.NotRunning => StatusSeverity.Info,
                DaemonStopOutcomeKind.Timeout => StatusSeverity.Warning,
                _ => StatusSeverity.Error,
            });
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex daemon stop contract failed", exception);
            await RefreshDaemonStatusCoreAsync(cliPath, static () => false, CancellationToken.None);
            SetStatus(
                exception.OutcomeUnknown
                    ? UiStrings.SettingsConfigOutcomeUnknown
                    : UiStrings.SettingsDaemonStopFailed,
                exception.OutcomeUnknown ? StatusSeverity.Warning : StatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static TimeSpan MaxTimeout(TimeSpan first, TimeSpan second) => first > second ? first : second;

    private static IReadOnlyList<ServerModeOption> CreateServerModeOptions() =>
    [
        new(
            ServerModeNames.PerClient,
            UiStrings.SettingsServerModePerClient,
            UiStrings.SettingsServerModePerClientDescription),
        new(
            ServerModeNames.Shared,
            UiStrings.SettingsServerModeShared,
            UiStrings.SettingsServerModeSharedDescription),
    ];

    private static string FormatServerModeLabel(string wireMode) => wireMode switch
    {
        ServerModeNames.Shared => UiStrings.SettingsServerModeShared,
        ServerModeNames.PerClient => UiStrings.SettingsServerModePerClient,
        _ => wireMode,
    };
}
