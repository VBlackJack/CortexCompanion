// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Pins the rows of the Home banner, the lines of the list and their words.</summary>
[TestClass]
public sealed class HomeRulesTests
{
    private static readonly DateTimeOffset Noon = new(2026, 5, 12, 12, 0, 0, TimeSpan.Zero);

    private static readonly AttentionCommands Commands = new(Command(), Command(), Command(), Command());

    [TestMethod]
    public void ItemsAreListedInTheOrderOfTheirCauses()
    {
        CortexStatusSnapshot report = new(CortexIndexState.Outdated)
        {
            KnowledgeBasePath = "folder",
            UnreadableCount = 2,
            Notices = [new("private_config_copy", "copy"), new("environment_override", "ignored")],
        };
        AttentionFacts facts = new()
        {
            Report = report,
            Stage = UpdateStage.IndexFailed,
            Health = Health("partial_failure", "degraded"),
            Pat = new(PatBadgeState.Expired, Noon, "config", null),
            MissingSections = ["notes"],
            CortexVersion = new(2027, 1, 1, 0),
            CompanionVersion = new(2026, 1, 1, 0),
            SharedServiceUnavailable = true,
        };

        CollectionAssert.AreEqual(
            new[]
            {
                AttentionCause.LastUpdateFailed, AttentionCause.ConfluenceAccess,
                AttentionCause.SectionFolderMissing, AttentionCause.PrivateSettingsCopy, AttentionCause.ForcedFolder,
                AttentionCause.PagesNotRead, AttentionCause.UnreadableDocuments, AttentionCause.NewerCortex,
                AttentionCause.SharedService,
            },
            AttentionItems.Build(facts, Commands).Select(item => item.Cause).ToArray());
    }

    [TestMethod]
    [DataRow("sync_already_running")]
    [DataRow("retention_cleanup_failed")]
    [DataRow("attempt_in_progress")]
    public void WhatNeedsNoActionIsNeverListed(string code)
    {
        AttentionFacts facts = new()
        {
            Report = new(CortexIndexState.Current),
            Health = Health(code, "error"),
            LastRun = Run(SyncRunKind.LocalDocuments, 1, cancelled: true),
        };

        Assert.IsEmpty(AttentionItems.Build(facts, Commands));
    }

    [TestMethod]
    [DataRow(1, true)]
    [DataRow(2, false)]
    public void ARunRefusedByAnotherUpdateIsNoFailure(int exit, bool listed)
    {
        AttentionFacts facts = new() { LastRun = Run(SyncRunKind.LocalDocuments, exit, cancelled: false) };

        Assert.AreEqual(listed, AttentionItems.Build(facts, Commands)
            .Any(item => item.Cause == AttentionCause.LastUpdateFailed));
    }

    [TestMethod]
    public void AnExpiredAccessBlocksNothingAndSaysSoOnce()
    {
        AttentionFacts facts = new()
        {
            Pat = new(PatBadgeState.Expired, Noon, "config", null),
            Health = Health("run_failed", "error"),
        };

        AttentionItem item = AttentionItems.Build(facts, Commands).Single();

        Assert.AreEqual(AttentionCause.ConfluenceAccess, item.Cause);
        Assert.IsFalse(item.IsBlocking);
    }

    [TestMethod]
    [DataRow("checking", DocumentsState.Checking, StatusSeverity.Info, "HomeCheckingTitle", "", HomeAction.None, NavigationPage.Home, PageSection.None)]
    [DataRow("no Cortex", DocumentsState.CortexUnavailable, StatusSeverity.Error, "HomeCortexUnavailableTitle", "HomeOpenSettings", HomeAction.Open, NavigationPage.Settings, PageSection.CortexConnection)]
    [DataRow("no folder", DocumentsState.NoFolder, StatusSeverity.Info, "HomeNoFolderTitle", "HomeChooseFolder", HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder)]
    [DataRow("updating", DocumentsState.Updating, StatusSeverity.Info, "HomeUpdatingTitle", "HomeSeeProgress", HomeAction.Open, NavigationPage.LocalKnowledgeBase, PageSection.None)]
    [DataRow("blocking item", DocumentsState.NeedsAttention, StatusSeverity.Error, "HomeFolderMissingTitle", "HomeOpenSettings", HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder)]
    [DataRow("never", DocumentsState.UpdateNeeded, StatusSeverity.Info, "HomeNeverTitle", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("new index", DocumentsState.UpdateNeeded, StatusSeverity.Error, "HomeIndexRenewTitle", "HomeRefresh", HomeAction.Refresh, NavigationPage.Home, PageSection.None)]
    [DataRow("rebuild", DocumentsState.UpdateNeeded, StatusSeverity.Warning, "HomeRebuildTitle", "HomeReadAgain", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("changes", DocumentsState.UpdateNeeded, StatusSeverity.Warning, "changes", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("settings changed", DocumentsState.UpdateNeeded, StatusSeverity.Warning, "HomeUpdateNeededTitle", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("interrupted", DocumentsState.UpdateNeeded, StatusSeverity.Warning, "HomeInterruptedTitle", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("need without reading", DocumentsState.UpdateNeeded, StatusSeverity.Warning, "HomeUpdateNeededTitle", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("empty folder", DocumentsState.Unconfirmed, StatusSeverity.Warning, "HomeEmptyFolderTitle", "HomeOpenSettings", HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder)]
    [DataRow("slow folder", DocumentsState.Unconfirmed, StatusSeverity.Info, "HomeUnconfirmedTitle", "HomeRefresh", HomeAction.Refresh, NavigationPage.Home, PageSection.None)]
    [DataRow("unknown", DocumentsState.Unconfirmed, StatusSeverity.Info, "HomeUnconfirmedTitle", "ExperienceUpdate", HomeAction.Update, NavigationPage.Home, PageSection.None)]
    [DataRow("unreadable", DocumentsState.Unconfirmed, StatusSeverity.Warning, "unreadable", "HomeOpenHistory", HomeAction.Open, NavigationPage.History, PageSection.None)]
    [DataRow("no document", DocumentsState.Ready, StatusSeverity.Info, "HomeNoDocumentTitle", "HomeChooseFolder", HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder)]
    [DataRow("ready", DocumentsState.Ready, StatusSeverity.Success, "HomeReadyTitle", "", HomeAction.None, NavigationPage.Home, PageSection.None)]
    public void EachBannerComesFromItsRow(
        string row,
        DocumentsState state,
        StatusSeverity severity,
        string title,
        string button,
        HomeAction action,
        NavigationPage destination,
        PageSection section)
    {
        CortexStatusSnapshot? report = BannerReport(row);
        IReadOnlyList<AttentionItem> items = AttentionItems.Build(new() { Report = report }, Commands);

        HomeBanner banner = HomeBannerRules.Build(new()
        {
            State = state,
            Report = report,
            Items = items,
            Commands = Commands,
            Now = Noon,
        });

        string expected = title switch
        {
            "changes" => UiStrings.FormatHomeChangesTitle(2, true),
            "unreadable" => UiStrings.FormatHomeUnreadableTitle(1),
            _ => Text(title),
        };
        Assert.AreEqual(expected, banner.Title);
        Assert.AreEqual(severity, banner.Severity);
        Assert.AreEqual(button.Length == 0 ? string.Empty : Text(button), banner.ActionLabel);
        Assert.AreEqual(action, banner.Action);
        Assert.AreEqual(destination, banner.Destination);
        Assert.AreEqual(section, banner.Section);
    }

    [TestMethod]
    [DataRow(AttentionCause.ConfigurationInvalid, true, "Settings", PageSection.DocumentsFolder)]
    [DataRow(AttentionCause.FolderMissing, true, "Settings", PageSection.DocumentsFolder)]
    [DataRow(AttentionCause.LastUpdateFailed, true, null, PageSection.None)]
    [DataRow(AttentionCause.ConfluenceAccess, false, "ConfluencePages", PageSection.ReconnectConfluence)]
    [DataRow(AttentionCause.ConfluenceDownloadFailed, false, "LocalKnowledgeBase", PageSection.None)]
    [DataRow(AttentionCause.AutomaticUpdateFailed, false, "History", PageSection.None)]
    [DataRow(AttentionCause.SectionFolderMissing, false, "Settings", PageSection.Sections)]
    [DataRow(AttentionCause.PrivateSettingsCopy, false, null, PageSection.None)]
    [DataRow(AttentionCause.ForcedFolder, false, "Settings", PageSection.DocumentsFolder)]
    [DataRow(AttentionCause.PagesNotRead, false, "LocalKnowledgeBase", PageSection.None)]
    [DataRow(AttentionCause.EmptySpace, false, "ConfluencePages", PageSection.None)]
    [DataRow(AttentionCause.UnreadableDocuments, false, "History", PageSection.None)]
    [DataRow(AttentionCause.ConfluenceAccessExpiresSoon, false, "ConfluencePages", PageSection.ReconnectConfluence)]
    [DataRow(AttentionCause.NewerCortex, false, null, PageSection.None)]
    [DataRow(AttentionCause.ConfluenceSettingsUnreadable, false, "ConfluencePages", PageSection.None)]
    [DataRow(AttentionCause.SharedService, false, "Settings", PageSection.SharedService)]
    public void EachCauseHasItsLine(AttentionCause cause, bool blocking, string? page, PageSection section)
    {
        AttentionItem item = AttentionItems.Build(FactsOf(cause), Commands).Single();

        Assert.AreEqual(cause, item.Cause);
        Assert.AreEqual(blocking, item.IsBlocking);
        Assert.AreEqual(page, item.Destination?.ToString());
        Assert.AreEqual(section, item.Section);
        Assert.AreEqual(page is null, item.Command is not null);
    }

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("fr-FR")]
    public void DatesAndNumbersAreSaidTheWayOneSaysThem(string name)
    {
        CultureInfo culture = CultureInfo.CurrentCulture;
        CultureInfo interfaceCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
            bool french = name == "fr-FR";
            Assert.StartsWith(french ? "aujourd'hui" : "today", UiStrings.FormatHomeDate(Noon, Noon));
            Assert.StartsWith(french ? "hier" : "yesterday", UiStrings.FormatHomeDate(Noon.AddDays(-1), Noon));
            Assert.AreEqual(Noon.AddDays(-2).ToString("g", CultureInfo.CurrentCulture),
                UiStrings.FormatHomeDate(Noon.AddDays(-2), Noon, TimeZoneInfo.Utc));
            Assert.AreEqual("1 document", UiStrings.FormatHomeDocuments(1));
            Assert.AreEqual("2 documents", UiStrings.FormatHomeDocuments(2));
            Assert.AreEqual(french ? "1 point à regarder" : "1 thing to look at", UiStrings.FormatHomeAttentionCount(1));
            Assert.AreEqual(french ? "1 nouveau, 2 supprimés" : "1 new, 2 removed", UiStrings.FormatHomeChanges(1, 0, 2));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = interfaceCulture;
        }
    }

    [TestMethod]
    [DataRow("partial_failure", 1, true)]
    [DataRow("partial_failure", -1, false)]
    [DataRow("run_failed", 1, false)]
    public void APartialDownloadIsNotAskedAgainUntilTheSettingsChange(string code, int hoursAfterSaving, bool done) =>
        Assert.AreEqual(done, MainViewModel.IsDownloadedAsFarAsPossible(
            Health(code, "degraded"), Noon.AddHours(-hoursAfterSaving)));

    [TestMethod]
    public void AnAccessThatExpiresSoonHidesNoPresentFailure()
    {
        AttentionFacts facts = FactsOf(AttentionCause.AutomaticUpdateFailed) with
        {
            Pat = new(PatBadgeState.Warning, Noon, "config", null),
            Health = Health("run_failed", "error"),
        };

        CollectionAssert.AreEqual(
            new[] { AttentionCause.ConfluenceDownloadFailed, AttentionCause.ConfluenceAccessExpiresSoon },
            AttentionItems.Build(facts, Commands).Select(item => item.Cause).ToArray());
        CollectionAssert.Contains(AttentionItems.Build(facts with { Health = null }, Commands)
            .Select(item => item.Cause).ToArray(), AttentionCause.AutomaticUpdateFailed);
    }

    [TestMethod]
    [DataRow(0, true)]
    [DataRow(200, false)]
    public void TheExpiryCodeCountsOnlyForTheCurrentAccess(int daysLater, bool listed)
    {
        AttentionFacts facts = new()
        {
            Pat = new(PatBadgeState.Ok, Noon.AddDays(daysLater), "config", null),
            Health = Health("credential_expires_soon", "degraded") with { AuthExpiresAt = Noon },
        };

        Assert.AreEqual(listed, AttentionItems.Build(facts, Commands)
            .Any(item => item.Cause == AttentionCause.ConfluenceAccessExpiresSoon));
    }

    [TestMethod]
    [DataRow(CortexIndexState.ConfigurationInvalid)]
    [DataRow(CortexIndexState.NoFolder)]
    [DataRow(null)]
    public void AFailedUpdateIsNotOfferedAgainWithoutUsableSettings(CortexIndexState? state)
    {
        AttentionFacts facts = new()
        {
            Stage = UpdateStage.IndexFailed,
            Report = state is { } known ? new(known) : null,
            SettingsUnreadable = state is null,
        };

        Assert.IsFalse(AttentionItems.Build(facts, Commands).Any(item => item.Cause == AttentionCause.LastUpdateFailed));
    }

    [TestMethod]
    [DataRow("documents current", true)]
    [DataRow("update running", false)]
    [DataRow("folder empty", false)]
    [DataRow("new index needed", false)]
    [DataRow("unreadable settings", false)]
    [DataRow("folder missing", false)]
    [DataRow("configuration invalid", false)]
    [DataRow("no folder", false)]
    [DataRow("updated since", false)]
    [DataRow("updated before", true)]
    public void AnInterruptedUpdateIsOfferedOnlyWhenItCanBeTried(string when, bool listed)
    {
        AttentionFacts facts = FactsOf(AttentionCause.AutomaticUpdateFailed) with
        {
            ScheduleFailure = ScheduledRunFailure.Interrupted,
            Report = new(CortexIndexState.Outdated),
        };
        DateTimeOffset run = facts.Schedule!.LastRunTime!.Value;
        facts = when switch
        {
            "documents current" => facts with { Report = new(CortexIndexState.Current) },
            "update running" => facts with { UpdateRunning = true },
            "folder empty" => facts with
            {
                Report = new(CortexIndexState.Outdated) { Notices = [new("folder_empty", null)] },
            },
            "new index needed" => facts with
            {
                Report = new(CortexIndexState.RebuildRequired) { RebuildReasons = ["embedding"] },
            },
            "unreadable settings" => facts with { Report = null, SettingsUnreadable = true },
            "folder missing" => facts with { Report = new(CortexIndexState.FolderMissing) },
            "configuration invalid" => facts with { Report = new(CortexIndexState.ConfigurationInvalid) },
            "no folder" => facts with { Report = new(CortexIndexState.NoFolder) },
            "updated since" => facts with { Report = null, LastUsableUpdate = run.AddMinutes(1) },
            _ => facts with { Report = null, LastUsableUpdate = run.AddMinutes(-1) },
        };

        Assert.AreEqual(listed, AttentionItems.Build(facts, Commands)
            .Any(item => item.Cause == AttentionCause.AutomaticUpdateFailed));
    }

    [TestMethod]
    [DataRow("changes", true)]
    [DataRow("changes", false)]
    [DataRow("settings", true)]
    [DataRow("settings", false)]
    [DataRow("rebuild", true)]
    [DataRow("rebuild", false)]
    public void AnInterruptionIsOneMoreLineUnderAnotherReason(string reason, bool interrupted)
    {
        CortexStatusSnapshot report = new(
            reason == "rebuild" ? CortexIndexState.RebuildRequired : CortexIndexState.Outdated)
        {
            Changes = reason == "changes" ? new(true, 1, 0, 0, []) : null,
            ConfigurationChanged = reason == "settings",
            Notices = interrupted ? [new("update_interrupted", null)] : [],
        };

        // Synchronization passes no date on purpose: the sentence does not depend on it.
        foreach (DateTimeOffset? lastUpdate in new DateTimeOffset?[] { Noon.AddDays(-1), null })
        {
            HomeBanner banner = HomeBannerRules.Build(new()
            {
                State = DocumentsState.UpdateNeeded,
                Report = report,
                Commands = Commands,
                LastUpdate = lastUpdate,
                Now = Noon,
            });

            string[] lines = banner.Detail.Split(Environment.NewLine);
            Assert.AreEqual(interrupted, lines.Contains(UiStrings.HomeInterruptedTry, StringComparer.Ordinal));
            CollectionAssert.DoesNotContain(lines, UiStrings.HomeInterruptedTitle);
            Assert.AreNotEqual(UiStrings.HomeInterruptedTitle, banner.Title);
        }
    }

    [TestMethod]
    [DataRow(ScheduledRunFailure.DownloadFailed, -1, true)]
    [DataRow(ScheduledRunFailure.DownloadFailed, 1, false)]
    [DataRow(ScheduledRunFailure.DocumentsFailed, -1, false)]
    [DataRow(ScheduledRunFailure.NotStarted, -1, false)]
    public void OnlyALaterDownloadHidesAFailedDownload(ScheduledRunFailure failure, int downloadHours, bool listed)
    {
        AttentionFacts facts = FactsOf(AttentionCause.AutomaticUpdateFailed) with
        {
            ScheduleFailure = failure,
            Report = new(CortexIndexState.Current) { LastUsableUpdateAt = Noon.AddMinutes(1) },
            Health = Health("ok", "ok") with { ErrorCode = null, LastSuccessAt = Noon.AddHours(downloadHours) },
        };

        Assert.AreEqual(listed, AttentionItems.Build(facts, Commands)
            .Any(item => item.Cause == AttentionCause.AutomaticUpdateFailed));
    }

    [TestMethod]
    public void ARunThatWindowsCouldNotStartLeadsToTheSchedule()
    {
        AttentionItem item = AttentionItems.Build(
            FactsOf(AttentionCause.AutomaticUpdateFailed) with { ScheduleFailure = ScheduledRunFailure.NotStarted },
            Commands).Single();

        Assert.AreEqual(NavigationPage.ConfluenceScheduling, item.Destination);
        Assert.AreEqual(UiStrings.HomeOpenSchedule, item.ActionLabel);
        Assert.Contains(UiStrings.HomeNotStarted, item.Detail, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public void AnInterruptedAutomaticUpdateIsSaidOnceWithTheUpdateAsItsButton(bool bannerSaysIt, bool listed)
    {
        AttentionFacts facts = FactsOf(AttentionCause.AutomaticUpdateFailed) with
        {
            ScheduleFailure = ScheduledRunFailure.Interrupted,
            Report = new(CortexIndexState.Outdated)
            {
                Notices = bannerSaysIt ? [new("update_interrupted", null)] : [],
            },
        };

        AttentionItem? item = AttentionItems.Build(facts, Commands)
            .SingleOrDefault(entry => entry.Cause == AttentionCause.AutomaticUpdateFailed);

        Assert.AreEqual(listed, item is not null);
        if (item is not null)
        {
            Assert.AreEqual(UiStrings.HomeInterruptedTitle, item.Title);
            Assert.Contains(UiStrings.HomeInterruptedDetail, item.Detail, StringComparison.Ordinal);
            Assert.AreEqual(UiStrings.ExperienceUpdate, item.ActionLabel);
            Assert.AreSame(Commands.Update, item.Command);
            Assert.IsNull(item.Destination);
        }
    }

    [TestMethod]
    public void AScheduleToSaveAgainTakesThePlaceOfItsFailure()
    {
        AttentionFacts failed = FactsOf(AttentionCause.AutomaticUpdateFailed);
        AttentionItem item = AttentionItems.Build(
            failed with { Schedule = failed.Schedule! with { DisplayState = ScheduledTaskDisplayState.NeedsReconfiguration } },
            Commands).Single();

        Assert.AreEqual(AttentionCause.AutomaticUpdateToSave, item.Cause);
        Assert.IsFalse(item.IsBlocking);
        Assert.AreEqual(UiStrings.HomeScheduleToSaveTitle, item.Title);
        Assert.AreEqual(UiStrings.SchedulingNeedsSaving, item.Detail);
        Assert.AreEqual(NavigationPage.ConfluenceScheduling, item.Destination);
    }

    [TestMethod]
    public void ADateOfAnotherSeasonKeepsItsOwnOffset()
    {
        TimeZoneInfo paris = TimeZoneInfo.FindSystemTimeZoneById("Romance Standard Time");
        DateTimeOffset now = new(2026, 10, 24, 18, 0, 0, TimeSpan.FromHours(2));
        DateTimeOffset next = new(2026, 10, 25, 12, 30, 0, TimeSpan.FromHours(1));

        Assert.AreEqual(new DateTime(2026, 10, 25, 12, 30, 0).ToString("g", CultureInfo.CurrentCulture),
            UiStrings.FormatHomeDate(next, now, paris));
    }

    private static string Text(string name) => (string)typeof(UiStrings).GetProperty(name)!.GetValue(null)!;

    private static AttentionFacts FactsOf(AttentionCause cause) => cause switch
    {
        AttentionCause.ConfigurationInvalid => new() { Report = new(CortexIndexState.ConfigurationInvalid) },
        AttentionCause.FolderMissing => new() { Report = new(CortexIndexState.FolderMissing) },
        AttentionCause.LastUpdateFailed => new() { Stage = UpdateStage.IndexFailed },
        AttentionCause.ConfluenceAccess => new() { Pat = new(PatBadgeState.Expired, Noon, "config", null) },
        AttentionCause.ConfluenceDownloadFailed => new() { Stage = UpdateStage.DownloadFailed },
        AttentionCause.AutomaticUpdateFailed => new()
        {
            Schedule = new(ScheduledTaskDisplayState.Active, true, true, true, false, null, Noon, 1, null, null),
            ScheduleFailure = ScheduledRunFailure.DocumentsFailed,
            Now = Noon,
        },
        AttentionCause.SectionFolderMissing => new() { MissingSections = ["notes"] },
        AttentionCause.PrivateSettingsCopy => new() { Report = new(CortexIndexState.Current) { Notices = [new("private_config_copy", "copy")] } },
        AttentionCause.ForcedFolder => new() { Report = new(CortexIndexState.Current) { Notices = [new("environment_override", "x")] } },
        AttentionCause.PagesNotRead => new() { Health = Health("partial_failure", "degraded") },
        AttentionCause.EmptySpace => new() { Health = Health("space_selection_empty", "degraded") },
        AttentionCause.UnreadableDocuments => new() { Report = new(CortexIndexState.Current) { UnreadableCount = 1 } },
        AttentionCause.ConfluenceAccessExpiresSoon => new() { Pat = new(PatBadgeState.Warning, Noon, "config", null) },
        AttentionCause.NewerCortex => new() { CortexVersion = new(2027, 1, 1, 0), CompanionVersion = new(2026, 1, 1, 0) },
        AttentionCause.ConfluenceSettingsUnreadable => new() { Pat = new(PatBadgeState.Error, null, "config", "error"), ConfluenceConfigPath = "config" },
        AttentionCause.SharedService => new() { SharedServiceUnavailable = true },
        _ => throw new ArgumentOutOfRangeException(nameof(cause)),
    };

    private static CortexStatusSnapshot? BannerReport(string row) => row switch
    {
        "checking" => null,
        "no Cortex" => null,
        "no folder" => null,
        "updating" => null,
        "blocking item" => new(CortexIndexState.FolderMissing),
        "never" => new(CortexIndexState.Never),
        "new index" => new(CortexIndexState.RebuildRequired) { RebuildReasons = ["embedding"] },
        "rebuild" => new(CortexIndexState.RebuildRequired) { RebuildReasons = ["format"] },
        "changes" => new(CortexIndexState.Outdated) { Changes = new(true, 1, 1, 0, []) },
        "settings changed" => new(CortexIndexState.Outdated) { ConfigurationChanged = true },
        "interrupted" => new(CortexIndexState.Outdated) { Notices = [new("update_interrupted", null)] },
        "need without reading" => null,
        "empty folder" => new(CortexIndexState.Unknown) { Notices = [new("folder_empty", null)] },
        "slow folder" => new(CortexIndexState.Unknown) { Changes = new(false, 0, 0, 0, []) },
        "unknown" => new(CortexIndexState.Unknown),
        "unreadable" => new(CortexIndexState.Unknown) { UnreadableCount = 1, LastUsableUpdateAt = Noon },
        "no document" => new(CortexIndexState.Current) { Documents = 0 },
        "ready" => new(CortexIndexState.Current) { Documents = 3 },
        _ => throw new ArgumentOutOfRangeException(nameof(row)),
    };

    private static RelayCommand<AttentionCause> Command() => new(_ => { });

    private static SyncRunSnapshot Run(SyncRunKind kind, int exit, bool cancelled) => new(
        new("run", "directory", 1, Noon, kind), string.Empty, string.Empty, false, true, false, exit, null, cancelled);

    private static IngestionHealthSnapshot Health(string code, string status) => new()
    {
        SchemaVersion = 1,
        SourceKind = "confluence",
        LastAttemptAt = Noon,
        Status = status,
        ErrorCode = code,
        Counts = new()
        {
            Seen = 0,
            Converted = 0,
            Failed = 0,
            CarryForward = 0,
            Tombstones = 0,
        },
    };
}
