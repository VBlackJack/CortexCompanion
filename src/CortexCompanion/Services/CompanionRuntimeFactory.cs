// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security.Principal;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Services;

/// <summary>Composes all CLI-bound features from one validated settings snapshot.</summary>
public sealed class CompanionRuntimeFactory : ICompanionRuntimeFactory
{
    private readonly AppPaths _paths;
    private readonly ICliHandshakeService _handshakeService;
    private readonly IProcessRunner _processRunner;
    private readonly IFileDialogService _fileDialogs;
    private readonly ConfluenceConverterProbe _converterProbe;
    // One service at a time for the whole window, whatever the runtime that asks for it.
    private readonly SearchServiceStarter _searchServiceStarter = new();

    /// <summary>Initializes the factory with application-owned paths and process services.</summary>
    public CompanionRuntimeFactory(
        AppPaths paths,
        ICliHandshakeService handshakeService,
        IProcessRunner processRunner,
        IFileDialogService fileDialogs)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _handshakeService = handshakeService ?? throw new ArgumentNullException(nameof(handshakeService));
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
        _fileDialogs = fileDialogs ?? throw new ArgumentNullException(nameof(fileDialogs));
        // One probe for the window: a runtime with the same converter does not run it again.
        _converterProbe = new ConfluenceConverterProbe(_processRunner);
    }

    /// <inheritdoc />
    public CompanionRuntime CreatePending()
    {
        PagesViewModel pages = new(null, null, null, null, null, [], isChecking: true);
        SyncViewModel sync = new(null, null, null, null, [], null);
        SchedulingViewModel scheduling = new(
            new TaskSchedulerComAdapter(),
            new SchedulingConfirmationService(),
            new ScheduledRunPersistence(_paths.ScheduledRunsDirectory),
            null,
            SchedulingEnvironmentInspector.GetActiveVariableNames(),
            SchedulingEnvironmentInspector.GetDifferingVariableNames());
        return new CompanionRuntime(
            pages,
            sync,
            scheduling,
            new CliHandshakeResult(CliHandshakeStatus.NotConfigured, null),
            null)
        {
            Search = new SearchViewModel(null, isChecking: true),
        };
    }

    /// <inheritdoc />
    public async Task<CompanionRuntime> CreateAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        CliHandshakeResult handshake = await _handshakeService.EvaluateAsync(settings, cancellationToken);
        CliPathValidationResult cliValidation = CliPathValidator.Validate(settings.CliPath);
        ConfluenceConfigPathResolution? configPath = null;
        PagesViewModel pages;
        if (cliValidation.IsValid && cliValidation.AbsolutePath is not null)
        {
            IReadOnlyList<ConfluenceEnvironmentOverride> overrides =
                ConfluenceEnvironmentInspector.GetActiveOverrides();
            configPath = ConfluenceConfigPathResolver.Resolve(cliValidation.AbsolutePath);
            IConfluenceCliClient cliClient = new ConfluenceCliClient(
                _processRunner,
                cliValidation.AbsolutePath,
                configPath.AbsolutePath,
                settings.EffectiveCliTimeout);
            IConfluenceConfigStore configStore = new ConfluenceConfigStore(configPath.AbsolutePath);
            PagesMutationService mutations = new(
                cliClient,
                configStore,
                new PageMutationConfirmationService(),
                previewPath => new ConfluenceCliClient(_processRunner, cliValidation.AbsolutePath,
                    previewPath, settings.EffectiveCliTimeout));
            string? consoleOverride = overrides
                .SingleOrDefault(item => string.Equals(
                    item.FieldName,
                    "console_path",
                    StringComparison.Ordinal))
                ?.Value;
            ConfluenceSetupService setup = new(
                configStore,
                _converterProbe,
                ConfluenceConverterPathResolver.ResolveDefault(cliValidation.AbsolutePath),
                consoleOverride);
            pages = new PagesViewModel(
                cliClient,
                mutations,
                setup,
                _fileDialogs,
                configPath,
                overrides,
                new ConfluenceSourceService(configStore, setup,
                    previewPath => new ConfluenceCliClient(_processRunner, cliValidation.AbsolutePath,
                        previewPath, settings.EffectiveCliTimeout),
                    new PageMutationConfirmationService()),
                isRefused: handshake.IsReadOnly);
        }
        else
        {
            pages = new PagesViewModel(
                null,
                null,
                null,
                null,
                null,
                ConfluenceEnvironmentInspector.GetActiveOverrides());
        }

        IngestionPathResolution? ingestionPath = null;
        try
        {
            ingestionPath = IngestionPathResolver.Resolve(cliValidation.AbsolutePath);
        }
        catch (IngestionPathResolutionException exception)
        {
            FileLogger.Error("Ingestion source-health path could not be resolved", exception);
        }

        ISyncRunCoordinator? syncCoordinator = null;
        if (cliValidation.IsValid &&
            cliValidation.AbsolutePath is not null &&
            configPath is not null &&
            Environment.ProcessPath is not null)
        {
            syncCoordinator = new SyncRunCoordinator(_paths.SyncRunsDirectory, Environment.ProcessPath);
        }

        SyncViewModel sync = new(
            syncCoordinator,
            cliValidation.AbsolutePath,
            configPath?.AbsolutePath,
            ingestionPath,
            ConfluenceEnvironmentInspector.GetActiveOverrides(),
            new RunInterruptionConfirmationService())
        {
            FreshnessReader = new IndexFreshnessReader(_paths.SyncRunsDirectory, ingestionPath),
        };
        ScheduledTaskContract? scheduledTaskContract = BuildScheduledTaskContract(
            cliValidation,
            configPath,
            ingestionPath);
        SchedulingViewModel scheduling = new(
            new TaskSchedulerComAdapter(),
            new SchedulingConfirmationService(),
            new ScheduledRunPersistence(_paths.ScheduledRunsDirectory),
            scheduledTaskContract,
            SchedulingEnvironmentInspector.GetActiveVariableNames(),
            SchedulingEnvironmentInspector.GetDifferingVariableNames());

        CompanionRuntimeStatus? status = !handshake.IsReadOnly && cliValidation.AbsolutePath is not null
            ? new CompanionRuntimeStatus(new CortexStatusClient(_processRunner), cliValidation.AbsolutePath)
            : null;

        return new CompanionRuntime(
            pages,
            sync,
            scheduling,
            handshake,
            cliValidation.AbsolutePath)
        {
            Search = CreateSearch(handshake, cliValidation.AbsolutePath, settings, status),
            Status = status,
        };
    }

    private SearchViewModel CreateSearch(
        CliHandshakeResult handshake,
        string? cliPath,
        AppSettings settings,
        CompanionRuntimeStatus? status)
    {
        if (!SupportsSearch(handshake) || cliPath is null)
        {
            return new SearchViewModel(null);
        }

        CortexDaemonClient daemon = new(
            handshake.DetectedVersion,
            expectedConfiguration: () => status?.Snapshot?.ServiceConfiguration);
        return new SearchViewModel(
            new SearchClient(_processRunner, cliPath, settings.EffectiveCliTimeout, daemon),
            status: status,
            starter: _searchServiceStarter,
            service: new SearchServiceTarget(cliPath, daemon, () => status?.Snapshot, handshake.IsReadOnly));
    }

    /// <summary>Initializes one screen so that its failure does not take the other screens down.</summary>
    internal static async Task InitializeScreenAsync(string screen, Func<Task> initialize)
    {
        try
        {
            await initialize();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            FileLogger.Error($"The {screen} screen could not be initialized", exception);
        }
    }

    /// <summary>Tells whether the handshake enables search.</summary>
    /// <remarks>
    /// Search has no floor of its own. The accepted floor is the CLI this build ships with,
    /// which already carries the search contract, so a second boundary below it could never
    /// refuse anything and only suggested a check that never happened.
    /// </remarks>
    internal static bool SupportsSearch(CliHandshakeResult handshake) => !handshake.IsReadOnly;

    /// <summary>Builds the task contract, available as soon as the Cortex path is usable.</summary>
    internal ScheduledTaskContract? BuildScheduledTaskContract(
        CliPathValidationResult cliValidation,
        ConfluenceConfigPathResolution? configPath,
        IngestionPathResolution? ingestionPath)
    {
        if (!cliValidation.IsValid ||
            cliValidation.AbsolutePath is null ||
            configPath is null ||
            ingestionPath is null ||
            Environment.ProcessPath is null)
        {
            return null;
        }

        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return new ScheduledTaskContract(
            Path.GetFullPath(Environment.ProcessPath),
            cliValidation.AbsolutePath,
            ingestionPath.ConfigPath,
            configPath.AbsolutePath,
            _paths.ScheduledRunsDirectory,
            AppConstants.IngestionSourceKind,
            identity.Name);
    }
}
