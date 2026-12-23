// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates on-demand AI tool registration and read-only health diagnostics.</summary>
public sealed partial class SettingsViewModel
{
    private const string ClientConnectedStatus = "OK";

    private ICortexDoctorClient? _doctorClient;
    private IClipboardService? _clipboardService;
    private AsyncRelayCommand _copySupportReportCommand = null!;
    private AsyncRelayCommand _checkHealthCommand = null!;
    private AsyncRelayCommand _connectAiToolsCommand = null!;
    private DoctorReport? _latestDoctorReport;
    private string _healthStatusText = UiStrings.StatusChecking;
    private bool _isHealthUnavailableShown = true;
    private string _healthRemediationText = string.Empty;
    private string _healthDetailsText = string.Empty;
    // What the latest connection could not do, kept until the next one.
    private ClientRegistrationItem[] _refusals = [];

    /// <summary>Gets the detected AI client health summary items.</summary>
    public ObservableCollection<AiClientHealthItem> DetectedClients { get; } = [];

    /// <summary>Gets the plain-language health summary shown in Settings.</summary>
    public string HealthStatusText
    {
        get => _healthStatusText;
        private set
        {
            // Any other message replaces the unavailable one.
            _isHealthUnavailableShown = false;
            SetProperty(ref _healthStatusText, value);
        }
    }

    /// <summary>Gets the optional guided remediation notice derived from doctor checks.</summary>
    public string HealthRemediationText
    {
        get => _healthRemediationText;
        private set
        {
            if (SetProperty(ref _healthRemediationText, value))
            {
                OnPropertyChanged(nameof(HasHealthRemediation));
            }
        }
    }

    /// <summary>Gets whether any actionable guided fix tip is active.</summary>
    public bool HasHealthRemediation => !string.IsNullOrWhiteSpace(HealthRemediationText);

    /// <summary>Gets the full support-oriented diagnostic check lines.</summary>
    public string HealthDetailsText
    {
        get => _healthDetailsText;
        private set
        {
            if (SetProperty(ref _healthDetailsText, value))
            {
                OnPropertyChanged(nameof(HasDiagnostic));
                _copySupportReportCommand?.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets whether a client list has been populated by diagnostics.</summary>
    public bool HasDetectedClients => DetectedClients.Count > 0;

    /// <summary>Gets whether a support report is ready to inspect or copy.</summary>
    public bool HasDoctorReport => _latestDoctorReport is not null;

    /// <summary>Gets whether the latest doctor run succeeded with zero warnings or failures.</summary>
    public bool IsHealthAllGood =>
        HasAiToolsAnswer && _latestDoctorReport is { Summary.Failures: 0, WarningCount: 0 };

    /// <summary>Gets the command that runs `cortex doctor --json` on demand.</summary>
    public ICommand CheckHealthCommand => _checkHealthCommand;

    /// <summary>Gets the command that runs `cortex register --yes --clients all --json` and refreshes health.</summary>
    public ICommand ConnectAiToolsCommand => _connectAiToolsCommand;

    /// <summary>Gets the command that copies the redacted plain-text diagnostic report.</summary>
    public ICommand CopySupportReportCommand => _copySupportReportCommand;

    private void InitializeDoctorSection(
        ICortexDoctorClient? doctorClient,
        IClipboardService? clipboardService)
    {
        _doctorClient = doctorClient;
        _clipboardService = clipboardService;
        _checkHealthCommand = CreateReportedCommand(CheckHealthAsync, CanRunDoctorAction);
        _connectAiToolsCommand = CreateReportedCommand(ConnectAiToolsAsync, CanRunDoctorAction);
        _copySupportReportCommand = CreateReportedCommand(CopySupportReportAsync, CanCopySupportReport);
        UpdateDoctorAvailability();
    }

    private bool CanRunDoctorAction() =>
        !IsBusy && IsCliReady && _doctorClient is not null;

    private bool CanCopySupportReport() =>
        !IsBusy && HasDiagnostic && _clipboardService is not null;

    private void UpdateDoctorAvailability()
    {
        if (!IsCliReady || _doctorClient is null)
        {
            HealthStatusText = _hasCheckedCli ? UiStrings.SettingsHealthUnavailable : UiStrings.StatusChecking;
            _isHealthUnavailableShown = true;
        }
        else if (_isHealthUnavailableShown)
        {
            HealthStatusText = UiStrings.SettingsHealthStatusIdle;
        }
    }

    private void ClearDoctorProjection()
    {
        _latestDoctorReport = null;
        _refusals = [];
        DetectedClients.Clear();
        HealthRemediationText = string.Empty;
        HealthDetailsText = string.Empty;
        OnPropertyChanged(nameof(HasDetectedClients));
        OnPropertyChanged(nameof(HasDoctorReport));
        OnPropertyChanged(nameof(IsHealthAllGood));
        AiToolsState = AiToolsState.NeverChecked;
        UpdateDoctorAvailability();
        _copySupportReportCommand?.RaiseCanExecuteChanged();
        NotifyPresentation();
    }

    private void RaiseDoctorCommandStates()
    {
        UpdateDoctorAvailability();
        _checkHealthCommand?.RaiseCanExecuteChanged();
        _connectAiToolsCommand?.RaiseCanExecuteChanged();
        _copySupportReportCommand?.RaiseCanExecuteChanged();
    }

    private async Task CheckHealthAsync()
    {
        if (_doctorClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        IsBusy = true;
        AiToolsState = AiToolsState.Checking;
        HealthStatusText = UiStrings.SettingsHealthChecking;
        SetStatus(UiStrings.SettingsHealthChecking, StatusSeverity.Info, quiet: true);
        try
        {
            DoctorReport report = await _doctorClient.RunDoctorAsync(
                cliPath,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            ApplyCheckReport(report);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex doctor diagnostic check failed", exception);
            AiToolsState = AiToolsState.CheckFailed;
            HealthStatusText = UiStrings.SettingsHealthCheckFailed;
            SetStatus(UiStrings.SettingsHealthCheckFailed, StatusSeverity.Error, quiet: true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ConnectAiToolsAsync()
    {
        if (_doctorClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        // Only a tool that was not connected before has to be restarted.
        HashSet<string> connectedBefore = [.. DetectedClients
            .Where(client => client.State == AiClientHealthState.Connected)
            .Select(client => client.ClientId)];
        IsBusy = true;
        AiToolsState = AiToolsState.Checking;
        ForgetRefusals();
        HealthStatusText = UiStrings.SettingsHealthConnectingClients;
        SetStatus(UiStrings.SettingsHealthConnectingClients, StatusSeverity.Info, quiet: true);
        try
        {
            ClientRegistrationReport registration;
            try
            {
                registration = await _doctorClient.RegisterAllClientsAsync(
                    cliPath,
                    _activeSettings.EffectiveCliTimeout,
                    CancellationToken.None);
            }
            catch (CortexCliContractException exception)
            {
                FileLogger.Error("Cortex client registration failed", exception);
                // Stopped before its answer: some tools may be connected, so look instead of guessing.
                if (exception.OutcomeUnknown)
                {
                    await CheckAfterUnknownConnectionAsync(_doctorClient, cliPath);
                }
                else
                {
                    ShowConnectFailure(UiStrings.SettingsHealthConnectFailed);
                }

                return;
            }

            ClientRegistrationItem[] failed = [.. registration.Clients.Where(client => !client.Successful)];
            string? summary = DescribeConnection(registration, connectedBefore, failed);

            // Registration already happened: show its result before the follow-up check, and
            // report a failing check as its own warning instead of "connecting failed".
            if (summary is not null)
            {
                HealthStatusText = summary;
                SetStatus(summary, RefusalSeverity(registration, failed.Length), quiet: true);
            }

            try
            {
                DoctorReport report = await _doctorClient.RunDoctorAsync(
                    cliPath,
                    _activeSettings.EffectiveCliTimeout,
                    CancellationToken.None);
                // A tool Cortex left alone is refused only when the check shows it still to repair.
                HashSet<string> toRepair = ClientsToRepair(report);
                _refusals = [.. registration.Clients.Where(client => !client.Successful ||
                    !string.Equals(client.Status, ClientConnectedStatus, StringComparison.Ordinal) &&
                    toRepair.Contains(client.ClientId))];
                ApplyDoctorReport(
                    report,
                    DescribeConnection(registration, connectedBefore, _refusals),
                    RefusalSeverity(registration, _refusals.Length),
                    _refusals);
            }
            catch (CortexCliContractException exception)
            {
                FileLogger.Error("Cortex doctor follow-up after registration failed", exception);
                string warning = UiStrings.FormatSettingsHealthRecheckFailed(summary ?? string.Empty).Trim();
                AiToolsState = AiToolsState.CheckFailed;
                // Without the check, a tool that is absent and one that was refused look the same.
                _refusals = failed;
                HealthDetailsText = failed.Length > 0 ? DescribeRefusals(failed) : HealthDetailsText;
                HealthStatusText = warning;
                SetStatus(warning, StatusSeverity.Warning, quiet: true);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CheckAfterUnknownConnectionAsync(ICortexDoctorClient doctorClient, string cliPath)
    {
        try
        {
            DoctorReport report = await doctorClient.RunDoctorAsync(
                cliPath,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            ApplyCheckReport(report);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex doctor check after an unfinished registration failed", exception);
            ShowConnectFailure(UiStrings.SettingsHealthCheckFailed);
        }
    }

    private void ShowConnectFailure(string sentence)
    {
        AiToolsState = AiToolsState.ConnectFailed;
        HealthStatusText = sentence;
        SetStatus(sentence, StatusSeverity.Error, quiet: true);
    }

    private void ForgetRefusals()
    {
        if (_refusals.Length == 0)
        {
            return;
        }

        _refusals = [];
        HealthDetailsText = _latestDoctorReport?.RenderSupportText() ?? string.Empty;
    }

    // A check keeps what the latest connection could not do, for the tools that still need repair.
    private void ApplyCheckReport(DoctorReport report)
    {
        HashSet<string> connected = [.. report.GetAiClients()
            .Where(client => client.State == AiClientHealthState.Connected)
            .Select(client => client.ClientId)];
        _refusals = [.. _refusals.Where(client => !connected.Contains(client.ClientId))];
        HashSet<string> toRepair = ClientsToRepair(report);
        ClientRegistrationItem[] refused = [.. _refusals.Where(client => toRepair.Contains(client.ClientId))];
        if (refused.Length == 0)
        {
            ApplyDoctorReport(report, statusOverride: null, StatusSeverity.Info, refused);
            return;
        }

        StatusSeverity severity = HealthSeverityOf(report);
        ApplyDoctorReport(
            report,
            DescribeNotConnected(refused),
            severity == StatusSeverity.Success ? StatusSeverity.Warning : severity,
            refused);
    }

    private static HashSet<string> ClientsToRepair(DoctorReport report) => [.. report.GetAiClients()
        .Where(client => client.State == AiClientHealthState.NeedsRepair)
        .Select(client => client.ClientId)];

    private static StatusSeverity RefusalSeverity(ClientRegistrationReport registration, int refused) =>
        refused == 0 ? StatusSeverity.Success
        : registration.RegisteredCount == 0 ? StatusSeverity.Error : StatusSeverity.Warning;

    private static string DescribeNotConnected(ClientRegistrationItem[] refused) =>
        UiStrings.FormatSettingsHealthNotConnected(string.Join(
            UiStrings.ListSeparator,
            refused.Select(client => client.DisplayName)));

    private static string? DescribeConnection(
        ClientRegistrationReport registration,
        HashSet<string> connectedBefore,
        ClientRegistrationItem[] refused)
    {
        string[] restart = [.. registration.Clients
            .Where(client => string.Equals(client.Status, ClientConnectedStatus, StringComparison.Ordinal) &&
                !connectedBefore.Contains(client.ClientId))
            .Select(client => client.DisplayName)];
        List<string> sentences = [];
        if (restart.Length > 0)
        {
            sentences.Add(UiStrings.FormatSettingsHealthRestart(string.Join(UiStrings.ListSeparator, restart)));
        }

        if (refused.Length > 0)
        {
            sentences.Add(DescribeNotConnected(refused));
        }

        return sentences.Count == 0 ? null : string.Join(" ", sentences);
    }

    private static string DescribeRefusals(ClientRegistrationItem[] refused) => string.Join(
        Environment.NewLine,
        refused.Select(client => UiStrings.FormatSettingsHealthClientStatus(client.DisplayName, client.Message)));

    private void ApplyDoctorReport(
        DoctorReport report,
        string? statusOverride,
        StatusSeverity overrideSeverity,
        ClientRegistrationItem[] refused)
    {
        _latestDoctorReport = report;
        DetectedClients.Clear();
        foreach (AiClientHealthItem item in report.GetAiClients())
        {
            DetectedClients.Add(item);
        }

        IReadOnlyList<string> tips = report.GetRemediationTips();
        // Asking to connect again is no help when every tool to repair has just been refused.
        HashSet<string> toRepair = ClientsToRepair(report);
        if (toRepair.Count > 0 && toRepair.IsSubsetOf(refused.Select(client => client.ClientId)))
        {
            // The report puts that tip first whenever a tool needs repair.
            tips = [.. tips.Skip(1)];
        }

        HealthRemediationText = tips.Count > 0 ? string.Join(Environment.NewLine, tips) : string.Empty;
        HealthDetailsText = refused.Length == 0
            ? report.RenderSupportText()
            : DescribeRefusals(refused) + Environment.NewLine + Environment.NewLine + report.RenderSupportText();

        AiClientHealthItem[] found = [.. DetectedClients.Where(client => client.State != AiClientHealthState.NotInstalled)];
        AiToolsState = found.Length == 0 ? AiToolsState.NoneFound
            : found.Any(client => client.State == AiClientHealthState.NeedsRepair) ? AiToolsState.NeedsConnection
            : found.All(client => client.State == AiClientHealthState.Connected) ? AiToolsState.AllConnected
            : AiToolsState.Unconfirmed;
        // A tool that did not answer in time is not one to connect; a failure keeps its own sentence.
        string summary = statusOverride ??
            (found.Length == 0 ? UiStrings.SettingsHealthNoneFound
                : AiToolsState == AiToolsState.Unconfirmed && report.Summary.Failures == 0
                    ? UiStrings.SettingsHealthUnconfirmed
                    : FormatHealthSummary(report));
        HealthStatusText = summary;
        StatusSeverity healthSeverity = HealthSeverityOf(report);
        SetStatus(
            summary,
            statusOverride is null ? healthSeverity :
                overrideSeverity == StatusSeverity.Success && healthSeverity != StatusSeverity.Success
                    ? StatusSeverity.Warning
                    : overrideSeverity,
            quiet: true);

        OnPropertyChanged(nameof(HasDetectedClients));
        OnPropertyChanged(nameof(HasDoctorReport));
        OnPropertyChanged(nameof(IsHealthAllGood));
        NotifyPresentation();
    }

    private static string FormatHealthSummary(DoctorReport report)
    {
        if (report.Summary.Failures > 0)
        {
            return UiStrings.FormatSettingsHealthAttentionNeeded(report.Summary.Failures);
        }

        if (report.WarningCount > 0)
        {
            return UiStrings.FormatSettingsHealthWarnings(report.WarningCount, report.ConnectedClientCount);
        }

        return UiStrings.FormatSettingsHealthAllGood(report.ConnectedClientCount);
    }

    private static StatusSeverity HealthSeverityOf(DoctorReport report) =>
        report.Summary.Failures > 0 ? StatusSeverity.Error :
        report.WarningCount > 0 ? StatusSeverity.Warning : StatusSeverity.Success;

    private Task CopySupportReportAsync()
    {
        if (!HasDiagnostic || _clipboardService is null)
        {
            return Task.CompletedTask;
        }

        try
        {
            _clipboardService.SetText(HealthDetailsText);
            HealthStatusText = UiStrings.SettingsHealthReportCopied;
            SetStatus(UiStrings.SettingsHealthReportCopied, StatusSeverity.Success, quiet: true);
        }
        catch (Exception exception)
        {
            FileLogger.Error("Copying support report to clipboard failed", exception);
            HealthStatusText = UiStrings.SettingsHealthCopyFailed;
            SetStatus(UiStrings.SettingsHealthCopyFailed, StatusSeverity.Error, quiet: true);
        }

        return Task.CompletedTask;
    }
}
