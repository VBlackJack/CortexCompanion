// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Globalization;
using System.Text;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.Services;

/// <summary>Guards what the automatic update reads, keeps and reports about its runs.</summary>
[TestClass]
public sealed class AutomaticUpdateRecordTests
{
    private const int LargeLineCount = 60_000;

    private const string SucceededReport = """
        {"contract_version":1,"operation":"sync","status":"succeeded",
        "counters":{"published_files":4,"removed_files":1,"skipped_files":2,"empty_files":0,"errors":0},
        "errors":[],"errors_truncated":false,"recommendation":"none"}
        """;

    private const string PartialReport = """
        {"contract_version":1,"operation":"sync","status":"partial",
        "counters":{"published_files":3,"removed_files":0,"skipped_files":0,"empty_files":0,"errors":1},
        "indexes":{"chroma":"ok","lexical":"ok"},
        "errors":[{"code":"extraction_failed","phase":"extract","path":"knowledge/bad.pdf"}],
        "errors_truncated":false,"recommendation":"check_sources"}
        """;

    [TestMethod]
    public async Task ALiveRunIsReadFromItsEndOnlyAndShowsTheSameProgress()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        try
        {
            SyncRunHandle handle = CreateLiveRun(temporary, worker);
            StringBuilder log = new();
            for (int index = 0; index < LargeLineCount; index++)
            {
                log.Append("warning: a long diagnostic line that pads the log well beyond the live window ")
                    .Append(index).Append('\n');
            }

            log.Append(Progress(7, 9)).Append('\n').Append("done\n");
            string path = Path.Combine(handle.RunDirectory, "stderr.log");
            await File.WriteAllTextAsync(path, log.ToString());
            await File.WriteAllTextAsync(Path.Combine(handle.RunDirectory, "stdout.log"), "report in progress");
            Assert.IsGreaterThan(4_000_000, new FileInfo(path).Length);
            SyncRunCoordinator coordinator = Coordinator(temporary);

            SyncRunSnapshot live = await coordinator.ObserveAsync(handle, CancellationToken.None);

            Assert.IsTrue(live.IsRunning);
            Assert.IsLessThanOrEqualTo(AppConstants.SyncRunLiveTailBytes, Encoding.UTF8.GetByteCount(live.StandardError));
            Assert.AreEqual(string.Empty, live.StandardOutput);
            Assert.AreEqual(
                SyncProgressParser.ReadLatest(log.ToString()),
                SyncProgressParser.ReadLatest(live.StandardError));

            // Later diagnostics push the record out of the window: the progress shown stays.
            await File.AppendAllTextAsync(path, log.ToString().Replace("CORTEX_PROGRESS", "noise", StringComparison.Ordinal));
            SyncRunSnapshot later = await coordinator.ObserveAsync(handle, CancellationToken.None);
            Assert.AreEqual(7, SyncProgressParser.ReadLatest(later.StandardError)?.Current);

            await SyncRunPersistence.WriteJsonAtomicAsync(
                Path.Combine(handle.RunDirectory, "result.json"),
                new SyncWorkerResult { ExitCode = 0, CompletedAt = DateTimeOffset.UtcNow },
                CancellationToken.None);
            SyncRunSnapshot finished = await coordinator.ObserveAsync(handle, CancellationToken.None);
            Assert.AreEqual(await File.ReadAllTextAsync(path), finished.StandardError);
            Assert.AreEqual("report in progress", finished.StandardOutput);
        }
        finally
        {
            worker.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public async Task ATailThatStartsInsideACharacterKeepsOnlyWholeLines()
    {
        using TemporaryDirectory temporary = new();
        string path = Path.Combine(temporary.Path, "stderr.log");
        // Each line is nine accented letters of two bytes and one line break.
        string line = new('\u00e9', 9);
        await File.WriteAllTextAsync(path, string.Concat(Enumerable.Repeat(line + "\n", 10)));

        // 38 bytes from the end fall on a line start; 30 and 33 fall inside a line, 33 inside a letter.
        foreach ((int window, int expected) in new[] { (38, 2), (30, 1), (33, 1) })
        {
            string tail = await SyncRunPersistence.ReadTailAsync(path, window, CancellationToken.None);

            CollectionAssert.AreEqual(
                Enumerable.Repeat(line, expected).ToArray(),
                tail.Split('\n', StringSplitOptions.RemoveEmptyEntries),
                $"window {window}");
        }

        Assert.AreEqual(
            await File.ReadAllTextAsync(path),
            await SyncRunPersistence.ReadTailAsync(path, 4_096, CancellationToken.None));
    }

    [TestMethod]
    public async Task TheLastSuccessfulDocumentUpdateSurvivesLaterFailures()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        string olderSuccess = await WriteRunAsync(paths, "000", SyncRunKind.LocalDocuments, 0, SucceededReport);
        string success = await WriteRunAsync(paths, "001", SyncRunKind.LocalDocuments, 1, PartialReport);
        string confluence = await WriteRunAsync(paths, "002", SyncRunKind.Confluence, 0, SucceededReport);
        for (int index = 10; index < 10 + AppConstants.SyncRunRetentionCount + 5; index++)
        {
            await WriteRunAsync(paths, $"{index:000}", SyncRunKind.LocalDocuments, 1, string.Empty);
        }

        await SyncWorker.PruneCompletedRunsAsync(Path.Combine(paths.SyncRunsDirectory, "999"));

        Assert.IsTrue(Directory.Exists(success), "Home reads the date of the last update from this run.");
        Assert.IsFalse(Directory.Exists(olderSuccess));
        Assert.IsFalse(Directory.Exists(confluence));
        Assert.HasCount(AppConstants.SyncRunRetentionCount, Directory.GetDirectories(paths.SyncRunsDirectory));
    }

    [TestMethod]
    [DataRow(0, 0, "succeeded")]
    [DataRow(1, 1, "partial")]
    [DataRow(1, 0, "partial")]
    public async Task AScheduledUpdateAndItsIndexingAreOneOperation(int scheduledExit, int indexExit, string expected)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        string report = indexExit == 0 ? SucceededReport : PartialReport;
        await WriteRunAsync(paths, "index-run", SyncRunKind.LocalDocuments, indexExit, report);
        await WriteScheduledAsync(paths, scheduledExit, "index-run");

        OperationHistoryEntry entry = (await ReadHistoryAsync(paths)).Single();

        Assert.AreEqual(HistoryKind.Automatic, entry.Kind);
        Assert.AreEqual(expected == "succeeded" ? HistoryOutcome.Succeeded : HistoryOutcome.Partial, entry.Outcome);
        Assert.AreEqual(
            indexExit == 0 ? new HistoryCounts(4, 1, 2, 0, 0) : new HistoryCounts(3, 0, 0, 0, 1),
            entry.Counts);
        Assert.AreEqual(indexExit == 1, entry.Problems.Any(problem => problem.Path == "knowledge/bad.pdf"));
    }

    [TestMethod]
    public async Task AScheduledUpdateShowsAFailedOrSkippedIndexing()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "broken", SyncRunKind.LocalDocuments, 1, string.Empty);
        await WriteScheduledAsync(paths, 1, "broken");
        OperationHistoryEntry entry = (await ReadHistoryAsync(paths)).Single();
        Assert.AreEqual(HistoryOutcome.Failed, entry.Outcome);
        HistoryRow row = new(entry, isNewest: true, DateTimeOffset.Now);
        Assert.AreEqual(UiStrings.HistoryInspect, row.Lines.Single().Text);
        Assert.IsTrue(row.ShowsRetry);

        using TemporaryDirectory skipped = new();
        AppPaths skippedPaths = new(skipped.Path);
        await WriteRunAsync(skippedPaths, "locked", SyncRunKind.LocalDocuments, 2, string.Empty);
        await WriteScheduledAsync(skippedPaths, 3, "locked");
        entry = (await ReadHistoryAsync(skippedPaths)).Single();
        Assert.AreEqual(HistoryOutcome.Skipped, entry.Outcome);
        row = new(entry, isNewest: true, DateTimeOffset.Now);
        Assert.IsFalse(row.HasDetails);
        Assert.IsFalse(row.ShowsRetry);
        Assert.IsFalse(row.HasSectionAction);
    }

    [TestMethod]
    [DataRow("IndexAlreadyActive")]
    [DataRow("AnotherKind")]
    public async Task AScheduledRunThatFoundAnotherIndexingUnderWayIsSkipped(string failureKind)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        ScheduledRunPersistence persistence = new(paths.ScheduledRunsDirectory);
        ScheduledRunHandle run = await persistence.CreateAsync();
        await persistence.CompleteAsync(run, new ScheduledWorkerResult(3, DateTimeOffset.UtcNow, failureKind));

        Assert.AreEqual(HistoryOutcome.Skipped, (await ReadHistoryAsync(paths)).Single().Outcome);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(3)]
    public async Task AScheduledUpdateWhoseIndexingRunIsGoneOrUnreadableIsStillListed(int exitCode)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteScheduledAsync(paths, exitCode, "gone");
        OperationHistoryEntry entry = (await ReadHistoryAsync(paths)).Single();
        Assert.AreEqual(ExpectedWithoutReport(exitCode), entry.Outcome);
        Assert.IsNull(entry.Counts);

        string broken = await WriteRunAsync(paths, "gone", SyncRunKind.LocalDocuments, 0, SucceededReport);
        await File.WriteAllTextAsync(Path.Combine(broken, "result.json"), "{");
        entry = (await ReadHistoryAsync(paths)).Single();
        Assert.AreEqual(ExpectedWithoutReport(exitCode), entry.Outcome);
        Assert.IsNull(entry.Counts);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(3)]
    public async Task AnOlderScheduledResultWithoutAnIndexingRunIsStillRead(int exitCode)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        ScheduledRunHandle run = await WriteScheduledAsync(paths, exitCode, indexRunId: null);
        // The exact shape older versions wrote: no index run property at all.
        await File.WriteAllTextAsync(
            Path.Combine(run.RunDirectory, "scheduled-run.json"),
            $$"""{"RunId":"{{run.RunId}}","StartedAt":"2026-12-01T10:00:00+00:00"}""");
        await WriteRunAsync(paths, "manual", SyncRunKind.LocalDocuments, 0, SucceededReport);

        IReadOnlyList<OperationHistoryEntry> entries = await ReadHistoryAsync(paths);

        Assert.HasCount(2, entries);
        // An older result with exit 3 and no failure kind is a download that found nothing due.
        Assert.AreEqual(
            exitCode == 1 ? HistoryOutcome.Failed : HistoryOutcome.Succeeded,
            entries.Single(entry => entry.Id == run.RunId).Outcome);
    }

    [TestMethod]
    public async Task ThirtyHourlyUpdatesStayThirtyAutomaticOperations()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        for (int index = 0; index < 34; index++)
        {
            string id = $"{index:000}";
            await SyncWorker.PruneCompletedRunsAsync(Path.Combine(paths.SyncRunsDirectory, id));
            await WriteRunAsync(paths, id, SyncRunKind.LocalDocuments, 0, SucceededReport);
            await WriteScheduledAsync(paths, 0, id);
            // Run identifiers start with the time of the run, to the millisecond.
            await Task.Delay(5);
        }

        IReadOnlyList<OperationHistoryEntry> entries = await ReadHistoryAsync(paths);

        Assert.HasCount(30, entries);
        Assert.IsTrue(entries.All(entry => entry.Kind == HistoryKind.Automatic));
        Assert.IsTrue(
            entries.All(entry => entry.Counts is not null),
            "Each kept automatic update still has the report of its indexing.");
    }

    [TestMethod]
    public async Task ALiveRunIsTheLatestEvenWhenAnotherSortsAfterIt()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        try
        {
            AppPaths paths = new(temporary.Path);
            // Sorts after the live run, as a run started while the clock was ahead would.
            await WriteRunAsync(paths, "zzz", SyncRunKind.LocalDocuments, 0, SucceededReport);
            SyncRunHandle live = new(
                "live",
                Directory.CreateDirectory(Path.Combine(paths.SyncRunsDirectory, "live")).FullName,
                worker.Id,
                worker.StartTime.ToUniversalTime(),
                SyncRunKind.LocalDocuments);
            SyncWorkerState state = new()
            {
                RunId = live.RunId,
                WorkerProcessId = live.WorkerProcessId,
                WorkerStartedAt = live.WorkerStartedAt,
                RunKind = live.RunKind,
            };
            await SyncRunPersistence.WriteJsonAtomicAsync(
                Path.Combine(live.RunDirectory, "worker.json"), state, CancellationToken.None);
            await SyncRunPersistence.WriteJsonAtomicAsync(
                Path.Combine(paths.SyncRunsDirectory, "active-run.json"), state, CancellationToken.None);

            SyncRunCoordinator coordinator = new(
                paths.SyncRunsDirectory,
                Path.Combine(temporary.Path, "CortexCompanion.exe"));

            SyncRunSnapshot? latest = await coordinator.GetLatestAsync(CancellationToken.None);

            Assert.AreEqual("live", latest?.Handle.RunId);
            Assert.IsTrue(latest!.IsRunning);
        }
        finally
        {
            worker.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public async Task AnUnfinishedRunGoesOnceItsWorkerIsGoneAndItIsOlderThanEveryKeptRun()
    {
        using TemporaryDirectory temporary = new();
        using Process worker = StartLongLivedProcess();
        try
        {
            AppPaths paths = new(temporary.Path);
            string abandoned = await WriteRunAsync(paths, "000", SyncRunKind.LocalDocuments, 0, string.Empty);
            string alive = await WriteRunAsync(paths, "001", SyncRunKind.LocalDocuments, 0, string.Empty);
            File.Delete(Path.Combine(abandoned, "result.json"));
            File.Delete(Path.Combine(alive, "result.json"));
            await SyncRunPersistence.WriteJsonAtomicAsync(
                Path.Combine(alive, "worker.json"),
                new SyncWorkerState
                {
                    RunId = "001",
                    WorkerProcessId = worker.Id,
                    WorkerStartedAt = worker.StartTime.ToUniversalTime(),
                    RunKind = SyncRunKind.LocalDocuments,
                },
                CancellationToken.None);
            for (int index = 100; index < 100 + AppConstants.SyncRunRetentionCount; index++)
            {
                await WriteRunAsync(paths, $"{index:000}", SyncRunKind.LocalDocuments, 0, SucceededReport);
            }

            string recent = await WriteRunAsync(paths, "500", SyncRunKind.LocalDocuments, 0, string.Empty);
            File.Delete(Path.Combine(recent, "result.json"));

            await SyncWorker.PruneCompletedRunsAsync(Path.Combine(paths.SyncRunsDirectory, "999"));

            Assert.IsFalse(Directory.Exists(abandoned), "The worker of this run is gone.");
            Assert.IsTrue(Directory.Exists(alive), "The worker of this run is still there.");
            Assert.IsTrue(Directory.Exists(recent), "This run is newer than the kept ones.");
        }
        finally
        {
            worker.Kill(entireProcessTree: true);
        }
    }

    [TestMethod]
    public async Task AScheduledRunWithoutAResultGoesAfterSevenDays()
    {
        using TemporaryDirectory temporary = new();
        string root = Path.Combine(temporary.Path, "scheduled-runs");
        string old = CreateScheduledLeftover(root, TimeSpan.FromDays(8));
        string recent = CreateScheduledLeftover(root, TimeSpan.FromDays(6));

        await new ScheduledRunPersistence(root).CreateAsync();

        Assert.IsFalse(Directory.Exists(old));
        Assert.IsTrue(Directory.Exists(recent));
    }

    private static string CreateScheduledLeftover(string root, TimeSpan age)
    {
        string name = DateTimeOffset.UtcNow.Subtract(age)
            .ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture) + "-leftover";
        return Directory.CreateDirectory(Path.Combine(root, name)).FullName;
    }

    private static HistoryOutcome ExpectedWithoutReport(int exitCode) => exitCode switch
    {
        0 => HistoryOutcome.Succeeded,
        1 => HistoryOutcome.Failed,
        _ => HistoryOutcome.Skipped,
    };

    private static Task<IReadOnlyList<OperationHistoryEntry>> ReadHistoryAsync(AppPaths paths) =>
        new OperationHistoryReader(paths).ReadAsync(CancellationToken.None);

    private static async Task<ScheduledRunHandle> WriteScheduledAsync(AppPaths paths, int exitCode, string? indexRunId)
    {
        ScheduledRunPersistence persistence = new(paths.ScheduledRunsDirectory);
        ScheduledRunHandle run = await persistence.CreateAsync();
        if (indexRunId is not null)
        {
            await persistence.RecordIndexRunAsync(run, indexRunId);
        }

        await persistence.CompleteAsync(run, new ScheduledWorkerResult(exitCode, DateTimeOffset.UtcNow, null));
        return run;
    }

    private static async Task<string> WriteRunAsync(
        AppPaths paths,
        string id,
        SyncRunKind kind,
        int exitCode,
        string output)
    {
        string directory = Path.Combine(paths.SyncRunsDirectory, id);
        Directory.CreateDirectory(directory);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "worker.json"),
            new SyncWorkerState
            {
                RunId = id,
                WorkerProcessId = 1,
                WorkerStartedAt = DateTimeOffset.UtcNow,
                RunKind = kind,
            },
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(directory, "stdout.log"), output);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "result.json"),
            new SyncWorkerResult { ExitCode = exitCode, CompletedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        return directory;
    }

    private static string Progress(int current, int total) =>
        SyncProgressParser.Prefix +
        $$"""{"contract_version":1,"phase":"indexation","current":{{current}},"total":{{total}}}""";

    private static SyncRunCoordinator Coordinator(TemporaryDirectory temporary) => new(
        Path.Combine(temporary.Path, "sync-runs"),
        Path.Combine(temporary.Path, "CortexCompanion.exe"));

    private static SyncRunHandle CreateLiveRun(TemporaryDirectory temporary, Process worker)
    {
        string directory = Path.Combine(temporary.Path, "sync-runs", "live");
        Directory.CreateDirectory(directory);
        return new SyncRunHandle(
            "live", directory, worker.Id, worker.StartTime.ToUniversalTime(), SyncRunKind.LocalDocuments);
    }

    private static Process StartLongLivedProcess()
    {
        ProcessStartInfo startInfo = new("ping.exe") { CreateNoWindow = true, UseShellExecute = false };
        startInfo.ArgumentList.Add("-n");
        startInfo.ArgumentList.Add("60");
        startInfo.ArgumentList.Add("127.0.0.1");
        return Process.Start(startInfo)!;
    }
}
