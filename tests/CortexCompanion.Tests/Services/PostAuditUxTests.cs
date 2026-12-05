// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Services;

/// <summary>Covers the post-audit UX helpers: handshake status text, timestamps, confirmation gating and accessible names.</summary>
[TestClass]
public sealed class PostAuditUxTests
{
    [TestMethod]
    public void IncompatibleVersionStatusTellsTheUserToUpdateCortex()
    {
        CliHandshakeResult incompatible = new(CliHandshakeStatus.IncompatibleVersion, new CliVersion(2025, 1, 1, 0));

        string text = CliHandshakePresenter.FormatSettingsFailure(incompatible);

        Assert.Contains(AppConstants.MinSupportedCliVersion, text, StringComparison.Ordinal);
        Assert.AreEqual(UiStrings.FormatSettingsCliHandshakeIncompatible(AppConstants.MinSupportedCliVersion), text);
        Assert.AreNotEqual(UiStrings.SettingsCliHandshakeFailed, text);
    }

    [TestMethod]
    [DataRow(CliHandshakeStatus.NotConfigured)]
    [DataRow(CliHandshakeStatus.LaunchFailed)]
    [DataRow(CliHandshakeStatus.TimedOut)]
    [DataRow(CliHandshakeStatus.NonZeroExitCode)]
    [DataRow(CliHandshakeStatus.UnparseableVersion)]
    public void OtherFailuresKeepTheGenericStatus(CliHandshakeStatus status)
    {
        Assert.AreEqual(
            UiStrings.SettingsCliHandshakeFailed,
            CliHandshakePresenter.FormatSettingsFailure(new CliHandshakeResult(status, null)));
    }

    [TestMethod]
    public void TimestampConverterFormatsRfc3339InTheCurrentCulture()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            string expected = new DateTimeOffset(2026, 12, 3, 8, 30, 0, TimeSpan.Zero)
                .ToLocalTime()
                .ToString("g", CultureInfo.CurrentCulture);

            Assert.AreEqual(expected, IsoTimestampConverter.Format("2026-12-03T08:30:00Z"));
            Assert.AreEqual(expected, IsoTimestampConverter.Format("2026-12-03T09:30:00+01:00"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [TestMethod]
    [DataRow("not a date")]
    [DataRow("")]
    public void TimestampConverterShowsUnparseableValuesAsIs(string raw)
    {
        Assert.AreEqual(raw, IsoTimestampConverter.Format(raw));
        Assert.AreEqual(string.Empty, IsoTimestampConverter.Format(null));
    }

    [TestMethod]
    [DataRow("DOC", "DOC", true)]
    [DataRow("doc", "DOC", false)]
    [DataRow("DOC ", "DOC", false)]
    [DataRow("", "DOC", false)]
    [DataRow(null, "DOC", false)]
    [DataRow("DOC", null, false)]
    public void TypedConfirmationRequiresTheExactKey(string? typed, string? expected, bool satisfied)
    {
        Assert.AreEqual(satisfied, ConfirmationDialog.IsTypedConfirmationSatisfied(typed, expected));
    }

    [TestMethod]
    public void RowAccessibleNamesIncludeTheRowIdentity()
    {
        ConfiguredPageViewModel page = new("DOC", "123", "Runbook", null);
        ConfiguredSpaceViewModel space = new("DOC", "docs", "internal", ConfluenceSelection.Pages, [page]);

        Assert.Contains("DOC", space.RemoveAccessibleName, StringComparison.Ordinal);
        Assert.Contains("DOC", space.EditAccessibleName, StringComparison.Ordinal);
        Assert.Contains("DOC", space.OpenAccessibleName, StringComparison.Ordinal);
        Assert.Contains("Runbook", page.RemoveAccessibleName, StringComparison.Ordinal);
        Assert.Contains("123", page.OpenAccessibleName, StringComparison.Ordinal);
        Assert.AreNotEqual(space.RemoveAccessibleName, space.OpenAccessibleName);
    }

    [TestMethod]
    public void WindowsThemeFollowingAppliesOnlyToTheSystemPreference()
    {
        Assert.IsTrue(ThemeService.FollowsWindowsTheme(null));
        Assert.IsTrue(ThemeService.FollowsWindowsTheme("unknown"));
        Assert.IsFalse(ThemeService.FollowsWindowsTheme(AppConstants.ThemeDark));
        Assert.IsFalse(ThemeService.FollowsWindowsTheme(AppConstants.ThemeLight));
    }
}
