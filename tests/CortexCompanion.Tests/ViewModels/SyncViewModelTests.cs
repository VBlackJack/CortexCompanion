// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Tests.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class SyncViewModelTests
{
    [TestMethod]
    public async Task ReadOnlyHandshakeKeepsDirectHealthVisibleAndDisablesBothActions()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string configPath = CreateConfig(temporary);
        string healthPath = CreateHealth(temporary, "sync_already_running");
        byte[] before = SHA256.HashData(File.ReadAllBytes(healthPath));
        StubSyncRunCoordinator coordinator = new();
        await using SyncViewModel viewModel = CreateViewModel(
            cliPath,
            configPath,
            healthPath,
            coordinator);

        await viewModel.InitializeAsync(isReadOnly: true, CancellationToken.None);

        Assert.IsTrue(viewModel.HasHealth);
        Assert.AreEqual(UiStrings.SyncHealthLockedInformation, viewModel.HealthStatus);
        Assert.IsFalse(viewModel.CanRunActions);
        Assert.IsFalse(viewModel.SyncCommand.CanExecute(null));
        CollectionAssert.AreEqual(before, SHA256.HashData(File.ReadAllBytes(healthPath)));
    }

    [TestMethod]
    public async Task SyncCommandIsNonReentrantWhileWorkerLaunchIsPending()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string configPath = CreateConfig(temporary);
        string healthPath = Path.Combine(temporary.Path, "source-health.json");
        BlockingSyncRunCoordinator coordinator = new();
        await using SyncViewModel viewModel = CreateViewModel(
            cliPath,
            configPath,
            healthPath,
            coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.SyncCommand.Execute(null);
        await coordinator.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        viewModel.SyncCommand.Execute(null);

        Assert.AreEqual(1, coordinator.StartCallCount);
        Assert.IsFalse(viewModel.SyncCommand.CanExecute(null));
        coordinator.Release.TrySetResult(coordinator.Handle);
        await WaitUntilAsync(() =>
            viewModel.RunResult == UiStrings.SyncSucceeded &&
            viewModel.StateMessage == UiStrings.SyncStateReady);
        Assert.AreEqual(1, coordinator.StartCallCount);
        Assert.AreEqual(UiStrings.LocalSyncRunTitle, viewModel.RunTitle);
    }

    [TestMethod]
    public async Task ManifestPresentationCoversMissingUnreadableOkAndError()
    {
        using TemporaryDirectory temporary = new();
        string healthPath = Path.Combine(temporary.Path, "source-health.json");
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            healthPath,
            new StubSyncRunCoordinator());

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(UiStrings.SyncNeverRun, viewModel.HealthStatus);
        Assert.IsFalse(viewModel.HasHealth);

        File.WriteAllText(healthPath, "{");
        viewModel.RefreshCommand.Execute(null);
        await WaitUntilAsync(() =>
            viewModel.HealthStatus == UiStrings.SyncHealthUnreadable &&
            !viewModel.IsBusy &&
            viewModel.RefreshCommand.CanExecute(null));
        Assert.IsFalse(viewModel.HasHealth);

        File.WriteAllText(healthPath, IngestionHealthReaderTests.ValidJson("ok", null));
        viewModel.RefreshCommand.Execute(null);
        await WaitUntilAsync(() =>
            viewModel.HealthStatus == UiStrings.SyncHealthOk &&
            !viewModel.IsBusy &&
            viewModel.RefreshCommand.CanExecute(null));
        Assert.IsTrue(viewModel.HasHealth);

        File.WriteAllText(healthPath, IngestionHealthReaderTests.ValidJson("error", "remote_failure"));
        viewModel.RefreshCommand.Execute(null);
        await WaitUntilAsync(() =>
            viewModel.HealthStatus == UiStrings.SyncHealthError &&
            !viewModel.IsBusy &&
            viewModel.RefreshCommand.CanExecute(null));
        Assert.AreEqual("remote_failure", viewModel.ErrorCode);
        Assert.IsFalse(viewModel.HasRecoveryAction);
        File.WriteAllText(healthPath, IngestionHealthReaderTests.ValidJson("error", "remote_failure").Replace(
            "\"action_required\": null", "\"action_required\": \"Check connection\"", StringComparison.Ordinal));
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        Assert.IsTrue(viewModel.HasRecoveryAction);
        Assert.AreEqual("Check connection", viewModel.ActionRequired);
        File.WriteAllText(healthPath, IngestionHealthReaderTests.ValidJson("ok", null));
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        Assert.IsFalse(viewModel.HasRecoveryAction);
    }

    [TestMethod]
    public async Task EmptyEnvironmentOverridesHaveOneExplicitVisibilityState()
    {
        using TemporaryDirectory temporary = new();
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            Path.Combine(temporary.Path, "source-health.json"),
            new StubSyncRunCoordinator());

        Assert.IsFalse(viewModel.HasOverrides);
    }

    [TestMethod]
    public async Task MissingConfluenceConfigurationKeepsLocalSyncActionable()
    {
        using TemporaryDirectory temporary = new();
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            Path.Combine(temporary.Path, "missing.toml"),
            Path.Combine(temporary.Path, "source-health.json"),
            new StubSyncRunCoordinator());

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.IsTrue(viewModel.CanRunLocalDocuments);
        Assert.IsTrue(viewModel.SyncCommand.CanExecute(null));
        Assert.IsFalse(viewModel.CanRunConfluenceActions);
        Assert.IsFalse(viewModel.ConfluenceSyncCommand.CanExecute(null));
    }

    [TestMethod]
    [DataRow(0, nameof(UiStrings.SyncDownloadSucceeded))]
    [DataRow(1, nameof(UiStrings.SyncDownloadFailed))]
    [DataRow(2, nameof(UiStrings.SyncLocked))]
    [DataRow(3, nameof(UiStrings.SyncNotDue))]
    [DataRow(4, nameof(UiStrings.SyncAuthFailed))]
    [DataRow(5, nameof(UiStrings.SyncRemoteFailed))]
    [DataRow(6, nameof(UiStrings.SyncDownloadSettingsUnreadable))]
    [DataRow(7, "SyncUnexpectedExit")]
    [DataRow(8, "SyncUnexpectedExit")]
    public async Task LatestRunMapsCompleteFrozenExitTable(int exitCode, string resource)
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string configPath = CreateConfig(temporary);
        SyncRunHandle handle = new("run", temporary.Path, Environment.ProcessId, DateTimeOffset.UtcNow);
        LatestRunCoordinator coordinator = new(new SyncRunSnapshot(
            handle,
            string.Empty,
            string.Empty,
            false,
            true,
            false,
            exitCode,
            null));
        await using SyncViewModel viewModel = CreateViewModel(
            cliPath,
            configPath,
            Path.Combine(temporary.Path, "source-health.json"),
            coordinator);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        string expected = resource == "SyncUnexpectedExit"
            ? UiStrings.FormatSyncUnexpectedExit(exitCode)
            : (string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!;
        Assert.AreEqual(expected, viewModel.RunResult);
        Assert.AreEqual(exitCode == 0, viewModel.LastRunSucceeded);
        Assert.AreEqual(UiStrings.ConfluenceSyncRunTitle, viewModel.RunTitle);
    }

    [TestMethod]
    public async Task CompletedProcessWithMissingLogsIsNotPresentedAsALaunchFailure()
    {
        using TemporaryDirectory temporary = new();
        SyncRunHandle handle = new("run", temporary.Path, Environment.ProcessId, DateTimeOffset.UtcNow);
        LatestRunCoordinator coordinator = new(new SyncRunSnapshot(
            handle, string.Empty, string.Empty, false, true, false, 0, "OutputPersistenceFailed"));
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(), CreateConfig(temporary),
            Path.Combine(temporary.Path, "source-health.json"), coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(UiStrings.SyncOutputPersistenceFailed, viewModel.RunResult);
        Assert.IsFalse(viewModel.LastRunSucceeded);
    }

    [TestMethod]
    [DataRow("check_sources", true)]
    [DataRow("retry_sync", false)]
    public async Task LocalRunWithOnlyUnreadableSourcesCountsAsAnUpdate(string recommendation, bool usable)
    {
        using TemporaryDirectory temporary = new();
        SyncRunHandle handle = new("run", temporary.Path, Environment.ProcessId, DateTimeOffset.UtcNow,
            SyncRunKind.LocalDocuments);
        string report = ExperienceTests.SourceOnlyPartialReport.Replace(
            "\"check_sources\"", $"\"{recommendation}\"", StringComparison.Ordinal);
        LatestRunCoordinator coordinator = new(new SyncRunSnapshot(
            handle, string.Empty, report, false, true, false, 1, null));
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(), CreateConfig(temporary),
            Path.Combine(temporary.Path, "source-health.json"), coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(usable, viewModel.LastRunSucceeded);
        Assert.AreEqual(usable ? UiStrings.FormatExperienceSourcesSkipped(1) : UiStrings.SyncFailed, viewModel.RunResult);
    }

    [TestMethod]
    public async Task LocalRunWithAMissingSectionRootCountsAsAnUpdateWithASectionNotice()
    {
        using TemporaryDirectory temporary = new();
        SyncRunHandle handle = new("run", temporary.Path, Environment.ProcessId, DateTimeOffset.UtcNow,
            SyncRunKind.LocalDocuments);
        string report = CliFixtures.Read("Sync", "sync-partial-fix-configuration.json");
        LatestRunCoordinator coordinator = new(new SyncRunSnapshot(
            handle, string.Empty, report, false, true, false, 1, null));
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(), CreateConfig(temporary),
            Path.Combine(temporary.Path, "source-health.json"), coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.IsTrue(viewModel.LastRunSucceeded);
        Assert.AreEqual(UiStrings.FormatExperienceSectionsUnavailable(1), viewModel.RunResult);
    }

    [TestMethod]
    public async Task LockedResultDoesNotRetryAndNeverWritesConfluenceToml()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string configPath = CreateConfig(temporary);
        byte[] before = SHA256.HashData(File.ReadAllBytes(configPath));
        ImmediateRunCoordinator coordinator = new(2);
        await using SyncViewModel viewModel = CreateViewModel(
            cliPath,
            configPath,
            Path.Combine(temporary.Path, "source-health.json"),
            coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.SyncCommand.Execute(null);
        await WaitUntilAsync(() =>
            viewModel.RunResult == UiStrings.SyncLocked &&
            viewModel.StateMessage == UiStrings.SyncStateReady &&
            !viewModel.IsBusy);

        Assert.AreEqual(1, coordinator.StartCallCount);
        CollectionAssert.AreEqual(before, SHA256.HashData(File.ReadAllBytes(configPath)));
    }

    [TestMethod]
    public async Task ConfluenceCollectAlwaysBypassesTheSchedule()
    {
        using TemporaryDirectory temporary = new();
        string cliPath = temporary.CreateFakeCli();
        string configPath = CreateConfig(temporary);
        RecordingConfluenceCoordinator coordinator = new();
        await using SyncViewModel viewModel = CreateViewModel(
            cliPath,
            configPath,
            Path.Combine(temporary.Path, "source-health.json"),
            coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        await ((AsyncRelayCommand)viewModel.ConfluenceSyncCommand).ExecuteAsync(parameter: null);

        Assert.IsTrue(coordinator.LastForce);
        Assert.AreEqual(Path.GetFullPath(configPath), coordinator.LastConfigPath);
    }

    [TestMethod]
    public async Task CancelCommandStaysUnavailableWhenNoWorkerIsAlive()
    {
        using TemporaryDirectory temporary = new();
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            new StubSyncRunCoordinator(),
            new StubInterruptionConfirmation(true));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.IsFalse(viewModel.CanCancelRun);
        Assert.IsFalse(viewModel.CancelCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task CancelCommandStopsTheLiveWorkerOnlyAfterConfirmation()
    {
        using TemporaryDirectory temporary = new();
        CancellableRunCoordinator coordinator = new();
        StubInterruptionConfirmation refused = new(false);
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            coordinator,
            refused);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.IsTrue(viewModel.CanCancelRun);
        viewModel.CancelCommand.Execute(null);
        await WaitUntilAsync(() => refused.StopRequests == 1);
        Assert.AreEqual(0, coordinator.CancelCallCount, "A refused confirmation must not stop the run.");
        Assert.AreEqual(SyncRunKind.Confluence, refused.LastRunKind);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ConfirmedCancelStopsTheWorkerAndReportsTheStoppedState(bool resultIsLate)
    {
        using TemporaryDirectory temporary = new();
        CancellableRunCoordinator coordinator = new() { ResultIsLate = resultIsLate };
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            coordinator,
            new StubInterruptionConfirmation(true));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        viewModel.CancelCommand.Execute(null);

        await WaitUntilAsync(() => coordinator.CancelCallCount == 1);
        await WaitUntilAsync(() => viewModel.RunResult == UiStrings.SyncCancelled);
        Assert.IsFalse(viewModel.LastRunSucceeded);
        Assert.IsFalse(viewModel.IsSyncRunning);
        Assert.IsFalse(viewModel.CanCancelRun);
    }

    [TestMethod]
    public async Task DisposeAsyncReleasesTheLocalStateFilesTheObserverReads()
    {
        using TemporaryDirectory temporary = new();
        CancellableRunCoordinator coordinator = new();
        string configPath = CreateConfig(temporary);
        SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            configPath,
            CreateHealth(temporary, null),
            coordinator,
            new StubInterruptionConfirmation(true));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        viewModel.CancelCommand.Execute(null);
        await WaitUntilAsync(() => coordinator.CancelCallCount == 1);

        await viewModel.DisposeAsync();

        // The observer refreshes local state once the run stops; disposal must outlive that read.
        File.Delete(configPath);
    }

    [TestMethod]
    public async Task CancelReportsHonestlyWhenNoLiveWorkerRemained()
    {
        using TemporaryDirectory temporary = new();
        CancellableRunCoordinator coordinator = new() { CancelResult = false };
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            coordinator,
            new StubInterruptionConfirmation(true));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        viewModel.CancelCommand.Execute(null);

        await WaitUntilAsync(() => viewModel.StateMessage == UiStrings.SyncCancelFailed);
    }

    [TestMethod]
    public async Task RestartingTheMonitorDoesNotClaimTheRunContinuesOutsideTheApplication()
    {
        using TemporaryDirectory temporary = new();
        SyncRunSnapshot first = RunningSnapshot(string.Empty);
        SyncRunSnapshot second = first with { Handle = first.Handle with { RunId = "next" } };
        LatestRunCoordinator latestCoordinator = new(first);
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            latestCoordinator);
        List<string> messages = [];
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SyncViewModel.StateMessage))
            {
                messages.Add(viewModel.StateMessage);
            }
        };

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        await WaitUntilAsync(() => latestCoordinator.ObservedRunIds.Contains(first.Handle.RunId));
        latestCoordinator.Latest = second;
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        // Refresh found another run: the monitor restarted for it observes it.
        await WaitUntilAsync(() => latestCoordinator.ObservedRunIds.Contains(second.Handle.RunId));
        for (int yields = 0; yields < 50; yields++)
        {
            await Task.Yield();
        }

        CollectionAssert.DoesNotContain(messages, UiStrings.SyncContinuesAfterClose);
    }

    [TestMethod]
    public async Task ApplicationShutdownTellsTheUserTheRunContinues()
    {
        using TemporaryDirectory temporary = new();
        using CancellationTokenSource application = new();
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            new LatestRunCoordinator(RunningSnapshot(string.Empty)));

        await viewModel.InitializeAsync(isReadOnly: false, application.Token);
        await application.CancelAsync();

        await WaitUntilAsync(() => viewModel.StateMessage == UiStrings.SyncContinuesAfterClose);
    }

    [TestMethod]
    public async Task ProgressAnnouncementFollowsPhasesAndStepsNotEveryPoll()
    {
        using TemporaryDirectory temporary = new();
        MutableRunCoordinator coordinator = new();
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            coordinator);
        List<string> announcements = [];
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SyncViewModel.ProgressAnnouncement))
            {
                announcements.Add(viewModel.ProgressAnnouncement);
            }
        };
        coordinator.Latest = RunningSnapshot(ProgressRecord("conversion", 1, 1000));
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        string first = viewModel.ProgressText;
        coordinator.Latest = RunningSnapshot(ProgressRecord("conversion", 2, 1000));
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        Assert.AreNotEqual(first, viewModel.ProgressText, "The visible text still follows every poll.");
        Assert.AreEqual(1, announcements.Count, "A poll inside the same step is not announced.");

        coordinator.Latest = RunningSnapshot(ProgressRecord("conversion", 500, 1000));
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        Assert.AreEqual(2, announcements.Count);
        Assert.AreEqual(viewModel.ProgressText, viewModel.ProgressAnnouncement);
    }

    [TestMethod]
    public async Task ALateRunningReadingDoesNotReopenAFinishedRunButANewRunDoes()
    {
        using TemporaryDirectory temporary = new();
        SyncRunSnapshot running = RunningSnapshot(string.Empty);
        MutableRunCoordinator coordinator = new()
        {
            Latest = running with { IsRunning = false, IsCompleted = true, ExitCode = 0 },
        };
        await using SyncViewModel viewModel = CreateViewModel(
            temporary.CreateFakeCli(),
            CreateConfig(temporary),
            CreateHealth(temporary, null),
            coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        string finalResult = viewModel.RunResult;
        Assert.AreEqual(UiStrings.SyncSucceeded, finalResult);

        coordinator.Latest = running;
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);

        Assert.IsFalse(viewModel.IsSyncRunning, "The finished run must stay finished.");
        Assert.AreEqual(finalResult, viewModel.RunResult);
        Assert.IsTrue(viewModel.LastRunSucceeded);

        coordinator.Latest = running with { Handle = running.Handle with { RunId = "next" } };
        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);

        Assert.IsTrue(viewModel.IsSyncRunning, "A new run is applied.");
        Assert.AreEqual(UiStrings.SyncRunning, viewModel.RunResult);
    }

    private static string ProgressRecord(string phase, int current, int total) =>
        $"CORTEX_PROGRESS {{\"contract_version\":1,\"current\":{current},\"phase\":\"{phase}\",\"total\":{total}}}";

    private static SyncRunSnapshot RunningSnapshot(string standardError) =>
        new(
            new SyncRunHandle(
                "run",
                Path.Combine(Path.GetTempPath(), "run"),
                Environment.ProcessId,
                DateTimeOffset.UtcNow,
                SyncRunKind.LocalDocuments),
            standardError,
            string.Empty,
            true,
            false,
            false,
            null,
            null);

    private sealed class MutableRunCoordinator : ISyncRunCoordinator
    {
        public SyncRunSnapshot Latest { get; set; } = RunningSnapshot(string.Empty);

        public Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected local sync launch."));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(Latest);

        public async Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken)
        {
            // Hold the monitor on the first poll so only explicit refreshes change the observation.
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return Latest;
        }

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    internal static SyncViewModel CreateForSnapshot(TemporaryDirectory temporary, SyncRunSnapshot snapshot) =>
        CreateViewModel(
            temporary.CreateFakeCli(), CreateConfig(temporary),
            Path.Combine(temporary.Path, "source-health.json"), new LatestRunCoordinator(snapshot));

    private static SyncViewModel CreateViewModel(
        string cliPath,
        string configPath,
        string healthPath,
        ISyncRunCoordinator coordinator,
        IRunInterruptionConfirmationService? interruption = null) =>
        new(
            coordinator,
            cliPath,
            configPath,
            new IngestionPathResolution(
                Path.Combine(Path.GetDirectoryName(healthPath)!, "ingestion.toml"),
                IngestionPathOrigin.Default,
                "APPDATA",
                Path.GetDirectoryName(Path.GetDirectoryName(healthPath)!)!,
                IngestionPathOrigin.Default,
                "LOCALAPPDATA",
                healthPath),
            [],
            interruption);

    private static string CreateConfig(TemporaryDirectory temporary)
    {
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(configPath, "schema_version = 1\nauth_expires_at = 2026-11-01T00:00:00+01:00\n");
        return configPath;
    }

    private static string CreateHealth(TemporaryDirectory temporary, string? errorCode)
    {
        string healthPath = Path.Combine(temporary.Path, "source-health.json");
        File.WriteAllText(healthPath, IngestionHealthReaderTests.ValidJson("error", errorCode));
        return healthPath;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail("The asynchronous view-model condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class StubSyncRunCoordinator : ISyncRunCoordinator
    {
        public Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected local sync launch."));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(null);

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunSnapshot>(new AssertFailedException("Unexpected sync observation."));

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    private sealed class BlockingSyncRunCoordinator : ISyncRunCoordinator
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<SyncRunHandle> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public SyncRunHandle Handle { get; } = new(
            "run",
            Path.Combine(Path.GetTempPath(), "run"),
            Environment.ProcessId,
            DateTimeOffset.UtcNow,
            SyncRunKind.LocalDocuments);
        public int StartCallCount { get; private set; }

        public async Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken)
        {
            StartCallCount++;
            Started.TrySetResult();
            return await Release.Task.WaitAsync(cancellationToken);
        }

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(null);

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SyncRunSnapshot(
                handle,
                string.Empty,
                "{}",
                false,
                true,
                false,
                0,
                null));

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    private sealed class LatestRunCoordinator(SyncRunSnapshot latest) : ISyncRunCoordinator
    {
        public SyncRunSnapshot Latest { get; set; } = latest;

        public System.Collections.Concurrent.ConcurrentQueue<string> ObservedRunIds { get; } = new();

        public Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected local sync launch."));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(Latest);

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken)
        {
            ObservedRunIds.Enqueue(handle.RunId);
            return Task.FromResult(Latest);
        }

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    private sealed class ImmediateRunCoordinator(int exitCode) : ISyncRunCoordinator
    {
        private readonly SyncRunHandle _handle = new(
            "run",
            Path.Combine(Path.GetTempPath(), "run"),
            Environment.ProcessId,
            DateTimeOffset.UtcNow,
            SyncRunKind.LocalDocuments);

        public int StartCallCount { get; private set; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken)
        {
            StartCallCount++;
            return Task.FromResult(_handle);
        }

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(null);

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SyncRunSnapshot(
                handle,
                string.Empty,
                string.Empty,
                false,
                true,
                false,
                exitCode,
                null));

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    private sealed class RecordingConfluenceCoordinator : ISyncRunCoordinator
    {
        private readonly SyncRunHandle _handle = new(
            "run",
            Path.Combine(Path.GetTempPath(), "run"),
            Environment.ProcessId,
            DateTimeOffset.UtcNow,
            SyncRunKind.Confluence);

        public bool? LastForce { get; private set; }

        public string? LastConfigPath { get; private set; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected local sync launch."));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken)
        {
            LastConfigPath = Path.GetFullPath(confluenceConfigPath);
            LastForce = force;
            return Task.FromResult(_handle);
        }

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(null);

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken) =>
            Task.FromResult(new SyncRunSnapshot(
                handle,
                string.Empty,
                string.Empty,
                false,
                true,
                false,
                0,
                null));

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromException<bool>(new AssertFailedException("Unexpected cancellation."));
    }

    private sealed class StubInterruptionConfirmation(bool confirms) : IRunInterruptionConfirmationService
    {
        public int StopRequests { get; private set; }

        public SyncRunKind? LastRunKind { get; private set; }

        public bool ConfirmStop(SyncRunKind runKind)
        {
            StopRequests++;
            LastRunKind = runKind;
            return confirms;
        }

        public bool ConfirmCloseWhileRunning() => confirms;
    }

    private sealed class CancellableRunCoordinator : ISyncRunCoordinator
    {
        private readonly SyncRunHandle _handle = new(
            "run",
            Path.Combine(Path.GetTempPath(), "run"),
            Environment.ProcessId,
            DateTimeOffset.UtcNow,
            SyncRunKind.Confluence);

        private bool _cancelled;

        public int CancelCallCount { get; private set; }

        public bool CancelResult { get; init; } = true;

        /// <summary>Reads the stopped worker before its result was written.</summary>
        public bool ResultIsLate { get; init; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(
            string cliPath,
            CancellationToken cancellationToken) =>
            Task.FromResult(_handle);

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromResult(_handle);

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(Snapshot());

        public Task<SyncRunSnapshot> ObserveAsync(
            SyncRunHandle handle,
            CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot());

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken)
        {
            CancelCallCount++;
            _cancelled = CancelResult;
            return Task.FromResult(CancelResult);
        }

        private SyncRunSnapshot Snapshot() => _cancelled
            ? new SyncRunSnapshot(_handle, string.Empty, string.Empty, false, !ResultIsLate, ResultIsLate, null, null,
                !ResultIsLate)
            : new SyncRunSnapshot(_handle, string.Empty, string.Empty, true, false, false, null, null);
    }
}
