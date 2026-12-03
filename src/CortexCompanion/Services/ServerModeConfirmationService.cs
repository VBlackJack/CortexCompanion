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
        string message = syncRunning == true || inFlight is > 0 || sessions is > 0
            ? UiStrings.FormatSettingsDaemonStopConfirmActive(sessions ?? 0, inFlight ?? 0)
            : UiStrings.SettingsDaemonStopConfirmIdle;
        return Confirm(UiStrings.SettingsDaemonStopConfirmTitle, message);
    }

    private static bool Confirm(string title, string message)
    {
        ConfirmationDialog dialog = ConfirmationDialog.CreateSimple(title, message, false);
        dialog.Owner = Application.Current.MainWindow;
        return ConfirmationDialog.IsConfirmed(dialog.ShowDialog());
    }
}
