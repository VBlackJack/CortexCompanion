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
        ConfirmationDialog dialog = ConfirmationDialog.CreateSimple(
            UiStrings.SettingsProfilesApplyConfirmTitle,
            BuildMessage(preview, replaceExistingSpaces),
            preview.ChangesConnection);
        dialog.Owner = Application.Current.MainWindow;
        return ConfirmationDialog.IsConfirmed(dialog.ShowDialog());
    }

    /// <summary>Builds the confirmation text, listing every connection change and its consequence.</summary>
    internal static string BuildMessage(TeamProfileApplyResult preview, bool replaceExistingSpaces)
    {
        ArgumentNullException.ThrowIfNull(preview);
        string profileLabel = string.IsNullOrWhiteSpace(preview.ProfileName)
            ? Path.GetFileName(preview.ProfilePath)
            : preview.ProfileName;
        string userChanged = preview.ConfigChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        string confluenceChanged = preview.ConfluenceChanged ? UiStrings.BooleanYes : UiStrings.BooleanNo;
        string summary = replaceExistingSpaces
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
        TeamProfileConnectionChanges? connection = preview.ConnectionChanges;
        if (connection is null || !connection.HasChanges)
        {
            return summary;
        }

        List<string> lines = [summary, string.Empty];
        if (connection.BaseUrl is not null)
        {
            lines.Add(FormatChange(UiStrings.SettingsProfilesConnectionBaseUrl, connection.BaseUrl));
        }

        if (connection.CredentialTarget is not null)
        {
            lines.Add(FormatChange(UiStrings.SettingsProfilesConnectionCredentialTarget, connection.CredentialTarget));
        }

        lines.Add(string.Empty);
        lines.Add(UiStrings.SettingsProfilesConnectionWarning);
        return string.Join(Environment.NewLine, lines);
    }

    private static string FormatChange(string label, TeamProfileConnectionChange change) =>
        UiStrings.FormatSettingsProfilesConnectionChange(
            label,
            string.IsNullOrEmpty(change.Old) ? UiStrings.SettingsProfilesConnectionNoPreviousValue : change.Old,
            change.New);
}
