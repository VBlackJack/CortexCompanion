// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Views;

namespace CortexCompanion.Services;

/// <summary>Confirms shared-server mode switches and daemon shutdown requests.</summary>
public sealed class ServerModeConfirmationService : IServerModeConfirmationService
{
    /// <inheritdoc />
    public bool ConfirmModeChange(string targetModeLabel, bool daemonRunning)
    {
        string message = daemonRunning
            ? UiStrings.FormatSettingsServerModeConfirmWithRunningDaemon(targetModeLabel)
            : UiStrings.FormatSettingsServerModeConfirm(targetModeLabel);
        return Confirm(UiStrings.SettingsServerModeConfirmTitle, message);
    }

    /// <inheritdoc />
    public bool ConfirmStopDaemon(int? sessions, int? inFlight, bool? syncRunning)
    {
        return Confirm(UiStrings.SettingsDaemonStopConfirmTitle, DescribeStop(sessions, inFlight, syncRunning));
    }

    // No count of connections means that the state is unknown: never say that the service is idle then.
    internal static string DescribeStop(int? sessions, int? inFlight, bool? syncRunning) =>
        sessions is null
            ? UiStrings.SettingsDaemonStopConfirmUnknown
            : syncRunning == true || inFlight is > 0 || sessions > 0
                ? UiStrings.FormatSettingsDaemonStopConfirmActive(sessions.Value, inFlight ?? 0)
                : UiStrings.SettingsDaemonStopConfirmIdle;

    private static bool Confirm(string title, string message)
    {
        ConfirmationDialog dialog = ConfirmationDialog.CreateSimple(title, message, false);
        dialog.Owner = Application.Current.MainWindow;
        return ConfirmationDialog.IsConfirmed(dialog.ShowDialog());
    }
}
