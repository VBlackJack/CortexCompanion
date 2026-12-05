// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Text.Json;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

/// <summary>Guards the identity checks and durable record of a stopped detached run.</summary>
[TestClass]
[DoNotParallelize]
public sealed class SyncRunCancellationTests
{
    [TestMethod]
    public async Task RestartRecoversADeadWorkerAsUnknownWithoutLosingItsLogs()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        SyncRunHandle handle = CreateRun(temporary, worker);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(handle.RunDirectory, SyncRunPersistence.WorkerStateFileName),
            new SyncWorkerState
            {
                RunId = handle.RunId,
                WorkerProcessId = handle.WorkerProcessId,
                WorkerStartedAt = handle.WorkerStartedAt,
                RunKind = handle.RunKind,
            }, CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(handle.RunDirectory, "stdout.log"), "partial output");
        worker.Kill(entireProcessTree: true);
        await worker.WaitForExitAsync();
        SyncRunCoordinator restarted = new(RunsRoot(temporary), FakeCompanion(temporary));
        SyncRunSnapshot? snapshot = await restarted.GetLatestAsync(CancellationToken.None);
        Assert.IsNotNull(snapshot);
        Assert.IsTrue(snapshot.IsUnknown);
        Assert.IsFalse(snapshot.IsCompleted);
        Assert.AreEqual("partial output", snapshot.StandardOutput);
        Assert.IsNull(snapshot.ExitCode);
    }

    [TestMethod]
    public async Task CancelStopsTheLiveWorkerAndRecordsTheCancelledResult()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        SyncRunHandle handle = CreateRun(temporary, worker);

        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary));
        bool stopped = await coordinator.CancelAsync(handle, CancellationToken.None);

        Assert.IsTrue(stopped);
        Assert.IsTrue(worker.WaitForExit(5_000));
        SyncWorkerResult? result = ReadResult(handle);
        Assert.IsNotNull(result);
        Assert.IsTrue(result.Cancelled);
        Assert.IsNull(result.ExitCode);
        Assert.IsNull(result.LaunchError);
    }

    [TestMethod]
    public async Task CancelReportsTheCancelledRunThroughObservation()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        SyncRunHandle handle = CreateRun(temporary, worker);

        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary));
        await coordinator.CancelAsync(handle, CancellationToken.None);
        SyncRunSnapshot snapshot = await coordinator.ObserveAsync(handle, CancellationToken.None);

        Assert.IsTrue(snapshot.IsCancelled);
        Assert.IsTrue(snapshot.IsCompleted);
        Assert.IsFalse(snapshot.IsRunning);
    }

    [TestMethod]
    public async Task CancelRefusesAnAlreadyTerminalRun()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        try
        {
            SyncRunHandle handle = CreateRun(temporary, worker);
            File.WriteAllText(
                Path.Combine(handle.RunDirectory, SyncRunPersistence.ResultFileName),
                """{"exit_code":0,"launch_error":null,"completed_at":"2026-09-01T00:00:00+00:00"}""");

            SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary));

            Assert.IsFalse(await coordinator.CancelAsync(handle, CancellationToken.None));
            Assert.IsFalse(worker.HasExited, "A terminal run must not kill an unrelated process.");
        }
        finally
        {
            worker.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public async Task CancelRefusesAHandleWhoseStartTimeDoesNotMatch()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        try
        {
            SyncRunHandle live = CreateRun(temporary, worker);
            // Same PID, different observed start: the PID was reused, so it is not ours.
            SyncRunHandle recycled = live with { WorkerStartedAt = live.WorkerStartedAt.AddHours(-1) };

            SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary));

            Assert.IsFalse(await coordinator.CancelAsync(recycled, CancellationToken.None));
            Assert.IsFalse(worker.HasExited, "A mismatched identity must never be killed.");
            Assert.IsFalse(File.Exists(
                Path.Combine(live.RunDirectory, SyncRunPersistence.ResultFileName)));
        }
        finally
        {
            worker.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public async Task CancelRefusesARunDirectoryOutsideTheApplicationRoot()
    {
        using TemporaryDirectory temporary = new();
        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary));
        SyncRunHandle escaped = new(
            "run",
            Path.Combine(temporary.Path, "elsewhere", "run"),
            Environment.ProcessId,
            DateTimeOffset.UtcNow,
            SyncRunKind.LocalDocuments);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => coordinator.CancelAsync(escaped, CancellationToken.None));
    }

    [TestMethod]
    public async Task CancelKeepsAResultThatAppearedWhileTheWorkerWasBeingStopped()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        SyncRunHandle handle = CreateRun(temporary, worker);
        const string workerResult = """{"exit_code":0,"launch_error":null,"completed_at":"2026-09-01T00:00:00+00:00"}""";
        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary))
        {
            AfterWorkerStopped = resultPath => File.WriteAllText(resultPath, workerResult),
        };

        bool cancelled = await coordinator.CancelAsync(handle, CancellationToken.None);

        Assert.IsFalse(cancelled);
        Assert.AreEqual(
            workerResult,
            File.ReadAllText(Path.Combine(handle.RunDirectory, SyncRunPersistence.ResultFileName)));
    }

    [TestMethod]
    public async Task CreateNewWriteNeverReplacesAnExistingFile()
    {
        using TemporaryDirectory temporary = new();
        string path = Path.Combine(temporary.Path, "result.json");

        bool first = await SyncRunPersistence.WriteJsonCreateNewAsync(
            path, new SyncWorkerResult { ExitCode = 0, CompletedAt = DateTimeOffset.UtcNow }, CancellationToken.None);
        string written = File.ReadAllText(path);
        bool second = await SyncRunPersistence.WriteJsonCreateNewAsync(
            path, new SyncWorkerResult { ExitCode = 7, CompletedAt = DateTimeOffset.UtcNow }, CancellationToken.None);

        Assert.IsTrue(first);
        Assert.IsFalse(second);
        Assert.AreEqual(written, File.ReadAllText(path));
        Assert.AreEqual(0, Directory.GetFiles(temporary.Path, "*.tmp").Length, "No temporary file may be left behind.");
    }

    [TestMethod]
    public async Task StartStopsTheWorkerWhenItsStateCannotBeRecorded()
    {
        using TemporaryDirectory temporary = new();
        int startedId = 0;
        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary))
        {
            ProcessStarter = _ => StartTracked(out startedId),
            StateWriter = (_, _, _) => Task.FromException(new IOException("disk full")),
        };

        await Assert.ThrowsExactlyAsync<IOException>(
            () => coordinator.StartLocalDocumentsAsync("cortex.exe", CancellationToken.None));

        Assert.IsTrue(HasExited(startedId), "An untracked worker must not be left running.");
        string[] results = Directory.GetFiles(
            RunsRoot(temporary),
            SyncRunPersistence.ResultFileName,
            SearchOption.AllDirectories);
        Assert.HasCount(1, results, "A killed untracked worker must leave a failed result.");
        SyncWorkerResult? recorded = JsonSerializer.Deserialize<SyncWorkerResult>(File.ReadAllText(results[0]));
        Assert.IsNotNull(recorded);
        Assert.IsNull(recorded.ExitCode);
        Assert.AreEqual(nameof(IOException), recorded.LaunchError);
    }

    [TestMethod]
    public async Task StartStopsTheWorkerWhenRecordingItsStateIsCancelled()
    {
        using TemporaryDirectory temporary = new();
        int startedId = 0;
        SyncRunCoordinator coordinator = new(RunsRoot(temporary), FakeCompanion(temporary))
        {
            ProcessStarter = _ => StartTracked(out startedId),
            StateWriter = (_, _, _) => Task.FromCanceled(new CancellationToken(canceled: true)),
        };

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(
            () => coordinator.StartLocalDocumentsAsync("cortex.exe", CancellationToken.None));

        Assert.IsTrue(HasExited(startedId), "An untracked worker must not be left running.");
    }

    [TestMethod]
    public async Task UnexpectedWorkerFailureLeavesAFailedResultAndKeepsAnExistingOne()
    {
        using TemporaryDirectory temporary = new();
        string runDirectory = Path.Combine(temporary.Path, "run");
        string resultPath = Path.Combine(runDirectory, SyncRunPersistence.ResultFileName);

        await SyncWorker.TryRecordFailureAsync(runDirectory, new InvalidDataException("boom"));
        SyncWorkerResult? failed = JsonSerializer.Deserialize<SyncWorkerResult>(File.ReadAllText(resultPath));

        Assert.IsNotNull(failed);
        Assert.IsNull(failed.ExitCode);
        Assert.AreEqual(nameof(InvalidDataException), failed.LaunchError);

        string before = File.ReadAllText(resultPath);
        await SyncWorker.TryRecordFailureAsync(runDirectory, new InvalidOperationException("later"));
        Assert.AreEqual(before, File.ReadAllText(resultPath));
    }

    private static Process StartTracked(out int processId)
    {
        Process process = StartLongLivedProcess();
        processId = process.Id;
        return process;
    }

    private static bool HasExited(int processId)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);
                if (process.HasExited)
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                return true;
            }

            Thread.Sleep(50);
        }

        return false;
    }

    private static string RunsRoot(TemporaryDirectory temporary) =>
        Path.Combine(temporary.Path, "sync-runs");

    private static string FakeCompanion(TemporaryDirectory temporary)
    {
        string path = Path.Combine(temporary.Path, "CortexCompanion.exe");
        if (!File.Exists(path))
        {
            File.WriteAllText(path, "test sentinel");
        }

        return path;
    }

    private static Process StartLongLivedProcess()
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = "cmd.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
        };
        startInfo.ArgumentList.Add("/c");
        startInfo.ArgumentList.Add("pause");
        return Process.Start(startInfo)
            ?? throw new InvalidOperationException("The test worker process did not start.");
    }

    private static SyncRunHandle CreateRun(TemporaryDirectory temporary, Process worker)
    {
        string runId = "20260901T000000000Z-" + Guid.NewGuid().ToString("N");
        string runDirectory = Path.Combine(RunsRoot(temporary), runId);
        Directory.CreateDirectory(runDirectory);
        return new SyncRunHandle(
            runId,
            runDirectory,
            worker.Id,
            worker.StartTime.ToUniversalTime(),
            SyncRunKind.LocalDocuments);
    }

    private static SyncWorkerResult? ReadResult(SyncRunHandle handle) =>
        JsonSerializer.Deserialize<SyncWorkerResult>(
            File.ReadAllText(Path.Combine(handle.RunDirectory, SyncRunPersistence.ResultFileName)));
}
