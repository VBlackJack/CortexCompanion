// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Follows Home while reports arrive and updates run.</summary>
public sealed partial class SettingsViewModelTests
{
    [TestMethod]
    public async Task ThreeLinesAreShownUntilAllAreAskedForAndTheBannerLineIsNotRepeated()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.FolderMissing)
        {
            KnowledgeBasePath = temporary.Path,
            MissingSections = ["notes"],
            UnreadableCount = 1,
            Notices = [new("private_config_copy", "copy"), new("environment_override", "ignored"),],
        });
        MainViewModel main = await ReadHomeAsync(temporary, status);

        Assert.AreEqual(AttentionCause.FolderMissing, main.Banner.Cause);
        Assert.DoesNotContain(item => item.Cause == AttentionCause.FolderMissing, main.Attention);
        Assert.HasCount(4, main.Attention);
        Assert.HasCount(3, main.VisibleAttention);
        Assert.IsTrue(main.HasMoreAttention);
        Assert.AreEqual(UiStrings.FormatHomeShowAll(4), main.ShowAllAttentionText);
        await ExecuteAsync(main.ShowAllAttentionCommand);
        Assert.HasCount(4, main.VisibleAttention);
        Assert.IsFalse(main.HasMoreAttention);
    }

    [TestMethod]
    public async Task TheSearchBoxNeedsDocumentsAndNotAnUpToDateIndex()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { IndexPresent = true, Documents = 0 });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        Assert.IsFalse(main.ShowsSearchBox);

        status.Report = new(CortexIndexState.Outdated) { IndexPresent = true, Documents = 2 };
        await ExecuteAsync(main.RefreshOverviewCommand);
        await WaitForHomeAsync(() => main.DocumentsState == DocumentsState.UpdateNeeded);
        Assert.IsTrue(main.ShowsSearchBox);

        main.HomeQuery = "  ";
        await ExecuteAsync(main.SearchFromHomeCommand);
        Assert.AreEqual(NavigationPage.Search, main.CurrentPage);
        Assert.AreEqual(string.Empty, main.Search.Query);
        main.HomeQuery = " words ";
        await ExecuteAsync(main.SearchFromHomeCommand);
        Assert.AreEqual("words", main.Search.Query);
    }

    [TestMethod]
    public async Task TheFirstStepsLeaveOnceDoneAndDoNotComeBack()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Never) { KnowledgeBasePath = temporary.Path });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        Assert.IsTrue(main.ShowsGuide);

        status.Report = new(CortexIndexState.Current) { KnowledgeBasePath = temporary.Path, IndexPresent = true };
        await ExecuteAsync(main.RefreshOverviewCommand);
        await WaitForHomeAsync(() => !main.ShowsGuide);

        status.Report = new(CortexIndexState.Never) { KnowledgeBasePath = temporary.Path };
        await ExecuteAsync(main.RefreshOverviewCommand);
        await WaitForHomeAsync(() => main.DocumentsState == DocumentsState.UpdateNeeded);
        Assert.IsFalse(main.ShowsGuide);
    }

    [TestMethod]
    public async Task AnUpdateOfAnotherProgramIsWatchedUntilItEnds()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { UpdateInProgress = true });
        TaskCompletionSource pause = new();
        int pauses = 0;
        MainViewModel main = await ReadHomeAsync(temporary, status, delay: (_, token) =>
        {
            pauses++;
            return pause.Task.WaitAsync(token);
        });
        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
        Assert.AreEqual(UiStrings.FlowOtherUpdate, main.SourceProgress);
        Assert.AreEqual(1, pauses);

        status.Report = new(CortexIndexState.Current);
        pause.SetResult();
        await WaitForHomeAsync(() => main.DocumentsState == DocumentsState.Ready);
        Assert.AreEqual(string.Empty, main.SourceProgress);
    }

    [TestMethod]
    public async Task AReportThatCannotBeReadThreeTimesNoLongerSaysInProgress()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { UpdateInProgress = true });
        MainViewModel main = await ReadHomeAsync(temporary, status,
            delay: (_, token) => Task.Delay(1, token));

        status.Report = null;

        await WaitForHomeAsync(() => main.DocumentsState != DocumentsState.Updating);
    }

    [TestMethod]
    [DataRow(2, 0, 0)]
    [DataRow(0, 2, 1)]
    public async Task AnUpdateRefusedByAnotherOneWaitsWithoutAnyFailure(int download, int documents, int indexes)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, download) { LocalExit = documents };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        await ExecuteAsync(main.UpdateDocumentsCommand);

        Assert.AreEqual(indexes, runs.Indexes);
        Assert.AreEqual(UiStrings.FlowOtherUpdate, main.SourceProgress);
        Assert.IsFalse(main.Pages.HasSourceError);
        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
        Assert.IsEmpty(main.Attention);
    }

    [TestMethod]
    [DataRow(0, 1, true)]
    [DataRow(5, 0, false)]
    public async Task ACurrentReportForgetsAFailedPreparationButNotAFailedDownload(int download, int documents, bool forgotten)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, download) { LocalExit = documents };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Outdated));
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreNotEqual(string.Empty, main.SourceProgress);
        Assert.IsTrue(main.Pages.HasSourceError);

        // The reading must be later than the failure, not at the same tick of the clock.
        main.Clock = () => DateTimeOffset.Now.AddMinutes(1);
        status.Report = new(CortexIndexState.Current);
        await ExecuteAsync(main.RefreshOverviewCommand);
        await WaitForHomeAsync(() => status.Reads > 1 && (main.SourceProgress.Length == 0) == forgotten);
        // The same button reads the files of the screens: the test folder is removed once they are closed.
        await WaitForHomeAsync(() => !main.Sync.IsBusy && !main.Settings.IsBusy);

        Assert.AreEqual(!forgotten, main.Pages.HasSourceError);
    }

    [TestMethod]
    public async Task ApplyingSourcesWithoutConfluenceRequiresNoDownload()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0);
        string cli = temporary.CreateFakeCli();
        await using SyncViewModel sync = new(runs, cli, Path.Combine(temporary.Path, "absent.toml"), null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        runs.LocalContext = null;
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);

        await main.Pages.ApplySourcesAsync!();

        Assert.AreEqual(1, runs.Indexes);
        Assert.AreNotEqual(UiStrings.FlowCollectionUnavailable, main.SourceProgress);
    }

    [TestMethod]
    public async Task NothingIsWatchedWhileTheUpdateOfThisWindowRuns()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { CollectionGate = new() };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Outdated));
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: status);
        int pauses = 0;
        MainViewModel main = new(context.Coordinator, context.ViewModel)
        {
            Delay = (_, token) =>
            {
                pauses++;
                return Task.Delay(Timeout.Infinite, token);
            },
        };
        Task update = ExecuteAsync(main.UpdateDocumentsCommand);
        await WaitForHomeAsync(() => runs.Collections == 1);

        status.Report = new(CortexIndexState.Outdated) { UpdateInProgress = true };
        await context.Coordinator.Current.Status!.ReadAsync();

        Assert.AreEqual(0, pauses);
        status.Report = new(CortexIndexState.Current);
        runs.CollectionGate.SetResult();
        await update;
    }

    [TestMethod]
    public async Task AFailedPreparationEndsWhenALaterRunSucceeds()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { LocalExit = 1 };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel)
        {
            Clock = () => DateTimeOffset.Now.AddMinutes(-1),
        };
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.IsTrue(main.Pages.HasSourceError);

        runs.LocalExit = 0;
        await ExecuteAsync(main.Sync.SyncCommand);

        await WaitForHomeAsync(() => main.SourceProgress.Length == 0);
        Assert.IsFalse(main.Pages.HasSourceError);
        Assert.AreNotEqual(DocumentsState.NeedsAttention, main.DocumentsState);
    }

    [TestMethod]
    public void AnErrorFoundWhileReadingTheSourcesIsNotForgotten()
    {
        PagesViewModel pages = new(null, null, null, null, null, []);
        typeof(PagesViewModel)
            .GetMethod("SetSourceError", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(pages, ["unreadable"]);

        pages.ForgetUpdateFailure();

        Assert.IsTrue(pages.HasSourceError);
    }

    private static async Task<MainViewModel> ReadHomeAsync(
        TemporaryDirectory temporary, StatusStub status, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        TestContext context = await CreateInitializedContextAsync(
            temporary, temporary.CreateFakeCli(), status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel)
        {
            Delay = delay ?? ((_, token) => Task.Delay(Timeout.Infinite, token)),
        };
        await context.Coordinator.Current.Status!.ReadAsync();
        return main;
    }

    private static async Task WaitForHomeAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline) { Assert.Fail("Home did not reach the expected state."); }
            await Task.Delay(10);
        }
    }

    private sealed class StatusStub(CortexStatusSnapshot report) : ICortexStatusClient
    {
        public CortexStatusSnapshot? Report { get; set; } = report;

        public int Reads { get; private set; }

        public Task<CortexStatusReading> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Report is null
                ? new CortexStatusReading(CortexStatusOutcome.Failed, null)
                : new CortexStatusReading(CortexStatusOutcome.Available, Report));
        }
    }
}
