// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Views;

namespace CortexCompanion.Services;

/// <summary>Confirms destructive deletion of local usage statistics before running `cortex stats --reset`.</summary>
public sealed class UsageStatsConfirmationService : IUsageStatsConfirmationService
{
    /// <inheritdoc />
    public bool ConfirmReset()
    {
        ConfirmationDialog dialog = ConfirmationDialog.CreateSimple(
            UiStrings.HistoryStatsResetConfirmTitle,
            UiStrings.HistoryStatsResetConfirmMessage,
            false);
        dialog.Owner = Application.Current.MainWindow;
        return ConfirmationDialog.IsConfirmed(dialog.ShowDialog());
    }
}
