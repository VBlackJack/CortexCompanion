// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Views;

namespace CortexCompanion.Services;

/// <summary>Confirms team-profile application with its dry-run preview before mutating local settings.</summary>
public sealed class TeamProfileConfirmationService : ITeamProfileConfirmationService
{
    /// <inheritdoc />
    public bool ConfirmApply(TeamProfileApplyResult preview, bool replaceExistingSpaces)
    {
        ArgumentNullException.ThrowIfNull(preview);
        string profileLabel = string.IsNullOrWhiteSpace(preview.ProfileName)
            ? Path.GetFileName(preview.ProfilePath)
            : preview.ProfileName;
        string userChanged = preview.ConfigChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        string confluenceChanged = preview.ConfluenceChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        string message = replaceExistingSpaces
            ? UiStrings.FormatSettingsProfilesApplyConfirmReplace(
                profileLabel,
                userChanged,
                confluenceChanged,
                preview.SpacesAdded)
            : UiStrings.FormatSettingsProfilesApplyConfirm(
                profileLabel,
                userChanged,
                confluenceChanged,
                preview.SpacesAdded,
                preview.SpacesUpdated,
                preview.SpacesPreserved);
        ConfirmationDialog dialog = ConfirmationDialog.CreateSimple(
            UiStrings.SettingsProfilesApplyConfirmTitle,
            message,
            false);
        dialog.Owner = Application.Current.MainWindow;
        return ConfirmationDialog.IsConfirmed(dialog.ShowDialog());
    }
}
