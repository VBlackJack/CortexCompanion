// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Localization;

namespace CortexCompanion.Services;

/// <summary>Records an exception nothing else handled, says so when a window exists, then ends the process.</summary>
public sealed class UnhandledExceptionReporter
{
    private readonly Action<string, Exception?> _log;
    private readonly Action _flush;
    private readonly Action<string, string> _showMessage;
    private readonly Action<int> _shutDown;
    private readonly Func<bool> _isWindowMode;
    private readonly string _logsDirectory;
    private bool _isEnding;

    /// <summary>Initializes a reporter over the application's logging, dialog and shutdown operations.</summary>
    /// <param name="log">Records a message and its exception.</param>
    /// <param name="flush">Writes pending log records to disk.</param>
    /// <param name="showMessage">Shows a modal message from its title and text.</param>
    /// <param name="shutDown">Ends the application with an exit code.</param>
    /// <param name="isWindowMode">States whether a person is in front of a window.</param>
    /// <param name="logsDirectory">The folder named in the message.</param>
    public UnhandledExceptionReporter(
        Action<string, Exception?> log,
        Action flush,
        Action<string, string> showMessage,
        Action<int> shutDown,
        Func<bool> isWindowMode,
        string logsDirectory)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _flush = flush ?? throw new ArgumentNullException(nameof(flush));
        _showMessage = showMessage ?? throw new ArgumentNullException(nameof(showMessage));
        _shutDown = shutDown ?? throw new ArgumentNullException(nameof(shutDown));
        _isWindowMode = isWindowMode ?? throw new ArgumentNullException(nameof(isWindowMode));
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);
        _logsDirectory = logsDirectory;
    }

    /// <summary>Handles an exception raised on the interface thread.</summary>
    public void ReportUiException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _log("Unhandled UI exception", exception);
        _flush();

        // A modal message keeps pumping: later failures are only recorded.
        if (_isEnding)
        {
            return;
        }

        _isEnding = true;
        try
        {
            // Worker modes have nobody to answer a dialog: a scheduled task would hang for ever.
            if (_isWindowMode())
            {
                _showMessage(UiStrings.CrashTitle, UiStrings.FormatCrashMessage(_logsDirectory));
            }
        }
        finally
        {
            _shutDown(AppConstants.CliExitError);
        }
    }

    /// <summary>Records an exception that is about to end the process.</summary>
    public void ReportDomainException(object exceptionObject)
    {
        _log("Unhandled application exception", exceptionObject as Exception);
        _flush();
    }
}
