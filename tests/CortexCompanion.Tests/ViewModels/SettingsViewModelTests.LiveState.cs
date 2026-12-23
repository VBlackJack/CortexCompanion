// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers that the state on Home and Synchronization follows what really runs.</summary>
public sealed partial class SettingsViewModelTests
{
    [TestMethod]
    [DataRow(NavigationPage.Home)]
    [DataRow(NavigationPage.Settings)]
    public async Task AnAutomaticUpdateUnderWayIsAnUpdateUntilItEnds(NavigationPage page)
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        main.NavigateCommand.Execute(page);
        DateTimeOffset tomorrow = follow.Now.AddDays(1);

        await follow.PublishAsync(TaskAt(tomorrow) with { IsRunning = true });

        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
        Assert.AreEqual(UiStrings.HomeAutomaticRunning, main.Banner.Detail);
        Assert.AreEqual(UiStrings.HomeAutomaticRunning, main.SyncBannerDetail);

        follow.Scheduler.Snapshot = TaskAt(tomorrow);
        follow.Pauses.End();

        Assert.AreEqual(DocumentsState.Ready, main.DocumentsState);
    }

    [TestMethod]
    public async Task ARunningTaskOfSomeoneElseIsNotOurUpdate()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);

        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true, IsOwned = false });

        Assert.AreEqual(DocumentsState.Ready, follow.Main.DocumentsState);
    }

    [TestMethod]
    public async Task ARunningTaskOfSomeoneElseDoesNotNameTheAutomaticUpdate()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        follow.Status.Report = new(CortexIndexState.Current) { Documents = 1, UpdateInProgress = true };
        await StatusOf(main).ReadAsync();

        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true, IsOwned = false });

        Assert.AreEqual(UiStrings.HomeOtherProgram, main.Banner.Detail);
        Assert.AreEqual(UiStrings.HomeOtherProgram, main.SyncBannerDetail);
    }

    [TestMethod]
    public async Task ATaskThatCannotBeReadAnyMoreIsNotSaidToRun()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true });
        int statusReads = follow.Status.Reads;

        follow.Scheduler.Fails = true;
        follow.Pauses.End();
        follow.Pauses.End();
        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
        follow.Pauses.End();

        Assert.AreEqual(DocumentsState.Ready, main.DocumentsState);
        Assert.AreEqual(statusReads + 1, follow.Status.Reads);

        // A task that answers again is believed again.
        follow.Scheduler.Fails = false;
        follow.Pauses.End();
        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AStepRefusedWithNothingSeenRunningIsSaidUntilThePageIsLeft(bool refusedAtStart)
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new() { Refuses = refusedAtStart };
        runs.Latest = Ended(ScriptedRuns.Handle("old", SyncRunKind.LocalDocuments), 0);
        runs.Answer = handle => Ended(handle, 2);
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        using Follow follow = await Follow.CreateAsync(temporary, sync);
        MainViewModel main = follow.Main;
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForHomeAsync(() => !sync.IsBusy);
        List<string> said = [];
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ResultLine)) { said.Add(main.ResultLine); }
        };

        await ExecuteAsync(sync.SyncCommand);
        await WaitForHomeAsync(() => main.ResultLine == UiStrings.SyncStepRefused);

        Assert.IsTrue(main.ShowsResultLine);
        CollectionAssert.DoesNotContain(said, UiStrings.SyncLocked, "Nothing is seen running.");

        main.NavigateCommand.Execute(NavigationPage.Settings);
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForHomeAsync(() => !sync.IsBusy);
        Assert.AreNotEqual(UiStrings.SyncStepRefused, main.ResultLine);
    }

    [TestMethod]
    public async Task TheNextStartEndsTheSentenceOfARefusedStep()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new() { Refuses = true };
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        using Follow follow = await Follow.CreateAsync(temporary, sync);
        MainViewModel main = follow.Main;
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForHomeAsync(() => !sync.IsBusy);
        await ExecuteAsync(sync.SyncCommand);
        await WaitForHomeAsync(() => main.ResultLine == UiStrings.SyncStepRefused);

        runs.Refuses = false;
        await ExecuteAsync(sync.SyncCommand);

        Assert.AreEqual(UiStrings.SyncSucceeded, main.ResultLine);
    }

    [TestMethod]
    public async Task AStepRefusedByTheAutomaticUpdateLeavesThePageFollowingIt()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new() { Refuses = true };
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);
        using Follow follow = await Follow.CreateAsync(temporary, sync);
        MainViewModel main = follow.Main;
        main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForHomeAsync(() => !sync.IsBusy);
        follow.Scheduler.Snapshot = TaskAt(follow.Now.AddDays(1)) with { IsRunning = true };

        await ExecuteAsync(sync.SyncCommand);
        await WaitForHomeAsync(() => main.DocumentsState == DocumentsState.Updating && !sync.IsBusy);

        Assert.AreNotEqual(UiStrings.SyncStepRefused, main.ResultLine);
    }

    [TestMethod]
    public async Task ARefusedUpdateWaitsForTheAutomaticOneThatRefusedIt()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 2);
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out _);
        await sync.InitializeAsync(false, CancellationToken.None);
        using Follow follow = await Follow.CreateAsync(temporary, sync);
        MainViewModel main = follow.Main;
        // The watch of the documents and the follow of the task each have a pause of their own.
        List<TaskCompletionSource> pauses = [];
        main.Delay = (_, token) =>
        {
            TaskCompletionSource pause = new();
            pauses.Add(pause);
            token.Register(() => pause.TrySetCanceled(token));
            return pause.Task;
        };
        DateTimeOffset tomorrow = follow.Now.AddDays(1);
        follow.Scheduler.Snapshot = TaskAt(tomorrow) with { IsRunning = true };
        int reads = follow.Scheduler.Reads;

        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(reads + 1, follow.Scheduler.Reads, "The task is read at the refusal.");

        follow.Now = follow.Now.AddMinutes(5);
        await StatusOf(main).ReadAsync();
        Assert.AreEqual(UiStrings.FlowOtherUpdate, main.SourceProgress);

        follow.Scheduler.Snapshot = TaskAt(tomorrow);
        foreach (TaskCompletionSource pause in pauses.ToArray()) { pause.TrySetResult(); }
        await WaitForHomeAsync(() => !main.Sync.IsBusy);
        await StatusOf(main).ReadAsync();
        Assert.AreEqual(string.Empty, main.SourceProgress);
    }

    [TestMethod]
    public async Task TheSentenceOfAFailedDownloadIsForTheLastStartOnly()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Answer = handle => Ended(handle, handle.RunKind == SyncRunKind.Confluence ? 5 : 0);
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out _);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(UiStrings.SyncRemoteFailed, main.ResultLine);

        // A start that fails leaves no run behind, and is an answer of its own.
        runs.FailsToStart = true;
        await ExecuteAsync(sync.SyncCommand);
        Assert.AreEqual(UiStrings.SyncLaunchFailed, main.ResultLine);

        runs.FailsToStart = false;
        await ExecuteAsync(sync.SyncCommand);
        Assert.AreEqual(UiStrings.SyncSucceeded, main.ResultLine);
    }

    [TestMethod]
    public async Task ARunSeenAfterAFailedDownloadReplacesItsSentence()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        runs.Answer = handle => Ended(handle, handle.RunKind == SyncRunKind.Confluence ? 5 : 0);
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out _);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);

        runs.Latest = Ended(ScriptedRuns.Handle("elsewhere", SyncRunKind.LocalDocuments), 0);
        await ExecuteAsync(sync.RefreshCommand);

        Assert.AreEqual(UiStrings.SyncSucceeded, main.ResultLine);
    }

    [TestMethod]
    public async Task NothingOlderIsSaidWhileAnUpdateOrAStepStarts()
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out _);
        await sync.InitializeAsync(false, CancellationToken.None);
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), sync);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(UiStrings.SyncSucceeded, sync.RunResult);
        List<string> said = [];
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ResultLine)) { said.Add(main.ResultLine); }
        };

        // The download of the second update gives its first state: the line stays empty until then.
        runs.Answer = handle => Ended(handle, handle.RunKind == SyncRunKind.Confluence ? 5 : 0);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.IsFalse(said.Contains(UiStrings.SyncSucceeded), string.Join(" | ", said));

        runs.Answer = handle => Ended(handle, 0);
        await ExecuteAsync(sync.SyncCommand);
        said.Clear();
        await ExecuteAsync(sync.ConfluenceSyncCommand);
        CollectionAssert.DoesNotContain(said, UiStrings.SyncSucceeded, string.Join(" | ", said));
        Assert.AreEqual(UiStrings.SyncDownloadSucceeded, main.ResultLine);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ARunMissedDuringASleepIsAwaitedUntilWindowsStartsIt(bool neverRan)
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        DateTimeOffset due = follow.Now.AddHours(2);
        await follow.PublishAsync(TaskAt(due));
        ScheduledTaskSnapshot late = TaskAt(due.AddDays(1)) with { LastRunTime = neverRan ? null : due.AddDays(-1) };
        int reads = follow.Scheduler.Reads;
        int statusReads = follow.Status.Reads;

        follow.Now = due.AddHours(6);
        follow.Scheduler.Snapshot = late;
        // A pause that is not waited for would read again and again as time passes.
        follow.Scheduler.OnRead = () => follow.Now = follow.Now.AddMinutes(1);
        follow.Pauses.End();

        Assert.AreEqual(reads + 1, follow.Scheduler.Reads);
        Assert.AreEqual(TimeSpan.FromSeconds(30), follow.Pauses.Last);
        Assert.AreEqual(statusReads, follow.Status.Reads);

        follow.Scheduler.Snapshot = late with { IsRunning = true };
        follow.Pauses.End();
        Assert.AreEqual(DocumentsState.Updating, follow.Main.DocumentsState);
        follow.Scheduler.Snapshot = late with { LastRunTime = due.AddHours(6) };
        follow.Pauses.End();

        Assert.AreEqual(statusReads + 1, follow.Status.Reads);
        Assert.AreEqual(TimeSpan.FromMinutes(1), follow.Pauses.Last, "The next time is awaited.");
    }

    [TestMethod]
    public async Task ARunThatWindowsNeverStartsIsNotAwaitedForEver()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        DateTimeOffset due = follow.Now.AddHours(2);
        await follow.PublishAsync(TaskAt(due));
        int statusReads = follow.Status.Reads;
        follow.Now = due.AddHours(6);
        follow.Scheduler.Snapshot = TaskAt(due.AddDays(1));
        follow.Pauses.End();

        follow.Now = follow.Now.AddMinutes(14);
        follow.Pauses.End();
        Assert.AreEqual(statusReads, follow.Status.Reads);
        follow.Now = follow.Now.AddMinutes(2);
        follow.Pauses.End();

        Assert.AreEqual(statusReads + 1, follow.Status.Reads);
        Assert.AreEqual(TimeSpan.FromMinutes(1), follow.Pauses.Last);
    }

    [TestMethod]
    public async Task AnIndexThatNeverWasShowsNoDateOfALastUpdate()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Never) { KnowledgeBasePath = temporary.Path });
        MainViewModel main = await ReadHomeAsync(temporary, status);

        // What the run files of Companion still remember.
        SetProperty(main.Sync, nameof(SyncViewModel.Freshness),
            main.Sync.Freshness with { LastIndexAt = DateTimeOffset.Now.AddDays(-1) });

        Assert.AreEqual(string.Empty, main.LastUpdateLine);
        Assert.AreEqual(UiStrings.ValueUnknown, main.LastUpdateText);
    }

    [TestMethod]
    public async Task TheCardOfTheFolderGivesTheLastUpdateThatHomeGivesWhenTheReportHasNone()
    {
        using TemporaryDirectory temporary = new();
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(CortexIndexState.Current) { Documents = 1, KnowledgeBasePath = temporary.Path }));
        DateTimeOffset now = Noon();
        main.Clock = () => now;
        DateTimeOffset at = now.AddDays(-1);

        SetProperty(main.Sync, nameof(SyncViewModel.Freshness), main.Sync.Freshness with { LastIndexAt = at });

        Assert.AreEqual(UiStrings.FormatSourcesLastUpdate(UiStrings.FormatHomeDate(at, now)), main.Settings.LastUpdateText);
        Assert.IsTrue(main.Settings.HasLastUpdateText);
    }

    [TestMethod]
    public async Task TheCardOfTheFolderSaysTheDateAsTheOtherPagesDo()
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset now = Noon();
        DateTimeOffset at = now.AddHours(-8);
        StatusStub status = new(new(CortexIndexState.Current) { Documents = 1, LastUsableUpdateAt = at });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        main.Clock = () => now;

        await StatusOf(main).ReadAsync();

        Assert.AreEqual(UiStrings.FormatSourcesLastUpdate(UiStrings.FormatHomeDate(at, now)), main.Settings.LastUpdateText);
    }

    [TestMethod]
    public async Task TheCardOfAnIndexThatNeverWasSaysThatNothingWasUpdated()
    {
        using TemporaryDirectory temporary = new();
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(CortexIndexState.Never) { KnowledgeBasePath = temporary.Path }));

        // What the run files of Companion still remember.
        SetProperty(main.Sync, nameof(SyncViewModel.Freshness),
            main.Sync.Freshness with { LastIndexAt = DateTimeOffset.Now.AddDays(-1) });

        Assert.AreEqual(UiStrings.SourcesNotUpdatedYet, main.Settings.LastUpdateText);
    }

    [TestMethod]
    public async Task TheCardHasNoLineWhenNothingIsKnownOfTheLastUpdate()
    {
        using TemporaryDirectory temporary = new();
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(CortexIndexState.Current) { Documents = 1, KnowledgeBasePath = temporary.Path }));

        Assert.AreEqual(string.Empty, main.Settings.LastUpdateText);
        Assert.IsFalse(main.Settings.HasLastUpdateText);
    }

    [TestMethod]
    public async Task HomeGivesTheStateOfTheTaskOnlyWhenItSaysSomething()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        SchedulingViewModel scheduling = follow.Main.Scheduling;
        ScheduledTaskSnapshot healthy = TaskAt(follow.Now.AddDays(1));

        await follow.PublishAsync(ScheduledTaskSnapshot.Absent);
        Assert.AreEqual(string.Empty, scheduling.HomeStateText);
        Assert.IsFalse(scheduling.HasHomeStateText);

        await follow.PublishAsync(healthy);
        Assert.AreEqual(string.Empty, scheduling.HomeStateText);

        await follow.PublishAsync(healthy with { DisplayState = ScheduledTaskDisplayState.Disabled, IsEnabled = false });
        Assert.AreEqual(UiStrings.SchedulingStateDisabled, scheduling.HomeStateText);
        Assert.IsTrue(scheduling.HasHomeStateText);

        await follow.PublishAsync(healthy with { LastTaskResult = 1 });
        Assert.AreNotEqual(ScheduledRunFailure.None, scheduling.LastRunFailure);
        Assert.AreEqual(string.Empty, scheduling.HomeStateText);

        follow.Scheduler.Fails = true;
        await follow.PublishAsync(healthy);
        Assert.AreEqual(UiStrings.SchedulingStateReadError, scheduling.HomeStateText);
    }

    [TestMethod]
    public async Task ARunningAutomaticUpdateIsLookedAtOftenOnlyWhileItAnswers()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);

        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true });
        Assert.AreEqual(TimeSpan.FromSeconds(5), follow.Pauses.Last);

        follow.Scheduler.Fails = true;
        follow.Pauses.End();
        Assert.AreEqual(TimeSpan.FromSeconds(30), follow.Pauses.Last);
        follow.Scheduler.Fails = false;
        follow.Pauses.End();
        Assert.AreEqual(TimeSpan.FromSeconds(5), follow.Pauses.Last);
    }

    [TestMethod]
    public async Task TheRefreshOfSynchronizationReadsTheTaskAfterTheStatus()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        int statusReads = follow.Status.Reads;
        List<int> seen = [];
        follow.Scheduler.OnRead = () => seen.Add(follow.Status.Reads);
        follow.Scheduler.Snapshot = TaskAt(follow.Now.AddDays(1)) with { IsRunning = true };

        await ExecuteAsync(main.RefreshUpdateCommand);

        Assert.AreEqual(statusReads + 1, seen.FirstOrDefault());
        Assert.AreEqual(UiStrings.HomeAutomaticRunning, main.SyncBannerDetail);
    }

    [TestMethod]
    public async Task AFailedReadOfTheTaskByARefreshIsNotCounted()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true });

        follow.Scheduler.Fails = true;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            await ExecuteAsync(main.RefreshUpdateCommand);
        }

        follow.Scheduler.Fails = false;
        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
    }

    [TestMethod]
    public async Task ASuccessfulReadOfTheTaskByARefreshForgetsTheFailedOnes()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true });
        follow.Scheduler.Fails = true;
        follow.Pauses.End();
        follow.Pauses.End();

        follow.Scheduler.Fails = false;
        await ExecuteAsync(main.RefreshUpdateCommand);
        follow.Scheduler.Fails = true;
        follow.Pauses.End();
        follow.Pauses.End();

        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
    }

    [TestMethod]
    public async Task AnUpdateKnownSinceTheInterruptedRunHidesItsCardWithoutAReport()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        DateTimeOffset run = follow.Now.AddHours(-1);
        SetProperty(main.Sync, nameof(SyncViewModel.Freshness),
            main.Sync.Freshness with { LastIndexAt = follow.Now });
        StatusOf(main).DropReport();
        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { LastRunTime = run, LastTaskResult = 2 });
        SetProperty(main.Scheduling, nameof(SchedulingViewModel.LastRunFailure), ScheduledRunFailure.Interrupted);

        Assert.IsFalse(main.Attention.Any(item => item.Cause == AttentionCause.AutomaticUpdateFailed));
        Assert.AreNotEqual(AttentionCause.AutomaticUpdateFailed, main.Banner.Cause);

        SetProperty(main.Sync, nameof(SyncViewModel.Freshness),
            main.Sync.Freshness with { LastIndexAt = run.AddHours(-1) });

        Assert.IsTrue(main.Attention.Any(item => item.Cause == AttentionCause.AutomaticUpdateFailed) ||
            main.Banner.Cause == AttentionCause.AutomaticUpdateFailed);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TheCardSaysYesterdayOnceTheDayHasChanged(bool restored)
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset today = Noon();
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(CortexIndexState.Current) { Documents = 1, LastUsableUpdateAt = today }));
        DateTimeOffset now = today;
        main.Clock = () => now;
        if (restored)
        {
            main.NavigateCommand.Execute(NavigationPage.ConfluencePages);
            main.SetMinimized(true);
        }
        else
        {
            await StatusOf(main).ReadAsync();
        }

        now = today.AddDays(1);
        if (restored)
        {
            main.SetMinimized(false);
        }
        else
        {
            main.NavigateCommand.Execute(NavigationPage.ConfluencePages);
        }

        Assert.AreEqual(UiStrings.FormatSourcesLastUpdate(UiStrings.FormatHomeDate(today, now)), main.Settings.LastUpdateText);
    }

    [TestMethod]
    [DataRow(CortexIndexState.NoFolder, false)]
    [DataRow(CortexIndexState.ConfigurationInvalid, false)]
    [DataRow(CortexIndexState.FolderMissing, true)]
    public async Task TheCardGivesNoDateThatIsNotKnownToBeTheOneOfItsFolder(CortexIndexState state, bool dated)
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset at = Noon().AddDays(-3);
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(state) { KnowledgeBasePath = temporary.Path, LastUsableUpdateAt = at }));

        Assert.AreEqual(
            dated ? UiStrings.FormatSourcesLastUpdate(UiStrings.FormatHomeDate(at, DateTimeOffset.Now)) : string.Empty,
            main.Settings.LastUpdateText);
    }

    [TestMethod]
    public async Task TheCardGivesNoDateWithoutAReportWhenNoFolderIsSaved()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        SetField(context.ViewModel, "_configSnapshot",
            new CortexConfigSnapshot(true, SnapshotHash, true, null, null));

        SetProperty(main.Sync, nameof(SyncViewModel.Freshness),
            main.Sync.Freshness with { LastIndexAt = Noon().AddDays(-1) });

        Assert.IsTrue(context.ViewModel.HasNoSavedFolder);
        Assert.AreEqual(string.Empty, main.Settings.LastUpdateText);
    }

    private static DateTimeOffset Noon() => new(DateTime.Today.AddHours(12));

    [TestMethod]
    [DataRow(3, nameof(UiStrings.HistoryReasonIngestionSettings))]
    [DataRow(0, nameof(UiStrings.HistoryReasonInvalidSettings))]
    public async Task TheReasonOfAFailedRunTellsWhichSettingsItIsAbout(int skipped, string resource)
    {
        using TemporaryDirectory temporary = new();
        ScriptedRuns runs = new();
        string report = """{"counters":{"skipped_files":SKIPPED},"errors":[{"code":"invalid_configuration"}]}"""
            .Replace("SKIPPED", $"{skipped}", StringComparison.Ordinal);
        runs.Answer = handle => Ended(handle, 6) with { StandardOutput = report };
        await using SyncViewModel sync = new(runs, temporary.CreateFakeCli(), null, null, []);
        await sync.InitializeAsync(false, CancellationToken.None);

        await ExecuteAsync(sync.SyncCommand);

        Assert.AreEqual((string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!, sync.RunResult);
    }
}
