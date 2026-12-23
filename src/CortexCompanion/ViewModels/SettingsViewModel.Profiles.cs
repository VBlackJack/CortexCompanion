// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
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
    private ITeamProfileConfirmationService _profileConfirmations = null!;
    private AsyncRelayCommand _importProfileCommand = null!;
    private AsyncRelayCommand _exportProfileCommand = null!;
    private bool _replaceExistingConfluenceSpaces;
    private string _profileStatusText = UiStrings.StatusChecking;
    private bool _isProfileUnavailableShown = true;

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
        private set
        {
            // Any other message replaces the unavailable one.
            _isProfileUnavailableShown = false;
            SetProperty(ref _profileStatusText, value);
        }
    }

    /// <summary>Gets or sets the application-owned directory that holds the pinned copy of a previewed profile.</summary>
    internal string ProfilePinsDirectory { get; set; } = new AppPaths().ProfilePinsDirectory;

    /// <summary>Gets the command that selects, validates, previews, and confirms applying a team profile.</summary>
    public ICommand ImportProfileCommand => _importProfileCommand;

    /// <summary>Gets the command that exports current non-secret configuration to a shareable team profile.</summary>
    public ICommand ExportProfileCommand => _exportProfileCommand;

    private void InitializeTeamProfileSection(
        ITeamProfileClient? teamProfileClient,
        ITeamProfileConfirmationService? profileConfirmations)
    {
        _teamProfileClient = teamProfileClient;
        // Consent fails closed: the service is always present, never an optional collaborator.
        _profileConfirmations = profileConfirmations ?? new TeamProfileConfirmationService();
        _importProfileCommand = CreateReportedCommand(ImportProfileAsync, CanImportProfile);
        _exportProfileCommand = CreateReportedCommand(ExportProfileAsync, CanExportProfile);
    }

    private bool CanImportProfile() =>
        !IsBusy && IsCliReady && _teamProfileClient is not null;

    private bool CanExportProfile() =>
        !IsBusy && IsCliReady && _teamProfileClient is not null && HasSavedKnowledgeBase;

    private void UpdateTeamProfileAvailability()
    {
        if (!IsCliReady || _teamProfileClient is null)
        {
            ProfileStatusText = _hasCheckedCli ? UiStrings.SettingsProfilesUnavailable : UiStrings.StatusChecking;
            _isProfileUnavailableShown = true;
        }
        else if (_isProfileUnavailableShown)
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

        TeamProfileApplyResult? applied;
        IsBusy = true;
        try
        {
            applied = await ApplyPinnedProfileAsync(_teamProfileClient, cliPath, selectedPath);
        }
        finally
        {
            IsBusy = false;
        }

        if (applied is null)
        {
            return;
        }

        ReadStatusAfterChange();
        await RefreshConfigCoreAsync(CancellationToken.None);
        if (TeamProfileAppliedAsync is not null)
        {
            await TeamProfileAppliedAsync.Invoke(applied.ConfluenceChanged);
        }
    }

    // Says the outcome itself; returns what was applied, or null when nothing was.
    private async Task<TeamProfileApplyResult?> ApplyPinnedProfileAsync(
        ITeamProfileClient teamProfileClient,
        string cliPath,
        string selectedPath)
    {
        bool replaceSpaces = ReplaceExistingConfluenceSpaces;
        ProfileStatusText = UiStrings.SettingsProfilesValidating;
        SetStatus(UiStrings.SettingsProfilesValidating, StatusSeverity.Info);
        PinnedProfile? pin = null;
        try
        {
            // A team profile is an untrusted file the user can still edit after the preview:
            // everything below reads one private copy, and the apply re-verifies its hash.
            try
            {
                pin = await PinnedProfile.CreateAsync(ProfilePinsDirectory, selectedPath, CancellationToken.None);
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                FileLogger.Error("Team profile could not be pinned for review", exception);
                SetProfileFailure(UiStrings.SettingsProfilesPinFailed);
                return null;
            }

            TeamProfileValidationResult validation = await teamProfileClient.ValidateAsync(
                cliPath,
                pin.Path,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            if (!validation.IsValid)
            {
                FileLogger.Warn("Team profile validation failed: " +
                    string.Join(UiStrings.ListSeparator, validation.Errors));
                SetProfileFailure(UiStrings.SettingsProfilesInvalid);
                return null;
            }

            TeamProfileApplyResult preview;
            try
            {
                preview = await teamProfileClient.ApplyAsync(
                    cliPath,
                    pin.Path,
                    dryRun: true,
                    replaceSpaces: replaceSpaces,
                    allowConnectionChange: false,
                    _activeSettings.EffectiveCliTimeout,
                    CancellationToken.None);
            }
            catch (CortexCliContractException previewException)
            {
                FileLogger.Error("Team profile dry-run preview failed", previewException);
                SetProfileFailure(UiStrings.FormatSettingsProfilesPreviewFailed(
                    DescribeProfileFailure(previewException)));
                return null;
            }

            if (!_profileConfirmations.ConfirmApply(preview, replaceSpaces))
            {
                SetProfileFailure(UiStrings.SettingsProfilesApplyCancelled, StatusSeverity.Info);
                return null;
            }

            // Consent covers exactly what was previewed: the flag is passed only when the preview
            // reported a connection change and the user confirmed it.
            bool allowConnectionChange = preview.ChangesConnection;
            if (!pin.Verify())
            {
                FileLogger.Warn("Team profile pinned copy no longer matches the previewed content");
                SetProfileFailure(UiStrings.SettingsProfilesPinChanged);
                return null;
            }

            ProfileStatusText = UiStrings.SettingsProfilesApplying;
            SetStatus(UiStrings.SettingsProfilesApplying, StatusSeverity.Info);
            TeamProfileApplyResult applied = await teamProfileClient.ApplyAsync(
                cliPath,
                pin.Path,
                dryRun: false,
                replaceSpaces: replaceSpaces,
                allowConnectionChange: allowConnectionChange,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);

            string appliedMessage = FormatProfileAppliedOutcome(applied);
            ProfileStatusText = appliedMessage;
            SetStatus(
                appliedMessage,
                applied.RestartRequired || applied.ReindexRequired ? StatusSeverity.Warning : StatusSeverity.Success);
            return applied;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Team profile import failed", exception);
            SetProfileFailure(exception.TimedOut
                ? UiStrings.SettingsConfigTimedOut
                : UiStrings.FormatSettingsProfilesApplyFailed(DescribeProfileFailure(exception)));
            return null;
        }
        finally
        {
            pin?.Dispose();
        }
    }

    private void SetProfileFailure(string message, StatusSeverity severity = StatusSeverity.Error)
    {
        ProfileStatusText = message;
        SetStatus(message, severity);
    }

    /// <summary>Maps a failed profile command to a stable localized sentence; the raw detail stays in the log.</summary>
    /// <remarks>
    /// The exception message is English and may carry raw CLI text, so it never reaches the screen.
    /// The exit code selects the sentence and the standard error passes through the same
    /// presenter the Confluence pages use, which drops log records.
    /// </remarks>
    internal static string DescribeProfileFailure(CortexCliContractException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception.Data[AppConstants.ProfileFailureExitCodeKey] is not int exitCode)
        {
            return UiStrings.SettingsProfilesCliError;
        }

        string stable = exitCode switch
        {
            AppConstants.CliExitLocked => UiStrings.SettingsProfilesCliLocked,
            AppConstants.CliExitInvalidInput => UiStrings.SettingsProfilesCliInvalidInput,
            AppConstants.CliExitConflict => UiStrings.SettingsProfilesCliConflict,
            _ => UiStrings.SettingsProfilesCliError,
        };
        string sentence = CliStandardErrorPresenter.UserFacing(
            exception.Data[AppConstants.ProfileFailureStandardErrorKey] as string);
        return sentence.Length == 0 ? stable : $"{stable} {sentence}";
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
        SetStatus(UiStrings.SettingsProfilesExporting, StatusSeverity.Info);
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
            SetStatus(message, exported.Warnings.Count > 0 ? StatusSeverity.Warning : StatusSeverity.Success);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Team profile export failed", exception);
            SetProfileFailure(exception.TimedOut
                ? UiStrings.SettingsConfigTimedOut
                : UiStrings.FormatSettingsProfilesExportFailed(DescribeProfileFailure(exception)));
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

    /// <summary>Holds a private, hash-verified copy of a previewed profile and deletes it when disposed.</summary>
    private sealed class PinnedProfile : IDisposable
    {
        private readonly string _directory;
        private readonly byte[] _hash;
        private FileStream? _lock;

        private PinnedProfile(string directory, string path, byte[] hash)
        {
            _directory = directory;
            Path = path;
            _hash = hash;
        }

        /// <summary>Gets the pinned copy every later profile command reads.</summary>
        public string Path { get; }

        /// <summary>Copies the profile into an application-owned directory, and records its SHA-256.</summary>
        public static async Task<PinnedProfile> CreateAsync(
            string pinsDirectory,
            string sourcePath,
            CancellationToken cancellationToken)
        {
            byte[] content = await ReadBoundedAsync(sourcePath, cancellationToken);
            byte[] hash = SHA256.HashData(content);
            SweepStalePins(pinsDirectory);
            string directory = System.IO.Path.Combine(pinsDirectory, Guid.NewGuid().ToString("N"));
            string path = System.IO.Path.Combine(directory, System.IO.Path.GetFileName(sourcePath));
            PinnedProfile pin = new(directory, path, hash);
            try
            {
                Directory.CreateDirectory(directory);
                string temporaryPath = System.IO.Path.Combine(
                    directory,
                    $".{System.IO.Path.GetFileName(sourcePath)}.{Guid.NewGuid():N}.tmp");
                await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
                File.Move(temporaryPath, path, overwrite: true);
            }
            catch
            {
                pin.Dispose();
                throw;
            }

            return pin;
        }

        /// <summary>Re-reads the pinned copy, holds it against writers, and returns whether its hash is unchanged.</summary>
        public bool Verify()
        {
            _lock?.Dispose();
            _lock = null;
            try
            {
                FileStream stream = new(Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                try
                {
                    byte[] actual = SHA256.HashData(stream);
                    if (!CryptographicOperations.FixedTimeEquals(actual, _hash))
                    {
                        stream.Dispose();
                        return false;
                    }

                    stream.Position = 0;
                    _lock = stream;
                    return true;
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Error("Pinned team profile could not be re-verified", exception);
                return false;
            }
        }

        /// <summary>Releases the verification lock and removes the pinned copy.</summary>
        public void Dispose()
        {
            _lock?.Dispose();
            _lock = null;
            try
            {
                if (Directory.Exists(_directory))
                {
                    Directory.Delete(_directory, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Warn($"Pinned team profile copy could not be removed: {exception.GetType().Name}");
            }
        }

        private static void SweepStalePins(string pinsDirectory)
        {
            try
            {
                if (!Directory.Exists(pinsDirectory))
                {
                    return;
                }

                DateTime cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(AppConstants.ProfilePinStaleAgeMinutes);
                foreach (string sibling in Directory.EnumerateDirectories(pinsDirectory))
                {
                    string name = System.IO.Path.GetFileName(sibling);
                    if (!Guid.TryParseExact(name, "N", out _) || Directory.GetCreationTimeUtc(sibling) >= cutoff)
                    {
                        continue;
                    }

                    try
                    {
                        Directory.Delete(sibling, recursive: true);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        FileLogger.Warn($"Stale pinned team profile copy could not be removed: {exception.GetType().Name}");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Warn($"Stale pinned team profile sweep failed: {exception.GetType().Name}");
            }
        }

        private static async Task<byte[]> ReadBoundedAsync(string sourcePath, CancellationToken cancellationToken)
        {
            await using FileStream source = new(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: 4096,
                useAsync: true);
            using MemoryStream buffer = new();
            byte[] chunk = new byte[4096];
            int read;
            while ((read = await source.ReadAsync(chunk, cancellationToken)) > 0)
            {
                if (buffer.Length + read > AppConstants.MaxProfileFileBytes)
                {
                    throw new InvalidDataException("The team profile exceeds the supported size.");
                }

                buffer.Write(chunk, 0, read);
            }

            return buffer.ToArray();
        }
    }
}
