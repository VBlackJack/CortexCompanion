// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class PagesViewModelTests
{
    private const string SnapshotHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [TestMethod]
    public async Task MissingConfigurationExplainsPrerequisiteAndDisablesPageMutation()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "missing.toml");
        StubCliClient cliClient = new();
        PagesMutationService mutations = new(
            cliClient,
            new StubConfigStore(),
            new RejectingConfirmationService());
        PagesViewModel viewModel = new(
            cliClient,
            mutations,
            null,
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);

        await viewModel.InitializeAsync(isReadOnly: false);

        Assert.IsFalse(viewModel.HasConfluenceConfiguration);
        Assert.IsFalse(viewModel.CanMutate);
        Assert.AreEqual(UiStrings.PagesConfigurationRequired, viewModel.StateMessage);
        Assert.AreEqual(0, cliClient.GetPagesCount);
    }

    [TestMethod]
    public void ConfigurationFailuresAreLocalizedAndNeverShowTheProfilePath()
    {
        string profilePath = Path.Combine(Path.GetTempPath(), "Profile-Sentinel", "confluence.toml");
        ConfluenceConfigValidationException unknownKey = Assert.ThrowsExactly<ConfluenceConfigValidationException>(() =>
            ConfluenceConfigParser.Parse(
                System.Text.Encoding.UTF8.GetBytes("schema_version = 1\nmystery_setting = true\n"),
                profilePath));
        Dictionary<Exception, string> expected = new()
        {
            [unknownKey] = UiStrings.FormatPagesConfigUnknownKeys("mystery_setting"),
            [new ConfluenceConfigValidationException($"Invalid Confluence configuration at '{profilePath}': bad.")] = UiStrings.PagesConfigInvalid,
            [new ConfluenceConfigLockedException($"Locked at '{profilePath}'.")] = UiStrings.PagesConfigLocked,
            [new ConfluenceConfigMutationException($"Round-trip failed at '{profilePath}'.")] = UiStrings.PagesConfigMutationFailed,
            [new ConfluenceConfigConflictException($"Changed at '{profilePath}'.")] = UiStrings.PagesCasConflict,
            [new IOException($"Sharing violation on '{profilePath}'.")] = UiStrings.PagesConfigFileAccessFailed,
            [new InvalidOperationException($"Unexpected at '{profilePath}'.")] = UiStrings.PagesConfigUnexpectedFailure,
            [new PageMutationRejectedException(UiStrings.PagesRejectPageAlreadyConfigured, PageMutationRejectionReason.PageAlreadyConfigured)] = UiStrings.PagesRejectPageAlreadyConfigured,
            [new ConfluenceSetupValidationException(UiStrings.ConfluenceSetupInvalidSpaceKey)] = UiStrings.ConfluenceSetupInvalidSpaceKey,
        };

        Assert.HasCount(1, unknownKey.UnknownKeys);
        Assert.AreEqual("mystery_setting", unknownKey.UnknownKeys[0]);
        foreach (KeyValuePair<Exception, string> pair in expected)
        {
            string shown = PagesViewModel.DescribeFailure(pair.Key);

            Assert.AreEqual(pair.Value, shown, pair.Key.GetType().Name);
            Assert.DoesNotContain("Profile-Sentinel", shown, StringComparison.Ordinal);
        }
    }

    [TestMethod]
    public async Task RefreshEnablesPageMutationAfterConfigurationAppears()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        StubCliClient cliClient = new();
        PagesMutationService mutations = new(
            cliClient,
            new StubConfigStore(),
            new RejectingConfirmationService());
        PagesViewModel viewModel = new(
            cliClient,
            mutations,
            null,
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);
        await viewModel.InitializeAsync(isReadOnly: false);
        await File.WriteAllTextAsync(configPath, "schema_version = 1\n");

        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(parameter: null);

        Assert.IsTrue(viewModel.HasConfluenceConfiguration);
        Assert.IsTrue(viewModel.CanMutate);
        Assert.AreEqual(UiStrings.PagesNoSpaces, viewModel.StateMessage);
        Assert.AreEqual(1, cliClient.GetPagesCount);
    }

    [TestMethod]
    public async Task RefreshTimeoutExplainsWhereToIncreaseTheSharedCliLimit()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        await File.WriteAllTextAsync(configPath, "schema_version = 2\n");
        StubCliClient cliClient = new()
        {
            PagesResult = new ConfluenceCliResult<PagesContract>(
                CortexExitCode.Error,
                null,
                string.Empty,
                true,
                null),
        };
        PagesViewModel viewModel = new(
            cliClient,
            new PagesMutationService(
                cliClient,
                new StubConfigStore(),
                new RejectingConfirmationService()),
            null,
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);

        await viewModel.InitializeAsync(isReadOnly: false);

        Assert.AreEqual(
            UiStrings.FormatPagesCliTimedOut(AppConstants.MaximumCliTimeoutSeconds),
            viewModel.StateMessage);
        Assert.Contains("Réglages", viewModel.StateMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("refusé", viewModel.StateMessage, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task FirstRunInfersSpaceCreatesConfigurationAndAddsConfirmedPage()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        string converterPath = Path.Combine(temporary.Path, "ConfluenceRAGBuilder.Console.exe");
        await File.WriteAllBytesAsync(converterPath, [0x4d, 0x5a]);
        StubCliClient cliClient = new();
        ConfluenceConfigStore store = new(configPath);
        PagesMutationService mutations = new(
            cliClient,
            store,
            new AcceptingConfirmationService());
        PagesViewModel viewModel = new(
            cliClient,
            mutations,
            new ConfluenceSetupService(
                store,
                new ConfluenceConverterProbe(new StubProcessRunner(ProcessRunResult.Completed(
                    0,
                    "{\"tool_version\":\"1.2.0\",\"schema_version\":1}",
                    string.Empty))),
                converterPath),
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);
        await viewModel.InitializeAsync(isReadOnly: false);

        viewModel.SetupPageUrl = "https://kazan.example.test/wiki/spaces/DOC/pages/1001/Run+Book";
        viewModel.SetupExpiryDate = new DateTime(2099, 12, 31);

        Assert.AreEqual("DOC", viewModel.SetupSpaceKey);
        Assert.IsTrue(viewModel.CanInitializeConfluence);
        await ((AsyncRelayCommand)viewModel.InitializeConfluenceCommand).ExecuteAsync(parameter: null);

        Assert.IsTrue(File.Exists(configPath), viewModel.StateMessage);
        ConfluenceConfigSnapshot snapshot = await store.ReadAsync(CancellationToken.None);
        Assert.IsTrue(viewModel.HasConfluenceConfiguration);
        Assert.IsFalse(viewModel.NeedsConfluenceConfiguration);
        Assert.AreEqual(1, cliClient.ResolveCount);
        Assert.AreEqual("1001", snapshot.Configuration.Spaces[0].PageIds.Single());
        Assert.AreEqual(UiStrings.PagesSetupCompleted, viewModel.StateMessage);
    }

    [TestMethod]
    public async Task ARefusedSpaceFillsTheAllowlistingCardAndNamesTheSpace()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(configPath, string.Empty);
        StubCliClient cliClient = new()
        {
            PreviewExitCode = CortexExitCode.OutsideAllowlist,
            PreviewStandardError = string.Join(
                '\n',
                "2026-09-03T11:44:05+0200 INFO cortex.ingestion.credentials credential_read_succeeded target=spike",
                "Cortex Confluence error: Resolved page belongs to a space outside the allowlist."),
        };
        PagesMutationService mutations = new(
            cliClient,
            new StubConfigStore(),
            new RejectingConfirmationService());
        PagesViewModel viewModel = new(
            cliClient,
            mutations,
            null,
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);

        await viewModel.InitializeAsync(isReadOnly: false);
        viewModel.PageReference = "https://wiki.example.test/spaces/ANSSIWS/pages/1683736048/ADSEC+Platform";
        await ((AsyncRelayCommand)viewModel.AddCommand).ExecuteAsync(parameter: null);

        Assert.AreEqual("ANSSIWS", viewModel.NewSpaceKey);
        Assert.AreEqual(viewModel.PageReference, viewModel.NewSpaceReference);
        Assert.IsTrue(viewModel.CanAddSpace);
        Assert.AreEqual(UiStrings.FormatPagesSpaceNotAllowlisted("ANSSIWS"), viewModel.StateMessage);
    }

    [TestMethod]
    public async Task ACliFailureNeverShowsItsLogRecordsOnScreen()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(configPath, string.Empty);
        StubCliClient cliClient = new()
        {
            PreviewExitCode = CortexExitCode.NotFound,
            PreviewStandardError = string.Join(
                '\n',
                "2026-09-03T11:44:05+0200 ERROR cortex.confluence_writer.cli confluence_resolve_not_found",
                "Cortex Confluence error: page absente."),
        };
        PagesMutationService mutations = new(
            cliClient,
            new StubConfigStore(),
            new RejectingConfirmationService());
        PagesViewModel viewModel = new(
            cliClient,
            mutations,
            null,
            null,
            new ConfluenceConfigPathResolution(
                configPath,
                ConfluenceConfigPathOrigin.Default,
                "APPDATA"),
            []);

        await viewModel.InitializeAsync(isReadOnly: false);
        viewModel.PageReference = "1683736048";
        await ((AsyncRelayCommand)viewModel.AddCommand).ExecuteAsync(parameter: null);

        Assert.DoesNotContain("cortex.confluence_writer.cli", viewModel.StateMessage);
        Assert.DoesNotContain("2026-09-03T11:44:05", viewModel.StateMessage);
        Assert.Contains("page absente.", viewModel.StateMessage);
    }

    [TestMethod]
    public async Task SourceReadinessRequiresBothSelectionAndMatchingIndexEvidence()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        await File.WriteAllTextAsync(configPath, "schema_version = 2\n");
        StubCliClient client = new() { SourceStatus = new SourceStatusContract { ContractVersion = 1, SelectionCurrent = true, GenerationId = "new", Status = "ok" } };
        PagesViewModel model = new(client, new PagesMutationService(client, new StubConfigStore(), new RejectingConfirmationService()), null, null,
            new ConfluenceConfigPathResolution(configPath, ConfluenceConfigPathOrigin.Default, "APPDATA"), []);
        await model.InitializeAsync(false);
        model.SetIndexEvidence(new IndexFreshness("new", "old", "today", IndexFreshnessState.Pending) { LatestLocalRunSucceeded = true });
        Assert.AreEqual(UiStrings.SourcesPending, model.SourceReadiness);
        model.SetIndexEvidence(new IndexFreshness("new", "new", "today", IndexFreshnessState.Current) { LatestLocalRunSucceeded = true });
        Assert.AreEqual(UiStrings.SourcesAvailable, model.SourceReadiness);
        model.BeginSourceUpdate();
        Assert.AreEqual(UiStrings.SourcesUpdating, model.SourceReadiness);
        Assert.IsFalse(model.CanMutate);
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);
        Assert.AreEqual(UiStrings.SourcesAttention, model.SourceReadiness);
        client.SourceStatus = client.SourceStatus with { SelectionCurrent = false };
        await model.EndSourceUpdateAsync(UpdateStage.Done);
        Assert.AreNotEqual(UiStrings.SourcesAvailable, model.SourceReadiness);
    }

    [TestMethod]
    public void SourceFilteringMatchesPageTitlesWithoutChangingSources()
    {
        PagesViewModel model = new(null, null, null, null, null, []);
        model.Spaces.Add(new ConfiguredSpaceViewModel("DOC", "doc", "pro-confidentiel", ConfluenceSelection.Pages,
            [new ConfiguredPageViewModel("DOC", "1", "Windows installation", null)]));
        model.SourceSearch = "windows";
        Assert.HasCount(1, model.VisibleSpaces);
        model.SourceSearch = "missing";
        Assert.IsTrue(model.NoMatchingSources);
        Assert.HasCount(1, model.Spaces);
    }

    private sealed class StubCliClient : IConfluenceCliClient
    {
        public SourceStatusContract? SourceStatus { get; set; }
        public Task<ConfluenceCliResult<SourceStatusContract>> GetSourceStatusAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ConfluenceCliResult<SourceStatusContract>(SourceStatus is null ? CortexExitCode.Error : CortexExitCode.Ok, SourceStatus, string.Empty, false, null));

        public ConfluenceCliResult<PagesContract>? PagesResult { get; init; }

        public CortexExitCode PreviewExitCode { get; init; } = CortexExitCode.Ok;

        public string PreviewStandardError { get; init; } = string.Empty;

        public int GetPagesCount { get; private set; }

        public int ResolveCount { get; private set; }

        public Task<ConfluenceCliResult<PagesContract>> GetPagesAsync(
            CancellationToken cancellationToken)
        {
            GetPagesCount++;
            return Task.FromResult(PagesResult ?? new ConfluenceCliResult<PagesContract>(
                CortexExitCode.Ok,
                new PagesContract
                {
                    ContractVersion = 2,
                    Spaces = [],
                    LastSync = new LastSyncContract(),
                },
                string.Empty,
                false,
                null));
        }

        public Task<ConfluenceCliResult<ResolvedPageContract>> ResolveAsync(
            string reference,
            CancellationToken cancellationToken)
        {
            ResolveCount++;
            return Task.FromResult(new ConfluenceCliResult<ResolvedPageContract>(
                CortexExitCode.Ok,
                new ResolvedPageContract
                {
                    ContractVersion = 1,
                    PageId = "1001",
                    Title = "Run Book",
                    SpaceKey = "DOC",
                    Configured = false,
                },
                string.Empty,
                false,
                null));
        }

        public async Task<ConfluenceCliResult<ScopePreviewContract>> PreviewAsync(
            string reference,
            CancellationToken cancellationToken)
        {
            ConfluenceCliResult<ResolvedPageContract> resolved = await ResolveAsync(
                reference,
                cancellationToken);
            if (PreviewExitCode != CortexExitCode.Ok)
            {
                return new ConfluenceCliResult<ScopePreviewContract>(
                    PreviewExitCode,
                    null,
                    PreviewStandardError,
                    false,
                    null);
            }

            return new ConfluenceCliResult<ScopePreviewContract>(
                resolved.ExitCode,
                new ScopePreviewContract
                {
                    ContractVersion = 2,
                    PageId = "1001",
                    Title = "Run Book",
                    SpaceKey = "DOC",
                    RecommendedSelection = "subtree",
                    Coverage = "none",
                    CoveringRoot = null,
                    PageOnly = new ScopeChoiceContract { PageCount = 1, EstimatedBytes = 393_216 },
                    Subtree = new ScopeChoiceContract { PageCount = 8, EstimatedBytes = 3_145_728 },
                    WholeSpace = new ScopeChoiceContract { PageCount = 10, EstimatedBytes = 3_932_160 },
                    StorageRoot = "C:\\state",
                    RetentionGenerations = 2,
                },
                string.Empty,
                false,
                null);
        }
    }

    private sealed class StubConfigStore : IConfluenceConfigStore
    {
        public Task<ConfluenceConfigSnapshot> ReadAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Config reads are outside this read-state test.");

        public Task<ConfluenceConfigSnapshot> WriteAsync(
            ConfluenceConfiguration configuration,
            string? expectedHash,
            CancellationToken cancellationToken) =>
            Task.FromResult(new ConfluenceConfigSnapshot([], SnapshotHash, configuration));
    }

    private sealed class RejectingConfirmationService : IPageMutationConfirmationService
    {
        public bool ConfirmAdd(ResolvedPageContract page) => false;

        public bool ConfirmAddSpace(string spaceKey, string classification) => false;

        public bool ConfirmDiscardEmptySpace(string spaceKey) => true;

        public ConfluenceSelection? ChooseScope(ScopePreviewContract preview) => null;

        public bool ConfirmRemove(string spaceKey, string pageId, string? title) => false;

        public string? ConfirmModeChange(
            string spaceKey,
            ConfluenceSelection targetSelection,
            IReadOnlyList<string> targetPageIds) => null;
    }

    private sealed class AcceptingConfirmationService : IPageMutationConfirmationService
    {
        public bool ConfirmAdd(ResolvedPageContract page) => true;

        public bool ConfirmAddSpace(string spaceKey, string classification) => true;

        public bool ConfirmDiscardEmptySpace(string spaceKey) => false;

        public ConfluenceSelection? ChooseScope(ScopePreviewContract preview) =>
            ConfluenceSelection.Subtree;

        public bool ConfirmRemove(string spaceKey, string pageId, string? title) => true;

        public string? ConfirmModeChange(
            string spaceKey,
            ConfluenceSelection targetSelection,
            IReadOnlyList<string> targetPageIds) => spaceKey;
    }
}
