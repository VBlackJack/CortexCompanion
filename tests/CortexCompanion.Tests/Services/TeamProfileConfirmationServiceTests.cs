// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class TeamProfileConfirmationServiceTests
{
    private static TeamProfileApplyResult Preview(TeamProfileConnectionChanges? changes) =>
        new(true, @"C:\Profiles\team.toml", "Engineering", true, true, 1, 0, 0, false, false, [], changes);

    [TestMethod]
    public void MessageShowsOldAndNewValuesAndTheCredentialWarning()
    {
        TeamProfileConnectionChanges changes = new(
            new TeamProfileConnectionChange("https://wiki-a.example", "https://wiki-b.example"),
            new TeamProfileConnectionChange("personal-pat", "git:https://github.com"));

        string message = TeamProfileConfirmationService.BuildMessage(Preview(changes), replaceExistingSpaces: false);

        Assert.Contains("https://wiki-a.example", message, StringComparison.Ordinal);
        Assert.Contains("https://wiki-b.example", message, StringComparison.Ordinal);
        Assert.Contains("personal-pat", message, StringComparison.Ordinal);
        Assert.Contains("git:https://github.com", message, StringComparison.Ordinal);
        Assert.Contains(UiStrings.SettingsProfilesConnectionBaseUrl, message, StringComparison.Ordinal);
        Assert.Contains(UiStrings.SettingsProfilesConnectionCredentialTarget, message, StringComparison.Ordinal);
        Assert.Contains(UiStrings.SettingsProfilesConnectionWarning, message, StringComparison.Ordinal);
        Assert.Contains("->", message, StringComparison.Ordinal);
    }

    [TestMethod]
    public void MessageNamesOnlyTheFieldThatChangesAndMarksAMissingPreviousValue()
    {
        TeamProfileConnectionChanges changes = new(
            new TeamProfileConnectionChange(null, "https://wiki-b.example"),
            null);

        string message = TeamProfileConfirmationService.BuildMessage(Preview(changes), replaceExistingSpaces: true);

        Assert.Contains(UiStrings.SettingsProfilesConnectionNoPreviousValue, message, StringComparison.Ordinal);
        Assert.Contains("https://wiki-b.example", message, StringComparison.Ordinal);
        Assert.DoesNotContain(UiStrings.SettingsProfilesConnectionCredentialTarget, message, StringComparison.Ordinal);
        Assert.Contains(UiStrings.SettingsProfilesConnectionWarning, message, StringComparison.Ordinal);
    }

    [TestMethod]
    public void MessageStaysUnchangedWithoutConnectionChanges()
    {
        string expected = UiStrings.FormatSettingsProfilesApplyConfirm(
            "Engineering", UiStrings.BooleanYes, UiStrings.BooleanYes, 1, 0, 0);

        Assert.AreEqual(
            expected,
            TeamProfileConfirmationService.BuildMessage(Preview(null), replaceExistingSpaces: false));
        Assert.AreEqual(
            expected,
            TeamProfileConfirmationService.BuildMessage(
                Preview(new TeamProfileConnectionChanges(null, null)),
                replaceExistingSpaces: false));
    }
}
