// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class ScheduledWorkerTests
{
    private const string UsablePartialReport = """
        {"contract_version":1,"operation":"sync","status":"partial",
        "counters":{"errors":1},"indexes":{"chroma":"ok","lexical":"ok"},"recommendation":"check_sources"}
        """;

    [TestMethod]
    public async Task WithoutAConfluenceFileTheDocumentsAreStillIndexed()
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([]);
        FakeCoordinator coordinator = new(Completed(0));
        ScheduledWorkerArguments arguments = CreateArguments(temporary);
        File.Delete(arguments.ConfluenceConfigPath);

        int result = await CreateWorker(temporary, runner, coordinator).ExecuteAsync(arguments);

        Assert.AreEqual(0, result);
        Assert.IsEmpty(runner.Calls);
        Assert.AreEqual(1, coordinator.StartCount);
        Assert.IsNull((await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    [DataRow(0, 0, null)]
    [DataRow(3, 0, null)]
    [DataRow(2, 0, null)]
    [DataRow(1, 1, "SyncExit1")]
    [DataRow(5, 1, "SyncExit5")]
    public async Task DocumentsAreIndexedWhateverConfluenceAnswers(
        int syncExit,
        int expectedExit,
        string? expectedFailure)
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([ScheduledProcessResult.Completed(syncExit)]);
        FakeCoordinator coordinator = new(Completed(0));

        int result = await CreateWorker(temporary, runner, coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(expectedExit, result);
        Assert.AreEqual(1, coordinator.StartCount);
        Assert.AreEqual(expectedFailure, (await ReadResultAsync(temporary)).FailureKind);
        Assert.HasCount(1, runner.Calls);
        CollectionAssert.AreEqual(
            new[]
            {
                "confluence", "--config", Path.Combine(temporary.Path, "confluence.toml"),
                "--ingestion-config", Path.Combine(temporary.Path, "ingestion.toml"), "sync",
            },
            runner.Calls[0].ToArray());
    }

    [TestMethod]
    public async Task AConfluenceLaunchErrorIsAFailedDownload()
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([ScheduledProcessResult.FailedToLaunch("Win32Exception")]);
        FakeCoordinator coordinator = new(Completed(0));

        int result = await CreateWorker(temporary, runner, coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(1, result);
        Assert.AreEqual(1, coordinator.StartCount);
    }

    [TestMethod]
    [DataRow(1, true, false, null, 0, null)]
    [DataRow(1, false, false, null, 1, "IndexExit1")]
    [DataRow(2, false, false, null, 3, "IndexLocked")]
    [DataRow(null, false, true, null, 3, "IndexCancelled")]
    [DataRow(null, false, false, "Win32Exception", 1, "IndexWin32Exception")]
    public async Task TheIndexingOutcomeDecidesTheExitCode(
        int? indexExit,
        bool usableReport,
        bool cancelled,
        string? launchError,
        int expectedExit,
        string? expectedFailure)
    {
        using TemporaryDirectory temporary = new();
        FakeCoordinator coordinator = new(Snapshot(
            indexExit,
            usableReport ? UsablePartialReport : string.Empty,
            cancelled: cancelled,
            launchError: launchError));

        int result = await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(expectedExit, result);
        Assert.AreEqual(expectedFailure, (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    public async Task AVanishedIndexingRunIsAFailure()
    {
        using TemporaryDirectory temporary = new();
        FakeCoordinator coordinator = new(
            Running(),
            _ => Snapshot(null, string.Empty, completed: false, unknown: true)(_));

        Assert.AreEqual(1, await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary)));

        Assert.AreEqual("IndexVanished", (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    [DataRow(true, 3, "IndexAlreadyActive")]
    [DataRow(false, 1, "IndexLaunch")]
    public async Task AnIndexingRunThatCannotStartIsNamed(bool alreadyActive, int expectedExit, string expectedFailure)
    {
        using TemporaryDirectory temporary = new();
        FakeCoordinator coordinator = new()
        {
            StartException = alreadyActive
                ? new SyncRunAlreadyActiveException()
                : new SyncWorkerLaunchException("sentinel"),
        };

        int result = await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(expectedExit, result);
        Assert.AreEqual(expectedFailure, (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    public async Task AFullDiskAfterAFailedDownloadKeepsTheDownloadReason()
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([ScheduledProcessResult.Completed(5)]);
        FakeCoordinator coordinator = new() { StartException = new IOException("disk full") };

        Assert.AreEqual(1, await CreateWorker(temporary, runner, coordinator).ExecuteAsync(CreateArguments(temporary)));

        Assert.AreEqual("SyncExit5", (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    public async Task ADocumentsStepThatCannotBePreparedIsALaunchFailure()
    {
        using TemporaryDirectory temporary = new();
        FakeCoordinator coordinator = new() { StartException = new UnauthorizedAccessException("denied") };

        Assert.AreEqual(1, await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary)));

        Assert.AreEqual("IndexLaunch", (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    public async Task AFailedDownloadStaysAFailureWhenTheDocumentsStepIsSkipped()
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([ScheduledProcessResult.Completed(1)]);
        FakeCoordinator coordinator = new() { StartException = new SyncRunAlreadyActiveException() };

        Assert.AreEqual(1, await CreateWorker(temporary, runner, coordinator).ExecuteAsync(CreateArguments(temporary)));

        // The download is what failed: its reason is the one recorded.
        Assert.AreEqual("SyncExit1", (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    [DataRow("vault_unavailable", "check_sources", false, 1)]
    [DataRow("vault_unavailable", "check_sources", true, 1)]
    [DataRow("vault_empty", "check_sources", false, 1)]
    [DataRow("vault_empty", "check_sources", true, 1)]
    [DataRow("vault_empty", "fix_configuration", true, 1)]
    [DataRow("section_unavailable", "fix_configuration", true, 0)]
    public async Task ADocumentsFolderThatWasNotReadIsAFailure(
        string code,
        string recommendation,
        bool withConfluencePages,
        int expectedExit)
    {
        using TemporaryDirectory temporary = new();
        string report = $$"""
            {"contract_version":1,"operation":"sync","status":"partial",
            "counters":{"published_files":{{(withConfluencePages ? 4 : 0)}},"errors":2},
            "indexes":{"chroma":"ok","lexical":"ok"},"recommendation":"{{recommendation}}",
            "errors":[{"code":"section_unavailable","phase":"validate","path":"a"},
            {"code":"{{code}}","phase":"validate","path":"b"}]}
            """;
        FakeCoordinator coordinator = new(Snapshot(1, report));

        int result = await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(expectedExit, result);
    }

    [TestMethod]
    public async Task ARunStoppedJustBeforeItsResultIsWrittenIsNotAVanishedRun()
    {
        using TemporaryDirectory temporary = new();
        FakeCoordinator coordinator = new(
            Snapshot(null, string.Empty, completed: false, unknown: true),
            Snapshot(null, string.Empty, cancelled: true));
        ScheduledWorker worker = CreateWorker(temporary, NotDue(), coordinator);
        List<TimeSpan> waits = [];
        worker.Delay = wait =>
        {
            waits.Add(wait);
            return Task.CompletedTask;
        };

        Assert.AreEqual(3, await worker.ExecuteAsync(CreateArguments(temporary)));

        Assert.AreEqual("IndexCancelled", (await ReadResultAsync(temporary)).FailureKind);
        CollectionAssert.AreEqual(new[] { AppConstants.ScheduledIndexPollingInterval }, waits);
    }

    [TestMethod]
    [DataRow(false, true, true)]
    [DataRow(true, true, false)]
    [DataRow(false, false, false)]
    public async Task ARunRefusedForAMissingCortexIsRecordedBelowItsOwnRootOnly(
        bool cliExists,
        bool expectedRoot,
        bool recorded)
    {
        using TemporaryDirectory temporary = new();
        string root = Path.Combine(temporary.Path, "scheduled-runs");
        string cliPath = temporary.CreateFakeCli();
        IReadOnlyList<string> arguments = ScheduledWorkerArguments.BuildWorkerArguments(
            root,
            cliPath,
            Path.Combine(temporary.Path, "ingestion.toml"),
            Path.Combine(temporary.Path, "confluence.toml"),
            AppConstants.IngestionSourceKind);
        if (!cliExists)
        {
            File.Delete(cliPath);
        }

        string owned = expectedRoot ? root : Path.Combine(temporary.Path, "elsewhere");

        Assert.AreEqual(recorded, await ScheduledWorker.TryRecordMissingCliAsync(arguments, owned));

        Assert.AreEqual(recorded, Directory.Exists(root));
        if (recorded)
        {
            ScheduledWorkerResult result = await ReadResultAsync(temporary);
            Assert.AreEqual(1, result.ExitCode);
            Assert.AreEqual("CliMissing", result.FailureKind);
        }
        else
        {
            Assert.IsFalse(Directory.Exists(owned));
        }
    }

    [TestMethod]
    [DataRow(3, 0)]
    [DataRow(AppConstants.SyncRunMaximumConsecutiveReadFailures - 1, 0)]
    [DataRow(AppConstants.SyncRunMaximumConsecutiveReadFailures, 1)]
    public async Task ReadFailuresAreToleratedUpToTheLimit(int failures, int expectedExit)
    {
        using TemporaryDirectory temporary = new();
        Func<SyncRunHandle, SyncRunSnapshot> fail = _ => throw new IOException("sentinel");
        FakeCoordinator coordinator = new([.. Enumerable.Repeat(fail, failures), Completed(0)]);

        int result = await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(expectedExit, result);
        Assert.AreEqual(expectedExit == 0 ? null : "IndexUnreadable", (await ReadResultAsync(temporary)).FailureKind);
    }

    [TestMethod]
    public async Task ReadFailuresOnlyCountWhenTheyAreConsecutive()
    {
        using TemporaryDirectory temporary = new();
        Func<SyncRunHandle, SyncRunSnapshot> fail = _ => throw new IOException("sentinel");
        Func<SyncRunHandle, SyncRunSnapshot>[] almost =
            [.. Enumerable.Repeat(fail, AppConstants.SyncRunMaximumConsecutiveReadFailures - 1)];
        FakeCoordinator coordinator = new([.. almost, Running(), .. almost, Completed(0)]);

        Assert.AreEqual(0, await CreateWorker(temporary, NotDue(), coordinator).ExecuteAsync(CreateArguments(temporary)));
    }

    [TestMethod]
    public async Task TheIndexingRunIsRecordedAsSoonAsItStartsAndPolledAtItsOwnPace()
    {
        using TemporaryDirectory temporary = new();
        string? recorded = null;
        List<TimeSpan> waits = [];
        FakeCoordinator coordinator = new(
            _ =>
            {
                recorded = ReadState(temporary).IndexRunId;
                return Running()(_);
            },
            Completed(0));
        ScheduledWorker worker = CreateWorker(temporary, NotDue(), coordinator);
        worker.Delay = wait =>
        {
            waits.Add(wait);
            return Task.CompletedTask;
        };

        await worker.ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(FakeCoordinator.RunId, recorded);
        CollectionAssert.AreEqual(new[] { AppConstants.ScheduledIndexPollingInterval }, waits);
        Assert.AreEqual(TimeSpan.FromSeconds(2), AppConstants.ScheduledIndexPollingInterval);
    }

    [TestMethod]
    public async Task FailedHandshakeDownloadsAndIndexesNothing()
    {
        using TemporaryDirectory temporary = new();
        QueueProcessRunner runner = new([]);
        FakeCoordinator coordinator = new(Completed(0));
        StubHandshake handshake = new(new CliHandshakeResult(
            CliHandshakeStatus.IncompatibleVersion,
            new CliVersion(2026, 8, 4, 0)));

        int result = await CreateWorker(temporary, runner, coordinator, handshake).ExecuteAsync(CreateArguments(temporary));

        Assert.AreEqual(1, result);
        Assert.IsEmpty(runner.Calls);
        Assert.AreEqual(0, coordinator.StartCount);
    }

    [TestMethod]
    public async Task DownloadWaitHasNoApplicationTimeoutOrCancellationPath()
    {
        using TemporaryDirectory temporary = new();
        BlockingProcessRunner runner = new();

        Task<int> execution = CreateWorker(temporary, runner, new FakeCoordinator(Completed(0)))
            .ExecuteAsync(CreateArguments(temporary));
        await runner.Started.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.IsFalse(execution.IsCompleted);
        runner.Release.TrySetResult(ScheduledProcessResult.Completed(3));
        Assert.AreEqual(0, await execution.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    [TestMethod]
    public async Task HandshakeUsesTheSavedCliTimeout()
    {
        using TemporaryDirectory temporary = new();
        StubHandshake handshake = CompatibleHandshake();
        ScheduledWorker worker = CreateWorker(
            temporary,
            NotDue(),
            new FakeCoordinator(Completed(0)),
            handshake,
            AppConstants.MaximumCliTimeoutSeconds);

        Assert.AreEqual(0, await worker.ExecuteAsync(CreateArguments(temporary)));

        Assert.IsNotNull(handshake.ObservedSettings);
        Assert.AreEqual(AppConstants.MaximumCliTimeoutSeconds, handshake.ObservedSettings.EffectiveCliTimeoutSeconds);
    }

    private static ScheduledWorker CreateWorker(
        TemporaryDirectory temporary,
        IScheduledProcessRunner runner,
        ISyncRunCoordinator coordinator,
        ICliHandshakeService? handshake = null,
        int? cliTimeoutSeconds = null) =>
        new(
            handshake ?? CompatibleHandshake(),
            runner,
            coordinator,
            new ScheduledRunPersistence(Path.Combine(temporary.Path, "scheduled-runs")),
            cliTimeoutSeconds)
        {
            Delay = _ => Task.CompletedTask,
        };

    private static QueueProcessRunner NotDue() => new([ScheduledProcessResult.Completed(3)]);

    private static StubHandshake CompatibleHandshake() => new(new CliHandshakeResult(
        CliHandshakeStatus.Compatible,
        new CliVersion(2026, 8, 5, 0)));

    private static Func<SyncRunHandle, SyncRunSnapshot> Snapshot(
        int? exitCode,
        string output,
        bool completed = true,
        bool unknown = false,
        bool cancelled = false,
        string? launchError = null) => handle => new SyncRunSnapshot(
            handle,
            string.Empty,
            output,
            !completed && !unknown,
            completed,
            unknown,
            exitCode,
            launchError,
            cancelled);

    private static Func<SyncRunHandle, SyncRunSnapshot> Completed(int exitCode) => Snapshot(exitCode, string.Empty);

    private static Func<SyncRunHandle, SyncRunSnapshot> Running() => Snapshot(null, string.Empty, completed: false);

    private static ScheduledRunState ReadState(TemporaryDirectory temporary) => Read<ScheduledRunState>(
        temporary,
        ScheduledRunPersistence.StateFileName);

    private static Task<ScheduledWorkerResult> ReadResultAsync(TemporaryDirectory temporary) =>
        Task.FromResult(Read<ScheduledWorkerResult>(temporary, ScheduledRunPersistence.ResultFileName));

    private static T Read<T>(TemporaryDirectory temporary, string fileName)
    {
        string run = Directory.GetDirectories(Path.Combine(temporary.Path, "scheduled-runs")).Single();
        return System.Text.Json.JsonSerializer.Deserialize<T>(File.ReadAllText(Path.Combine(run, fileName)))!;
    }

    private static ScheduledWorkerArguments CreateArguments(TemporaryDirectory temporary)
    {
        string confluencePath = Path.Combine(temporary.Path, "confluence.toml");
        File.WriteAllText(confluencePath, "schema_version = 1");
        return new ScheduledWorkerArguments(
            Path.Combine(temporary.Path, "scheduled-runs"),
            temporary.CreateFakeCli(),
            Path.Combine(temporary.Path, "ingestion.toml"),
            confluencePath,
            AppConstants.IngestionSourceKind);
    }

    // Answers each observation with the next step; the last step is repeated.
    private sealed class FakeCoordinator(params Func<SyncRunHandle, SyncRunSnapshot>[] steps) : ISyncRunCoordinator
    {
        public const string RunId = "index-run";
        private int _next;

        public Exception? StartException { get; init; }

        public int StartCount { get; private set; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken)
        {
            StartCount++;
            return StartException is null
                ? Task.FromResult(new SyncRunHandle(
                    RunId, RunId, 1, DateTimeOffset.UtcNow, SyncRunKind.LocalDocuments))
                : Task.FromException<SyncRunHandle>(StartException);
        }

        public Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromResult(steps[Math.Min(_next++, steps.Length - 1)](handle));

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath,
            string confluenceConfigPath,
            bool force,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubHandshake(CliHandshakeResult result) : ICliHandshakeService
    {
        public AppSettings? ObservedSettings { get; private set; }

        public Task<CliHandshakeResult> EvaluateAsync(
            AppSettings settings,
            CancellationToken cancellationToken = default)
        {
            ObservedSettings = settings;
            return Task.FromResult(result);
        }
    }

    private sealed class QueueProcessRunner(IEnumerable<ScheduledProcessResult> results) : IScheduledProcessRunner
    {
        private readonly Queue<ScheduledProcessResult> _results = new(results);

        public List<IReadOnlyList<string>> Calls { get; } = [];

        public Task<ScheduledProcessResult> RunAsync(
            string filePath,
            IReadOnlyList<string> arguments,
            string standardOutputPath,
            string standardErrorPath)
        {
            Calls.Add(arguments);
            return Task.FromResult(_results.Dequeue());
        }
    }

    private sealed class BlockingProcessRunner : IScheduledProcessRunner
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<ScheduledProcessResult> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ScheduledProcessResult> RunAsync(
            string filePath,
            IReadOnlyList<string> arguments,
            string standardOutputPath,
            string standardErrorPath)
        {
            Started.TrySetResult();
            return Release.Task;
        }
    }
}
