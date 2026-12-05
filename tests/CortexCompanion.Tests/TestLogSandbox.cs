// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Logging;

namespace CortexCompanion.Tests;

/// <summary>Keeps the static file logger away from the real per-user log directory during a test run.</summary>
public static class TestLogSandbox
{
    private const string SandboxPrefix = "CortexCompanion.Tests.Logs.";

    private static string? _directory;

    /// <summary>Gets the temporary directory every test-run log message is flushed to.</summary>
    public static string LogDirectory => _directory
        ?? throw new InvalidOperationException("The test log sandbox is not initialized.");

    /// <summary>Points the logger at a temporary directory before any test can log.</summary>
    public static void RedirectLogger()
    {
        _directory = Path.Combine(Path.GetTempPath(), SandboxPrefix + Guid.NewGuid().ToString("N"));
        FileLogger.Initialize(_directory);
    }

    /// <summary>Stops the logger and removes the temporary directory.</summary>
    public static void RestoreLogger()
    {
        FileLogger.SetEnabled(false);
        if (_directory is not null)
        {
            try
            {
                System.IO.Directory.Delete(_directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Best effort: a leftover temporary directory must not fail the run.
            }
        }
    }
}
