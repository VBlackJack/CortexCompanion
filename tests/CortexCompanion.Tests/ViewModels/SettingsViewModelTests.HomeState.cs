// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers what Home says of the present state: reads, runs, the schedule and the first steps.</summary>
public sealed partial class SettingsViewModelTests
{
    [TestMethod]
    public async Task OneReadWaitsAndAChangeNeverJoinsAReadThatStarted()
    {
        GatedStatus client = new();
        CompanionRuntimeStatus status = new(client, "cortex");

        Task first = status.ReadAsync();
        Task second = status.ReadRequestedAsync();
        Task third = status.ReadRequestedAsync();
        Task change = status.ReadAfterChangeAsync();

        Assert.AreEqual(1, client.Reads, "A request never joins a read that started.");
        Assert.AreSame(second, third);
        Assert.AreSame(second, change);
        client.Answer(new(CortexIndexState.Outdated));
        await first;
        Assert.AreEqual(2, client.Reads);
        // The waiting read was marked: its failure drops the report that a change made old.
        client.Answer(null);
        await change;
        Assert.AreEqual(2, client.Reads);
        Assert.IsNull(status.Snapshot);
    }

    [TestMethod]
    public async Task OnlyAReadThatWasAskedForShowsAsReading()
    {
        GatedStatus client = new();
        CompanionRuntimeStatus status = new(client, "cortex");
        List<bool> raised = [];
        status.IsReadingChanged += (_, _) => raised.Add(status.IsReading);

        Task watch = status.ReadInBackgroundAsync();
        Assert.IsFalse(status.IsReading);
        Task queued = status.ReadInBackgroundAsync();
        Task asked = status.ReadRequestedAsync();
        Assert.IsTrue(status.IsReading, "A waiting read that the user joins is asked for.");
        client.Answer(new(CortexIndexState.Current));
        await watch;
        Assert.IsTrue(status.IsReading);
        client.Answer(null);
        await asked;
        Assert.AreEqual("True False", string.Join(' ', raised));
        Assert.AreSame(queued, asked);

        using CancellationTokenSource cancelled = new();
        Task stopped = status.ReadRequestedAsync(cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => stopped);
        Assert.IsFalse(status.IsReading);
    }

    [TestMethod]
    public async Task AFailedCheckKeepsTheReportAndSaysThatItIsOld()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { Documents = 3 });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        CompanionRuntimeStatus holder = StatusOf(main);
        Assert.AreEqual(StatusSeverity.Success, main.Banner.Severity);
        string line = UiStrings.FormatHomeLastCheckFailed(
            UiStrings.FormatHomeDate(holder.LastGoodReadAt!.Value, DateTimeOffset.Now));

        status.Report = null;
        await holder.ReadInBackgroundAsync();
        Assert.IsFalse(main.Banner.Detail.Contains(line, StringComparison.Ordinal), "One failed watch read says nothing.");
        await holder.ReadRequestedAsync();

        Assert.Contains(line, main.Banner.Detail, StringComparison.Ordinal);
        Assert.AreEqual(StatusSeverity.Info, main.Banner.Severity);
        HomeBanner updating = HomeBannerRules.Build(new()
        {
            State = DocumentsState.Updating,
            Report = new(CortexIndexState.Current),
            OutdatedSince = DateTimeOffset.Now,
            Commands = new(main.UpdateDocumentsCommand, main.RefreshOverviewCommand, main.UpdateDocumentsCommand,
                main.UpdateDocumentsCommand),
            Now = DateTimeOffset.Now,
        });
        Assert.AreEqual(string.Empty, updating.Detail);
        status.Report = new(CortexIndexState.Current) { Documents = 3 };
        await holder.ReadRequestedAsync();
        Assert.IsFalse(main.Banner.Detail.Contains(line, StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task TheMainButtonComesBackWhenTheUpdateCommandHasEnded()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { LocalExit = 1 };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Outdated) { KnowledgeBasePath = temporary.Path });
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await StatusOf(main).ReadAsync();
        bool? enabled = null;
        main.ContinueSetupCommand.CanExecuteChanged += (_, _) => enabled = main.ContinueSetupCommand.CanExecute(null);

        await ExecuteAsync(main.UpdateDocumentsCommand);

        Assert.AreEqual(HomeAction.Update, main.Banner.Action);
        Assert.AreEqual(true, enabled);
    }

    [TestMethod]
    public async Task ProgressAndTheStageAreSaidOnlyWhileTheyAreTrue()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.Current) { UpdateInProgress = true });
        MainViewModel main = await ReadHomeAsync(temporary, status);
        // What a followed run that stopped midway leaves behind.
        SetProperty(main.Sync, nameof(SyncViewModel.ProgressMaximum), 100);
        SetProperty(main.Sync, nameof(SyncViewModel.ProgressCurrent), 40);
        SetProperty(main.Sync, nameof(SyncViewModel.HasProgress), true);
        Assert.AreEqual(UiStrings.HomeOtherProgram, main.Banner.Detail);

        object flow = Field(main, "_updateFlow");
        SetProperty(flow, "IsRunning", true);
        foreach (UpdateStage stage in Enum.GetValues<UpdateStage>())
        {
            SetProperty(flow, "Stage", stage);
            bool running = stage is UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Indexing;
            Assert.AreEqual(running ? DocumentsStateRules.Describe(stage) : string.Empty, main.Banner.Detail, $"{stage}");
        }
    }

    [TestMethod]
    public async Task AFailedPreparationEndsWhenALaterUpdateOfAnyProgramIsUsable()
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0) { LocalExit = 1 };
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        StatusStub status = new(new(CortexIndexState.Outdated));
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: status);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await ExecuteAsync(main.UpdateDocumentsCommand);
        Assert.AreEqual(DocumentsState.NeedsAttention, main.DocumentsState);

        status.Report = new(CortexIndexState.Outdated) { LastUsableUpdateAt = DateTimeOffset.Now.AddMinutes(1) };
        await StatusOf(main).ReadAsync();

        Assert.AreEqual(DocumentsState.UpdateNeeded, main.DocumentsState);
    }

    [TestMethod]
    public async Task ARuntimeAppliedAfterAFailedStartGivesTheRealReason()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        main.ReportInitializationFailure();
        Assert.IsTrue((bool)Field(main, "_initializationFailed"));

        await context.Coordinator.ApplyAsync(new AppSettings(temporary.CreateFakeCli()));

        Assert.IsFalse((bool)Field(main, "_initializationFailed"));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task HomeStaysOnCheckingUntilTheSourcesWereReadOnce(bool withReport)
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel pages, _, _) = await SourcesStubs.PagesAsync(temporary.Path, initialize: false);
        SetProperty(pages, nameof(PagesViewModel.HasConfluenceConfiguration), true);
        StatusStub status = new(withReport ? new(CortexIndexState.Current) : null!);
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli(), status: status);
        context.Coordinator.Replace(context.Coordinator.Current with { Pages = pages });
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await StatusOf(main).ReadAsync();
        Assert.AreEqual(DocumentsState.Checking, main.DocumentsState);
        List<string?> raised = [];
        main.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        typeof(PagesViewModel).GetMethod("EndFirstRead", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(pages, null);

        Assert.AreNotEqual(DocumentsState.Checking, main.DocumentsState);
        CollectionAssert.Contains(raised, nameof(MainViewModel.DocumentsState));
    }

    [TestMethod]
    [DataRow("reads")]
    [DataRow("fails")]
    [DataRow("replaced")]
    public async Task AfterASingleRunHomeStaysUpdatingUntilTheStatusWasRead(string end)
    {
        using TemporaryDirectory temporary = new();
        GuidedRunCoordinator runs = new(temporary.Path, 0);
        await using SyncViewModel sync = CreateConfluenceSync(temporary, runs, out string cli);
        await sync.InitializeAsync(false, CancellationToken.None);
        GatedStatus client = new();
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, status: client);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        Task first = StatusOf(main).ReadAsync();
        client.Answer(new(CortexIndexState.Outdated) { KnowledgeBasePath = temporary.Path, Changes = new(true, 3, 0, 0, []) });
        await first;
        Assert.AreEqual(DocumentsState.UpdateNeeded, main.DocumentsState);

        await ExecuteAsync(main.Sync.SyncCommand);
        await WaitForHomeAsync(() => client.Reads == 2);

        Assert.AreEqual(DocumentsState.Updating, main.DocumentsState);
        Assert.IsFalse(main.UpdateDocumentsCommand.CanExecute(null));
        Assert.AreEqual(UiStrings.FlowIndexing, main.Banner.Detail);
        if (end == "replaced")
        {
            await context.Coordinator.ApplyAsync(new AppSettings(cli));
        }
        else
        {
            client.Answer(end == "fails" ? null : new(CortexIndexState.Current) { KnowledgeBasePath = temporary.Path });
        }

        await WaitForHomeAsync(() => main.DocumentsState != DocumentsState.Updating);
        if (end == "reads") { Assert.AreEqual(DocumentsState.Ready, main.DocumentsState); }
        Assert.AreEqual(2, client.Reads, "No reading starts another one.");
    }

    [TestMethod]
    public async Task TheSharedModeIsTheSavedOne()
    {
        using TemporaryDirectory temporary = new();
        MainViewModel main = await ReadHomeAsync(temporary, new(new(CortexIndexState.Current)));

        main.Settings.SelectedServerMode = main.Settings.ServerModeOptions
            .First(option => option.WireValue == ServerModeNames.Shared);
        Assert.IsFalse(main.IsSharedModeConfigured, "A choice that was not applied changes nothing.");

        typeof(SettingsViewModel).GetMethod("ApplyServerConfig", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(main.Settings, [new ServerConfigSnapshot(true, "hash", true, new(ServerModeNames.Shared, 300), null), null]);
        Assert.IsTrue(main.IsSharedModeConfigured);
    }

    [TestMethod]
    public async Task DetailsAndTheBannerGiveTheSameLastUpdate()
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset at = DateTimeOffset.Now.AddDays(-3);
        MainViewModel main = await ReadHomeAsync(temporary,
            new(new(CortexIndexState.Current) { Documents = 1, LastUsableUpdateAt = at }));
        string date = UiStrings.FormatHomeDate(at, DateTimeOffset.Now);

        Assert.AreEqual(date, main.LastUpdateText);
        Assert.Contains(UiStrings.FormatHomeLastUpdate(date), main.Banner.Detail, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task TheFirstStepsAreHiddenWhenNothingCanBeKnownOfThem()
    {
        using TemporaryDirectory temporary = new();
        StatusStub status = new(new(CortexIndexState.ConfigurationInvalid));
        MainViewModel main = await ReadHomeAsync(temporary, status);
        Assert.IsFalse(main.ShowsGuide);

        status.Report = new(CortexIndexState.Never) { KnowledgeBasePath = temporary.Path };
        await StatusOf(main).ReadAsync();
        Assert.IsTrue(main.ShowsGuide);

        // A Cortex that cannot be used.
        SetProperty(main.Settings, nameof(SettingsViewModel.IsCliReady), false);
        Assert.AreEqual(DocumentsState.CortexUnavailable, main.DocumentsState);
        Assert.IsFalse(main.ShowsGuide);
    }

    [TestMethod]
    public async Task TheFirstStepsAreHiddenWhenTheSettingsCannotBeRead()
    {
        using TemporaryDirectory temporary = new();
        TestContext context = await CreateInitializedContextAsync(temporary, temporary.CreateFakeCli());
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        object snapshot = Field(context.ViewModel, "_configSnapshot");
        Assert.IsTrue(main.ShowsGuide);

        SetField(context.ViewModel, "_configSnapshot",
            new CortexConfigSnapshot(false, SnapshotHash, false, null, null));

        Assert.IsTrue(context.ViewModel.IsFolderUnreadable);
        Assert.IsFalse(main.ShowsGuide);
        SetField(context.ViewModel, "_configSnapshot", snapshot);
    }

    [TestMethod]
    public async Task APastTimeIsNotAnnouncedAndTheRunIsFollowedToItsEnd()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        DateTimeOffset due = follow.Now.AddHours(2);
        await follow.PublishAsync(TaskAt(due));
        Assert.Contains(UiStrings.FormatHomeNextUpdate(UiStrings.FormatHomeDate(due, follow.Now)), main.Banner.Detail, StringComparison.Ordinal);
        Assert.AreEqual(TimeSpan.FromMinutes(1), follow.Pauses.Last, "One wait is never longer than a minute.");
        int taskReads = follow.Scheduler.Reads;
        int statusReads = follow.Status.Reads;

        // The computer slept: the clock jumped over the time during one step.
        follow.Now = due.AddHours(6);
        follow.Scheduler.Snapshot = TaskAt(due.AddDays(1)) with { IsRunning = true };
        follow.Pauses.End();

        Assert.AreEqual(taskReads + 1, follow.Scheduler.Reads);
        Assert.AreEqual(statusReads, follow.Status.Reads, "The status is read when the run has ended.");
        Assert.AreEqual(TimeSpan.FromSeconds(30), follow.Pauses.Last);
        follow.Pauses.End();
        Assert.AreEqual(taskReads + 2, follow.Scheduler.Reads);
        follow.Scheduler.Snapshot = TaskAt(due.AddDays(1));
        follow.Pauses.End();

        Assert.AreEqual(taskReads + 3, follow.Scheduler.Reads);
        Assert.AreEqual(statusReads + 1, follow.Status.Reads);
        Assert.AreEqual(TimeSpan.FromMinutes(1), follow.Pauses.Last, "The next time is awaited.");

        follow.Now = due.AddDays(2);
        // The answer announces another time that is past too.
        DateTimeOffset past = due.AddDays(1).AddHours(1);
        follow.Scheduler.Snapshot = TaskAt(past) with { LastTaskResult = 0, LastRunTime = due.AddDays(1) };
        int before = follow.Scheduler.Reads;
        follow.Pauses.End();
        Assert.IsFalse(main.Banner.Detail.Contains(UiStrings.FormatHomeNextUpdate(
            UiStrings.FormatHomeDate(past, follow.Now)), StringComparison.Ordinal));
        Assert.IsFalse(follow.Pauses.IsWaiting, "The same time causes one read only.");
        Assert.AreEqual(before + 1, follow.Scheduler.Reads);
    }

    [TestMethod]
    public async Task AMissedTimeIsCaughtUpWhenTheWindowComesBack()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        DateTimeOffset due = follow.Now.AddHours(1);
        await follow.PublishAsync(TaskAt(due));
        int reads = follow.Scheduler.Reads;

        follow.Main.SetMinimized(true);
        follow.Now = due.AddHours(1);
        follow.Scheduler.Snapshot = TaskAt(due.AddDays(1));
        follow.Pauses.End();
        Assert.AreEqual(reads, follow.Scheduler.Reads);
        follow.Main.SetMinimized(false);

        Assert.AreEqual(reads + 1, follow.Scheduler.Reads);
        follow.Main.StopWatching();
        follow.Pauses.End();
        Assert.AreEqual(reads + 1, follow.Scheduler.Reads);
    }

    [TestMethod]
    public async Task AReplacedRuntimeStopsTheWaitForItsTask()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        await follow.PublishAsync(TaskAt(follow.Now.AddHours(1)));
        Assert.IsTrue(follow.Pauses.IsWaiting);

        SchedulingViewModel unread = new(follow.Scheduler, new NoConfirmation(),
            new ScheduledRunPersistence(Path.Combine(temporary.Path, "other-runs")), null, []);
        follow.Coordinator.Replace(follow.Coordinator.Current with { Scheduling = unread });
        await follow.Coordinator.ApplyAsync(new AppSettings(temporary.CreateFakeCli()));

        Assert.IsFalse(follow.Pauses.IsWaiting);
    }

    [TestMethod]
    public async Task ARunningTaskIsReadUntilItEndsWithoutTouchingTheSchedulePage()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        SchedulingViewModel scheduling = follow.Main.Scheduling;
        await follow.PublishAsync(TaskAt(follow.Now.AddDays(1)) with { IsRunning = true });
        SetProperty(scheduling, nameof(SchedulingViewModel.OperationMessage), UiStrings.SchedulingSaved);
        scheduling.StartTimeText = "17:45";

        follow.Scheduler.Fails = true;
        follow.Pauses.End();
        Assert.AreEqual(UiStrings.SchedulingSaved, scheduling.OperationMessage);
        follow.Scheduler.Fails = false;
        follow.Scheduler.Snapshot = TaskAt(follow.Now.AddDays(1));
        follow.Pauses.End();

        Assert.IsFalse(scheduling.TaskSnapshot!.IsRunning);
        Assert.AreEqual(UiStrings.SchedulingSaved, scheduling.OperationMessage);
        Assert.AreEqual("17:45", scheduling.StartTimeText);
        Assert.IsFalse(scheduling.IsBusy);
    }

    [TestMethod]
    public async Task AQuietReadLeavesARunningSaveAlone()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        SchedulingViewModel scheduling = follow.Main.Scheduling;
        SetProperty(scheduling, nameof(SchedulingViewModel.IsBusy), true);
        int reads = follow.Scheduler.Reads;

        Assert.IsFalse(await scheduling.ReadQuietlyAsync());

        Assert.IsTrue(scheduling.IsBusy);
        Assert.AreEqual(reads, follow.Scheduler.Reads);
    }

    [TestMethod]
    public async Task TwoReadsOfTheSameFailedRunLeaveTheListAlone()
    {
        using TemporaryDirectory temporary = new();
        using Follow follow = await Follow.CreateAsync(temporary);
        MainViewModel main = follow.Main;
        ScheduledTaskSnapshot failed = TaskAt(follow.Now.AddDays(1)) with { LastTaskResult = 1 };
        await follow.PublishAsync(failed);
        IReadOnlyList<AttentionItem> list = main.Attention;
        Assert.ContainsSingle(item => item.Cause == AttentionCause.AutomaticUpdateFailed, list);
        int announced = 0;
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.AttentionAnnouncement) or nameof(MainViewModel.Attention))
            { announced++; }
        };

        await follow.PublishAsync(failed);

        Assert.AreSame(list, main.Attention);
        Assert.AreEqual(0, announced);
    }

    private static ScheduledTaskSnapshot TaskAt(DateTimeOffset next) => new(
        ScheduledTaskDisplayState.Active, true, true, true, false, next, DateTimeOffset.Now.AddHours(-1), 0,
        SchedulingPreset.Daily, new TimeOnly(2, 0));

    private static CompanionRuntimeStatus StatusOf(MainViewModel main) => (CompanionRuntimeStatus)Field(main, "_status");

    private static object Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    // Sets a value the screen only sets from a process, and says so.
    private static void SetField(SettingsViewModel owner, string name, object value)
    {
        typeof(SettingsViewModel).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(owner, value);
        typeof(ViewModelBase).GetMethod("OnPropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(owner, [nameof(SettingsViewModel.IsFolderUnreadable)]);
    }

    private static void SetProperty(object owner, string name, object value) =>
        owner.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(owner, value);

    /// <summary>Answers each status read only when the test says so.</summary>
    private sealed class GatedStatus : ICortexStatusClient
    {
        private TaskCompletionSource<CortexStatusReading>? _current;

        public int Reads { get; private set; }

        public Task<CortexStatusReading> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Reads++;
            _current = new TaskCompletionSource<CortexStatusReading>();
            return _current.Task.WaitAsync(cancellationToken);
        }

        public void Answer(CortexStatusSnapshot? report) => _current!.SetResult(report is null
            ? new(CortexStatusOutcome.Failed, null)
            : new(CortexStatusOutcome.Available, report));
    }

    /// <summary>Holds the pauses of Home until the test ends them.</summary>
    private sealed class Pauses
    {
        private TaskCompletionSource? _current;

        public TimeSpan Last { get; private set; }

        public bool IsWaiting => _current is { Task.IsCompleted: false };

        public Task WaitAsync(TimeSpan duration, CancellationToken cancellationToken)
        {
            Last = duration;
            _current = new TaskCompletionSource();
            TaskCompletionSource pause = _current;
            cancellationToken.Register(() => pause.TrySetCanceled(cancellationToken));
            return pause.Task;
        }

        public void End() => _current?.TrySetResult();
    }

    private sealed class FollowScheduler : ITaskSchedulerService
    {
        public ScheduledTaskSnapshot Snapshot { get; set; } = ScheduledTaskSnapshot.Absent;

        public bool Fails { get; set; }

        public int Reads { get; private set; }

        public Action? OnRead { get; set; }

        public Task<ScheduledTaskSnapshot> ReadAsync(ScheduledTaskContract? expectedContract, CancellationToken cancellationToken)
        {
            Reads++;
            OnRead?.Invoke();
            return Fails
                ? Task.FromException<ScheduledTaskSnapshot>(new TaskSchedulerCollisionException())
                : Task.FromResult(Snapshot);
        }

        public Task CreateOrUpdateAsync(ScheduledTaskRegistration registration, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class NoConfirmation : ISchedulingConfirmationService
    {
        public bool ConfirmDelete() => false;
    }

    /// <summary>Home over a scheduler, a status, pauses and a clock that the test drives.</summary>
    private sealed class Follow : IDisposable
    {
        public required MainViewModel Main { get; init; }

        public required FollowScheduler Scheduler { get; init; }

        public required StatusStub Status { get; init; }

        public required TestRuntimeCoordinator Coordinator { get; init; }

        public Pauses Pauses { get; } = new();

        public DateTimeOffset Now { get; set; } = DateTimeOffset.Now;

        public static async Task<Follow> CreateAsync(TemporaryDirectory temporary, SyncViewModel? sync = null)
        {
            StatusStub status = new(new(CortexIndexState.Current) { Documents = 1 });
            TestContext context = await CreateInitializedContextAsync(
                temporary, temporary.CreateFakeCli(), sync, status: status);
            FollowScheduler scheduler = new();
            SchedulingViewModel scheduling = new(scheduler, new NoConfirmation(),
                new ScheduledRunPersistence(Path.Combine(temporary.Path, "scheduled-runs")), null, []);
            context.Coordinator.Replace(context.Coordinator.Current with { Scheduling = scheduling });
            Follow follow = new()
            {
                Main = new(context.Coordinator, context.ViewModel),
                Scheduler = scheduler,
                Status = status,
                Coordinator = context.Coordinator,
            };
            follow.Main.Delay = follow.Pauses.WaitAsync;
            follow.Main.Clock = () => follow.Now;
            await StatusOf(follow.Main).ReadAsync();
            await scheduling.InitializeAsync(false, CancellationToken.None);
            return follow;
        }

        public async Task PublishAsync(ScheduledTaskSnapshot snapshot)
        {
            Scheduler.Snapshot = snapshot;
            await ((AsyncRelayCommand)Main.Scheduling.RefreshCommand).ExecuteAsync(null);
        }

        public void Dispose() => Main.StopWatching();
    }
}
