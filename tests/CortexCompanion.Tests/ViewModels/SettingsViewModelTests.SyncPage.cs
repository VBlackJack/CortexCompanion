// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers what the Synchronization page shows during and after an update.</summary>
public sealed partial class SettingsViewModelTests
{
    [TestMethod]
    [DataRow(0, 0, false, false, "Download:Done,Index:Done")]
    [DataRow(5, 0, false, false, "Download:Failed,Index:Done")]
    [DataRow(0, 1, false, false, "Download:Done,Index:Failed")]
    [DataRow(0, 0, true, false, "Download:Stopped,Index:Waiting")]
    [DataRow(0, 0, false, true, "Download:Done,Index:Stopped")]
    public async Task AFinishingUpdateLosesNothingAndKeepsItsStepsEnded(
        int download, int documents, bool stopsDownload, bool stopsDocuments, string expected)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, download)
        { LocalExit = documents, CollectionCancelled = stopsDownload, IndexCancelled = stopsDocuments };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        HeldStatus status = new(new(CortexIndexState.Current));
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await context.Coordinator.Current.Status!.ReadAsync();
        status.Hold();

        Task update = ExecuteAsync(main.UpdateDocumentsCommand);
        await WaitForHomeAsync(() => status.IsAsked);

        Assert.IsTrue(main.IsUpdateInProgress);
        Assert.AreEqual(expected, Describe(main.UpdateSteps));
        Assert.IsFalse(main.ClosingLosesAStep);
        Assert.AreEqual(string.Empty, main.ClosingLine);
        Assert.IsFalse(main.ShowsSyncBanner);

        status.Release();
        await update.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.IsTrue(main.ShowsSyncBanner);
        Assert.IsEmpty(main.UpdateSteps);
    }

    [TestMethod]
    public async Task TheNextUpdateStillLosesItsStepBeforeTheDocumentsRun()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        for (int update = 1; update <= 2; update++)
        {
            runs.LocalStartGate = new();
            Task running = ExecuteAsync(main.UpdateDocumentsCommand);
            await WaitForHomeAsync(() => runs.Indexes == update);

            Assert.IsTrue(main.ClosingLosesAStep, $"Update {update}: the documents run has not started.");

            runs.LocalStartGate.SetResult();
            await running.WaitAsync(TimeSpan.FromSeconds(20));
            Assert.IsFalse(main.ClosingLosesAStep);
        }
    }

    [TestMethod]
    public async Task AnOldResultIsNotShownAndTheOneOfAnUpdateStartedHereIs()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Latest = Ended(ScriptedRuns.Handle("old", SyncRunKind.LocalDocuments), 0);
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Current));
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await context.Coordinator.Current.Status!.ReadAsync();

        Assert.IsTrue(sync.ShowsRunResult);
        Assert.IsFalse(main.ShowsResultLine);

        await ExecuteAsync(sync.SyncCommand);
        Assert.IsTrue(main.ShowsResultLine);
        await ExecuteAsync(sync.RefreshCommand);
        Assert.IsTrue(main.ShowsResultLine, "A refresh of the followed run keeps its result.");

        status.Report = new(CortexIndexState.Current) { UpdateInProgress = true };
        await context.Coordinator.Current.Status!.ReadAsync();
        Assert.IsFalse(main.ShowsResultLine, "Documents being updated say nothing of an ended run.");

        status.Report = new(CortexIndexState.Current);
        await context.Coordinator.Current.Status!.ReadAsync();
        runs.Latest = Ended(ScriptedRuns.Handle("scheduled", SyncRunKind.LocalDocuments), 0);
        await ExecuteAsync(sync.RefreshCommand);
        Assert.IsFalse(main.ShowsResultLine, "Another ended run is not the one followed here.");
    }

    [TestMethod]
    public async Task ARunFollowedFromItsMiddleToItsEndShowsItsResult()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        SyncRunHandle handle = ScriptedRuns.Handle("found", SyncRunKind.LocalDocuments);
        runs.Latest = Running(handle, string.Empty);
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);

        await sync.InitializeAsync(false, CancellationToken.None);
        await WaitForHomeAsync(() => !sync.IsSyncRunning);

        Assert.IsTrue(sync.IsResultOfThisWindow);
    }

    [TestMethod]
    public async Task ARefusedUpdateIsSaidOnlyWhileTheOtherOneRuns()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new() { Refuses = true };
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Current));
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await context.Coordinator.Current.Status!.ReadAsync();
        await ExecuteAsync(sync.SyncCommand);

        status.Report = new(CortexIndexState.Current) { UpdateInProgress = true };
        await context.Coordinator.Current.Status!.ReadAsync();
        await WaitForHomeAsync(() => !sync.IsBusy);
        Assert.AreEqual(UiStrings.SyncLocked, main.ResultLine);
        Assert.IsTrue(main.ShowsResultLine);

        // The page is not refreshed by hand: the end of the other update is enough to hide the sentence.
        status.Report = new(CortexIndexState.Current);
        await context.Coordinator.Current.Status!.ReadAsync();
        await WaitForHomeAsync(() => !sync.IsBusy);
        Assert.AreEqual(DocumentsState.Ready, main.DocumentsState);
        Assert.IsFalse(main.ShowsResultLine);
    }

    [TestMethod]
    public async Task TheSentenceTheBannerGivesIsNotRepeatedBelow()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Answer = handle => Ended(handle, 1);
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Outdated));
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await context.Coordinator.Current.Status!.ReadAsync();

        await ExecuteAsync(sync.SyncCommand);

        Assert.AreEqual(AttentionCause.LastUpdateFailed, main.Banner.Cause);
        Assert.AreEqual(UiStrings.SyncFailed, main.Banner.Detail);
        Assert.AreEqual(UiStrings.SyncFailed, main.ResultLine, "The hidden line keeps announcing.");
        Assert.IsFalse(main.ShowsResultLine);
    }

    [TestMethod]
    [DataRow(5, false, nameof(UiStrings.SyncRemoteFailed))]
    [DataRow(0, true, nameof(UiStrings.FlowCollectionUnavailable))]
    public async Task AFailedDownloadKeepsItsSentenceAndSuccessIsNeverSaid(int download, bool unavailable, string resource)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, download);
        await using SyncViewModel sync = unavailable
            ? new(runs, temporary.CreateFakeCli(), null, null, [])
            : CreateConfluenceSync(temporary, runs, out _);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        List<string> said = [];
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ResultLine)) { said.Add(main.ResultLine); }
        };
        string expected = (string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!;

        await ExecuteAsync(unavailable ? main.CollectSourceCommand : main.UpdateDocumentsCommand);

        Assert.AreEqual(expected, main.ResultLine);
        Assert.AreEqual(expected, said[^1]);
        Assert.IsTrue(main.ShowsResultLine);
        Assert.IsFalse(said.Contains(UiStrings.SyncSucceeded), string.Join(" | ", said.Distinct()));
    }

    [TestMethod]
    public async Task ASlowFolderOffersTheUpdateInPlaceOfRefresh()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Unknown) { Changes = new(false, 0, 0, 0, []) });
        MainViewModel main = await ReadHomeAsync(temporary, status);

        Assert.AreEqual(HomeAction.Refresh, main.Banner.Action, "Home keeps its button.");
        Assert.AreEqual(UiStrings.ExperienceUpdate, main.SyncActionLabel);
        Assert.AreSame(main.UpdateDocumentsCommand, main.SyncActionCommand);
        Assert.IsTrue(main.ShowsUpdateHelp);
        Assert.IsFalse(main.ShowsSecondUpdate);
    }

    [TestMethod]
    public async Task AnotherActionOfTheBannerGetsTheUpdateAsASecondButton()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Unknown)
        { LastUsableUpdateAt = DateTimeOffset.Now.AddDays(-1), MissingSections = ["notes"] });
        MainViewModel main = await ReadHomeAsync(temporary, status);

        Assert.AreEqual(UiStrings.HomeOpenSettings, main.SyncActionLabel);
        Assert.IsTrue(main.ShowsSecondUpdate);
        Assert.IsTrue(main.ShowsUpdateHelp);

        status.Report = new(CortexIndexState.Unknown) { Notices = [new("folder_empty", null)] };
        await ExecuteAsync(main.RefreshUpdateCommand);
        Assert.IsFalse(main.ShowsSecondUpdate);
        Assert.IsFalse(main.ShowsUpdateHelp);
        Assert.AreEqual(UiStrings.HomeOpenSettings, main.SyncActionLabel);
    }

    [TestMethod]
    public async Task TheRefreshOfTheBannerStaysGreyedUntilTheAnswer()
    {
        using TemporaryDirectory temporary = new();
        HeldStatus status = new(new(CortexIndexState.RebuildRequired) { RebuildReasons = ["embedding"] });
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await context.Coordinator.Current.Status!.ReadAsync();
        Assert.AreEqual(HomeAction.Refresh, main.Banner.Action);
        Assert.AreSame(main.RefreshUpdateCommand, main.SyncActionCommand);
        status.Hold();

        Task refresh = ExecuteAsync(main.SyncActionCommand);
        await WaitForHomeAsync(() => status.IsAsked);
        Assert.IsFalse(main.SyncActionCommand.CanExecute(null));

        status.Release();
        await refresh.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.IsTrue(main.SyncActionCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task ANewRunIsAnnouncedFromItsStart()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Latest = Ended(ScriptedRuns.Handle("old", SyncRunKind.LocalDocuments), 0, Record("indexation", 10, 10));
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        List<string> announced = Announcements(sync);
        TaskCompletionSource end = new();
        runs.Answer = handle => end.Task.IsCompleted ? Ended(handle, 0) : Running(handle, Record("indexation", 1, 10));

        Task run = ExecuteAsync(sync.SyncCommand);
        await WaitForHomeAsync(() => sync.ProgressText.Length > 0);
        string first = sync.ProgressText;
        end.SetResult();
        await run.WaitAsync(TimeSpan.FromSeconds(20));

        CollectionAssert.Contains(announced, first);
    }

    [TestMethod]
    public async Task ARunFoundByARefreshIsAnnouncedFromItsStart()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Latest = Ended(ScriptedRuns.Handle("old", SyncRunKind.LocalDocuments), 0, Record("indexation", 10, 10));
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        List<string> announced = Announcements(sync);

        runs.Latest = Ended(ScriptedRuns.Handle("next", SyncRunKind.LocalDocuments), 0, Record("indexation", 1, 10));
        await ExecuteAsync(sync.RefreshCommand);

        CollectionAssert.Contains(announced, UiStrings.FormatProgress(UiStrings.ProgressIndexation, 1, 10));
    }

    [TestMethod]
    [DataRow(SyncRunKind.LocalDocuments, nameof(UiStrings.ProgressIndexation))]
    [DataRow(SyncRunKind.Confluence, nameof(UiStrings.SyncStarting))]
    public async Task ARunWithoutARecordMovesAndIsAnnouncedByItsKind(SyncRunKind kind, string resource)
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Latest = Running(ScriptedRuns.Handle("run", kind), string.Empty);
        runs.Answer = handle => Running(handle, string.Empty);
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        List<string> announced = Announcements(sync);
        string expected = (string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!;

        await sync.InitializeAsync(false, CancellationToken.None);

        Assert.IsTrue(sync.HasProgress);
        Assert.IsTrue(sync.IsProgressIndeterminate);
        Assert.AreEqual(expected, sync.ProgressText);
        CollectionAssert.Contains(announced, expected);
    }

    [TestMethod]
    public async Task TheListingOfThePagesHasNoCounter()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Latest = Running(ScriptedRuns.Handle("run", SyncRunKind.Confluence), Record("enumeration", 0, 1));
        runs.Answer = handle => Running(handle, Record("enumeration", 0, 1));
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);

        await sync.InitializeAsync(false, CancellationToken.None);

        Assert.AreEqual(UiStrings.ProgressEnumeration, sync.ProgressText);
        Assert.IsTrue(sync.HasProgress);
        Assert.IsTrue(sync.IsProgressIndeterminate);
    }

    [TestMethod]
    public async Task TheEndOfAnUpdateOfAnotherProgramIsAnnouncedOnThePage()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { UpdateInProgress = true });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForHomeAsync(() => !main.Sync.IsBusy);
        Assert.AreEqual(string.Empty, main.SyncBannerAnnouncement, "Opening the page is not a change.");

        status.Report = new(CortexIndexState.Current);
        await ExecuteAsync(main.RefreshUpdateCommand);
        await WaitForHomeAsync(() => main.DocumentsState == DocumentsState.Ready);
        Assert.AreEqual(UiStrings.HomeReadyTitle, main.SyncBannerAnnouncement);

        main.NavigateCommand.Execute(NavigationPage.Settings);
        status.Report = new(CortexIndexState.Outdated);
        await ExecuteAsync(main.RefreshUpdateCommand);
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        Assert.AreEqual(string.Empty, main.SyncBannerAnnouncement);
        await WaitForHomeAsync(() => !main.Sync.IsBusy && !main.Settings.IsBusy);
    }

    [TestMethod]
    public async Task ThePageDoesNotRepeatTheDateOfTheLastUpdate()
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset at = DateTimeOffset.Now.AddHours(-2);
        StatusStub status = new(new(CortexIndexState.Current) { Documents = 3, LastUsableUpdateAt = at });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        string date = UiStrings.FormatHomeLastUpdate(UiStrings.FormatHomeDate(at, main.Clock()));

        Assert.Contains(date, main.Banner.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(date, main.SyncBannerDetail, StringComparison.Ordinal);
        Assert.Contains(UiStrings.FormatHomeDocuments(3), main.SyncBannerDetail, StringComparison.Ordinal);
        Assert.AreEqual(date, main.LastUpdateLine);
    }

    [TestMethod]
    public async Task AWorkerGoneWithoutAResultIsSaidToBeInterrupted()
    {
        using TemporaryDirectory temporary = new();
        string root = Path.Combine(temporary.Path, "runs");
        string run = Path.Combine(root, "run");
        await SyncRunPersistence.WriteJsonAtomicAsync(Path.Combine(run, SyncRunPersistence.WorkerStateFileName),
            new SyncWorkerState { RunId = "run", WorkerProcessId = int.MaxValue, WorkerStartedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        SyncRunCoordinator coordinator = new(root, Path.Combine(temporary.Path, "companion.exe"));
        await using SyncViewModel sync = new(coordinator, temporary.CreateFakeCli(), null, null, []);

        await sync.InitializeAsync(false, CancellationToken.None);

        Assert.AreEqual(
            string.Join(Environment.NewLine, UiStrings.HomeInterruptedTitle, UiStrings.HomeInterruptedDetail),
            sync.RunResult);

        // A result that cannot be read is another matter: reading it again may work.
        await File.WriteAllTextAsync(Path.Combine(run, SyncRunPersistence.ResultFileName), "{ damaged");
        await ExecuteAsync(sync.RefreshCommand);
        Assert.AreEqual(UiStrings.SyncRunUnknown, sync.RunResult);
    }

    [TestMethod]
    public async Task TheCardsOfThePreviousDownloadLeaveWhileANewOneIsUnderWay()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { CollectionGate = new() };
        string cli = temporary.CreateFakeCli();
        string config = Path.Combine(temporary.Path, "confluence.toml");
        await File.WriteAllTextAsync(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n");
        string health = Path.Combine(temporary.Path, "health.json");
        await File.WriteAllTextAsync(health, IngestionHealthReaderTests.ValidJson("error", "transient_retries_exhausted"));
        IngestionPathResolution path = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
            IngestionPathOrigin.Default, "default", health);
        await using SyncViewModel sync = new(runs, cli, config, path, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        Task update = ExecuteAsync(main.UpdateDocumentsCommand);
        await WaitForHomeAsync(() => sync.IsSyncRunning);
        Assert.IsFalse(main.ConfluenceAttention.Any(item => item.Cause == AttentionCause.ConfluenceDownloadFailed));

        runs.CollectionGate!.SetResult();
        await update.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.IsTrue(main.ConfluenceAttention.Any(item => item.Cause == AttentionCause.ConfluenceDownloadFailed) ||
            main.Banner.Cause == AttentionCause.ConfluenceDownloadFailed);
    }

    [TestMethod]
    public async Task TheFolderOfTheDownloadedPagesNeedsADownload()
    {
        using TemporaryDirectory temporary = new();
        string health = Path.Combine(temporary.Path, "health.json");
        IngestionPathResolution path = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
            IngestionPathOrigin.Default, "default", health);
        await using SyncViewModel sync = new(new ScriptedRuns(), temporary.CreateFakeCli(), null, path, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        Assert.IsFalse(sync.HasDownloadedPages);
        List<string?> raised = [];
        sync.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        await File.WriteAllTextAsync(health, IngestionHealthReaderTests.ValidJson("ok", null));
        await ExecuteAsync(sync.RefreshCommand);

        Assert.IsTrue(sync.HasDownloadedPages);
        CollectionAssert.Contains(raised, nameof(SyncViewModel.HasDownloadedPages));
    }

    private static string Describe(IReadOnlyList<UpdateStep> steps) =>
        string.Join(",", steps.Select(step => $"{step.Kind}:{step.State}"));

    private static List<string> Announcements(SyncViewModel sync)
    {
        List<string> announced = [];
        sync.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SyncViewModel.ProgressAnnouncement)) { announced.Add(sync.ProgressAnnouncement); }
        };
        return announced;
    }

    private static string Record(string phase, int current, int total) =>
        $"CORTEX_PROGRESS {{\"contract_version\":1,\"current\":{current},\"phase\":\"{phase}\",\"total\":{total}}}";

    private static SyncRunSnapshot Running(SyncRunHandle handle, string standardError) =>
        new(handle, standardError, string.Empty, true, false, false, null, null);

    private static SyncRunSnapshot Ended(SyncRunHandle handle, int exitCode, string standardError = "") =>
        new(handle, standardError, "{}", false, true, false, exitCode, null);

    /// <summary>A status whose next answers can be held back.</summary>
    private sealed class HeldStatus(CortexStatusSnapshot report) : ICortexStatusClient
    {
        private TaskCompletionSource? _gate;

        public bool IsAsked { get; private set; }

        public void Hold()
        {
            _gate = new();
            IsAsked = false;
        }

        public void Release() => _gate?.SetResult();

        public async Task<CortexStatusReading> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (_gate is { } gate)
            {
                IsAsked = true;
                await gate.Task;
            }

            return new CortexStatusReading(CortexStatusOutcome.Available, report);
        }
    }

    /// <summary>Runs whose observations the test writes.</summary>
    private sealed class ScriptedRuns : ISyncRunCoordinator
    {
        private int _started;

        public SyncRunSnapshot? Latest { get; set; }

        public bool Refuses { get; set; }

        public bool FailsToStart { get; set; }

        public Func<SyncRunHandle, SyncRunSnapshot> Answer { get; set; } = handle => Ended(handle, 0);

        public static SyncRunHandle Handle(string runId, SyncRunKind kind) =>
            new(runId, Path.GetTempPath(), Environment.ProcessId, DateTimeOffset.UtcNow, kind);

        public Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken) =>
            Start(SyncRunKind.LocalDocuments);

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath, string confluenceConfigPath, bool force, CancellationToken cancellationToken) =>
            Start(SyncRunKind.Confluence);

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) => Task.FromResult(Latest);

        public Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken)
        {
            SyncRunSnapshot snapshot = Answer(handle);
            Latest = snapshot;
            return Task.FromResult(snapshot);
        }

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private Task<SyncRunHandle> Start(SyncRunKind kind) =>
            FailsToStart ? Task.FromException<SyncRunHandle>(new SyncWorkerLaunchException("test", new IOException()))
            : Refuses ? Task.FromException<SyncRunHandle>(new SyncRunAlreadyActiveException())
            : Task.FromResult(Handle($"started-{++_started}", kind));
    }
}
