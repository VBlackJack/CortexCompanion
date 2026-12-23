// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

/// <summary>Exposes the texts of the update steps and of the history.</summary>
public static partial class UiStrings
{
    private static readonly CompositeFormat SyncStepNumberedFormat = CompositeFormat.Parse(GetString("SyncStepNumbered"));
    private static readonly CompositeFormat SyncLastUpdateWithCountsFormat = CompositeFormat.Parse(GetString("SyncLastUpdateWithCounts"));
    private static readonly CompositeFormat HistoryReasonOtherFormat = CompositeFormat.Parse(GetString("HistoryReasonOther"));
    private static readonly CompositeFormat HistoryConfluencePageFormat = CompositeFormat.Parse(GetString("HistoryConfluencePage"));
    private static readonly CompositeFormat HistoryCountSentenceFormat = CompositeFormat.Parse(GetString("HistoryCountSentence"));
    private static readonly CompositeFormat HistoryMoreOneFormat = CompositeFormat.Parse(GetString("HistoryMoreOne"));
    private static readonly CompositeFormat HistoryMoreManyFormat = CompositeFormat.Parse(GetString("HistoryMoreMany"));
    private static readonly CompositeFormat HistoryCountChangedOneFormat = CompositeFormat.Parse(GetString("HistoryCountChangedOne"));
    private static readonly CompositeFormat HistoryCountChangedManyFormat = CompositeFormat.Parse(GetString("HistoryCountChangedMany"));
    private static readonly CompositeFormat HistoryCountRemovedOneFormat = CompositeFormat.Parse(GetString("HistoryCountRemovedOne"));
    private static readonly CompositeFormat HistoryCountRemovedManyFormat = CompositeFormat.Parse(GetString("HistoryCountRemovedMany"));
    private static readonly CompositeFormat HistoryCountCurrentOneFormat = CompositeFormat.Parse(GetString("HistoryCountCurrentOne"));
    private static readonly CompositeFormat HistoryCountCurrentManyFormat = CompositeFormat.Parse(GetString("HistoryCountCurrentMany"));
    private static readonly CompositeFormat HistoryCountLeftOutOneFormat = CompositeFormat.Parse(GetString("HistoryCountLeftOutOne"));
    private static readonly CompositeFormat HistoryCountLeftOutManyFormat = CompositeFormat.Parse(GetString("HistoryCountLeftOutMany"));
    private static readonly CompositeFormat HistoryCountProblemOneFormat = CompositeFormat.Parse(GetString("HistoryCountProblemOne"));
    private static readonly CompositeFormat HistoryCountProblemManyFormat = CompositeFormat.Parse(GetString("HistoryCountProblemMany"));


    /// <summary>Gets the resource SyncStepDownload.</summary>
    public static string SyncStepDownload => GetString("SyncStepDownload");

    /// <summary>Gets the resource SyncStepIndex.</summary>
    public static string SyncStepIndex => GetString("SyncStepIndex");

    /// <summary>Gets the resource SyncStepWaiting.</summary>
    public static string SyncStepWaiting => GetString("SyncStepWaiting");

    /// <summary>Gets the resource SyncStepInProgress.</summary>
    public static string SyncStepInProgress => GetString("SyncStepInProgress");

    /// <summary>Gets the resource SyncStepDone.</summary>
    public static string SyncStepDone => GetString("SyncStepDone");

    /// <summary>Gets the resource SyncStepFailed.</summary>
    public static string SyncStepFailed => GetString("SyncStepFailed");

    /// <summary>Gets the resource SyncClosingLosesStep.</summary>
    public static string SyncClosingLosesStep => GetString("SyncClosingLosesStep");

    /// <summary>Gets the resource SyncSeeHistory.</summary>
    public static string SyncSeeHistory => GetString("SyncSeeHistory");

    /// <summary>Gets the resource SyncSearchDocuments.</summary>
    public static string SyncSearchDocuments => GetString("SyncSearchDocuments");

    /// <summary>Gets the resource SyncNowHelp.</summary>
    public static string SyncNowHelp => GetString("SyncNowHelp");

    /// <summary>Gets the resource ConfluenceSyncNowHelp.</summary>
    public static string ConfluenceSyncNowHelp => GetString("ConfluenceSyncNowHelp");

    /// <summary>Gets the resource SyncDownloadSucceeded.</summary>
    public static string SyncDownloadSucceeded => GetString("SyncDownloadSucceeded");

    /// <summary>Gets the resource SyncDownloadFailed.</summary>
    public static string SyncDownloadFailed => GetString("SyncDownloadFailed");

    /// <summary>Gets the resource SyncDownloadSettingsUnreadable.</summary>
    public static string SyncDownloadSettingsUnreadable => GetString("SyncDownloadSettingsUnreadable");

    /// <summary>Gets the resource ExperienceUpdateHelpLocal.</summary>
    public static string ExperienceUpdateHelpLocal => GetString("ExperienceUpdateHelpLocal");

    /// <summary>Gets the resource HistoryRefreshName.</summary>
    public static string HistoryRefreshName => GetString("HistoryRefreshName");

    /// <summary>Gets the resource HistoryStatsRefreshName.</summary>
    public static string HistoryStatsRefreshName => GetString("HistoryStatsRefreshName");

    /// <summary>Gets the resource HistoryReasonExtraction.</summary>
    public static string HistoryReasonExtraction => GetString("HistoryReasonExtraction");

    /// <summary>Gets the resource HistoryReasonFolderUnreadable.</summary>
    public static string HistoryReasonFolderUnreadable => GetString("HistoryReasonFolderUnreadable");

    /// <summary>Gets the resource HistoryReasonVaultEmpty.</summary>
    public static string HistoryReasonVaultEmpty => GetString("HistoryReasonVaultEmpty");

    /// <summary>Gets the resource HistoryReasonVaultUnavailable.</summary>
    public static string HistoryReasonVaultUnavailable => GetString("HistoryReasonVaultUnavailable");

    /// <summary>Gets the resource HistoryReasonSectionUnavailable.</summary>
    public static string HistoryReasonSectionUnavailable => GetString("HistoryReasonSectionUnavailable");

    /// <summary>Gets the resource HistoryReasonInvalidSettings.</summary>
    public static string HistoryReasonInvalidSettings => GetString("HistoryReasonInvalidSettings");

    /// <summary>Gets the resource HistoryReasonNotSaved.</summary>
    public static string HistoryReasonNotSaved => GetString("HistoryReasonNotSaved");

    /// <summary>Gets the resource HistoryReasonIncompatibleIndex.</summary>
    public static string HistoryReasonIncompatibleIndex => GetString("HistoryReasonIncompatibleIndex");

    /// <summary>Gets the resource HistoryReasonInconsistentGeneration.</summary>
    public static string HistoryReasonInconsistentGeneration => GetString("HistoryReasonInconsistentGeneration");

    /// <summary>Gets the resource HistoryReasonUnexpected.</summary>
    public static string HistoryReasonUnexpected => GetString("HistoryReasonUnexpected");

    /// <summary>Gets the resource HistoryReasonDataMigration.</summary>
    public static string HistoryReasonDataMigration => GetString("HistoryReasonDataMigration");

    /// <summary>Gets the resource HistoryCopy.</summary>
    public static string HistoryCopy => GetString("HistoryCopy");

    /// <summary>Gets the resource HistoryCountNothing.</summary>
    public static string HistoryCountNothing => GetString("HistoryCountNothing");

    /// <summary>Gets the resource HistoryStatsSurfaceMcp.</summary>
    public static string HistoryStatsSurfaceMcp => GetString("HistoryStatsSurfaceMcp");

    /// <summary>Gets the resource HistoryStatsSurfaceDesktop.</summary>
    public static string HistoryStatsSurfaceDesktop => GetString("HistoryStatsSurfaceDesktop");

    /// <summary>Gets the resource HistoryStatsSurfaceCli.</summary>
    public static string HistoryStatsSurfaceCli => GetString("HistoryStatsSurfaceCli");

    /// <summary>Gets the resource HistoryStatsModeVector.</summary>
    public static string HistoryStatsModeVector => GetString("HistoryStatsModeVector");

    /// <summary>Gets the resource HistoryStatsModeHybrid.</summary>
    public static string HistoryStatsModeHybrid => GetString("HistoryStatsModeHybrid");

    /// <summary>Gets the resource HistoryStatsModeRerank.</summary>
    public static string HistoryStatsModeRerank => GetString("HistoryStatsModeRerank");

    /// <summary>Gets the resource ExperienceSourcesSkippedOne.</summary>
    public static string ExperienceSourcesSkippedOne => GetString("ExperienceSourcesSkippedOne");

    /// <summary>Gets the resource ExperienceSectionsUnavailableOne.</summary>
    public static string ExperienceSectionsUnavailableOne => GetString("ExperienceSectionsUnavailableOne");

    /// <summary>Formats the resource SyncStepNumbered.</summary>
    public static string FormatSyncStepNumbered(int number, string step) =>
        string.Format(CultureInfo.CurrentCulture, SyncStepNumberedFormat, number, step);

    /// <summary>Formats the resource SyncLastUpdateWithCounts.</summary>
    public static string FormatSyncLastUpdateWithCounts(string line, string counts) =>
        string.Format(CultureInfo.CurrentCulture, SyncLastUpdateWithCountsFormat, line, counts);

    /// <summary>Formats the resource HistoryReasonOther.</summary>
    public static string FormatHistoryReasonOther(string code) =>
        string.Format(CultureInfo.CurrentCulture, HistoryReasonOtherFormat, code);

    /// <summary>Formats the resource HistoryConfluencePage.</summary>
    public static string FormatHistoryConfluencePage(string number) =>
        string.Format(CultureInfo.CurrentCulture, HistoryConfluencePageFormat, number);

    /// <summary>Formats the resource HistoryCountSentence.</summary>
    public static string FormatHistoryCountSentence(string parts) =>
        string.Format(CultureInfo.CurrentCulture, HistoryCountSentenceFormat, parts);

    /// <summary>Formats the resources HistoryMoreOne and HistoryMoreMany.</summary>
    public static string FormatHistoryMore(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryMoreOneFormat : HistoryMoreManyFormat, count);

    /// <summary>Formats the resources HistoryCountChangedOne and HistoryCountChangedMany.</summary>
    public static string FormatHistoryCountChanged(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryCountChangedOneFormat : HistoryCountChangedManyFormat, count);

    /// <summary>Formats the resources HistoryCountRemovedOne and HistoryCountRemovedMany.</summary>
    public static string FormatHistoryCountRemoved(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryCountRemovedOneFormat : HistoryCountRemovedManyFormat, count);

    /// <summary>Formats the resources HistoryCountCurrentOne and HistoryCountCurrentMany.</summary>
    public static string FormatHistoryCountCurrent(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryCountCurrentOneFormat : HistoryCountCurrentManyFormat, count);

    /// <summary>Formats the resources HistoryCountLeftOutOne and HistoryCountLeftOutMany.</summary>
    public static string FormatHistoryCountLeftOut(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryCountLeftOutOneFormat : HistoryCountLeftOutManyFormat, count);

    /// <summary>Formats the resources HistoryCountProblemOne and HistoryCountProblemMany.</summary>
    public static string FormatHistoryCountProblem(int count) =>
        string.Format(CultureInfo.CurrentCulture, count == 1 ? HistoryCountProblemOneFormat : HistoryCountProblemManyFormat, count);
}
