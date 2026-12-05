// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
[DoNotParallelize]
public sealed class ProcessRunnerTests
{
    [TestMethod]
    public async Task RunAsyncUsesBomlessStrictUtf8ForOutput()
    {
        string probePath = FindLockProbe();
        ProcessRunner runner = new();
        ProcessRequest request = new(
            probePath,
            ["unicode-output"],
            TimeSpan.FromSeconds(10),
            4_096);

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        Assert.AreEqual(0, result.ExitCode);
        Assert.IsNull(result.LaunchError);
        Assert.IsFalse(result.OutcomeUnknown);
        Assert.Contains("G:/Équipe/🔒", result.StandardOutput, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RunAsyncKillsTheRealProcessTreeOnTimeout()
    {
        ProcessRunner runner = new();
        // The probe starts a real child process and prints its identifier before sleeping
        // for thirty seconds. Half a second was not enough room for that start on a loaded
        // machine, so the kill sometimes landed before anything reached standard output and
        // the assertion failed for a reason the test does not care about. The timeout still
        // expires far short of the probe's sleep, so the termination path is unchanged.
        ProcessRequest request = new(
            FindLockProbe(),
            ["spawn-child-tree"],
            TimeSpan.FromSeconds(10),
            4_096);

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        Assert.IsTrue(result.TimedOut);
        Assert.IsTrue(result.OutcomeUnknown);
        Assert.IsTrue(
            int.TryParse(result.StandardOutput.Trim(), out int childProcessId),
            $"Expected numeric child PID in stdout, got '{result.StandardOutput}' (stderr='{result.StandardError}').");
        await AssertProcessExitedAsync(childProcessId);
    }

    [TestMethod]
    [Timeout(15_000, CooperativeCancellation = true)]
    public async Task RunAsyncTimeoutRemainsBoundedWhenTreeTerminationFails()
    {
        int processId = 0;
        bool terminationRequested = false;
        Stopwatch stopwatch = new();
        ProcessRunner runner = new(process =>
        {
            processId = process.Id;
            terminationRequested = true;
            stopwatch.Restart();
            return Task.FromResult(false);
        });
        ProcessRequest request = new(
            FindLockProbe(),
            ["hold-process"],
            TimeSpan.FromMilliseconds(200),
            4_096);
        ProcessRunResult result;
        try
        {
            result = await runner.RunAsync(request, CancellationToken.None);
        }
        finally
        {
            stopwatch.Stop();
            await KillProcessIfAliveAsync(processId);
        }

        Assert.IsTrue(result.TimedOut);
        Assert.IsTrue(result.OutcomeUnknown);
        Assert.IsTrue(terminationRequested);
        Assert.IsTrue(
            stopwatch.Elapsed < TimeSpan.FromSeconds(3),
            $"Timeout boundary took {stopwatch.Elapsed}.");
    }

    [TestMethod]
    [Timeout(15_000, CooperativeCancellation = true)]
    public async Task RunAsyncDoesNotWaitIndefinitelyForInheritedOutputAfterParentExit()
    {
        using TemporaryDirectory temporary = new();
        string childProcessIdPath = Path.Combine(temporary.Path, "child.pid");
        ProcessRunner runner = new();
        ProcessRequest request = new(
            FindLockProbe(),
            ["exit-with-child-tree", childProcessIdPath],
            TimeSpan.FromSeconds(10),
            4_096);
        Stopwatch stopwatch = Stopwatch.StartNew();
        ProcessRunResult result;
        int childProcessId = 0;
        try
        {
            result = await runner.RunAsync(request, CancellationToken.None);
            stopwatch.Stop();
            childProcessId = await TryReadProcessIdAsync(childProcessIdPath);
        }
        finally
        {
            stopwatch.Stop();
            if (childProcessId == 0)
            {
                childProcessId = await TryReadProcessIdAsync(childProcessIdPath);
            }

            await KillProcessIfAliveAsync(childProcessId);
        }

        Assert.AreNotEqual(0, childProcessId);
        Assert.IsTrue(result.OutcomeUnknown);
        Assert.IsNotNull(result.LaunchError);
        Assert.Contains("could not be drained", result.LaunchError, StringComparison.Ordinal);
        Assert.IsTrue(
            stopwatch.Elapsed < TimeSpan.FromSeconds(10),
            $"Output-drain boundary took {stopwatch.Elapsed}.");
    }

    [TestMethod]
    [Timeout(15_000, CooperativeCancellation = true)]
    public async Task RunAsyncCancellationRemainsBoundedWhenTreeTerminationFails()
    {
        int processId = 0;
        bool terminationRequested = false;
        Stopwatch stopwatch = new();
        ProcessRunner runner = new(process =>
        {
            processId = process.Id;
            terminationRequested = true;
            stopwatch.Restart();
            return Task.FromResult(false);
        });
        ProcessRequest request = new(
            FindLockProbe(),
            ["hold-process"],
            TimeSpan.FromSeconds(30),
            4_096);
        using CancellationTokenSource cancellationSource = new(TimeSpan.FromMilliseconds(200));
        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() =>
                runner.RunAsync(request, cancellationSource.Token));
        }
        finally
        {
            stopwatch.Stop();
            await KillProcessIfAliveAsync(processId);
        }

        Assert.IsTrue(terminationRequested);
        Assert.IsTrue(
            stopwatch.Elapsed < TimeSpan.FromSeconds(3),
            $"Cancellation boundary took {stopwatch.Elapsed}.");
    }

    [TestMethod]
    public async Task RunAsyncRejectsInvalidUtf8OutputWithoutLeakingRawBytes()
    {
        ProcessRunner runner = new();
        ProcessRequest request = new(
            FindLockProbe(),
            ["invalid-utf8"],
            TimeSpan.FromSeconds(10),
            4_096);

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        Assert.IsNotNull(result.LaunchError);
        Assert.Contains("not valid UTF-8", result.LaunchError, StringComparison.Ordinal);
        Assert.AreEqual(string.Empty, result.StandardOutput);
    }

    [TestMethod]
    public async Task RunAsyncDoesNotAutoDetectAUtf16BomInsteadOfTheUtf8Contract()
    {
        ProcessRunner runner = new();
        ProcessRequest request = new(
            FindLockProbe(),
            ["utf16-output"],
            TimeSpan.FromSeconds(10),
            4_096);

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        Assert.IsNotNull(result.LaunchError);
        Assert.Contains("not valid UTF-8", result.LaunchError, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow(1000)]
    [DataRow(10000)]
    public async Task SourceCatalogueCrossesTheRealProcessBoundaryWithoutTruncation(int count)
    {
        CatalogueRunner runner = new(FindLockProbe(), count);
        ConfluenceCliClient client = new(runner, FindLockProbe(), Path.GetFullPath("test-config.toml"), TimeSpan.FromSeconds(30));
        ConfluenceCliResult<SourceCatalogContract> result = await client.GetCatalogAsync("TEST", CancellationToken.None);
        Assert.IsTrue(result.IsSuccess);
        Assert.HasCount(count, result.Value!.Pages);
        Assert.IsGreaterThan(16384, runner.Result!.StandardOutput.Length);
        Assert.IsFalse(runner.Result.OutputTruncated);
    }

    [TestMethod]
    public async Task OutputOverflowHasAnExplicitRejectedOutcome()
    {
        ProcessRunResult result = await new ProcessRunner().RunAsync(new ProcessRequest(FindLockProbe(),
            ["catalog-output", "1000"], TimeSpan.FromSeconds(30), 1024), CancellationToken.None);
        Assert.IsTrue(result.OutputTruncated);
        Assert.IsTrue(result.OutcomeUnknown);
        Assert.AreEqual(1024, result.StandardOutput.Length);
        Assert.AreEqual("OutputTruncated", result.LaunchError);
    }

    [TestMethod]
    public async Task RunAsyncStreamsStderrLinesIncrementallyAndSurvivesCallbackErrors()
    {
        using TemporaryDirectory temporary = new();
        string gatePath = Path.Combine(temporary.Path, "first-line-seen.flag");
        List<string> lines = [];
        ProcessRunner runner = new();
        ProcessRequest request = new(
            FindLockProbe(),
            ["stream-progress-gated", gatePath],
            TimeSpan.FromSeconds(30),
            16_384)
        {
            StandardErrorLineReceived = line =>
            {
                int count;
                lock (lines)
                {
                    lines.Add(line);
                    count = lines.Count;
                }

                if (count == 1)
                {
                    // Opens the gate the probe waits on before it writes its second line and exits.
                    File.WriteAllText(gatePath, string.Empty);
                    throw new InvalidOperationException("simulated UI handler failure");
                }
            },
        };

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        // Exit code 0 means the probe saw the gate before exiting: the first callback fired
        // while the process was still running, not after it ended.
        Assert.AreEqual(0, result.ExitCode, $"stderr='{result.StandardError}'");
        Assert.HasCount(2, lines);
    }

    [TestMethod]
    public async Task RunAsyncKeepsCompleteStdoutWhenStderrHoldsInvalidUtf8()
    {
        ProcessRunResult result = await new ProcessRunner().RunAsync(
            new ProcessRequest(FindLockProbe(), ["stderr-invalid-utf8"], TimeSpan.FromSeconds(30), 4_096),
            CancellationToken.None);

        Assert.AreEqual(0, result.ExitCode);
        Assert.IsNull(result.LaunchError);
        Assert.IsFalse(result.OutcomeUnknown);
        Assert.IsFalse(result.OutputTruncated);
        Assert.Contains("contract_version", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("\uFFFD", result.StandardError, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RunAsyncKeepsCompleteStdoutAndAStderrTailWhenStderrOverflows()
    {
        ProcessRunResult result = await new ProcessRunner().RunAsync(
            new ProcessRequest(FindLockProbe(), ["stderr-flood"], TimeSpan.FromSeconds(30), 4_096),
            CancellationToken.None);

        Assert.AreEqual(0, result.ExitCode);
        Assert.IsNull(result.LaunchError);
        Assert.IsFalse(result.OutcomeUnknown);
        Assert.IsFalse(result.OutputTruncated);
        Assert.IsTrue(result.StandardErrorTruncated);
        Assert.Contains("contract_version", result.StandardOutput, StringComparison.Ordinal);
        Assert.AreEqual(AppConstants.MaxStandardErrorCharacters, result.StandardError.Length);
        Assert.EndsWith("END-OF-STDERR" + Environment.NewLine, result.StandardError, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task RunAsyncSkipsOverlongStderrLinesWithoutDroppingSubsequentProgress()
    {
        List<string> lines = [];
        ProcessRunner runner = new();
        ProcessRequest request = new(
            FindLockProbe(),
            ["overlong-stderr-line"],
            TimeSpan.FromSeconds(10),
            16_384)
        {
            StandardErrorLineReceived = line =>
            {
                lock (lines)
                {
                    lines.Add(line);
                }
            },
        };

        ProcessRunResult result = await runner.RunAsync(request, CancellationToken.None);

        Assert.AreEqual(0, result.ExitCode);
        Assert.HasCount(1, lines);
        SyncProgressRecord? parsed = SyncProgressParser.TryParseLine(lines[0]);
        Assert.IsNotNull(parsed);
        Assert.AreEqual(1, parsed.Current);
        Assert.AreEqual(1, parsed.Total);
    }

    [TestMethod]
    public async Task ConfluenceCliClientForwardsStreamedCatalogProgressRecords()
    {
        List<SyncProgressRecord> records = [];
        string probePath = FindLockProbe();
        CatalogStreamRunner runner = new(probePath);
        ConfluenceCliClient client = new(
            runner,
            probePath,
            Path.Combine(Path.GetTempPath(), "confluence.toml"),
            TimeSpan.FromSeconds(10));

        ConfluenceCliResult<SourceCatalogContract> result = await client.GetCatalogAsync(
            "TEST",
            record => records.Add(record),
            CancellationToken.None);

        Assert.IsTrue(result.IsSuccess);
        Assert.HasCount(2, records);
        Assert.AreEqual(1, records[0].Current);
        Assert.AreEqual(2, records[1].Current);
    }

    private sealed class CatalogStreamRunner(string executable) : CortexCompanion.Interfaces.IProcessRunner
    {
        public Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken) =>
            new ProcessRunner().RunAsync(
                request with { FilePath = executable, Arguments = ["stream-progress"] },
                cancellationToken);
    }

    private sealed class CatalogueRunner(string executable, int count) : CortexCompanion.Interfaces.IProcessRunner
    {
        public ProcessRunResult? Result { get; private set; }
        public async Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken token)
        {
            Result = await new ProcessRunner().RunAsync(request with
            { FilePath = executable, Arguments = ["catalog-output", count.ToString(System.Globalization.CultureInfo.InvariantCulture)] }, token);
            return Result;
        }
    }

    private static string FindLockProbe()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(
                directory.FullName,
                "tests",
                "CortexCompanion.LockProbe",
                "bin",
                "Release",
                "net10.0-windows",
                "CortexCompanion.LockProbe.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("The built CortexCompanion.LockProbe.exe was not found.");
    }

    private static async Task AssertProcessExitedAsync(int processId)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                using Process process = Process.GetProcessById(processId);
                if (process.HasExited)
                {
                    return;
                }
            }
            catch (ArgumentException)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100));
        }

        Assert.Fail($"Descendant process {processId} survived tree termination.");
    }

    private static async Task<int> TryReadProcessIdAsync(string path)
    {
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (File.Exists(path) &&
                    int.TryParse(
                        await File.ReadAllTextAsync(path),
                        System.Globalization.CultureInfo.InvariantCulture,
                        out int processId))
                {
                    return processId;
                }
            }
            catch (IOException)
            {
                // The probe may still be atomically closing its process-id file.
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50));
        }

        return 0;
    }

    private static async Task KillProcessIfAliveAsync(int processId)
    {
        if (processId <= 0)
        {
            return;
        }

        try
        {
            using Process process = Process.GetProcessById(processId);
            if (process.HasExited)
            {
                return;
            }

            process.Kill(entireProcessTree: true);
            using CancellationTokenSource cleanupSource = new(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(cleanupSource.Token);
        }
        catch (ArgumentException)
        {
        }
    }
}
