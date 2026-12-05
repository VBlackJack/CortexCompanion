// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    private static readonly CompositeFormat SettingsHealthAllGoodFormat =
        CompositeFormat.Parse(GetString("SettingsHealthAllGood"));
    private static readonly CompositeFormat SettingsHealthWarningsFormat =
        CompositeFormat.Parse(GetString("SettingsHealthWarnings"));
    private static readonly CompositeFormat SettingsHealthAttentionNeededFormat =
        CompositeFormat.Parse(GetString("SettingsHealthAttentionNeeded"));
    private static readonly CompositeFormat SettingsHealthConnectSucceededFormat =
        CompositeFormat.Parse(GetString("SettingsHealthConnectSucceeded"));
    private static readonly CompositeFormat SettingsHealthConnectPartialFormat =
        CompositeFormat.Parse(GetString("SettingsHealthConnectPartial"));
    private static readonly CompositeFormat SettingsHealthRecheckFailedFormat =
        CompositeFormat.Parse(GetString("SettingsHealthRecheckFailed"));
    private static readonly CompositeFormat SettingsHealthClientStatusFormat =
        CompositeFormat.Parse(GetString("SettingsHealthClientStatus"));

    /// <summary>Gets the AI tools and health card heading.</summary>
    public static string SettingsHealthTitle => GetString(nameof(SettingsHealthTitle));

    /// <summary>Gets the plain-language AI tools and health description.</summary>
    public static string SettingsHealthDescription => GetString(nameof(SettingsHealthDescription));

    /// <summary>Gets the ready-to-check status placeholder.</summary>
    public static string SettingsHealthStatusIdle => GetString(nameof(SettingsHealthStatusIdle));

    /// <summary>Gets the unavailable message when Cortex is not connected.</summary>
    public static string SettingsHealthUnavailable => GetString(nameof(SettingsHealthUnavailable));

    /// <summary>Gets the in-flight message shown while running health checks.</summary>
    public static string SettingsHealthChecking => GetString(nameof(SettingsHealthChecking));

    /// <summary>Gets the in-flight message shown while registering AI tools.</summary>
    public static string SettingsHealthConnectingClients => GetString(nameof(SettingsHealthConnectingClients));

    /// <summary>Formats the healthy status summary.</summary>
    public static string FormatSettingsHealthAllGood(int connectedCount) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthAllGoodFormat, connectedCount);

    /// <summary>Formats the warning status summary.</summary>
    public static string FormatSettingsHealthWarnings(int warningCount, int connectedCount) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthWarningsFormat, warningCount, connectedCount);

    /// <summary>Formats the failure attention summary.</summary>
    public static string FormatSettingsHealthAttentionNeeded(int failureCount) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthAttentionNeededFormat, failureCount);

    /// <summary>Formats the client registration success summary.</summary>
    public static string FormatSettingsHealthConnectSucceeded(int registeredCount, int skippedCount) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthConnectSucceededFormat, registeredCount, skippedCount);

    /// <summary>Formats the partial client registration failure summary.</summary>
    public static string FormatSettingsHealthConnectPartial(int registeredCount, int failedCount) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthConnectPartialFormat, registeredCount, failedCount);

    /// <summary>Formats the warning shown when the check after a successful connection fails.</summary>
    public static string FormatSettingsHealthRecheckFailed(string connectSummary) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthRecheckFailedFormat, connectSummary);

    /// <summary>Gets the button label for connecting installed AI tools.</summary>
    public static string SettingsHealthConnectAiTools => GetString(nameof(SettingsHealthConnectAiTools));

    /// <summary>Gets the button label for running a read-only health check.</summary>
    public static string SettingsHealthCheckNow => GetString(nameof(SettingsHealthCheckNow));

    /// <summary>Gets the button label for copying the support report.</summary>
    public static string SettingsHealthCopyReport => GetString(nameof(SettingsHealthCopyReport));

    /// <summary>Gets the status shown after copying the support report.</summary>
    public static string SettingsHealthReportCopied => GetString(nameof(SettingsHealthReportCopied));

    /// <summary>Gets the status shown when clipboard copy fails.</summary>
    public static string SettingsHealthCopyFailed => GetString(nameof(SettingsHealthCopyFailed));

    /// <summary>Gets the fallback message when the health check process fails.</summary>
    public static string SettingsHealthCheckFailed => GetString(nameof(SettingsHealthCheckFailed));

    /// <summary>Gets the fallback message when connecting AI tools fails.</summary>
    public static string SettingsHealthConnectFailed => GetString(nameof(SettingsHealthConnectFailed));

    /// <summary>Gets the collapsible diagnostic details header.</summary>
    public static string SettingsHealthDetailsHeader => GetString(nameof(SettingsHealthDetailsHeader));

    /// <summary>Gets the detected AI tools subheading.</summary>
    public static string SettingsHealthClientsHeading => GetString(nameof(SettingsHealthClientsHeading));

    /// <summary>Gets the Connected client state label.</summary>
    public static string SettingsHealthClientConnected => GetString(nameof(SettingsHealthClientConnected));

    /// <summary>Gets the Needs connection client state label.</summary>
    public static string SettingsHealthClientNeedsRepair => GetString(nameof(SettingsHealthClientNeedsRepair));

    /// <summary>Gets the Not installed client state label.</summary>
    public static string SettingsHealthClientNotInstalled => GetString(nameof(SettingsHealthClientNotInstalled));

    /// <summary>Gets the Unknown client state label.</summary>
    public static string SettingsHealthClientUnknown => GetString(nameof(SettingsHealthClientUnknown));

    /// <summary>Formats one AI client display name and status label.</summary>
    public static string FormatSettingsHealthClientStatus(string displayName, string stateLabel) =>
        string.Format(CultureInfo.CurrentCulture, SettingsHealthClientStatusFormat, displayName, stateLabel);

    /// <summary>Gets guided remediation when an AI client needs connection.</summary>
    public static string SettingsHealthFixClients => GetString(nameof(SettingsHealthFixClients));

    /// <summary>Gets guided remediation when the vector or lexical index needs rebuild.</summary>
    public static string SettingsHealthFixIndex => GetString(nameof(SettingsHealthFixIndex));

    /// <summary>Gets guided remediation when the write lock is held or stale.</summary>
    public static string SettingsHealthFixLock => GetString(nameof(SettingsHealthFixLock));

    /// <summary>Gets guided remediation when the MCP handshake check fails.</summary>
    public static string SettingsHealthFixMcp => GetString(nameof(SettingsHealthFixMcp));
}
