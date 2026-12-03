// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates non-secret team profile validation, dry-run previewed import, and export.</summary>
public sealed partial class SettingsViewModel
{
    private ITeamProfileClient? _teamProfileClient;
    private ITeamProfileConfirmationService? _profileConfirmations;
    private AsyncRelayCommand _importProfileCommand = null!;
    private AsyncRelayCommand _exportProfileCommand = null!;
    private bool _replaceExistingConfluenceSpaces;
    private string _profileStatusText = UiStrings.SettingsProfilesUnavailable;

    /// <summary>Raised after a team profile changes local settings; carries whether Confluence config changed.</summary>
    public event Func<bool, Task>? TeamProfileAppliedAsync;

    /// <summary>Gets or sets whether applying a profile replaces existing Confluence spaces instead of merging.</summary>
    public bool ReplaceExistingConfluenceSpaces
    {
        get => _replaceExistingConfluenceSpaces;
        set => SetProperty(ref _replaceExistingConfluenceSpaces, value);
    }

    /// <summary>Gets the current Team Profiles workflow status text.</summary>
    public string ProfileStatusText
    {
        get => _profileStatusText;
        private set => SetProperty(ref _profileStatusText, value);
    }

    /// <summary>Gets the command that selects, validates, previews, and confirms applying a team profile.</summary>
    public ICommand ImportProfileCommand => _importProfileCommand;

    /// <summary>Gets the command that exports current non-secret configuration to a shareable team profile.</summary>
    public ICommand ExportProfileCommand => _exportProfileCommand;

    private void InitializeTeamProfileSection(
        ITeamProfileClient? teamProfileClient,
        ITeamProfileConfirmationService? profileConfirmations)
    {
        _teamProfileClient = teamProfileClient;
        _profileConfirmations = profileConfirmations ?? new TeamProfileConfirmationService();
        _importProfileCommand = new AsyncRelayCommand(ImportProfileAsync, CanImportProfile);
        _exportProfileCommand = new AsyncRelayCommand(ExportProfileAsync, CanExportProfile);
    }

    private bool CanImportProfile() =>
        !IsBusy && IsCliReady && _teamProfileClient is not null;

    private bool CanExportProfile() =>
        !IsBusy && IsCliReady && _teamProfileClient is not null && HasSavedKnowledgeBase;

    private void UpdateTeamProfileAvailability()
    {
        if (!IsCliReady || _teamProfileClient is null)
        {
            ProfileStatusText = UiStrings.SettingsProfilesUnavailable;
        }
        else if (ProfileStatusText == UiStrings.SettingsProfilesUnavailable)
        {
            ProfileStatusText = UiStrings.SettingsProfilesStatusIdle;
        }
    }

    private void RaiseTeamProfileCommandStates()
    {
        UpdateTeamProfileAvailability();
        _importProfileCommand?.RaiseCanExecuteChanged();
        _exportProfileCommand?.RaiseCanExecuteChanged();
    }

    private async Task ImportProfileAsync()
    {
        if (_teamProfileClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        string? selectedPath = _fileDialogs.SelectProfileToImport();
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            return;
        }

        bool replaceSpaces = ReplaceExistingConfluenceSpaces;
        IsBusy = true;
        ProfileStatusText = UiStrings.SettingsProfilesValidating;
        StatusMessage = UiStrings.SettingsProfilesValidating;
        try
        {
            TeamProfileValidationResult validation = await _teamProfileClient.ValidateAsync(
                cliPath,
                selectedPath,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            if (!validation.IsValid)
            {
                string validationDetail = string.Join(UiStrings.ListSeparator, validation.Errors);
                string invalidMessage = UiStrings.FormatSettingsProfilesInvalid(validationDetail);
                ProfileStatusText = invalidMessage;
                StatusMessage = invalidMessage;
                return;
            }

            TeamProfileApplyResult preview;
            try
            {
                preview = await _teamProfileClient.ApplyAsync(
                    cliPath,
                    selectedPath,
                    dryRun: true,
                    replaceSpaces: replaceSpaces,
                    _activeSettings.EffectiveCliTimeout,
                    CancellationToken.None);
            }
            catch (CortexCliContractException previewException)
            {
                FileLogger.Error("Team profile dry-run preview failed", previewException);
                string previewFailure = UiStrings.FormatSettingsProfilesPreviewFailed(previewException.Message);
                ProfileStatusText = previewFailure;
                StatusMessage = previewFailure;
                return;
            }

            if (_profileConfirmations is not null && !_profileConfirmations.ConfirmApply(preview, replaceSpaces))
            {
                ProfileStatusText = UiStrings.SettingsProfilesApplyCancelled;
                StatusMessage = UiStrings.SettingsProfilesApplyCancelled;
                return;
            }

            ProfileStatusText = UiStrings.SettingsProfilesApplying;
            StatusMessage = UiStrings.SettingsProfilesApplying;
            TeamProfileApplyResult applied = await _teamProfileClient.ApplyAsync(
                cliPath,
                selectedPath,
                dryRun: false,
                replaceSpaces: replaceSpaces,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);

            await RefreshConfigCoreAsync(CancellationToken.None);
            if (TeamProfileAppliedAsync is not null)
            {
                await TeamProfileAppliedAsync.Invoke(applied.ConfluenceChanged);
            }

            string appliedMessage = FormatProfileAppliedOutcome(applied);
            ProfileStatusText = appliedMessage;
            StatusMessage = appliedMessage;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Team profile import failed", exception);
            string failure = exception.TimedOut
                ? UiStrings.SettingsConfigTimedOut
                : UiStrings.FormatSettingsProfilesApplyFailed(exception.Message);
            ProfileStatusText = failure;
            StatusMessage = failure;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ExportProfileAsync()
    {
        if (_teamProfileClient is null || !TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            return;
        }

        string? destinationPath = _fileDialogs.SelectProfileExportPath();
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return;
        }

        IsBusy = true;
        ProfileStatusText = UiStrings.SettingsProfilesExporting;
        StatusMessage = UiStrings.SettingsProfilesExporting;
        try
        {
            TeamProfileExportResult exported = await _teamProfileClient.ExportAsync(
                cliPath,
                destinationPath,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            string outputLabel = exported.OutputPath ?? destinationPath;
            string message = exported.Warnings.Count > 0
                ? UiStrings.FormatSettingsProfilesExportedWarnings(
                    outputLabel,
                    string.Join(UiStrings.ListSeparator, exported.Warnings))
                : UiStrings.FormatSettingsProfilesExported(outputLabel);
            ProfileStatusText = message;
            StatusMessage = message;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Team profile export failed", exception);
            string failure = exception.TimedOut
                ? UiStrings.SettingsConfigTimedOut
                : UiStrings.FormatSettingsProfilesExportFailed(exception.Message);
            ProfileStatusText = failure;
            StatusMessage = failure;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string FormatProfileAppliedOutcome(TeamProfileApplyResult applied)
    {
        string userChanged = applied.ConfigChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        string confluenceChanged = applied.ConfluenceChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        List<string> hints = [];
        if (applied.RestartRequired)
        {
            hints.Add(UiStrings.SettingsProfilesRestartHint);
        }

        if (applied.ReindexRequired)
        {
            hints.Add(UiStrings.SettingsProfilesReindexHint);
        }

        return hints.Count == 0
            ? UiStrings.FormatSettingsProfilesApplied(userChanged, confluenceChanged)
            : UiStrings.FormatSettingsProfilesAppliedWithActions(
                userChanged,
                confluenceChanged,
                string.Join(" ", hints));
    }
}
