// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Owns novice-safe CLI setup and Cortex configuration workflows.</summary>
public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly SettingsStore _settingsStore;
    private readonly CliPathDiscovery _cliPathDiscovery;
    private readonly ICompanionRuntimeCoordinator _runtimeCoordinator;
    private readonly ICortexConfigClient _configClient;
    private readonly IFileDialogService _fileDialogs;
    private readonly IConfluenceCredentialTargetProvider _credentialTargetProvider;
    private readonly IConfluenceCredentialStore _credentialStore;
    private readonly IReadOnlyList<int> _cliTimeoutOptions;
    private readonly AsyncRelayCommand _browseCliCommand;
    private readonly AsyncRelayCommand _saveCliCommand;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _browseKnowledgeBaseCommand;
    private readonly AsyncRelayCommand _saveKnowledgeBaseCommand;
    private AppSettings _activeSettings = AppSettings.Empty;
    private CortexConfigSnapshot? _configSnapshot;
    private string _cliPath = string.Empty;
    private int _cliTimeoutSeconds = AppConstants.DefaultCliTimeoutSeconds;
    private readonly IReadOnlyList<UiLanguageOption> _uiLanguageOptions = UiLanguageOption.Build();
    private UiLanguageOption _selectedUiLanguage = UiLanguageOption.Build()[0];
    private readonly IReadOnlyList<UiThemeOption> _uiThemeOptions = UiThemeOption.Build();
    private UiThemeOption _selectedUiTheme = UiThemeOption.Build()[0];
    private readonly AsyncRelayCommand _savePreferencesCommand;
    private string _preferencesStatusText = string.Empty;
    private bool _preferencesInitialized;
    private bool _isPreferencesSaved;
    private string _knowledgeBasePath = string.Empty;
    private string _knowledgeBaseBaseline = string.Empty;
    private string _cliValidationMessage = UiStrings.SettingsCliNotConfigured;
    private string _statusMessage = UiStrings.SettingsLoading;
    private StatusSeverity _statusSeverity = StatusSeverity.Info;
    private bool _isRefreshing;
    private string _configStateText = UiStrings.StatusChecking;
    private string _confluenceCredentialTarget = string.Empty;
    private string _confluenceCredentialStateText = UiStrings.StatusChecking;
    private bool _isBusy;
    private bool _isCliReady;

    /// <summary>Initializes settings with only application-owned and CLI-backed persistence.</summary>
    public SettingsViewModel(
        SettingsStore settingsStore,
        CliPathDiscovery cliPathDiscovery,
        ICompanionRuntimeCoordinator runtimeCoordinator,
        ICortexConfigClient configClient,
        ISectionRootsClient sectionRootsClient,
        IFileDialogService fileDialogs,
        IConfluenceCredentialTargetProvider credentialTargetProvider,
        IConfluenceCredentialStore credentialStore,
        ISectionRootConfirmationService sectionRootConfirmations,
        IServerConfigClient? serverConfigClient = null,
        ICortexDaemonControlClient? daemonControlClient = null,
        IServerModeConfirmationService? serverModeConfirmations = null,
        ITeamProfileClient? teamProfileClient = null,
        ITeamProfileConfirmationService? profileConfirmations = null,
        ICortexDoctorClient? doctorClient = null,
        IClipboardService? clipboardService = null)
    {
        _settingsStore = settingsStore ?? throw new ArgumentNullException(nameof(settingsStore));
        _cliPathDiscovery = cliPathDiscovery ?? throw new ArgumentNullException(nameof(cliPathDiscovery));
        _runtimeCoordinator = runtimeCoordinator ?? throw new ArgumentNullException(nameof(runtimeCoordinator));
        _configClient = configClient ?? throw new ArgumentNullException(nameof(configClient));
        _sectionRootsClient = sectionRootsClient ?? throw new ArgumentNullException(nameof(sectionRootsClient));
        _fileDialogs = fileDialogs ?? throw new ArgumentNullException(nameof(fileDialogs));
        _credentialTargetProvider = credentialTargetProvider ??
            throw new ArgumentNullException(nameof(credentialTargetProvider));
        _credentialStore = credentialStore ?? throw new ArgumentNullException(nameof(credentialStore));
        _sectionRootConfirmations = sectionRootConfirmations ??
            throw new ArgumentNullException(nameof(sectionRootConfirmations));
        _cliTimeoutOptions = AppConstants.CliTimeoutOptions;

        _browseCliCommand = CreateReportedCommand(BrowseCliAsync, () => !IsBusy);
        BrowseCliCommand = _browseCliCommand;
        _saveCliCommand = CreateReportedCommand(SaveCliAsync, () => !IsBusy);
        SaveCliCommand = _saveCliCommand;
        _refreshCommand = CreateReportedCommand(RefreshAsync, () => !IsBusy && IsCliReady);
        RefreshCommand = _refreshCommand;
        _browseKnowledgeBaseCommand = CreateReportedCommand(
            BrowseKnowledgeBaseAsync,
            () => !IsBusy && IsCliReady);
        BrowseKnowledgeBaseCommand = _browseKnowledgeBaseCommand;
        _saveKnowledgeBaseCommand = CreateReportedCommand(
            SaveKnowledgeBaseAsync,
            () => !IsBusy && IsCliReady);
        SaveKnowledgeBaseCommand = _saveKnowledgeBaseCommand;
        _mountSectionElsewhereCommand = CreateReportedCommand<SectionRootItem>(
            MountSectionElsewhereAsync,
            item => !IsBusy && IsCliReady && item.CanMountElsewhere);
        _useDefaultSectionLocationCommand = CreateReportedCommand<SectionRootItem>(
            UseDefaultSectionLocationAsync,
            item => !IsBusy && IsCliReady && item.CanUseDefaultLocation);
        _savePreferencesCommand = CreateReportedCommand(SavePreferencesAsync, () => !IsBusy);
        SavePreferencesCommand = _savePreferencesCommand;
        InitializeServerModeSection(serverConfigClient, daemonControlClient, serverModeConfirmations);
        InitializeTeamProfileSection(teamProfileClient, profileConfirmations);
        InitializeDoctorSection(doctorClient, clipboardService);
        _runtimeCoordinator.RuntimeChanged += ObserveRuntime;
    }

    /// <summary>Gets or sets the Cortex executable selected by the user.</summary>
    public string CliPath
    {
        get => _cliPath;
        set
        {
            if (SetProperty(ref _cliPath, value))
            {
                CliValidationMessage = FormatPathValidation(CliPathValidator.Validate(value));
            }
        }
    }

    /// <summary>Gets the bounded Cortex CLI timeout choices.</summary>
    public IReadOnlyList<int> CliTimeoutOptions => _cliTimeoutOptions;

    /// <summary>Gets or sets the maximum wait for every bounded Cortex CLI operation.</summary>
    public int CliTimeoutSeconds
    {
        get => _cliTimeoutSeconds;
        set => SetProperty(
            ref _cliTimeoutSeconds,
            AppConstants.NormalizeCliTimeoutSeconds(value));
    }

    /// <summary>Gets the interface languages Companion ships.</summary>
    public IReadOnlyList<UiLanguageOption> UiLanguageOptions => _uiLanguageOptions;

    /// <summary>Gets or sets the interface language, or the Windows default.</summary>
    /// <remarks>
    /// Saving records the choice; the interface itself changes at the next start, because
    /// several localized formats are parsed once when their type is first touched.
    /// </remarks>
    public UiLanguageOption SelectedUiLanguage
    {
        get => _selectedUiLanguage;
        set => SetProperty(ref _selectedUiLanguage, value ?? _uiLanguageOptions[0]);
    }

    /// <summary>Gets the visual themes Companion offers.</summary>
    public IReadOnlyList<UiThemeOption> UiThemeOptions => _uiThemeOptions;

    /// <summary>Gets or sets the selected theme option, applying immediately when changed interactively.</summary>
    public UiThemeOption SelectedUiTheme
    {
        get => _selectedUiTheme;
        set
        {
            UiThemeOption resolved = value ?? _uiThemeOptions[0];
            if (SetProperty(ref _selectedUiTheme, resolved))
            {
                OnPropertyChanged(nameof(HasUnsavedThemeChange));
                if (_preferencesInitialized)
                {
                    // Preview only: persisting stays an explicit Save preferences action.
                    ThemeService.ApplyTheme(System.Windows.Application.Current, resolved.Theme);
                }
            }
        }
    }

    /// <summary>Gets whether the previewed theme differs from the saved one and would be lost on restart.</summary>
    public bool HasUnsavedThemeChange => !string.Equals(
        _selectedUiTheme.Theme,
        _activeSettings.EffectiveUiTheme,
        StringComparison.Ordinal);

    /// <summary>Gets the confirmation or error feedback for appearance and language changes.</summary>
    public string PreferencesStatusText
    {
        get => _preferencesStatusText;
        private set => SetProperty(ref _preferencesStatusText, value);
    }

    /// <summary>Gets whether the appearance and language confirmation represents a saved state.</summary>
    public bool IsPreferencesSaved
    {
        get => _isPreferencesSaved;
        private set => SetProperty(ref _isPreferencesSaved, value);
    }

    /// <summary>Gets how the current status message must be read.</summary>
    public StatusSeverity StatusSeverity
    {
        get => _statusSeverity;
        private set
        {
            if (SetProperty(ref _statusSeverity, value)) { NotifyPresentation(); }
        }
    }

    /// <summary>Saves visual theme and interface language directly to application settings.</summary>
    public ICommand SavePreferencesCommand { get; }

    /// <summary>Gets or sets the knowledge-base destination projected by Cortex.</summary>
    public string KnowledgeBasePath
    {
        get => _knowledgeBasePath;
        set { if (SetProperty(ref _knowledgeBasePath, value)) { OnPropertyChanged(nameof(HasUnsavedKnowledgeBase)); NotifyPresentation(); } }
    }

    /// <summary>Distinguishes the current folder draft from the persisted configuration.</summary>
    public bool HasUnsavedKnowledgeBase => KnowledgeBasePath != _knowledgeBaseBaseline;

    /// <summary>Gets the localized CLI path validation state.</summary>
    public string CliValidationMessage
    {
        get => _cliValidationMessage;
        private set => SetProperty(ref _cliValidationMessage, value);
    }

    /// <summary>Gets the current action or recovery guidance.</summary>
    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
                NotifyPresentation();
            }
        }
    }

    /// <summary>Gets whether there is a status message to show.</summary>
    public bool HasStatusMessage => !string.IsNullOrEmpty(StatusMessage);

    /// <summary>Gets whether the configuration is being reloaded; the last message stays meanwhile.</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetProperty(ref _isRefreshing, value);
    }

    /// <summary>Gets the projected Cortex configuration state.</summary>
    public string ConfigStateText
    {
        get => _configStateText;
        private set
        {
            if (SetProperty(ref _configStateText, value)) { NotifyPresentation(); }
        }
    }

    /// <summary>Gets the configured non-secret Windows credential target.</summary>
    public string ConfluenceCredentialTarget
    {
        get => _confluenceCredentialTarget;
        private set
        {
            if (SetProperty(ref _confluenceCredentialTarget, value))
            {
                OnPropertyChanged(nameof(CanStoreConfluenceCredential));
            }
        }
    }

    /// <summary>Gets the current Confluence credential readiness or save result.</summary>
    public string ConfluenceCredentialStateText
    {
        get => _confluenceCredentialStateText;
        private set => SetProperty(ref _confluenceCredentialStateText, value);
    }

    /// <summary>Gets whether a PAT can be stored under the active Confluence target.</summary>
    public bool CanStoreConfluenceCredential =>
        IsCliReady && !IsBusy && !string.IsNullOrWhiteSpace(ConfluenceCredentialTarget);

    /// <summary>Gets whether an operation is currently running.</summary>
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Gets whether the selected Cortex CLI passed the compatibility handshake.</summary>
    public bool IsCliReady
    {
        get => _isCliReady;
        private set
        {
            if (SetProperty(ref _isCliReady, value))
            {
                RaiseCommandStates();
            }
        }
    }

    /// <summary>Gets the native executable picker command.</summary>
    public ICommand BrowseCliCommand { get; }

    /// <summary>Gets the validate, persist, and reconnect command.</summary>
    public ICommand SaveCliCommand { get; }

    /// <summary>Gets the Cortex configuration refresh command.</summary>
    public ICommand RefreshCommand { get; }

    /// <summary>Gets the native knowledge-base folder picker command.</summary>
    public ICommand BrowseKnowledgeBaseCommand { get; }

    /// <summary>Gets the knowledge-base compare-and-swap command.</summary>
    public ICommand SaveKnowledgeBaseCommand { get; }

    /// <summary>Stores a Confluence PAT without retaining or serializing managed clear text.</summary>
    public async Task<bool> StoreConfluenceCredentialAsync(
        SecureString personalAccessToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(personalAccessToken);
        if (personalAccessToken.Length == 0)
        {
            SetStatus(UiStrings.SettingsConfluenceCredentialEmpty, StatusSeverity.Warning);
            return false;
        }

        if (!CanStoreConfluenceCredential)
        {
            SetStatus(UiStrings.SettingsConfluenceCredentialUnavailable, StatusSeverity.Warning);
            return false;
        }

        string credentialTarget = ConfluenceCredentialTarget;
        IsBusy = true;
        SetStatus(UiStrings.SettingsConfluenceCredentialSaving, StatusSeverity.Info);
        try
        {
            await _credentialStore.StoreAsync(
                credentialTarget,
                personalAccessToken,
                cancellationToken);
            SetStatus(UiStrings.SettingsConfluenceCredentialStored, StatusSeverity.Success);
            ConfluenceCredentialStateText = UiStrings.SettingsConfluenceCredentialStored;
            FileLogger.Info("Confluence credential stored in Windows Credential Manager");
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ConfluenceCredentialStoreException exception)
        {
            FileLogger.Error("Confluence credential could not be stored", exception);
            SetStatus(UiStrings.SettingsConfluenceCredentialSaveFailed, StatusSeverity.Error);
            return false;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Initializes the first-run path and publishes an operational runtime after the window is visible.</summary>
    public async Task InitializeAsync(
        SettingsLoadResult settingsResult,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settingsResult);
        _activeSettings = settingsResult.Settings;
        OnPropertyChanged(nameof(HasUnsavedThemeChange));
        CliPath = settingsResult.Settings.CliPath ?? string.Empty;
        CliTimeoutSeconds = settingsResult.Settings.EffectiveCliTimeoutSeconds;
        SelectedUiLanguage = UiLanguageOption.Resolve(
            _uiLanguageOptions,
            settingsResult.Settings.EffectiveUiLanguage);
        SelectedUiTheme = UiThemeOption.Resolve(
            _uiThemeOptions,
            settingsResult.Settings.EffectiveUiTheme);
        _preferencesInitialized = true;
        bool discovered = false;
        if (!CliPathValidator.Validate(CliPath).IsValid)
        {
            string? discoveredPath = _cliPathDiscovery.Discover();
            if (discoveredPath is not null)
            {
                CliPath = discoveredPath;
                discovered = true;
            }
        }

        if (string.IsNullOrWhiteSpace(CliPath))
        {
            await _runtimeCoordinator.ApplyAsync(_activeSettings, cancellationToken);
            MarkCliChecked();
            (string message, StatusSeverity severity) = settingsResult.State switch
            {
                SettingsLoadState.Corrupt => (UiStrings.SettingsFileCorrupt, StatusSeverity.Warning),
                SettingsLoadState.Unreadable => (UiStrings.SettingsFileUnreadable, StatusSeverity.Error),
                _ => (UiStrings.SettingsFirstRun, StatusSeverity.Info),
            };
            SetStatus(message, severity);
            return;
        }

        CompanionRuntime? runtime = await ApplyRuntimeAsync(CreateCandidateSettings(CliPath), cancellationToken);
        if (runtime is null || runtime.Handshake.IsReadOnly)
        {
            return;
        }

        if (discovered)
        {
            AppSettings discoveredSettings = CreateCandidateSettings(runtime.CliPath);
            try
            {
                await _settingsStore.SaveAsync(discoveredSettings, cancellationToken);
                _activeSettings = discoveredSettings;
                OnPropertyChanged(nameof(HasUnsavedThemeChange));
                SetStatus(UiStrings.SettingsCliDetected, StatusSeverity.Success, quiet: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                FileLogger.Error("Automatically discovered CLI path could not be persisted", exception);
                CompanionRuntime reverted = await _runtimeCoordinator.ApplyAsync(
                    _activeSettings,
                    cancellationToken);
                IsCliReady = !reverted.Handshake.IsReadOnly;
                SetStatus(UiStrings.SettingsSaveFailed, StatusSeverity.Error);
            }
        }
        else
        {
            SetStatus(UiStrings.SettingsCliReady, StatusSeverity.Success, quiet: true);
        }

        // The settings are read beside the status and the screens that the runtime already reads.
        CompanionRuntime current = _runtimeCoordinator.Current;
        await Task.WhenAll(RefreshConfigCoreAsync(cancellationToken), current.Loading);
    }

    /// <summary>Keeps the visible settings screen actionable after an unexpected startup failure.</summary>
    public void ReportInitializationFailure()
    {
        IsCliReady = false;
        MarkCliChecked();
        SetStatus(UiStrings.StartupInitializationError, StatusSeverity.Error);
        ClearConfigProjection();
    }

    // A quiet message tells nothing the page does not show already: it opens no banner.
    private void SetStatus(string message, StatusSeverity severity, bool quiet = false, bool dismissed = false)
    {
        _statusNumber++;
        _isStatusQuiet = quiet;
        _isStatusDismissed = dismissed;
        StatusSeverity = severity;
        StatusMessage = message;
        NotifyPresentation();
    }

    private static StatusSeverity SeverityOf(CortexConfigMutationStatus status, bool followUpRequired) => status switch
    {
        CortexConfigMutationStatus.Succeeded => followUpRequired ? StatusSeverity.Warning : StatusSeverity.Success,
        CortexConfigMutationStatus.Unchanged => StatusSeverity.Info,
        _ => StatusSeverity.Error,
    };

    private Task BrowseCliAsync()
    {
        string? selected = _fileDialogs.SelectCliExecutable(CliPath);
        if (selected is not null)
        {
            CliPath = selected;
            SetStatus(UiStrings.SettingsCliSelectionPending, StatusSeverity.Warning);
        }

        return Task.CompletedTask;
    }

    private async Task SaveCliAsync()
    {
        CliPathValidationResult validation = CliPathValidator.Validate(CliPath);
        CliValidationMessage = FormatPathValidation(validation);
        if (!validation.IsValid || validation.AbsolutePath is null)
        {
            SetStatus(UiStrings.SettingsCliFixPath, StatusSeverity.Error);
            return;
        }

        AppSettings candidate = CreateCandidateSettings(validation.AbsolutePath);
        CompanionRuntime? runtime = await ApplyRuntimeAsync(candidate, CancellationToken.None);
        if (runtime is null || runtime.Handshake.IsReadOnly || runtime.CliPath is null)
        {
            return;
        }

        try
        {
            AppSettings updatedSettings = CreateCandidateSettings(runtime.CliPath);
            await _settingsStore.SaveAsync(updatedSettings);
            _activeSettings = updatedSettings;
            OnPropertyChanged(nameof(HasUnsavedThemeChange));
            CliPath = runtime.CliPath;
            SetStatus(UiStrings.SettingsCliSaved, StatusSeverity.Success);
            await RefreshConfigCoreAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("Companion settings could not be saved", exception);
            await RevertRuntimeAsync();
        }
    }

    // The choice could not be kept: the previous Cortex comes back and the page is read from it.
    private async Task RevertRuntimeAsync()
    {
        IsBusy = true;
        try
        {
            CompanionRuntime reverted = await _runtimeCoordinator.ApplyAsync(_activeSettings, CancellationToken.None);
            IsCliReady = !reverted.Handshake.IsReadOnly;
            MarkCliChecked();
        }
        finally
        {
            IsBusy = false;
        }

        // With no usable Cortex there is nothing to read: the cards say so instead of waiting.
        if (!IsCliReady)
        {
            ClearConfigProjection();
        }

        SetStatus(UiStrings.SettingsSaveFailed, StatusSeverity.Error);
        if (IsCliReady)
        {
            await RefreshConfigCoreAsync(CancellationToken.None);
        }
    }

    private async Task<CompanionRuntime?> ApplyRuntimeAsync(
        AppSettings settings,
        CancellationToken cancellationToken)
    {
        IsBusy = true;
        SetStatus(UiStrings.SettingsCheckingCli, StatusSeverity.Info);
        string? previousPath = _activeSettings.CliPath;
        try
        {
            CompanionRuntime runtime = await _runtimeCoordinator.ApplyAsync(
                settings,
                cancellationToken);
            IsCliReady = !runtime.Handshake.IsReadOnly;
            CliValidationMessage = CliHandshakePresenter.Format(runtime.Handshake);
            if (!IsCliReady)
            {
                SetStatus(CliHandshakePresenter.FormatSettingsFailure(runtime.Handshake), StatusSeverity.Error);
                ClearConfigProjection();
            }
            else if (previousPath is not null &&
                     !string.Equals(previousPath, runtime.CliPath, StringComparison.OrdinalIgnoreCase))
            {
                ResetToChecking();
            }

            return runtime;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            FileLogger.Error("Cortex runtime could not be composed", exception);
            CompanionRuntime current = _runtimeCoordinator.Current;
            IsCliReady = !current.Handshake.IsReadOnly;
            CliPath = _activeSettings.CliPath ?? string.Empty;
            CliTimeoutSeconds = _activeSettings.EffectiveCliTimeoutSeconds;
            SelectedUiLanguage = UiLanguageOption.Resolve(
                _uiLanguageOptions,
                _activeSettings.EffectiveUiLanguage);
            SelectedUiTheme = UiThemeOption.Resolve(
                _uiThemeOptions,
                _activeSettings.EffectiveUiTheme);
            CliValidationMessage = CliHandshakePresenter.Format(current.Handshake);
            SetStatus(
                IsCliReady
                    ? UiStrings.SettingsCliReplacementFailedPreviousRetained
                    : CliHandshakePresenter.FormatSettingsFailure(current.Handshake),
                StatusSeverity.Error);
            if (!IsCliReady)
            {
                ClearConfigProjection();
            }

            return null;
        }
        finally
        {
            IsBusy = false;
            MarkCliChecked();
        }
    }

    private async Task SavePreferencesAsync()
    {
        IsBusy = true;
        try
        {
            AppSettings updated = _activeSettings with
            {
                UiLanguage = SelectedUiLanguage.Culture,
                UiTheme = SelectedUiTheme.Theme,
            };
            bool languageChanged = !string.Equals(
                _activeSettings.EffectiveUiLanguage,
                updated.EffectiveUiLanguage,
                StringComparison.OrdinalIgnoreCase);
            await _settingsStore.SaveAsync(updated);
            _activeSettings = updated;
            OnPropertyChanged(nameof(HasUnsavedThemeChange));
            ThemeService.ApplyTheme(System.Windows.Application.Current, _activeSettings.EffectiveUiTheme);
            string confirmation = languageChanged
                ? UiStrings.SettingsPreferencesSavedRestart
                : UiStrings.SettingsPreferencesSaved;
            PreferencesStatusText = confirmation;
            IsPreferencesSaved = true;
            SetStatus(confirmation, StatusSeverity.Success);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            FileLogger.Error("Appearance and language preferences could not be saved", exception);
            PreferencesStatusText = UiStrings.SettingsSaveFailed;
            IsPreferencesSaved = false;
            SetStatus(UiStrings.SettingsSaveFailed, StatusSeverity.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private AppSettings CreateCandidateSettings(string? cliPath) =>
        new(cliPath, CliTimeoutSeconds, SelectedUiLanguage.Culture, SelectedUiTheme.Theme);

    private async Task RefreshAsync()
    {
        ReadOutcome outcome = await RefreshConfigCoreAsync(CancellationToken.None);
        // A read of a Cortex that was replaced says nothing, neither good nor bad.
        if (outcome == ReadOutcome.Replaced)
        {
            return;
        }

        bool refreshed = outcome == ReadOutcome.Refreshed;
        StatusSeverity severity = !refreshed
            ? _configSnapshot is null ? StatusSeverity.Error : StatusSeverity.Warning
            : _configSnapshot is { IsValid: false } ? StatusSeverity.Warning : StatusSeverity.Success;
        SetStatus(refreshed ? UiStrings.SettingsRefreshed : ConfigStateText, severity, quiet: refreshed);
    }

    private Task<ReadOutcome> RefreshConfigCoreAsync(CancellationToken cancellationToken) =>
        ReadAloneAsync(() => ReadConfigAsync(cancellationToken), cancellationToken);

    // Writes no banner: the caller says what the read, or the change before it, has to say.
    private async Task<ReadOutcome> ReadConfigAsync(CancellationToken cancellationToken)
    {
        if (!TryGetActiveCliPath(out string? cliPath) || cliPath is null)
        {
            ClearConfigProjection();
            _hasFailedToRead = true;
            RaiseCommandStates();
            return ReadOutcome.Failed;
        }

        // A runtime replaced while these reads run gets nothing from them.
        CompanionRuntime owner = _runtimeCoordinator.Current;
        bool IsReplaced() => !ReferenceEquals(owner, _runtimeCoordinator.Current);
        bool configRefreshed;
        try
        {
            CortexConfigSnapshot snapshot = await _configClient.GetAsync(
                cliPath,
                _activeSettings.EffectiveCliTimeout,
                cancellationToken);
            if (IsReplaced()) { return ReadOutcome.Replaced; }
            if (snapshot.Error is not null)
            {
                LogCliOutcome("config_get", "succeeded", snapshot.Error);
            }

            _hasFailedToRead = false;
            _configSnapshot = snapshot;
            OnPropertyChanged(nameof(SavedIndexContext));
            bool hasDraft = KnowledgeBasePath != _knowledgeBaseBaseline;
            _knowledgeBaseBaseline = snapshot.KnowledgeBasePath ?? string.Empty;
            if (!hasDraft) { KnowledgeBasePath = _knowledgeBaseBaseline; }
            OnPropertyChanged(nameof(HasUnsavedKnowledgeBase));
            ConfigStateText = snapshot.IsValid
                ? snapshot.Present
                    ? UiStrings.SettingsConfigLoaded
                    : UiStrings.SettingsConfigDefaults
                : UiStrings.SettingsConfigInvalid;
            configRefreshed = true;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex configuration contract could not be read", exception);
            if (IsReplaced()) { return ReadOutcome.Replaced; }
            _hasFailedToRead = true;
            // The last values that were read stay: a failed read says nothing about them.
            ConfigStateText = exception.TimedOut
                ? UiStrings.SettingsConfigTimedOut
                : exception.OutcomeUnknown
                    ? UiStrings.SettingsConfigOutcomeUnknown
                    : _configSnapshot is null
                        ? UiStrings.SettingsConfigReadFailed
                        : UiStrings.StatusSettingsNotRefreshed;
            configRefreshed = false;
        }

        RaiseCommandStates();
        await RefreshSectionRootsCoreAsync(cliPath, IsReplaced, cancellationToken);
        if (IsReplaced()) { return ReadOutcome.Replaced; }
        await RefreshConfluenceCredentialTargetAsync(cliPath, IsReplaced, cancellationToken);
        if (IsReplaced()) { return ReadOutcome.Replaced; }
        await RefreshServerAndDaemonCoreAsync(cliPath, IsReplaced, cancellationToken);
        if (IsReplaced()) { return ReadOutcome.Replaced; }
        _readAt = TimeProvider.System.GetTimestamp();
        RaiseCommandStates();
        return configRefreshed ? ReadOutcome.Refreshed : ReadOutcome.Failed;
    }

    private async Task RefreshConfluenceCredentialTargetAsync(
        string cliPath,
        Func<bool> isReplaced,
        CancellationToken cancellationToken)
    {
        try
        {
            string? credentialTarget = await _credentialTargetProvider.GetTargetAsync(
                cliPath,
                cancellationToken);
            if (isReplaced()) { return; }
            ConfluenceCredentialTarget = credentialTarget ?? string.Empty;
            ConfluenceCredentialStateText = credentialTarget is null
                ? UiStrings.SettingsConfluenceCredentialConfigMissing
                : UiStrings.FormatSettingsConfluenceCredentialReady(credentialTarget);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          ArgumentException or NotSupportedException or
                                          ConfluenceConfigValidationException)
        {
            FileLogger.Error("Confluence credential target could not be read", exception);
            ConfluenceCredentialTarget = string.Empty;
            ConfluenceCredentialStateText = UiStrings.SettingsConfluenceCredentialConfigInvalid;
        }
    }

    private Task BrowseKnowledgeBaseAsync()
    {
        string? selected = _fileDialogs.SelectKnowledgeBaseDirectory(KnowledgeBasePath);
        if (selected is not null)
        {
            KnowledgeBasePath = selected;
            SetStatus(UiStrings.SettingsKnowledgeBaseSelectionPending, StatusSeverity.Warning, quiet: true);
        }

        return Task.CompletedTask;
    }

    private async Task SaveKnowledgeBaseAsync()
    {
        if (!Directory.Exists(KnowledgeBasePath) || !Path.IsPathFullyQualified(KnowledgeBasePath))
        {
            SetStatus(UiStrings.SettingsKnowledgeBaseInvalid, StatusSeverity.Error);
            return;
        }

        string submittedPath = KnowledgeBasePath;
        if (await RunChangeAsync(
            UiStrings.SettingsSavingKnowledgeBase,
            _ => SubmitKnowledgeBaseAsync(submittedPath)))
        {
            ReadStatusAfterChange();
            await RefreshConfigCoreAsync(CancellationToken.None);
        }
    }

    // True once Cortex has answered: the settings are then read again, after the change is over.
    private async Task<bool> SubmitKnowledgeBaseAsync(string submittedPath)
    {
        try
        {
            await WaitForReadAsync();
            if (!TryGetActiveCliPath(out string? cliPath) || cliPath is null || _configSnapshot is null)
            {
                SetStatus(UiStrings.SettingsConfigRefreshRequired, StatusSeverity.Warning);
                return false;
            }

            SetStatus(UiStrings.SettingsSavingKnowledgeBase, StatusSeverity.Info);
            CortexConfigMutationResult result = await _configClient.SetKnowledgeBasePathAsync(
                cliPath,
                Path.GetFullPath(submittedPath),
                _configSnapshot.ContentHash,
                !_configSnapshot.Present,
                _activeSettings.EffectiveCliTimeout,
                CancellationToken.None);
            LogCliOutcome("config_set", result.Status, result.Error);
            if (result.Status is CortexConfigMutationStatus.Succeeded or CortexConfigMutationStatus.Unchanged)
            {
                _knowledgeBaseBaseline = submittedPath;
                OnPropertyChanged(nameof(HasUnsavedKnowledgeBase));
            }
            string outcome = result.Status switch
            {
                CortexConfigMutationStatus.Succeeded => result.ReindexRequired
                    ? UiStrings.SettingsKnowledgeBaseSavedReindex
                    : UiStrings.SettingsKnowledgeBaseSaved,
                CortexConfigMutationStatus.Unchanged => UiStrings.SettingsKnowledgeBaseUnchanged,
                CortexConfigMutationStatus.Conflict => UiStrings.SettingsConfigConflict,
                CortexConfigMutationStatus.Locked => UiStrings.SettingsConfigLocked,
                _ => UiStrings.SettingsKnowledgeBaseSaveFailed,
            };
            SetStatus(outcome, SeverityOf(result.Status, result.ReindexRequired));
            return true;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex knowledge-base mutation contract failed", exception);
            SetStatus(
                exception.OutcomeUnknown
                    ? UiStrings.SettingsConfigOutcomeUnknown
                    : UiStrings.SettingsKnowledgeBaseSaveFailed,
                exception.OutcomeUnknown ? StatusSeverity.Warning : StatusSeverity.Error);
            return false;
        }
    }

    private static void LogCliOutcome(
        string operation,
        CortexConfigMutationStatus status,
        CortexCliError? error) =>
        LogCliOutcome(operation, status.ToString().ToLowerInvariant(), error);

    private static void LogCliOutcome(string operation, string status, CortexCliError? error)
    {
        if (error is null)
        {
            return;
        }

        FileLogger.Error(
            $"Cortex CLI operation={operation} status={status} " +
            $"error_code={error.Code} error_phase={error.Phase}");
    }

    private bool TryGetActiveCliPath(out string? cliPath)
    {
        CliPathValidationResult validation = CliPathValidator.Validate(_activeSettings.CliPath);
        cliPath = validation.AbsolutePath;
        return IsCliReady && validation.IsValid;
    }

    private void ClearConfigProjection()
    {
        _configSnapshot = null;
        if (KnowledgeBasePath == _knowledgeBaseBaseline) { KnowledgeBasePath = string.Empty; }
        _knowledgeBaseBaseline = string.Empty;
        ConfigStateText = UiStrings.SettingsConfigUnavailable;
        ConfluenceCredentialTarget = string.Empty;
        ConfluenceCredentialStateText = UiStrings.SettingsConfluenceCredentialUnavailable;
        _hasFailedToRead = false;
        _readAt = null;
        ApplySectionRoots(null, null);
        ClearServerModeProjection();
        ClearDoctorProjection();
    }

    private void RaiseCommandStates()
    {
        OnPropertyChanged(nameof(HasSavedKnowledgeBase));
        OnPropertyChanged(nameof(SavedKnowledgeBasePath));
        OnPropertyChanged(nameof(NeedsCliSetup));
        _saveCliCommand.RaiseCanExecuteChanged();
        _savePreferencesCommand.RaiseCanExecuteChanged();
        _browseCliCommand.RaiseCanExecuteChanged();
        _refreshCommand.RaiseCanExecuteChanged();
        _browseKnowledgeBaseCommand.RaiseCanExecuteChanged();
        _saveKnowledgeBaseCommand.RaiseCanExecuteChanged();
        _cancelFolderCommand?.RaiseCanExecuteChanged();
        _mountSectionElsewhereCommand.RaiseCanExecuteChanged();
        _useDefaultSectionLocationCommand.RaiseCanExecuteChanged();
        RaiseServerModeCommandStates();
        RaiseTeamProfileCommandStates();
        RaiseDoctorCommandStates();
        OnPropertyChanged(nameof(CanStoreConfluenceCredential));
        NotifyPresentation();
    }

    /// <summary>Reports validated persisted configuration, never an unsaved path draft.</summary>
    public bool HasSavedKnowledgeBase => IsCliReady && (_configSnapshot is null
        ? !string.IsNullOrWhiteSpace(StatusFolder)
        : _configSnapshot.IsValid && !string.IsNullOrWhiteSpace(_configSnapshot.KnowledgeBasePath));

    /// <summary>Gets the saved folder independently of unsaved edits.</summary>
    public string SavedKnowledgeBasePath =>
        (_configSnapshot is null ? StatusFolder : _configSnapshot.KnowledgeBasePath) ?? string.Empty;

    /// <summary>Gets the saved indexing scope independently of edits in progress.</summary>
    public LocalIndexContext? SavedIndexContext => LocalIndexContext.Create(_activeSettings.CliPath, _configSnapshot);

    /// <summary>Exposes technical recovery once Cortex was checked and is unavailable.</summary>
    public bool NeedsCliSetup => _hasCheckedCli && !IsCliReady;

    private static string FormatPathValidation(CliPathValidationResult validation) => validation.Status switch
    {
        CliPathValidationStatus.Missing => UiStrings.SettingsCliNotConfigured,
        CliPathValidationStatus.Relative => UiStrings.SettingsCliPathMustBeAbsolute,
        CliPathValidationStatus.WrongFileName => UiStrings.SettingsCliWrongFileName,
        CliPathValidationStatus.FileNotFound => UiStrings.SettingsCliFileNotFound,
        CliPathValidationStatus.InvalidPath => UiStrings.SettingsCliInvalidPath,
        CliPathValidationStatus.Valid => UiStrings.SettingsCliPathValid,
        _ => UiStrings.SettingsCliFixPath,
    };
}
