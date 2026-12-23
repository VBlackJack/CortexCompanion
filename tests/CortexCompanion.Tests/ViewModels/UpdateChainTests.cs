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

/// <summary>Covers unreadable run files and interrupted observations of the documents update.</summary>
[TestClass]
public sealed class UpdateChainTests
{
    [TestMethod]
    public async Task TransientReadFailuresDoNotEndTheObservation()
    {
        using TemporaryDirectory temporary = new();
        FailingRunCoordinator coordinator = new() { FailuresBeforeSuccess = 3 };
        await using SyncViewModel viewModel = CreateSync(temporary, coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        await ((AsyncRelayCommand)viewModel.SyncCommand).ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.IsTrue(viewModel.LastRunSucceeded);
        Assert.AreEqual(UiStrings.SyncSucceeded, viewModel.RunResult);
    }

    [TestMethod]
    public async Task PersistentReadFailuresEndTheObservationAsUnknown()
    {
        using TemporaryDirectory temporary = new();
        FailingRunCoordinator coordinator = new() { FailuresBeforeSuccess = int.MaxValue };
        await using SyncViewModel viewModel = CreateSync(temporary, coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        await ((AsyncRelayCommand)viewModel.SyncCommand).ExecuteAsync(null).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.AreEqual(AppConstants.SyncRunMaximumConsecutiveReadFailures, coordinator.ObserveCount);
        Assert.AreEqual(UiStrings.SyncRunUnknown, viewModel.RunResult);
        Assert.IsFalse(viewModel.IsSyncRunning);
    }

    [TestMethod]
    public async Task UnreadableLatestRunIsReportedOnTheScreen()
    {
        using TemporaryDirectory temporary = new();
        FailingRunCoordinator coordinator = new() { LatestFailure = new InvalidDataException("damaged") };
        await using SyncViewModel viewModel = CreateSync(temporary, coordinator);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SyncStateUnreadable, viewModel.StateMessage);
    }

    [TestMethod]
    public async Task StopSeenBeforeItsResultIsWrittenStillCountsAsStopped()
    {
        using TemporaryDirectory temporary = new();
        FailingRunCoordinator coordinator = new() { RunsUntilCancelled = true };
        await using SyncViewModel viewModel = CreateSync(temporary, coordinator);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Task run = ((AsyncRelayCommand)viewModel.SyncCommand).ExecuteAsync(null);

        await ((AsyncRelayCommand)viewModel.CancelCommand).ExecuteAsync(null);
        await run.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.IsTrue(viewModel.LastRunCancelled);
    }

    [TestMethod]
    public async Task LatestRunWithAnUnreadableResultIsReportedAsUnknown()
    {
        using TemporaryDirectory temporary = new();
        string runs = Path.Combine(temporary.Path, "runs");
        string run = Path.Combine(runs, "run");
        await SyncRunPersistence.WriteJsonAtomicAsync(Path.Combine(run, SyncRunPersistence.WorkerStateFileName),
            new SyncWorkerState { RunId = "run", WorkerProcessId = int.MaxValue, WorkerStartedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(run, SyncRunPersistence.ResultFileName), "{ damaged");
        SyncRunCoordinator coordinator = new(runs, Path.Combine(temporary.Path, "companion.exe"));

        SyncRunSnapshot? latest = await coordinator.GetLatestAsync(CancellationToken.None);

        Assert.IsNotNull(latest);
        Assert.AreEqual("run", latest.Handle.RunId);
        Assert.IsTrue(latest.IsUnknown);
        Assert.IsFalse(latest.IsRunning);
    }

    [TestMethod]
    public async Task CorruptActiveRunMarkerDoesNotBlockANewRun()
    {
        using TemporaryDirectory temporary = new();
        string runs = Path.Combine(temporary.Path, "runs");
        Directory.CreateDirectory(runs);
        await File.WriteAllTextAsync(Path.Combine(runs, SyncRunPersistence.ActiveRunFileName), "{ damaged");
        SyncRunCoordinator coordinator = new(runs, Path.Combine(temporary.Path, "companion.exe"))
        {
            // No process is started: reaching the launcher proves the marker was passed.
            ProcessStarter = _ => null,
        };

        await Assert.ThrowsExactlyAsync<SyncWorkerLaunchException>(
            () => coordinator.StartLocalDocumentsAsync("cortex.exe", CancellationToken.None));
    }

    [TestMethod]
    public async Task UnreadableConfluenceConfigurationIsReportedWithoutFailing()
    {
        using TemporaryDirectory temporary = new();
        string configPath = Path.Combine(temporary.Path, "confluence.toml");
        await File.WriteAllTextAsync(configPath, "schema_version = 1\n");
        DeniedConfigStore store = new();
        ConfluenceSetupService setup = new(store,
            new ConfluenceConverterProbe(new StubProcessRunner(ProcessRunResult.Completed(0, string.Empty, string.Empty))),
            Path.Combine(temporary.Path, "converter.exe"), null);
        ConfluenceCliClient client = new(
            new StubProcessRunner(ProcessRunResult.Completed(0, string.Empty, string.Empty)),
            temporary.CreateFakeCli(), configPath, TimeSpan.FromSeconds(30));
        PagesViewModel viewModel = new(client, null, setup, null,
            new ConfluenceConfigPathResolution(configPath, ConfluenceConfigPathOrigin.Default, "APPDATA"), []);

        await viewModel.InitializeAsync(isReadOnly: false);

        Assert.AreEqual(UiStrings.PagesConfigFileAccessFailed, viewModel.StateMessage);
    }

    [TestMethod]
    public async Task OneScreenThatCannotInitializeIsContained()
    {
        await CompanionRuntimeFactory.InitializeScreenAsync("pages",
            () => Task.FromException(new UnauthorizedAccessException("denied")));

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            CompanionRuntimeFactory.InitializeScreenAsync("pages",
                () => Task.FromException(new OperationCanceledException())));
    }

    private static SyncViewModel CreateSync(TemporaryDirectory temporary, ISyncRunCoordinator coordinator) =>
        new(coordinator, temporary.CreateFakeCli(), null, null, [], new AcceptingInterruption());

    private sealed class AcceptingInterruption : IRunInterruptionConfirmationService
    {
        public bool ConfirmStop(SyncRunKind runKind) => true;

        public bool ConfirmCloseWhileRunning() => true;
    }

    private sealed class DeniedConfigStore : IConfluenceConfigStore
    {
        public Task<ConfluenceConfigSnapshot> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromException<ConfluenceConfigSnapshot>(new UnauthorizedAccessException("denied"));

        public Task<ConfluenceConfigSnapshot> WriteAsync(
            ConfluenceConfiguration configuration,
            string? expectedHash,
            CancellationToken cancellationToken) =>
            Task.FromException<ConfluenceConfigSnapshot>(new AssertFailedException("Unexpected write."));
    }

    private sealed class FailingRunCoordinator : ISyncRunCoordinator
    {
        private bool _cancelled;

        public int FailuresBeforeSuccess { get; init; }

        public int ObserveCount { get; private set; }

        public bool RunsUntilCancelled { get; init; }

        public Exception? LatestFailure { get; init; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken) =>
            Task.FromResult(new SyncRunHandle("run", Path.GetTempPath(), Environment.ProcessId,
                DateTimeOffset.UtcNow, SyncRunKind.LocalDocuments));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) =>
            Task.FromException<SyncRunHandle>(new AssertFailedException("Unexpected Confluence sync launch."));

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            LatestFailure is null
                ? Task.FromResult<SyncRunSnapshot?>(null)
                : Task.FromException<SyncRunSnapshot?>(LatestFailure);

        public Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken)
        {
            ObserveCount++;
            if (RunsUntilCancelled)
            {
                // The worker is gone and its cancelled result is not on disk yet.
                return Task.FromResult(new SyncRunSnapshot(handle, string.Empty, string.Empty,
                    !_cancelled, false, _cancelled, null, null));
            }

            return ObserveCount <= FailuresBeforeSuccess
                ? Task.FromException<SyncRunSnapshot>(new IOException("sharing violation"))
                : Task.FromResult(new SyncRunSnapshot(handle, string.Empty, string.Empty, false, true, false, 0, null));
        }

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken)
        {
            _cancelled = true;
            return Task.FromResult(true);
        }
    }
}
