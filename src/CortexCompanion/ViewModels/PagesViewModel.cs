// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Coordinates local Pages reads and explicit confirmed mutations.</summary>
public sealed partial class PagesViewModel : ViewModelBase
{
    private readonly IConfluenceCliClient? _cliClient;
    private readonly PagesMutationService? _mutations;
    private readonly ConfluenceSetupService? _setupService;
    private readonly IFileDialogService? _fileDialogs;
    private readonly string? _configurationPath;
    private readonly AsyncRelayCommand _refreshCommand;
    private readonly AsyncRelayCommand _addCommand;
    private readonly AsyncRelayCommand _addSpaceCommand;
    private readonly AsyncRelayCommand _initializeConfluenceCommand;
    private readonly AsyncRelayCommand _browseConverterCommand;
    private readonly AsyncRelayCommand<ConfiguredSpaceViewModel> _switchModeCommand;
    private readonly AsyncRelayCommand<ConfiguredSpaceViewModel> _expandSubtreeCommand;
    private readonly AsyncRelayCommand<ConfiguredPageViewModel> _removeCommand;
    private string _pageReference = string.Empty;
    private string _newSpaceReference = string.Empty;
    private string? _newSpaceKey;
    private string _setupPageUrl = string.Empty;
    private string _setupSpaceKey = string.Empty;
    private string? _lastInferredSpaceKey;
    private DateTime? _setupExpiryDate;
    private string _setupConverterPath = string.Empty;
    private ConfluenceClassificationOption _selectedClassification;
    private string _stateMessage;
    private bool _isBusy;
    private bool _isReadOnly = true;
    private bool _isLoading;
    private readonly bool _isChecking;
    private readonly CompanionRuntimeGate _reads = new();
    private bool _hasConfluenceConfiguration;
    private bool _isConfluenceConfigurationReady;

    /// <summary>Initializes a configured or explicitly non-configured Pages projection.</summary>
    public PagesViewModel(
        IConfluenceCliClient? cliClient,
        PagesMutationService? mutations,
        ConfluenceSetupService? setupService,
        IFileDialogService? fileDialogs,
        ConfluenceConfigPathResolution? pathResolution,
        IReadOnlyList<ConfluenceEnvironmentOverride> overrides,
        ConfluenceSourceService? sourceService = null,
        bool isChecking = false,
        bool isRefused = false)
    {
        // A refused Cortex is never read: nothing is awaited from it.
        _firstReadEnded = isRefused;
        _isChecking = isChecking;
        _cliClient = cliClient;
        _mutations = mutations;
        _setupService = setupService;
        _fileDialogs = fileDialogs;
        _configurationPath = pathResolution?.AbsolutePath;
        _hasConfluenceConfiguration = _configurationPath is not null && File.Exists(_configurationPath);
        _setupConverterPath = setupService?.DefaultConsolePath ?? string.Empty;
        ConfigPath = pathResolution?.AbsolutePath ?? UiStrings.ConfigPathUnavailable;
        ConfigOrigin = pathResolution is null
            ? UiStrings.ConfigOriginUnavailable
            : UiStrings.FormatConfigOrigin(pathResolution.OriginName);
        Overrides = new ReadOnlyCollection<EnvironmentOverrideViewModel>(overrides
            .Select(item => new EnvironmentOverrideViewModel(item.FieldName, item.EnvironmentName, item.Value))
            .ToArray());
        ClassificationOptions = new ReadOnlyCollection<ConfluenceClassificationOption>(
        [
            new("pro-confidentiel", UiStrings.PagesSetupProfessional),
            new("perso-non-sensible", UiStrings.PagesSetupPersonal),
        ]);
        _selectedClassification = ClassificationOptions[0];
        _stateMessage = cliClient is null && !isChecking ? UiStrings.PagesNotConfigured : UiStrings.PagesLoading;
        _needsCortex = cliClient is null && !isChecking;
        _refreshCommand = new AsyncRelayCommand(RefreshFromButtonAsync, () => CanRead);
        _addCommand = CreateReportedCommand(AddAsync, () => CanMutate && !string.IsNullOrWhiteSpace(PageReference));
        _initializeConfluenceCommand = CreateReportedCommand(
            InitializeConfluenceAsync,
            () => CanInitializeConfluence);
        _browseConverterCommand = CreateReportedCommand(
            BrowseConverterAsync,
            () => CanBrowseConverter);
        _switchModeCommand = CreateReportedCommand<ConfiguredSpaceViewModel>(
            SwitchModeAsync,
            _ => CanMutate);
        _expandSubtreeCommand = CreateReportedCommand<ConfiguredSpaceViewModel>(
            ExpandSubtreeAsync,
            space => CanMutate && space?.HasScopeWarning == true);
        _removeCommand = CreateReportedCommand<ConfiguredPageViewModel>(RemoveAsync, _ => CanMutate && !HasOverrides);
        _addSpaceCommand = CreateReportedCommand(AddSpaceAsync, () => CanAddSpace);
        InitializeSourceExperience();
        InitializeManagementCommands();
        _sourceService = sourceService;
        _inspectSourceCommand = new AsyncRelayCommand(InspectSourceAsync, () =>
            _sourceService is not null && !IsReadOnly && !IsBusy && !IsApplyingSources && !string.IsNullOrWhiteSpace(SourceUrl));
        _inspectSourceCommand.ExecutionFailed += (_, _) => SetSourceError(UiStrings.FlowUnexpectedFailure);
        _refreshCommand.ExecutionFailed += (_, _) => { _retryAction = RefreshAsync; SetSourceError(UiStrings.SourcesReadFailed); };
    }

    /// <summary>Gets the current spaces projection.</summary>
    public ObservableCollection<ConfiguredSpaceViewModel> Spaces { get; } = [];

    /// <summary>Gets active, supported root-field environment overrides.</summary>
    public IReadOnlyList<EnvironmentOverrideViewModel> Overrides { get; }

    /// <summary>Gets the two explicit classification choices, with fail-closed first.</summary>
    public IReadOnlyList<ConfluenceClassificationOption> ClassificationOptions { get; }

    /// <summary>Gets whether the environment-lock section has content.</summary>
    public bool HasOverrides => Overrides.Count > 0;

    /// <summary>Gets the absolute session TOML path.</summary>
    public string ConfigPath { get; }

    /// <summary>Gets the displayed path origin.</summary>
    public string ConfigOrigin { get; }

    /// <summary>Gets the origin label and value as one unbreakable run.</summary>
    public string ConfigOriginSummary =>
        UiStrings.FormatLabelledValue(UiStrings.ConfigOriginLabel, ConfigOrigin);

    /// <summary>Gets or sets the pasted URL or numeric page ID.</summary>
    public string PageReference
    {
        get => _pageReference;
        set
        {
            if (SetProperty(ref _pageReference, value))
            {
                _addCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets or sets the page URL whose space is to be allowlisted.</summary>
    public string NewSpaceReference
    {
        get => _newSpaceReference;
        set
        {
            if (!SetProperty(ref _newSpaceReference, value))
            {
                return;
            }

            NewSpaceKey = InferSpaceKeyOrNull(value);
            _addSpaceCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Gets the space key read from the pending reference, or null when unreadable.</summary>
    public string? NewSpaceKey
    {
        get => _newSpaceKey;
        private set
        {
            if (SetProperty(ref _newSpaceKey, value))
            {
                OnPropertyChanged(nameof(NewSpaceKeyMessage));
                OnPropertyChanged(nameof(CanAddSpace));
            }
        }
    }

    /// <summary>Gets the sentence naming the space that allowlisting would authorize.</summary>
    public string NewSpaceKeyMessage => string.IsNullOrWhiteSpace(NewSpaceReference)
        ? string.Empty
        : NewSpaceKey is null
            ? UiStrings.PagesAddSpaceNoInferredKey
            : UiStrings.FormatPagesAddSpaceInferredKey(NewSpaceKey);

    /// <summary>Gets whether an allowlisting write can be attempted right now.</summary>
    public bool CanAddSpace => CanMutate && NewSpaceKey is not null;

    /// <summary>Gets the space allowlisting command.</summary>
    public ICommand AddSpaceCommand => _addSpaceCommand;

    /// <summary>Gets or sets the full page URL used by first-run setup.</summary>
    public string SetupPageUrl
    {
        get => _setupPageUrl;
        set
        {
            if (!SetProperty(ref _setupPageUrl, value))
            {
                return;
            }

            InferSpaceKey(value);
            NotifySetupAvailability();
        }
    }

    /// <summary>Gets or sets the explicit Confluence space key used by first-run setup.</summary>
    public string SetupSpaceKey
    {
        get => _setupSpaceKey;
        set
        {
            if (SetProperty(ref _setupSpaceKey, value))
            {
                NotifySetupAvailability();
            }
        }
    }

    /// <summary>Gets or sets the user-declared PAT expiry date.</summary>
    public DateTime? SetupExpiryDate
    {
        get => _setupExpiryDate;
        set
        {
            if (SetProperty(ref _setupExpiryDate, value))
            {
                NotifySetupAvailability();
            }
        }
    }

    /// <summary>Gets or sets the optional external converter path.</summary>
    public string SetupConverterPath
    {
        get => _setupConverterPath;
        set => SetProperty(ref _setupConverterPath, value);
    }

    /// <summary>Gets or sets the selected persisted classification.</summary>
    public ConfluenceClassificationOption SelectedClassification
    {
        get => _selectedClassification;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (SetProperty(ref _selectedClassification, value))
            {
                NotifySetupAvailability();
            }
        }
    }

    /// <summary>Gets the current user-safe state message.</summary>
    public string StateMessage
    {
        get => _stateMessage;
        private set
        {
            _isStateQuiet = false;
            _ = SetProperty(ref _stateMessage, value);
            NotifyPresentation();
        }
    }

    /// <summary>Gets whether one local or child-process operation is active.</summary>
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

    /// <summary>Gets whether every mutation is disabled by the handshake.</summary>
    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set
        {
            if (SetProperty(ref _isReadOnly, value))
            {
                NotifyCommandAvailability();
                OnPropertyChanged(nameof(CanMutate));
            }
        }
    }

    /// <summary>Gets whether the screen can call the local-only CLI read surface.</summary>
    public bool CanRead => _cliClient is not null && !IsBusy && !IsLoading;

    /// <summary>Gets the section of the page that a link asked for.</summary>
    public SectionRequest SectionRequest { get; } = new();

    /// <summary>Gets whether the configured sources are being read; unlike a change, it blocks no update.</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets whether the configured mutation boundaries are currently enabled.</summary>
    public bool CanMutate =>
        _mutations is not null && HasConfluenceConfiguration &&
        _isConfluenceConfigurationReady && !IsReadOnly && !IsBusy && !IsLoading && !IsApplyingSources;

    /// <summary>Gets whether the novice first-run card must be shown.</summary>
    public bool NeedsConfluenceConfiguration => !HasConfluenceConfiguration && !_isChecking;

    /// <summary>Gets whether all required first-run values can be committed.</summary>
    public bool CanInitializeConfluence =>
        _setupService is not null &&
        _mutations is not null &&
        NeedsConfluenceConfiguration &&
        !IsReadOnly &&
        !IsBusy &&
        !string.IsNullOrWhiteSpace(SetupPageUrl) &&
        !string.IsNullOrWhiteSpace(SetupSpaceKey) &&
        SetupExpiryDate.HasValue;

    /// <summary>Gets whether the optional converter picker is available.</summary>
    public bool CanBrowseConverter =>
        _fileDialogs is not null && NeedsConfluenceConfiguration && !IsReadOnly && !IsBusy;

    /// <summary>Gets whether the session Confluence TOML currently exists.</summary>
    public bool HasConfluenceConfiguration
    {
        get => _hasConfluenceConfiguration;
        private set
        {
            if (SetProperty(ref _hasConfluenceConfiguration, value))
            {
                OnPropertyChanged(nameof(NeedsConfluenceConfiguration));
                OnPropertyChanged(nameof(IsFirstSourceReadPending));
                OnPropertyChanged(nameof(CanInitializeConfluence));
                OnPropertyChanged(nameof(CanBrowseConverter));
                NotifyCommandAvailability();
            }
        }
    }

    /// <summary>Gets the refresh command.</summary>
    public ICommand RefreshCommand => _refreshCommand;

    /// <summary>Gets the resolve-first add command.</summary>
    public ICommand AddCommand => _addCommand;

    /// <summary>Gets the first-run initialize-and-add command.</summary>
    public ICommand InitializeConfluenceCommand => _initializeConfluenceCommand;

    /// <summary>Gets the optional converter browse command.</summary>
    public ICommand BrowseConverterCommand => _browseConverterCommand;

    /// <summary>Gets the typed mode-switch command.</summary>
    public ICommand SwitchModeCommand => _switchModeCommand;

    /// <summary>Gets the precise one-click subtree expansion command.</summary>
    public ICommand ExpandSubtreeCommand => _expandSubtreeCommand;

    /// <summary>Gets the tombstone-confirmed removal command.</summary>
    public ICommand RemoveCommand => _removeCommand;

    /// <summary>Raised when a full read of the sources ends without an error of its own.</summary>
    internal event EventHandler? SourcesRead;

    /// <summary>Applies the handshake mode and loads local Pages data when a compatible CLI exists.</summary>
    public async Task InitializeAsync(bool isReadOnly)
    {
        IsReadOnly = isReadOnly;
        _needsCortex = _cliClient is null || isReadOnly;
        NotifyPresentation();
        if (_cliClient is null)
        {
            StateMessage = UiStrings.PagesNotConfigured;
            EndFirstRead();
            return;
        }

        if (isReadOnly)
        {
            StateMessage = UiStrings.PagesReadOnly;
            EndFirstRead();
            return;
        }

        await RefreshAsync();
    }

    // The reload that ends an update must not run into the first read of the screen.
    private async Task RefreshAsync()
    {
        _fullReads++;
        _sourceWork++;
        try
        {
            _ = await _reads.RunAsync(async () =>
            {
                try
                {
                    IsLoading = true;
                    await ReadSourcesAsync();
                    return true;
                }
                finally
                {
                    IsLoading = false;
                }
            });
        }
        finally
        {
            _fullReads--;
            EndFirstRead();
        }

        if (!_hasOwnError) { SourcesRead?.Invoke(this, EventArgs.Empty); }
        ReadNewGenerationIfNeeded();
    }

    private async Task ReadSourcesAsync()
    {
        if (_cliClient is null)
        {
            return;
        }

        // A stop or a wait is old news once the sources are read anew; a failure is not.
        if (_updateProblem is { Kind: not UpdateProblemKind.Failed })
        {
            SetUpdateProblem(null);
        }

        HasConfluenceConfiguration =
            _configurationPath is not null && File.Exists(_configurationPath);
        if (!HasConfluenceConfiguration)
        {
            Spaces.Clear();
            ClearSourceError();
            MarkSourcesRead();
            SetQuietState(UiStrings.PagesConfigurationRequired);
            return;
        }

        try
        {
            if (_setupService is not null)
            {
                _ = await _setupService.EnsureReadyAsync(CancellationToken.None);
            }

            _isConfluenceConfigurationReady = true;
        }
        catch (Exception exception) when (exception is ConfluenceSetupValidationException or
                                          ConfluenceConfigConflictException or
                                          ConfluenceConfigLockedException or
                                          ConfluenceConfigMutationException or
                                          ConfluenceConfigValidationException or
                                          IOException or
                                          UnauthorizedAccessException)
        {
            _isConfluenceConfigurationReady = false;
            _retryAction = RefreshAsync;
            SetSourceError(DescribeFailure(exception));
            NotifyCommandAvailability();
            return;
        }

        // Read after the preparation, which may write the file.
        _settingsWrittenAt = ReadSettingsWriteTime();
        ClearSourceError();
        StateMessage = UiStrings.PagesLoading;
        ConfluenceCliResult<PagesContract> result = await _cliClient.GetPagesAsync(CancellationToken.None);
        if (!result.IsSuccess || result.Value is null)
        {
            _sourceStatus = null;
            _retryAction = RefreshAsync;
            SetSourceError(FormatCliFailure(result.ExitCode, result.StandardError, result.TimedOut, result.LaunchError));
            MarkTokenRefused(result.ExitCode == CortexExitCode.Auth);
            return;
        }

        Project(result.Value);
        MarkSourcesRead();
        ConfluenceCliResult<SourceStatusContract> status = await _cliClient.GetSourceStatusAsync(CancellationToken.None);
        TakeSourceStatus(status.IsSuccess ? status.Value : null);
        SetQuietState(Spaces.Count == 0 ? UiStrings.PagesNoSpaces : UiStrings.PagesReady);
    }

    private async Task AddAsync()
    {
        if (_mutations is null)
        {
            return;
        }

        await RunMutationAsync(
            async () =>
            {
                bool changed = await _mutations.AddPageAsync(PageReference, IsReadOnly, CancellationToken.None);
                if (changed)
                {
                    PageReference = string.Empty;
                }

                return changed;
            },
            OfferToAllowlistRefusedSpace);
    }

    private string? OfferToAllowlistRefusedSpace(ConfluenceCliOperationException exception)
    {
        if (exception.ExitCode != CortexExitCode.OutsideAllowlist)
        {
            return null;
        }

        // The CLI refuses before it reveals the space, so the key comes from the
        // reference the user just pasted; the card is filled in so one click is enough.
        NewSpaceReference = PageReference;
        return NewSpaceKey is null
            ? null
            : UiStrings.FormatPagesSpaceNotAllowlisted(NewSpaceKey);
    }

    private async Task AddSpaceAsync()
    {
        if (_mutations is null)
        {
            return;
        }

        await RunMutationAsync(async () =>
        {
            // The service allowlists the space and adds this page in one gesture, and
            // never leaves an empty space behind without asking.
            string reference = NewSpaceReference;
            bool added = await _mutations.AddSpaceAsync(
                reference,
                SelectedClassification.Code,
                IsReadOnly,
                CancellationToken.None);
            if (!added)
            {
                return false;
            }

            NewSpaceReference = string.Empty;
            if (string.Equals(PageReference, reference, StringComparison.Ordinal))
            {
                PageReference = string.Empty;
            }

            return true;
        });
    }

    private static string? InferSpaceKeyOrNull(string reference)
    {
        try
        {
            return ConfluencePageUrlAnalyzer.Analyze(reference).InferredSpaceKey;
        }
        catch (ConfluenceSetupValidationException)
        {
            return null;
        }
    }

    private async Task InitializeConfluenceAsync()
    {
        if (_setupService is null || _mutations is null || SetupExpiryDate is null)
        {
            return;
        }

        IsBusy = true;
        bool configurationCreated = false;
        string terminalMessage;
        try
        {
            ConfluenceSetupRequest request = new(
                SetupPageUrl,
                SetupSpaceKey,
                ToEndOfLocalDay(SetupExpiryDate.Value),
                SetupConverterPath,
                SelectedClassification.Code);
            await _setupService.InitializeAsync(request, CancellationToken.None);
            configurationCreated = true;
            HasConfluenceConfiguration = true;
            _isConfluenceConfigurationReady = true;
            PageReference = SetupPageUrl;
            bool changed = await _mutations.AddPageAsync(
                SetupPageUrl,
                IsReadOnly,
                CancellationToken.None);
            terminalMessage = changed
                ? UiStrings.PagesSetupCompleted
                : UiStrings.PagesSetupCreatedAddCancelled;
            if (changed)
            {
                PageReference = string.Empty;
            }
            else
            {
                await _mutations.ConfirmOrDiscardEmptySpaceAsync(
                    SetupSpaceKey.Trim(),
                    CancellationToken.None);
            }
        }
        catch (ConfluenceConfigConflictException)
        {
            terminalMessage = UiStrings.PagesCasConflict;
        }
        catch (ConfluenceCliOperationException exception)
        {
            terminalMessage = configurationCreated
                ? $"{UiStrings.PagesSetupCreatedAddFailed} {FormatCliFailure(exception.ExitCode, exception.Message, exception.TimedOut, null)}"
                : FormatCliFailure(exception.ExitCode, exception.Message, exception.TimedOut, null);
        }
        catch (Exception exception) when (exception is ConfluenceSetupValidationException or
                                          PageMutationRejectedException or
                                          ConfluenceConfigLockedException or
                                          ConfluenceConfigMutationException or
                                          ConfluenceConfigValidationException or
                                          IOException)
        {
            terminalMessage = configurationCreated
                ? $"{UiStrings.PagesSetupCreatedAddFailed} {DescribeFailure(exception)}"
                : DescribeFailure(exception);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync();
        StateMessage = terminalMessage;
    }

    private async Task BrowseConverterAsync()
    {
        string? selected = _fileDialogs?.SelectConfluenceConverterExecutable(SetupConverterPath);
        if (selected is null || _setupService is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            SetupConverterPath = await _setupService.ValidateConverterAsync(
                selected,
                CancellationToken.None);
        }
        catch (ConfluenceSetupValidationException exception)
        {
            StateMessage = DescribeFailure(exception);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void InferSpaceKey(string pageUrl)
    {
        try
        {
            ConfluencePageUrlAnalysis analysis = ConfluencePageUrlAnalyzer.Analyze(pageUrl);
            if (analysis.InferredSpaceKey is not null &&
                (string.IsNullOrWhiteSpace(SetupSpaceKey) ||
                 string.Equals(SetupSpaceKey, _lastInferredSpaceKey, StringComparison.Ordinal)))
            {
                SetupSpaceKey = analysis.InferredSpaceKey;
                _lastInferredSpaceKey = analysis.InferredSpaceKey;
            }
        }
        catch (ConfluenceSetupValidationException)
        {
            // Partial user input remains editable without presenting an error before submission.
        }
    }

    private static DateTimeOffset ToEndOfLocalDay(DateTime selectedDate)
    {
        DateTime localEnd = DateTime.SpecifyKind(
            selectedDate.Date.AddDays(1).AddSeconds(-1),
            DateTimeKind.Unspecified);
        TimeSpan offset = TimeZoneInfo.Local.GetUtcOffset(localEnd);
        return new DateTimeOffset(localEnd, offset);
    }

    private Task SwitchModeAsync(ConfiguredSpaceViewModel space) => RunMutationAsync(() =>
        _mutations!.SwitchModeAsync(space.SpaceKey, IsReadOnly, CancellationToken.None));

    private Task ExpandSubtreeAsync(ConfiguredSpaceViewModel space) => RunMutationAsync(() =>
        _mutations!.ExpandToSubtreeAsync(space.SpaceKey, IsReadOnly, CancellationToken.None));

    private Task RemoveAsync(ConfiguredPageViewModel page)
    {
        ErrorContext = page.DisplayTitle;
        return RunMutationAsync(() => _mutations!.RemovePageAsync(page.SpaceKey, page.PageId, page.Title, IsReadOnly, CancellationToken.None));
    }

    private async Task<MutationOutcome> RunMutationAsync(
        Func<Task<bool>> action,
        Func<ConfluenceCliOperationException, string?>? cliFailureOverride = null,
        bool changesSources = true)
    {
        _sourceWork++;
        _retryAction = () => RunMutationAsync(action, cliFailureOverride, changesSources);
        ClearSourceError();
        IsBusy = true;
        string terminalMessage;
        bool failed = false;
        bool tokenRefused = false;
        bool changed = false;
        try
        {
            changed = await action();
            SourceAdded = SourceAdded || changed && changesSources;
            terminalMessage = changed ? UiStrings.PagesMutationCommitted : UiStrings.PagesMutationCancelled;
        }
        catch (ConfluenceConfigRefreshRequiredException)
        {
            failed = true;
            terminalMessage = UiStrings.PagesCasConflict;
        }
        catch (ConfluenceCliOperationException exception)
        {
            failed = true;
            tokenRefused = exception.ExitCode == CortexExitCode.Auth;
            terminalMessage = cliFailureOverride?.Invoke(exception)
                ?? FormatCliFailure(exception.ExitCode, exception.Message, exception.TimedOut, null);
        }
        catch (Exception exception) when (exception is ConfluenceSetupValidationException or PageMutationRejectedException or
                                          ConfluenceConfigLockedException or
                                          ConfluenceConfigMutationException or
                                          ConfluenceConfigValidationException or
                                          IOException)
        {
            failed = true;
            terminalMessage = DescribeFailure(exception);
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshAsync();
        if (failed)
        {
            StateMessage = terminalMessage;
            SetOwnError(true);
        }
        else
        {
            ShowChangeOutcome(terminalMessage, changed);
        }

        if (tokenRefused) { MarkTokenRefused(true); }
        NotifySourceState();
        ReadNewGenerationIfNeeded();
        return failed ? MutationOutcome.Failed : changed ? MutationOutcome.Saved : MutationOutcome.Unchanged;
    }

    // The read that follows a change may fail: what was saved and why the list is missing are both said.
    private void ShowChangeOutcome(string sentence, bool saved)
    {
        if (!_hasOwnError)
        {
            StateMessage = sentence;
        }
        else if (saved)
        {
            StateMessage = $"{sentence} {StateMessage}";
        }
    }

    private enum MutationOutcome
    {
        Failed,
        Saved,
        Unchanged,
    }

    private void Project(PagesContract contract)
    {
        Spaces.Clear();
        foreach (ConfiguredSpaceContract space in contract.Spaces)
        {
            ConfluenceSelection selection = space.Selection switch
            {
                "pages" => ConfluenceSelection.Pages,
                "subtree" => ConfluenceSelection.Subtree,
                _ => ConfluenceSelection.WholeSpace,
            };
            IReadOnlyList<ConfiguredPageViewModel> pages = space.Pages?
                .Select(page => new ConfiguredPageViewModel(
                    space.SpaceKey,
                    page.PageId,
                    page.Title,
                    contract.LastSync.LastSuccessAt))
                .ToArray() ?? [];
            Spaces.Add(new ConfiguredSpaceViewModel(
                space.SpaceKey,
                space.Target,
                space.Classification,
                selection,
                pages,
                contract.LastSync.ScopeSummaries.SingleOrDefault(summary =>
                    string.Equals(summary.SpaceKey, space.SpaceKey, StringComparison.OrdinalIgnoreCase))));
        }
    }

    private static string FormatCliFailure(
        CortexExitCode exitCode,
        string detail,
        bool timedOut,
        string? launchError)
    {
        if (timedOut)
        {
            return UiStrings.FormatPagesCliTimedOut(AppConstants.MaximumCliTimeoutSeconds);
        }

        if (launchError is not null)
        {
            return UiStrings.PagesCliLaunchFailed;
        }

        string stable = exitCode switch
        {
            CortexExitCode.Locked => UiStrings.PagesCliLocked,
            CortexExitCode.NotDue => UiStrings.PagesCliNotDue,
            CortexExitCode.Auth => UiStrings.PagesCliAuth,
            CortexExitCode.Remote => UiStrings.PagesCliRemote,
            CortexExitCode.InvalidInput => UiStrings.PagesCliInvalidInput,
            CortexExitCode.NotFound => UiStrings.PagesCliNotFound,
            CortexExitCode.OutsideAllowlist => UiStrings.PagesCliOutsideAllowlist,
            _ => UiStrings.PagesCliError,
        };
        string sentence = CliStandardErrorPresenter.UserFacing(detail);
        return sentence.Length == 0 ? stable : $"{stable} {sentence}";
    }

    /// <summary>Maps a source or configuration failure to localized screen text.</summary>
    /// <remarks>
    /// Setup validation and mutation refusals already carry localized text. The configuration
    /// store and parser speak English and name the absolute profile path, so their message goes
    /// to the log only and the screen and live region receive a stable localized sentence.
    /// </remarks>
    internal static string DescribeFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is ConfluenceSetupValidationException or PageMutationRejectedException)
        {
            return exception.Message;
        }

        FileLogger.Error("Confluence configuration operation failed", exception);
        return exception switch
        {
            ConfluenceConfigValidationException { UnknownKeys.Count: > 0 } validation =>
                UiStrings.FormatPagesConfigUnknownKeys(string.Join(", ", validation.UnknownKeys)),
            ConfluenceConfigValidationException => UiStrings.PagesConfigInvalid,
            ConfluenceConfigLockedException => UiStrings.PagesConfigLocked,
            ConfluenceConfigMutationException => UiStrings.PagesConfigMutationFailed,
            ConfluenceConfigConflictException => UiStrings.PagesCasConflict,
            IOException or UnauthorizedAccessException => UiStrings.PagesConfigFileAccessFailed,
            _ => UiStrings.PagesConfigUnexpectedFailure,
        };
    }

    private void NotifyCommandAvailability()
    {
        OnPropertyChanged(nameof(CanEditSource));
        _inspectSourceCommand?.RaiseCanExecuteChanged();
        _applyPendingSourcesCommand?.RaiseCanExecuteChanged();
        _undoRemovalCommand?.RaiseCanExecuteChanged();
        _retrySourceCommand?.RaiseCanExecuteChanged();
        _showAddSourceCommand?.RaiseCanExecuteChanged();
        _reconnectSourceCommand?.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanUndoRemoval));
        _editSelectionCommand?.RaiseCanExecuteChanged();
        _removeSourceCommand?.RaiseCanExecuteChanged();
        _openSourceCommand?.RaiseCanExecuteChanged();
        _openPageCommand?.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanRead));
        OnPropertyChanged(nameof(CanMutate));
        OnPropertyChanged(nameof(CanInitializeConfluence));
        OnPropertyChanged(nameof(CanBrowseConverter));
        _refreshCommand.RaiseCanExecuteChanged();
        _addCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(CanAddSpace));
        _addSpaceCommand.RaiseCanExecuteChanged();
        _initializeConfluenceCommand.RaiseCanExecuteChanged();
        _browseConverterCommand.RaiseCanExecuteChanged();
        _switchModeCommand.RaiseCanExecuteChanged();
        _expandSubtreeCommand.RaiseCanExecuteChanged();
        _removeCommand.RaiseCanExecuteChanged();
    }

    private void NotifySetupAvailability()
    {
        OnPropertyChanged(nameof(ShowSourceDetails));
        OnPropertyChanged(nameof(CanInitializeConfluence));
        _initializeConfluenceCommand.RaiseCanExecuteChanged();
    }
}
