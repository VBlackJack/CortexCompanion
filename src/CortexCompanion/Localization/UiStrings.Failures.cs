// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    private static readonly CompositeFormat CrashMessageFormat =
        CompositeFormat.Parse(GetString("CrashMessage"));

    /// <summary>Gets the notice shown when an action failed without a message of its own.</summary>
    public static string UnexpectedFailureNotice => GetString(nameof(UnexpectedFailureNotice));

    /// <summary>Gets the label that closes the failure notice.</summary>
    public static string UnexpectedFailureDismiss => GetString(nameof(UnexpectedFailureDismiss));

    /// <summary>Gets the label that opens the log folder from the failure notice.</summary>
    public static string UnexpectedFailureOpenLogs => GetString(nameof(UnexpectedFailureOpenLogs));

    /// <summary>Gets the title of the message shown before an unexpected shutdown.</summary>
    public static string CrashTitle => GetString(nameof(CrashTitle));

    /// <summary>Formats the message shown before an unexpected shutdown.</summary>
    public static string FormatCrashMessage(string logsDirectory) =>
        string.Format(CultureInfo.CurrentCulture, CrashMessageFormat, logsDirectory);

    /// <summary>Gets the label that removes a space collecting nothing.</summary>
    public static string ConfirmDiscardEmptySpaceConfirm => GetString(nameof(ConfirmDiscardEmptySpaceConfirm));

    /// <summary>Gets the label that keeps a space collecting nothing.</summary>
    public static string ConfirmDiscardEmptySpaceCancel => GetString(nameof(ConfirmDiscardEmptySpaceCancel));

    /// <summary>Gets the label that stops a running operation.</summary>
    public static string ConfirmStopRunConfirm => GetString(nameof(ConfirmStopRunConfirm));

    /// <summary>Gets the label that lets a running operation continue.</summary>
    public static string ConfirmStopRunCancel => GetString(nameof(ConfirmStopRunCancel));

    /// <summary>Gets the label that closes the application during an operation.</summary>
    public static string ConfirmCloseConfirm => GetString(nameof(ConfirmCloseConfirm));

    /// <summary>Gets the label that keeps the application open during an operation.</summary>
    public static string ConfirmCloseCancel => GetString(nameof(ConfirmCloseCancel));
}
