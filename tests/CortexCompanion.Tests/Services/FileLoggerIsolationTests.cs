// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Logging;
using CortexCompanion.Services;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class FileLoggerIsolationTests
{
    [TestMethod]
    public void LoggerWritesBelowTheTestSandboxNotTheUserLogDirectory()
    {
        string? current = FileLogger.CurrentLogDirectory;
        string userLogs = new AppPaths().LogsDirectory;

        Assert.IsNotNull(current);
        Assert.AreEqual(
            Path.GetFullPath(TestLogSandbox.LogDirectory),
            Path.GetFullPath(current));
        Assert.AreNotEqual(
            Path.GetFullPath(userLogs).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar),
            StringComparer.OrdinalIgnoreCase);
    }

    [TestMethod]
    public void FlushedMessagesReachTheSandboxOnly()
    {
        string marker = "isolation-marker-" + Guid.NewGuid().ToString("N");

        FileLogger.Info(marker);
        FileLogger.Flush();

        bool inSandbox = Directory.Exists(TestLogSandbox.LogDirectory) &&
            Directory.EnumerateFiles(TestLogSandbox.LogDirectory, "*.log")
                .Any(file => File.ReadAllText(file).Contains(marker, StringComparison.Ordinal));
        Assert.IsTrue(inSandbox, "The message was not written to the sandbox log directory.");

        string userLogs = new AppPaths().LogsDirectory;
        bool leaked = Directory.Exists(userLogs) &&
            Directory.EnumerateFiles(userLogs, "*.log")
                .Any(file => ReadSharedText(file).Contains(marker, StringComparison.Ordinal));
        Assert.IsFalse(leaked, "A test log message reached the real user log directory.");
    }

    private static string ReadSharedText(string path)
    {
        using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using StreamReader reader = new(stream);
        return reader.ReadToEnd();
    }
}
