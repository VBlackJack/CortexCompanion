// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>
/// Runs a configured executable without a shell or console window and captures bounded output.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    private static readonly Encoding Utf8WithoutBom = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    // Diagnostic stderr never decides the verdict: invalid bytes become replacement characters.
    private static readonly Encoding LenientUtf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false);
    private readonly Func<Process, Task<bool>> _terminateProcessAsync;

    /// <summary>Initializes the production process boundary with bounded tree termination.</summary>
    public ProcessRunner()
        : this(TryTerminateAsync)
    {
    }

    internal ProcessRunner(Func<Process, Task<bool>> terminateProcessAsync)
    {
        _terminateProcessAsync = terminateProcessAsync ??
            throw new ArgumentNullException(nameof(terminateProcessAsync));
    }

    /// <inheritdoc />
    public async Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Stopwatch stopwatch = Stopwatch.StartNew();

        ProcessStartInfo startInfo = new()
        {
            FileName = request.FilePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8WithoutBom,
            StandardErrorEncoding = Utf8WithoutBom,
            WorkingDirectory = Path.GetDirectoryName(request.FilePath) ?? string.Empty,
        };

        foreach (string argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using Process process = new() { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                FileLogger.Warn("Cortex CLI process did not start");
                return ProcessRunResult.FailedToLaunch("Process.Start returned false.");
            }
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            FileLogger.Error("Cortex CLI process could not be started", exception);
            return ProcessRunResult.FailedToLaunch(exception.GetType().Name);
        }

        using StreamReader standardOutputReader = new(
            process.StandardOutput.BaseStream,
            Utf8WithoutBom,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1_024,
            leaveOpen: true);
        using StreamReader standardErrorReader = new(
            process.StandardError.BaseStream,
            LenientUtf8,
            detectEncodingFromByteOrderMarks: false,
            bufferSize: 1_024,
            leaveOpen: true);
        using CancellationTokenSource outputReadSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        Task<BoundedOutput> standardOutputTask = ReadBoundedAsync(
            standardOutputReader,
            request.MaxOutputCharacters,
            outputReadSource.Token);
        Task<BoundedOutput> standardErrorTask = ReadBoundedAsync(
            standardErrorReader,
            AppConstants.MaxStandardErrorCharacters,
            outputReadSource.Token,
            request.StandardErrorLineReceived,
            keepTail: true);

        using CancellationTokenSource timeoutSource = new(request.Timeout);
        using CancellationTokenSource linkedSource = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            timeoutSource.Token);

        try
        {
            await process.WaitForExitAsync(linkedSource.Token);
        }
        catch (OperationCanceledException) when (timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            ProcessOutputCapture timedOut = await TerminateAndCaptureAsync(
                process,
                standardOutputTask,
                standardErrorTask,
                outputReadSource);
            FileLogger.Warn(
                $"Cortex CLI process timed out timeoutMilliseconds={(long)request.Timeout.TotalMilliseconds} " +
                $"elapsedMilliseconds={stopwatch.ElapsedMilliseconds}");
            return ProcessRunResult.Timeout(timedOut.StandardOutput, timedOut.StandardError);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = await TerminateAndCaptureAsync(
                process,
                standardOutputTask,
                standardErrorTask,
                outputReadSource);
            throw;
        }
        catch (Exception exception) when (
            exception is ObjectDisposedException or
            InvalidOperationException)
        {
            ProcessOutputCapture rejected = await TerminateAndCaptureAsync(
                process,
                standardOutputTask,
                standardErrorTask,
                outputReadSource);
            FileLogger.Error("Cortex CLI process completion could not be observed", exception);
            return ProcessRunResult.OutcomeUnknownFailure(
                rejected.StandardOutput,
                rejected.StandardError,
                "Process completion could not be observed.");
        }

        ProcessOutputCapture completed = await CaptureOutputBoundedAsync(
            standardOutputTask,
            standardErrorTask,
            outputReadSource);
        outputReadSource.Cancel();
        if (!completed.IsComplete)
        {
            FileLogger.Warn("Cortex CLI process output did not close after process exit");
            return ProcessRunResult.OutcomeUnknownFailure(
                completed.StandardOutput,
                completed.StandardError,
                "Process output could not be drained within the bounded grace period.");
        }

        if (!completed.IsValidUtf8)
        {
            FileLogger.Warn("Cortex CLI process output was not valid UTF-8");
            return ProcessRunResult.OutcomeUnknownFailure(
                string.Empty,
                string.Empty,
                "Process output was not valid UTF-8.");
        }

        if (completed.Truncated)
        {
            return ProcessRunResult.OutcomeUnknownFailure(completed.StandardOutput, completed.StandardError,
                "OutputTruncated") with
            { OutputTruncated = true };
        }

        return ProcessRunResult.Completed(
            process.ExitCode,
            completed.StandardOutput,
            completed.StandardError) with
        {
            StandardErrorTruncated = completed.StandardErrorTruncated,
        };
    }

    private static async Task<BoundedOutput> ReadBoundedAsync(
        StreamReader reader,
        int maximumCharacters,
        CancellationToken cancellationToken,
        Action<string>? lineCallback = null,
        bool keepTail = false)
    {
        const int BufferLength = 1_024;
        char[] buffer = new char[BufferLength];
        StringBuilder retained = new(Math.Min(maximumCharacters, BufferLength));
        StringBuilder? lineBuffer = lineCallback is not null ? new(256) : null;
        bool lineOverflowed = false;
        bool truncated = false;

        while (true)
        {
            int charactersRead = await reader.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (charactersRead == 0)
            {
                if (lineCallback is not null && lineBuffer is not null && !lineOverflowed && lineBuffer.Length > 0)
                {
                    if (lineBuffer[^1] == '\r')
                    {
                        lineBuffer.Length -= 1;
                    }

                    if (lineBuffer.Length > 0)
                    {
                        InvokeLineCallback(lineCallback, lineBuffer.ToString());
                    }
                }

                return new BoundedOutput(retained.ToString(), truncated);
            }

            if (lineCallback is not null && lineBuffer is not null)
            {
                for (int index = 0; index < charactersRead; index++)
                {
                    char character = buffer[index];
                    if (character == '\n')
                    {
                        if (!lineOverflowed)
                        {
                            if (lineBuffer.Length > 0 && lineBuffer[^1] == '\r')
                            {
                                lineBuffer.Length -= 1;
                            }

                            InvokeLineCallback(lineCallback, lineBuffer.ToString());
                        }

                        lineBuffer.Clear();
                        lineOverflowed = false;
                    }
                    else if (!lineOverflowed)
                    {
                        if (lineBuffer.Length < AppConstants.MaxProgressLineCharacters)
                        {
                            lineBuffer.Append(character);
                        }
                        else
                        {
                            lineOverflowed = true;
                            lineBuffer.Clear();
                        }
                    }
                }
            }

            if (keepTail)
            {
                // Keep the end of the stream: the last diagnostic lines explain a failure best.
                retained.Append(buffer, 0, charactersRead);
                if (retained.Length > maximumCharacters)
                {
                    retained.Remove(0, retained.Length - maximumCharacters);
                    truncated = true;
                }

                continue;
            }

            int remaining = maximumCharacters - retained.Length;
            truncated |= charactersRead > remaining;
            if (remaining > 0)
            {
                retained.Append(buffer, 0, Math.Min(remaining, charactersRead));
            }
        }
    }

    private static void InvokeLineCallback(Action<string> lineCallback, string line)
    {
        try
        {
            lineCallback(line);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            FileLogger.Warn($"Cortex CLI stderr line callback failed: {exception.GetType().Name}");
        }
    }

    private static async Task<ProcessOutputCapture> CaptureOutputAsync(
        Task<BoundedOutput> standardOutputTask,
        Task<BoundedOutput> standardErrorTask)
    {
        try
        {
            BoundedOutput standardOutput = await standardOutputTask;
            BoundedOutput standardError = await standardErrorTask;
            return new ProcessOutputCapture(true, true, standardOutput.Text, standardError.Text)
            {
                Truncated = standardOutput.Truncated,
                StandardErrorTruncated = standardError.Truncated,
            };
        }
        catch (DecoderFallbackException)
        {
            ObserveFault(standardOutputTask);
            ObserveFault(standardErrorTask);
            return new ProcessOutputCapture(true, false, string.Empty, string.Empty);
        }
    }

    private async Task<ProcessOutputCapture> TerminateAndCaptureAsync(
        Process process,
        Task<BoundedOutput> standardOutputTask,
        Task<BoundedOutput> standardErrorTask,
        CancellationTokenSource outputReadSource)
    {
        bool terminated;
        try
        {
            terminated = await _terminateProcessAsync(process);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            FileLogger.Error("Timed-out Cortex CLI process could not be terminated", exception);
            terminated = false;
        }

        if (!terminated)
        {
            outputReadSource.Cancel();
        }

        ProcessOutputCapture capture = await CaptureOutputBoundedAsync(
            standardOutputTask,
            standardErrorTask,
            outputReadSource);
        outputReadSource.Cancel();
        return capture;
    }

    private static async Task<ProcessOutputCapture> CaptureOutputBoundedAsync(
        Task<BoundedOutput> standardOutputTask,
        Task<BoundedOutput> standardErrorTask,
        CancellationTokenSource outputReadSource)
    {
        Task<ProcessOutputCapture> captureTask = CaptureOutputAsync(
            standardOutputTask,
            standardErrorTask);
        try
        {
            return await captureTask.WaitAsync(AppConstants.ProcessOutputDrainGracePeriod);
        }
        catch (OperationCanceledException)
        {
            return ProcessOutputCapture.Empty;
        }
        catch (TimeoutException)
        {
            FileLogger.Warn("Cortex CLI output drain timed out after process termination");
            outputReadSource.Cancel();
            ObserveFault(captureTask);
            return ProcessOutputCapture.Empty;
        }
    }

    private static async Task<bool> TryTerminateAsync(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return true;
            }

            process.Kill(entireProcessTree: true);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            FileLogger.Error("Cortex CLI process tree could not be terminated", exception);
            return HasExited(process);
        }

        using CancellationTokenSource graceSource = new(AppConstants.ProcessTerminationGracePeriod);
        try
        {
            await process.WaitForExitAsync(graceSource.Token);
            return true;
        }
        catch (OperationCanceledException) when (graceSource.IsCancellationRequested)
        {
            FileLogger.Warn("Cortex CLI process did not exit within the termination grace period");
            return HasExited(process);
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            FileLogger.Error("Cortex CLI process exit could not be observed", exception);
            return HasExited(process);
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    private static void ObserveFault(Task task)
    {
        _ = task.ContinueWith(
            static completed => _ = completed.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private sealed record BoundedOutput(string Text, bool Truncated);

    private sealed record ProcessOutputCapture(
        bool IsComplete,
        bool IsValidUtf8,
        string StandardOutput,
        string StandardError)
    {
        public bool Truncated { get; init; }
        public bool StandardErrorTruncated { get; init; }
        public static ProcessOutputCapture Empty { get; } = new(false, true, string.Empty, string.Empty);
    }
}
