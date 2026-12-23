// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Text.Json;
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
public sealed partial class SettingsViewModelTests
{
    private const string SnapshotHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [TestMethod]
    [DataRow(0, 1)]
    [DataRow(4, 1)]
    [DataRow(5, 1)]
    public async Task GuidedCollectionStillPreparesLocalDocumentsAfterAFailedDownload(int collectionExit, int expectedIndexes)
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string config = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n");
        GuidedRunCoordinator runs = new(temporary.Path, collectionExit);
        await using SyncViewModel sync = new(runs, cli, config, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.CollectSourceCommand);
        Assert.AreEqual(1, runs.Collections);
        Assert.AreEqual(expectedIndexes, runs.Indexes);
        Assert.AreEqual(collectionExit == 0 ? UiStrings.FlowIndexUnconfirmed : UiStrings.FlowCollectionUnconfirmed,
            main.SourceProgress);
    }

    [TestMethod]
    [DataRow(false, 0, 0, 1)]
    [DataRow(true, 0, 1, 1)]
    [DataRow(true, 4, 1, 1)]
    [DataRow(true, 5, 1, 1)]
    public async Task UnifiedUpdateCollectsOnlyConfiguredSourcesAndPreparesDocumentsAfterAFailedDownload(bool confluence, int exit, int collections, int indexes)
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string config = Path.Combine(temporary.Path, "confluence.toml");
        if (confluence) { File.WriteAllText(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n"); }
        GuidedRunCoordinator runs = new(temporary.Path, exit);
        await using SyncViewModel sync = new(runs, cli, config, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        Assert.IsTrue(main.UpdateDocumentsCommand.CanExecute(null));
        string saved = main.LocalSourcePath;
        context.ViewModel.KnowledgeBasePath = Path.Combine(temporary.Path, "unsaved");
        Assert.AreEqual(saved, main.LocalSourcePath);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(collections, runs.Collections);
        Assert.AreEqual(indexes, runs.Indexes);
        Assert.AreNotEqual(DocumentsState.Ready, main.DocumentsState);
        if (exit != 0)
        {
            // The local documents were updated: the failed download is listed and blocks nothing.
            Assert.AreNotEqual(DocumentsState.NeedsAttention, main.DocumentsState);
            Assert.Contains(item => item.Cause == AttentionCause.ConfluenceDownloadFailed, main.Attention);
        }
        Assert.IsTrue(main.UpdateDocumentsCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task LocalSuccessIsReadyAndSavingAnotherFolderInvalidatesItIncludingAfterRestart()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string runRoot = Path.Combine(temporary.Path, "runs");
        GuidedRunCoordinator runs = new(runRoot, 0);
        await using SyncViewModel sync = new(runs, cli, Path.Combine(temporary.Path, "absent.toml"), null, [])
        { FreshnessReader = new IndexFreshnessReader(runRoot, null) };
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        runs.LocalContext = context.ViewModel.SavedIndexContext;
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(UiStrings.HomeReadyTitle, main.DocumentsStatus);
        Assert.IsTrue(main.ShowSearchAfterUpdate);
        Assert.IsFalse(main.Pages.HasSourceError);
        string replacement = Path.Combine(temporary.Path, "replacement"); Directory.CreateDirectory(replacement);
        context.ViewModel.KnowledgeBasePath = replacement;
        await ExecuteAsync(context.ViewModel.SaveKnowledgeBaseCommand);
        Assert.AreEqual(replacement, main.LocalSourcePath);
        Assert.AreEqual(UiStrings.HomeUpdateNeededTitle, main.DocumentsStatus);
        Assert.IsFalse(main.ShowSearchAfterUpdate);
        Assert.AreEqual(string.Empty, main.SourceProgress);
        Assert.AreEqual(UiStrings.GuidePending, main.SetupIndexState);
        IndexFreshness restarted = await new IndexFreshnessReader(runRoot, null).ReadAsync(CancellationToken.None);
        Assert.IsFalse(restarted.MatchesLocalConfiguration(context.ViewModel.SavedIndexContext));
        runs.LocalContext = context.ViewModel.SavedIndexContext;
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(UiStrings.HomeReadyTitle, main.DocumentsStatus);
    }

    [TestMethod]
    [DataRow(5, 1, false)]
    [DataRow(5, 0, true)]
    public async Task FailedDownloadClaimsUpdatedDocumentsOnlyWhenTheyWereUpdated(int collectionExit, int localExit, bool updated)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, collectionExit) { LocalExit = localExit };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        await ExecuteAsync(main.UpdateDocumentsCommand);

        Assert.AreEqual(1, runs.Indexes);
        Assert.AreEqual(updated ? UiStrings.FlowCollectionUnconfirmed : UiStrings.FlowIndexUnconfirmed, main.SourceProgress);
        Assert.AreEqual(!updated, main.DocumentsState == DocumentsState.NeedsAttention);
        if (updated) { Assert.Contains(item => item.Cause == AttentionCause.ConfluenceDownloadFailed, main.Attention); }
    }

    [TestMethod]
    public async Task StoppedDownloadDoesNotStartTheLocalStage()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { CollectionCancelled = true };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        await ExecuteAsync(main.UpdateDocumentsCommand);

        Assert.AreEqual(0, runs.Indexes);
        Assert.AreEqual(UiStrings.FlowStopped, main.SourceProgress);
    }

    [TestMethod]
    public async Task NavigatingHomeDuringTheDownloadKeepsTheUpdateGoing()
    {
        using TemporaryDirectory temporary = new();
        string runRoot = Path.Combine(temporary.Path, "runs");
        Directory.CreateDirectory(Path.Combine(temporary.Path, "doc", "generations", "published", "documents"));
        await File.WriteAllTextAsync(Path.Combine(temporary.Path, "doc", "current.json"),
            """{"schema_version":1,"generation_id":"published"}""");
        IngestionPathResolution publication = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
            IngestionPathOrigin.Default, "default", Path.Combine(temporary.Path, "health.json"));
        GuidedRunCoordinator runs = new(runRoot, 0) { CollectionGate = new TaskCompletionSource() };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli,
            new IndexFreshnessReader(runRoot, publication));
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        runs.LocalContext = context.ViewModel.SavedIndexContext;
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        Task update = ExecuteAsync(main.UpdateDocumentsCommand);
        await WaitForAsync(() => sync.IsSyncRunning);
        main.NavigateCommand.Execute(NavigationPage.Home);
        await WaitForAsync(() => runs.LatestReads > 1 && sync.RefreshCommand.CanExecute(null));
        runs.CollectionGate.SetResult();
        await update.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual(1, runs.Indexes);
        Assert.AreEqual(UiStrings.FlowSearchReady, main.SourceProgress);
    }

    [TestMethod]
    public async Task HomeButtonStaysAvailableWhileItsUpdateRuns()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { CollectionGate = new TaskCompletionSource() };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        Task button = ExecuteAsync(main.ContinueSetupCommand);
        await WaitForAsync(() => sync.IsSyncRunning);

        Assert.IsTrue(main.ContinueSetupCommand.CanExecute(null));
        runs.CollectionGate.SetResult();
        await button.WaitAsync(TimeSpan.FromSeconds(10));
        await WaitForAsync(() => !main.IsUpdateInProgress);
        Assert.AreEqual(1, runs.Indexes);
    }

    [TestMethod]
    public async Task UpdateStaysInProgressBetweenTwoStages()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { LocalStartGate = new TaskCompletionSource() };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        Assert.IsFalse(main.IsUpdateInProgress);

        Task update = ExecuteAsync(main.UpdateDocumentsCommand);
        await WaitForAsync(() => runs.Indexes == 1);

        Assert.IsFalse(sync.IsSyncRunning);
        Assert.IsTrue(main.IsUpdateInProgress);
        runs.LocalStartGate.SetResult();
        await update.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsFalse(main.IsUpdateInProgress);
    }

    [TestMethod]
    public async Task SourceWorkRaisesEveryHomeStateProperty()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cli);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        List<string?> raised = [];
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        main.Pages.BeginSourceUpdate();

        CollectionAssert.IsSubsetOf(new[]
        {
            nameof(MainViewModel.DocumentsStatus),
            nameof(MainViewModel.IsDocumentsReady),
            nameof(MainViewModel.NeedsDocumentsAttention),
            nameof(MainViewModel.RecommendedAction),
            nameof(MainViewModel.ShowSearchAfterUpdate),
            nameof(MainViewModel.IsUpdateInProgress),
        }, raised);
        Assert.IsTrue(main.IsUpdateInProgress);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task UserStopIsNotReportedAsAProblem(bool duringDownload)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0)
        { CollectionCancelled = duringDownload, IndexCancelled = !duringDownload };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        await ExecuteAsync(main.UpdateDocumentsCommand);

        Assert.AreEqual(UiStrings.FlowStopped, main.SourceProgress);
        Assert.IsFalse(main.Pages.HasSourceError);
        Assert.AreEqual(SourceNotice.UpdateFailed, main.Pages.Notice);
        Assert.AreEqual(UiStrings.FlowStopped, main.Pages.NoticeText);
        Assert.AreNotEqual(DocumentsState.NeedsAttention, main.DocumentsState);
        Assert.IsFalse(main.NeedsDocumentsAttention);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ASecondStartFromEitherEntryPointIsRefused(bool homeFirst)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { CollectionGate = new TaskCompletionSource() };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        System.Windows.Input.ICommand first = homeFirst ? main.UpdateDocumentsCommand : main.CollectSourceCommand;
        System.Windows.Input.ICommand second = homeFirst ? main.CollectSourceCommand : main.UpdateDocumentsCommand;

        Task running = ExecuteAsync(first);
        await WaitForAsync(() => sync.IsSyncRunning);
        await ExecuteAsync(second);
        Assert.IsTrue(main.IsUpdateInProgress);
        runs.CollectionGate.SetResult();
        await running.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual(1, runs.Collections);
        Assert.AreEqual(1, runs.Indexes);
    }

    [TestMethod]
    public async Task ChangingOnlyTheConfluenceConfigurationRaisesTheHomeState()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        List<string?> raised = [];
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        // Only this property changes: a refresh would also raise others and hide a missing notification.
        typeof(PagesViewModel).GetProperty(nameof(PagesViewModel.HasConfluenceConfiguration))!
            .SetValue(main.Pages, !main.Pages.HasConfluenceConfiguration);

        CollectionAssert.IsSubsetOf(HomeStateProperties, raised);
    }

    [TestMethod]
    public async Task TheEndOfStartUpRaisesTheHomeState()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        List<string?> raised = [];
        main.PropertyChanged += (_, e) =>
        {
            // Loading the settings raises the same names: only what follows the end of start-up counts.
            if (e.PropertyName == nameof(MainViewModel.IsInitializing)) { raised.Clear(); }
            raised.Add(e.PropertyName);
        };

        await main.InitializeAsync(await context.SettingsStore.LoadAsync());

        Assert.IsFalse(main.IsInitializing);
        CollectionAssert.IsSubsetOf(HomeStateProperties, raised);
    }

    private static readonly string[] HomeStateProperties =
    [
        nameof(MainViewModel.DocumentsState),
        nameof(MainViewModel.DocumentsStatus),
        nameof(MainViewModel.IsDocumentsReady),
        nameof(MainViewModel.NeedsDocumentsAttention),
        nameof(MainViewModel.RecommendedAction),
        nameof(MainViewModel.ShowSearchAfterUpdate),
    ];

    private static SyncViewModel CreateConfluenceSync(
        TemporaryDirectory temporary,
        ISyncRunCoordinator runs,
        out string cli,
        IndexFreshnessReader? freshness = null)
    {
        cli = temporary.CreateFakeCli();
        string config = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n");
        return new SyncViewModel(runs, cli, config, null, []) { FreshnessReader = freshness };
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail("The asynchronous view-model condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    internal sealed class GuidedRunCoordinator(string root, int collectionExit) : ISyncRunCoordinator
    {
        public LocalIndexContext? LocalContext { get; set; }
        public int Collections { get; private set; }
        public int Indexes { get; private set; }
        public int LatestReads { get; private set; }
        public int LocalExit { get; set; }
        public bool CollectionCancelled { get; init; }
        public bool IndexCancelled { get; init; }
        public TaskCompletionSource? CollectionGate { get; init; }
        public TaskCompletionSource? LocalStartGate { get; set; }
        private SyncRunHandle? _heldCollection;
        public Task<SyncRunHandle> StartConfluenceAsync(string cliPath, string confluenceConfigPath, bool force, CancellationToken cancellationToken)
        {
            Collections++;
            Assert.IsTrue(force);
            SyncRunHandle handle = new("collect", root, Environment.ProcessId, DateTimeOffset.UtcNow, SyncRunKind.Confluence);
            _heldCollection = CollectionGate is null ? null : handle;
            return Task.FromResult(handle);
        }
        public async Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken)
        {
            Indexes++;
            if (LocalStartGate is not null) { await LocalStartGate.Task; }
            string directory = Path.Combine(root, "index");
            if (LocalContext is not null)
            {
                Directory.CreateDirectory(directory);
                await SyncRunPersistence.WriteJsonAtomicAsync(Path.Combine(directory, "worker.json"), new SyncWorkerState
                { RunId = "index", WorkerProcessId = 1, WorkerStartedAt = DateTimeOffset.UtcNow, RunKind = SyncRunKind.LocalDocuments }, cancellationToken);
                await SyncRunPersistence.WriteJsonAtomicAsync(Path.Combine(directory, "result.json"), new SyncWorkerResult
                { ExitCode = 0, CompletedAt = DateTimeOffset.UtcNow }, cancellationToken);
                await File.WriteAllTextAsync(Path.Combine(directory, "stdout.log"), """{"contract_version":1,"operation":"sync","status":"succeeded","scope":{"included_ingestion_documents":true},"ingestion":{"indexed_generation_id":"published"}}""", cancellationToken);
                await LocalIndexContext.PersistIfUnchangedAsync(directory, LocalContext, LocalContext);
            }
            return new SyncRunHandle("index", directory, Environment.ProcessId, DateTimeOffset.UtcNow, SyncRunKind.LocalDocuments);
        }
        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken)
        {
            LatestReads++;
            return Task.FromResult(_heldCollection is null || CollectionGate!.Task.IsCompleted ? null : Observe(_heldCollection));
        }
        public Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromResult(Observe(handle));
        private SyncRunSnapshot Observe(SyncRunHandle handle)
        {
            bool collection = handle.RunKind == SyncRunKind.Confluence;
            if (collection && CollectionGate?.Task.IsCompleted == false)
            {
                return new SyncRunSnapshot(handle, string.Empty, string.Empty, true, false, false, null, null);
            }

            return new SyncRunSnapshot(handle, string.Empty, "{}", false, true, false,
                collection ? collectionExit : LocalExit, null, collection ? CollectionCancelled : IndexCancelled);
        }
        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [TestMethod]
    public async Task OverviewGuidesFromPersistedConfigurationAndKeepsItAfterAReadFailure()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        Assert.AreEqual(UiStrings.GuideDone, main.SetupConfigurationState);
        Assert.AreEqual(UiStrings.ExperienceUpdate, main.RecommendedAction);
        await ExecuteAsync(main.ContinueSetupCommand);
        Assert.AreEqual(NavigationPage.LocalKnowledgeBase, main.CurrentPage);
        string recommended = main.RecommendedAction;
        context.ConfigClient.GetException = new CortexCliContractException("Read failed.");
        context.ViewModel.KnowledgeBasePath = Path.Combine(temporary.Path, "unsaved");
        await ExecuteAsync(context.ViewModel.RefreshCommand);
        // A failed read says nothing about the configuration: the user does not become a new one.
        Assert.AreEqual(UiStrings.GuideDone, main.SetupConfigurationState);
        Assert.AreEqual(recommended, main.RecommendedAction);
        Assert.AreNotEqual(UiStrings.HomeChooseFolder, main.RecommendedAction);
        await ExecuteAsync(main.ContinueSetupCommand);
        Assert.AreEqual(NavigationPage.LocalKnowledgeBase, main.CurrentPage);
    }

    [TestMethod]
    public async Task RefreshPreservesUnsavedKnowledgeBasePathIncludingReadFailure()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        string draft = Path.Combine(temporary.Path, "draft");
        context.ViewModel.KnowledgeBasePath = draft;
        Assert.IsTrue(context.ViewModel.HasUnsavedKnowledgeBase);
        await ExecuteAsync(context.ViewModel.RefreshCommand);
        Assert.AreEqual(draft, context.ViewModel.KnowledgeBasePath);
        context.ConfigClient.GetException = new CortexCliContractException("test");
        await ExecuteAsync(context.ViewModel.RefreshCommand);
        Assert.AreEqual(draft, context.ViewModel.KnowledgeBasePath);
    }
    private static readonly int[] ExpectedCliTimeoutOptions = [15, 30, 60, 120];
    private static readonly string[] ExpectedPersistedSettingsProperties =
        ["cliPath", "cliHandshakeTimeoutSeconds", "uiLanguage", "uiTheme"];

    [TestMethod]
    public async Task SaveCliDoesNotPersistOrReportSuccessWhenReplacementCompositionFails()
    {
        using TemporaryDirectory temporary = new();
        string cliA = temporary.CreateFakeCli();
        string replacementDirectory = Path.Combine(temporary.Path, "replacement");
        string cliB = Path.Combine(replacementDirectory, "cortex.exe");
        Directory.CreateDirectory(replacementDirectory);
        File.WriteAllText(cliB, string.Empty);
        TestContext context = await CreateInitializedContextAsync(temporary, cliA);
        context.Coordinator.FailPath = cliB;

        context.ViewModel.CliPath = cliB;
        await ExecuteAsync(context.ViewModel.SaveCliCommand);

        SettingsLoadResult stored = await context.SettingsStore.LoadAsync();
        Assert.AreEqual(cliA, stored.Settings.CliPath);
        Assert.AreEqual(cliA, context.ViewModel.CliPath);
        Assert.AreEqual(UiStrings.SettingsCliReplacementFailedPreviousRetained, context.ViewModel.StatusMessage);
        Assert.AreNotEqual(UiStrings.SettingsCliSaved, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task SaveCliAppliesAndPersistsSelectedTimeoutForEveryCliClient()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        CollectionAssert.AreEqual(
            ExpectedCliTimeoutOptions,
            context.ViewModel.CliTimeoutOptions.ToArray());
        Assert.AreEqual(
            AppConstants.DefaultCliTimeoutSeconds,
            context.ViewModel.CliTimeoutSeconds);
        context.ViewModel.CliTimeoutSeconds = 120;

        await ExecuteAsync(context.ViewModel.SaveCliCommand);

        SettingsLoadResult stored = await context.SettingsStore.LoadAsync();
        Assert.AreEqual(120, stored.Settings.CliHandshakeTimeoutSeconds);
        Assert.AreEqual(120, context.Coordinator.LastSettings?.CliHandshakeTimeoutSeconds);
        Assert.AreEqual(TimeSpan.FromSeconds(120), context.ConfigClient.LastTimeout);
        Assert.AreEqual(UiStrings.SettingsCliSaved, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task RefreshFailureNeverReportsConfigurationRefreshed()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        context.ConfigClient.GetException = new CortexCliContractException("Simulated invalid response.");

        await ExecuteAsync(context.ViewModel.RefreshCommand);

        Assert.AreEqual(UiStrings.StatusSettingsNotRefreshed, context.ViewModel.ConfigStateText);
        Assert.AreEqual(UiStrings.StatusSettingsNotRefreshed, context.ViewModel.StatusMessage);
        Assert.AreNotEqual(UiStrings.SettingsRefreshed, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task RefreshOutcomeUnknownBlocksSuccessLanguage()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        context.ConfigClient.GetException = new CortexCliContractException(
            "Simulated unknown outcome.",
            outcomeUnknown: true);

        await ExecuteAsync(context.ViewModel.RefreshCommand);

        Assert.AreEqual(UiStrings.SettingsConfigOutcomeUnknown, context.ViewModel.ConfigStateText);
        Assert.AreEqual(UiStrings.SettingsConfigOutcomeUnknown, context.ViewModel.StatusMessage);
        Assert.AreNotEqual(UiStrings.SettingsRefreshed, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task RefreshTimeoutShowsActionableConfiguredTimeoutGuidance()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        context.ConfigClient.GetException = new CortexCliContractException(
            "Simulated timeout.",
            outcomeUnknown: true,
            timedOut: true);

        await ExecuteAsync(context.ViewModel.RefreshCommand);

        Assert.AreEqual(UiStrings.SettingsConfigTimedOut, context.ViewModel.ConfigStateText);
        Assert.AreEqual(UiStrings.SettingsConfigTimedOut, context.ViewModel.StatusMessage);
        Assert.Contains("Réglages", context.ViewModel.StatusMessage, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task StartupFailureNavigatesFromLocalHomeToActionableSettings()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        Assert.AreEqual(NavigationPage.Home, main.CurrentPage);

        main.ReportInitializationFailure();

        Assert.AreEqual(NavigationPage.Settings, main.CurrentPage);
        Assert.IsTrue(main.IsSettingsVisible);
        Assert.IsFalse(main.IsInitializing);
        Assert.AreEqual(UiStrings.StartupInitializationError, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task StoreConfluenceCredentialUsesConfiguredTargetWithoutPersistingPat()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        const string personalAccessToken = "test-pat-never-persist";
        using SecureString secureToken = CreateSecureString(personalAccessToken);

        bool stored = await context.ViewModel.StoreConfluenceCredentialAsync(secureToken);
        string storedJson = await File.ReadAllTextAsync(context.SettingsPath);
        using JsonDocument storedSettings = JsonDocument.Parse(storedJson);
        string[] propertyNames = storedSettings.RootElement
            .EnumerateObject()
            .Select(property => property.Name)
            .ToArray();

        Assert.IsTrue(stored);
        Assert.AreEqual("cortex-confluence", context.CredentialStore.TargetName);
        Assert.AreEqual(personalAccessToken.Length, context.CredentialStore.SecretLength);
        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialStored, context.ViewModel.StatusMessage);
        Assert.DoesNotContain(personalAccessToken, storedJson, StringComparison.Ordinal);
        CollectionAssert.AreEquivalent(
            ExpectedPersistedSettingsProperties,
            propertyNames);
    }

    [TestMethod]
    public async Task EmptyConfluenceCredentialIsRejectedBeforeCredentialManagerWrite()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath);
        using SecureString emptyToken = new();

        bool stored = await context.ViewModel.StoreConfluenceCredentialAsync(emptyToken);

        Assert.IsFalse(stored);
        Assert.AreEqual(0, context.CredentialStore.StoreCount);
        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialEmpty, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task MissingSectionFolderFromTheRealCliIsShownInSettingsAndOnTheOverview()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new() { Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json") };
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath, sectionRoots: roots);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        Assert.HasCount(2, context.ViewModel.SectionRoots);
        SectionRootItem memory = context.ViewModel.SectionRoots[0];
        Assert.AreEqual("_memory", memory.Section);
        Assert.IsTrue(memory.IsMounted);
        Assert.IsTrue(memory.IsMissing);
        Assert.IsFalse(context.ViewModel.SectionRoots[1].IsMissing);
        Assert.AreEqual(UiStrings.FormatSettingsSectionsMissing(1), context.ViewModel.SectionRootsStateText);
        Assert.IsTrue(main.HasMissingSectionRoots);
        Assert.AreEqual(UiStrings.FormatExperienceSectionRootsMissing("_memory"), main.MissingSectionRootsNotice);

        roots.Snapshot = roots.Snapshot with
        {
            Sections = [.. roots.Snapshot.Sections.Select(entry => entry with { Exists = true })],
        };
        await ExecuteAsync(context.ViewModel.RefreshCommand);

        Assert.AreEqual(2, roots.GetCount);
        Assert.AreEqual(UiStrings.SettingsSectionsLoaded, context.ViewModel.SectionRootsStateText);
        Assert.IsFalse(main.HasMissingSectionRoots);
        Assert.AreEqual(string.Empty, main.MissingSectionRootsNotice);
    }

    [TestMethod]
    public async Task InvalidConfigurationFromTheRealCliListsNoSection()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new() { Snapshot = await ReadRootsFixtureAsync("config-roots-invalid.json") };
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath, sectionRoots: roots);

        Assert.IsEmpty(context.ViewModel.SectionRoots);
        Assert.AreEqual(UiStrings.SettingsSectionsInvalid, context.ViewModel.SectionRootsStateText);
        Assert.IsFalse(context.ViewModel.HasMissingSectionRoots);
    }

    [TestMethod]
    public async Task UnreadableSectionRootsKeepTheRestOfSettingsUsable()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new() { GetException = new CortexCliContractException("Simulated failure.") };
        TestContext context = await CreateInitializedContextAsync(temporary, cliPath, sectionRoots: roots);

        Assert.IsEmpty(context.ViewModel.SectionRoots);
        Assert.AreEqual(UiStrings.SettingsSectionsReadFailed, context.ViewModel.SectionRootsStateText);
        Assert.AreEqual(UiStrings.SettingsConfigLoaded, context.ViewModel.ConfigStateText);
        Assert.IsTrue(context.ViewModel.HasSavedKnowledgeBase);
    }

    [TestMethod]
    public async Task ConfirmedMountWritesWithTheListedHashReportsTheRestartAndReloads()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string target = Directory.CreateDirectory(Path.Combine(temporary.Path, "moved", "_memory")).FullName;
        SectionRootMutationResult saved = await ReadMutationFixtureAsync("config-set-root-succeeded.json", 0, "_memory");
        TestSectionRootsClient roots = new()
        {
            Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json"),
            MutationResult = saved,
        };
        TestSectionRootConfirmations confirmations = new(true);
        TestContext context = await CreateInitializedContextAsync(
            temporary, cliPath, sectionRoots: roots,
            fileDialogs: new NullFileDialogs { SectionRoot = target }, sectionRootConfirmations: confirmations);
        SectionRootItem memory = context.ViewModel.SectionRoots[0];
        string listedHash = roots.Snapshot.ContentHash!;

        Assert.IsTrue(context.ViewModel.MountSectionElsewhereCommand.CanExecute(memory));
        await ExecuteItemAsync(context.ViewModel.MountSectionElsewhereCommand, memory);

        Assert.AreEqual(1, confirmations.Count);
        Assert.AreEqual(target, confirmations.LastRoot);
        Assert.AreEqual(1, roots.WriteCount);
        Assert.IsFalse(roots.LastWasClear);
        Assert.AreEqual("_memory", roots.LastSection);
        Assert.AreEqual(target, roots.LastRoot);
        Assert.AreEqual(listedHash, roots.LastExpectedHash);
        Assert.AreEqual(2, roots.GetCount);
        Assert.AreEqual(
            UiStrings.FormatSettingsSectionMountSavedRestart("_memory", saved.Root!),
            context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task DeclinedMountWritesNothing()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new() { Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json") };
        TestContext context = await CreateInitializedContextAsync(
            temporary, cliPath, sectionRoots: roots,
            fileDialogs: new NullFileDialogs { SectionRoot = temporary.Path },
            sectionRootConfirmations: new TestSectionRootConfirmations(false));

        await ExecuteItemAsync(context.ViewModel.MountSectionElsewhereCommand, context.ViewModel.SectionRoots[0]);

        Assert.AreEqual(0, roots.WriteCount);
        Assert.AreEqual(UiStrings.SettingsSectionChangeCancelled, context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task StaleHashReloadsTheSectionsAndAsksToChooseAgain()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new()
        {
            Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json"),
            MutationResult = await ReadMutationFixtureAsync("config-set-root-conflict.json", 9, "_memory"),
        };
        TestContext context = await CreateInitializedContextAsync(
            temporary, cliPath, sectionRoots: roots,
            fileDialogs: new NullFileDialogs { SectionRoot = temporary.Path },
            sectionRootConfirmations: new TestSectionRootConfirmations(true));

        await ExecuteItemAsync(context.ViewModel.MountSectionElsewhereCommand, context.ViewModel.SectionRoots[0]);

        Assert.AreEqual(1, roots.WriteCount);
        Assert.AreEqual(2, roots.GetCount);
        Assert.AreEqual(UiStrings.SettingsSectionConflict, context.ViewModel.StatusMessage);
        Assert.IsFalse(context.ViewModel.IsBusy);
    }

    [TestMethod]
    public async Task UseDefaultLocationConfirmsTheFolderUnderTheDocumentFolderAndClearsTheMount()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new()
        {
            Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json"),
            MutationResult = await ReadMutationFixtureAsync("config-clear-root-succeeded.json", 0, "_memory", clear: true),
        };
        TestSectionRootConfirmations confirmations = new(true);
        TestContext context = await CreateInitializedContextAsync(
            temporary, cliPath, sectionRoots: roots, sectionRootConfirmations: confirmations);
        SectionRootItem memory = context.ViewModel.SectionRoots[0];
        SectionRootItem knowledge = context.ViewModel.SectionRoots[1];

        Assert.IsFalse(context.ViewModel.UseDefaultSectionLocationCommand.CanExecute(knowledge));
        await ExecuteItemAsync(context.ViewModel.UseDefaultSectionLocationCommand, memory);

        Assert.AreEqual(Path.Combine(roots.Snapshot.KnowledgeBasePath!, "_memory"), confirmations.LastRoot);
        Assert.IsTrue(roots.LastWasClear);
        Assert.AreEqual(UiStrings.FormatSettingsSectionDefaultSavedRestart("_memory"), context.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task RefusedFolderNamesTheSectionWithoutClaimingAWrite()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        TestSectionRootsClient roots = new()
        {
            Snapshot = await ReadRootsFixtureAsync("config-roots-missing.json"),
            MutationResult = await ReadMutationFixtureAsync("config-set-root-invalid-argument.json", 6, "unknown"),
        };
        TestContext context = await CreateInitializedContextAsync(
            temporary, cliPath, sectionRoots: roots,
            fileDialogs: new NullFileDialogs { SectionRoot = temporary.Path },
            sectionRootConfirmations: new TestSectionRootConfirmations(true));

        await ExecuteItemAsync(context.ViewModel.MountSectionElsewhereCommand, context.ViewModel.SectionRoots[0]);

        Assert.AreEqual(UiStrings.FormatSettingsSectionRejected("_memory"), context.ViewModel.StatusMessage);
    }

    private static Task ExecuteItemAsync(System.Windows.Input.ICommand command, SectionRootItem item) =>
        ((AsyncRelayCommand<SectionRootItem>)command).ExecuteAsync(item);

    private static async Task<TestContext> CreateInitializedContextAsync(
        TemporaryDirectory temporary,
        string cliPath,
        SyncViewModel? sync = null,
        TestSectionRootsClient? sectionRoots = null,
        NullFileDialogs? fileDialogs = null,
        TestSectionRootConfirmations? sectionRootConfirmations = null,
        ICortexStatusClient? status = null,
        PagesViewModel? pages = null,
        IConfluenceCredentialTargetProvider? targets = null)
    {
        string settingsPath = Path.Combine(temporary.Path, "state", "settings.json");
        SettingsStore store = new(settingsPath);
        AppSettings settings = new(cliPath);
        await store.SaveAsync(settings);
        CompanionRuntime runtime = CreateCompatibleRuntime(temporary.Path, cliPath);
        if (sync is not null) { runtime = runtime with { Sync = sync }; }
        if (pages is not null) { runtime = runtime with { Pages = pages }; }
        if (status is not null) { runtime = runtime with { Status = new CompanionRuntimeStatus(status, cliPath) }; }
        TestRuntimeCoordinator coordinator = new(runtime);
        TestConfigClient configClient = new(temporary.Path);
        TestSectionRootsClient sectionRootsClient = sectionRoots ?? new TestSectionRootsClient();
        IConfluenceCredentialTargetProvider credentialTargetProvider =
            targets ?? new TestCredentialTargetProvider("cortex-confluence");
        TestCredentialStore credentialStore = new();
        SettingsViewModel viewModel = new(
            store,
            new CliPathDiscovery(Path.GetDirectoryName(cliPath), temporary.Path),
            coordinator,
            configClient,
            sectionRootsClient,
            fileDialogs ?? new NullFileDialogs(),
            credentialTargetProvider,
            credentialStore,
            sectionRootConfirmations ?? new TestSectionRootConfirmations(false));
        await viewModel.InitializeAsync(new SettingsLoadResult(settings, SettingsLoadState.Loaded));
        return new TestContext(
            viewModel,
            store,
            settingsPath,
            coordinator,
            configClient,
            credentialStore);
    }

    private static async Task<SectionRootsSnapshot> ReadRootsFixtureAsync(string name)
    {
        CortexConfigClient client = new(new StubProcessRunner(
            ProcessRunResult.Completed(0, CliFixtures.Read("SectionRoots", name), string.Empty)));
        return await client.GetSectionRootsAsync(@"C:\Cortex\cortex.exe", TimeSpan.FromSeconds(30));
    }

    private static async Task<SectionRootMutationResult> ReadMutationFixtureAsync(
        string name,
        int exitCode,
        string section,
        bool clear = false)
    {
        CortexConfigClient client = new(new StubProcessRunner(
            ProcessRunResult.Completed(exitCode, CliFixtures.Read("SectionRoots", name), string.Empty)));
        return clear
            ? await client.ClearSectionRootAsync(@"C:\Cortex\cortex.exe", section, SnapshotHash, TimeSpan.FromSeconds(30))
            : await client.SetSectionRootAsync(
                @"C:\Cortex\cortex.exe", section, @"D:\Moved", SnapshotHash, TimeSpan.FromSeconds(30));
    }

    private static CompanionRuntime CreateCompatibleRuntime(string root, string cliPath)
    {
        StubProcessRunner processRunner = new(
            ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(root),
            new CliHandshakeService(new CliVersionPolicy(), processRunner),
            processRunner,
            new NullFileDialogs());
        CompanionRuntime pending = factory.CreatePending();
        return pending with
        {
            Handshake = new CliHandshakeResult(
                CliHandshakeStatus.Compatible,
                new CliVersion(2026, 8, 8, 0)),
            CliPath = cliPath,
        };
    }

    private static Task ExecuteAsync(System.Windows.Input.ICommand command) =>
        ((AsyncRelayCommand)command).ExecuteAsync(parameter: null);

    private static SecureString CreateSecureString(string value)
    {
        SecureString secret = new();
        foreach (char character in value)
        {
            secret.AppendChar(character);
        }

        secret.MakeReadOnly();
        return secret;
    }

    private sealed record TestContext(
        SettingsViewModel ViewModel,
        SettingsStore SettingsStore,
        string SettingsPath,
        TestRuntimeCoordinator Coordinator,
        TestConfigClient ConfigClient,
        TestCredentialStore CredentialStore);

    private sealed class TestRuntimeCoordinator(CompanionRuntime current) : ICompanionRuntimeCoordinator
    {
        public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;

        public CompanionRuntime Current { get; private set; } = current;

        public string? FailPath { get; set; }

        public AppSettings? LastSettings { get; private set; }

        public void Replace(CompanionRuntime runtime) => Current = runtime;

        public Task<CompanionRuntime> ApplyAsync(
            AppSettings settings,
            CancellationToken cancellationToken = default)
        {
            LastSettings = settings;
            if (string.Equals(settings.CliPath, FailPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Simulated composition failure.");
            }

            Current = Current with { CliPath = settings.CliPath };
            RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(Current));
            return Task.FromResult(Current);
        }
    }

    private sealed class TestConfigClient(string knowledgeBasePath) : ICortexConfigClient
    {
        public string Folder { get; set; } = knowledgeBasePath;
        public CortexCliContractException? GetException { get; set; }

        public TimeSpan? LastTimeout { get; private set; }

        public Task<CortexConfigSnapshot> GetAsync(
            string cliPath,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            LastTimeout = timeout;
            return GetException is null
                ? Task.FromResult(new CortexConfigSnapshot(
                    true,
                    SnapshotHash,
                    true,
                    Folder,
                    null))
                : Task.FromException<CortexConfigSnapshot>(GetException);
        }

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath,
            string knowledgeBasePathValue,
            string? expectedContentHash,
            bool expectAbsent,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            LastTimeout = timeout;
            Folder = knowledgeBasePathValue;
            return Task.FromResult(new CortexConfigMutationResult(
                CortexConfigMutationStatus.Succeeded,
                true,
                SnapshotHash,
                true,
                true,
                null));
        }
    }

    private sealed class TestSectionRootsClient : ISectionRootsClient
    {
        public SectionRootsSnapshot Snapshot { get; set; } =
            new(true, SnapshotHash, true, null, false, [], null);

        public CortexCliContractException? GetException { get; set; }

        public int GetCount { get; private set; }

        public Task<SectionRootsSnapshot> GetSectionRootsAsync(
            string cliPath,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            GetCount++;
            return GetException is null
                ? Task.FromResult(Snapshot)
                : Task.FromException<SectionRootsSnapshot>(GetException);
        }

        public SectionRootMutationResult? MutationResult { get; set; }

        public int WriteCount { get; private set; }

        public string? LastSection { get; private set; }

        public string? LastRoot { get; private set; }

        public string? LastExpectedHash { get; private set; }

        public bool LastWasClear { get; private set; }

        public Task<SectionRootMutationResult> SetSectionRootAsync(
            string cliPath,
            string section,
            string root,
            string expectedContentHash,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            Record(section, root, expectedContentHash, false);

        public Task<SectionRootMutationResult> ClearSectionRootAsync(
            string cliPath,
            string section,
            string expectedContentHash,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            Record(section, null, expectedContentHash, true);

        private Task<SectionRootMutationResult> Record(string section, string? root, string expectedContentHash, bool clear)
        {
            WriteCount++;
            LastSection = section;
            LastRoot = root;
            LastExpectedHash = expectedContentHash;
            LastWasClear = clear;
            return Task.FromResult(MutationResult ?? throw new AssertFailedException("No section root may be written."));
        }
    }

    private sealed class TestSectionRootConfirmations(bool accept) : ISectionRootConfirmationService
    {
        public int Count { get; private set; }

        public string? LastRoot { get; private set; }

        public bool ConfirmMount(string section, string root)
        {
            Count++;
            LastRoot = root;
            return accept;
        }

        public bool ConfirmUseDefault(string section, string defaultRoot)
        {
            Count++;
            LastRoot = defaultRoot;
            return accept;
        }
    }

    private sealed class NullFileDialogs : IFileDialogService
    {
        public string? SectionRoot { get; init; }

        public string? SelectCliExecutable(string? currentPath) => null;

        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;

        public string? SelectSectionRootDirectory(string section, string? currentPath) => SectionRoot;

        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;
    }

    private sealed class TestCredentialTargetProvider(string? target) : IConfluenceCredentialTargetProvider
    {
        public Task<string?> GetTargetAsync(
            string cliPath,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(target);
    }

    private sealed class TestCredentialStore : IConfluenceCredentialStore
    {
        public int StoreCount { get; private set; }

        public string? TargetName { get; private set; }

        public int SecretLength { get; private set; }

        public Task StoreAsync(
            string targetName,
            SecureString personalAccessToken,
            CancellationToken cancellationToken = default)
        {
            StoreCount++;
            TargetName = targetName;
            SecretLength = personalAccessToken.Length;
            return Task.CompletedTask;
        }
    }
}
