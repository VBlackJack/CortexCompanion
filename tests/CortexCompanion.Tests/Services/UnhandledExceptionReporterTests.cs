// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Services;

namespace CortexCompanion.Tests.Services;

/// <summary>Guards what an exception nothing else handled does in each mode.</summary>
[TestClass]
public sealed class UnhandledExceptionReporterTests
{
    private const string LogsDirectory = @"C:\Users\Example\AppData\Local\CortexCompanion\logs";

    [TestMethod]
    public void WindowModeLogsFlushesShowsOneMessageThenShutsDown()
    {
        Recorder recorder = new(windowMode: true);

        recorder.Reporter.ReportUiException(new InvalidOperationException("boom"));

        Assert.AreEqual("log,flush,show,shutdown", string.Join(',', recorder.Calls));
        Assert.AreEqual(UiStrings.CrashTitle, recorder.Title);
        Assert.AreEqual(UiStrings.FormatCrashMessage(LogsDirectory), recorder.Message);
        Assert.Contains(LogsDirectory, recorder.Message!, StringComparison.Ordinal);
        Assert.AreEqual(AppConstants.CliExitError, recorder.ExitCode);
    }

    [TestMethod]
    public void WorkerModeNeverShowsADialogAndExitsWithTheErrorCode()
    {
        Recorder recorder = new(windowMode: false);

        recorder.Reporter.ReportUiException(new InvalidOperationException("boom"));

        Assert.AreEqual("log,flush,shutdown", string.Join(',', recorder.Calls));
        Assert.AreEqual(AppConstants.CliExitError, recorder.ExitCode);
    }

    [TestMethod]
    public void ASecondExceptionWhileTheMessageIsOpenIsOnlyLogged()
    {
        Recorder recorder = new(windowMode: true);
        recorder.WhileShowing = () =>
        {
            recorder.WhileShowing = null;
            recorder.Reporter.ReportUiException(new InvalidOperationException("second"));
        };

        recorder.Reporter.ReportUiException(new InvalidOperationException("first"));

        Assert.AreEqual("log,flush,show,log,flush,shutdown", string.Join(',', recorder.Calls));
    }

    [TestMethod]
    public void AMessageThatCannotBeShownStillEndsTheApplication()
    {
        Recorder recorder = new(windowMode: true)
        {
            WhileShowing = () => throw new InvalidOperationException("no desktop"),
        };

        Assert.ThrowsExactly<InvalidOperationException>(
            () => recorder.Reporter.ReportUiException(new InvalidOperationException("boom")));

        Assert.AreEqual("shutdown", recorder.Calls[^1]);
    }

    [TestMethod]
    public void ADomainExceptionIsLoggedAndFlushedOnly()
    {
        Recorder recorder = new(windowMode: true);

        recorder.Reporter.ReportDomainException(new InvalidOperationException("boom"));

        Assert.AreEqual("log,flush", string.Join(',', recorder.Calls));
    }

    private sealed class Recorder
    {
        public Recorder(bool windowMode) => Reporter = new UnhandledExceptionReporter(
            (_, _) => Calls.Add("log"),
            () => Calls.Add("flush"),
            (title, message) =>
            {
                Calls.Add("show");
                Title = title;
                Message = message;
                WhileShowing?.Invoke();
            },
            code =>
            {
                Calls.Add("shutdown");
                ExitCode = code;
            },
            () => windowMode,
            LogsDirectory);

        public UnhandledExceptionReporter Reporter { get; }

        public List<string> Calls { get; } = [];

        public string? Title { get; private set; }

        public string? Message { get; private set; }

        public int? ExitCode { get; private set; }

        public Action? WhileShowing { get; set; }
    }
}
