// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>The typed observations from which the attention items are built.</summary>
public sealed record AttentionFacts
{
    /// <summary>Gets the latest report of Cortex, or null without one.</summary>
    public CortexStatusSnapshot? Report { get; init; }

    /// <summary>Gets whether the settings cannot be read; only used without a report.</summary>
    public bool SettingsUnreadable { get; init; }

    /// <summary>Gets whether an update runs here or elsewhere.</summary>
    public bool UpdateRunning { get; init; }

    /// <summary>Gets the stage of the latest update of this window.</summary>
    public UpdateStage Stage { get; init; }

    /// <summary>Gets the latest observed run.</summary>
    public SyncRunSnapshot? LastRun { get; init; }

    /// <summary>Gets whether that run produced a usable result.</summary>
    public bool LastRunSucceeded { get; init; }

    /// <summary>Gets the explanation of that run, shown as it is.</summary>
    public string RunResult { get; init; } = string.Empty;

    /// <summary>Gets the latest download health record.</summary>
    public IngestionHealthSnapshot? Health { get; init; }

    /// <summary>Gets the latest reading of the access expiry.</summary>
    public PatBadgeResult? Pat { get; init; }

    /// <summary>Gets the path of the Confluence settings.</summary>
    public string ConfluenceConfigPath { get; init; } = string.Empty;

    /// <summary>Gets the scheduled task, null before the first read.</summary>
    public ScheduledTaskSnapshot? Schedule { get; init; }

    /// <summary>Gets how the latest run of the scheduled task failed, when it did.</summary>
    public ScheduledRunFailure ScheduleFailure { get; init; }

    /// <summary>Gets the sections whose folder is missing.</summary>
    public IReadOnlyList<string> MissingSections { get; init; } = [];

    /// <summary>Gets the version of the Cortex in use, when known.</summary>
    public CliVersion? CortexVersion { get; init; }

    /// <summary>Gets the version of Companion, when known.</summary>
    public CliVersion? CompanionVersion { get; init; }

    /// <summary>Gets whether shared mode is configured and its service does not answer.</summary>
    public bool SharedServiceUnavailable { get; init; }

    /// <summary>Gets when the documents were last updated, as the banner says it.</summary>
    public DateTimeOffset? LastUsableUpdate { get; init; }

    /// <summary>Gets the current time, for the dates said in words.</summary>
    public DateTimeOffset Now { get; init; }

    /// <summary>Gets the reason given by the shared service.</summary>
    public string SharedServiceReason { get; init; } = string.Empty;
}

/// <summary>What the buttons of the items run; the builder creates no command.</summary>
/// <param name="Update">Starts the documents update.</param>
/// <param name="Refresh">Reads everything again.</param>
/// <param name="ShowFile">Shows the old copy of the settings in Explorer.</param>
/// <param name="CheckUpdates">Looks for a newer Companion.</param>
public sealed record AttentionCommands(ICommand Update, ICommand Refresh, ICommand ShowFile, ICommand CheckUpdates);

/// <summary>Builds the ordered list of what deserves a look, from typed inputs only.</summary>
public static class AttentionItems
{
    private const int NamedSamples = 3;

    private static readonly string[] DownloadFailureCodes =
        ["transient_retries_exhausted", "source_attempt_failed", "failure_threshold_exceeded", "run_failed"];

    // Codes that either have their own item or are never listed.
    private static readonly string[] OtherCodes =
    [
        "sync_already_running", "retention_cleanup_failed", "attempt_in_progress",
        "partial_failure", "space_selection_empty",
    ];

    /// <summary>Returns the items, in the order of <see cref="AttentionCause"/>.</summary>
    public static IReadOnlyList<AttentionItem> Build(AttentionFacts facts, AttentionCommands commands)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(commands);
        List<AttentionItem> items = [];
        CortexStatusSnapshot? report = facts.Report;
        bool emptyFolder = HasNotice(report, "folder_empty");

        if (report?.State == CortexIndexState.ConfigurationInvalid || report is null && facts.SettingsUnreadable)
        {
            items.Add(new(AttentionCause.ConfigurationInvalid, true, UiStrings.HomeSettingsUnreadableTitle,
                UiStrings.HomeSettingsUnreadableDetail, UiStrings.HomeOpenSettings, NavigationPage.Settings, null,
                PageSection.DocumentsFolder));
        }

        if (report?.State == CortexIndexState.FolderMissing)
        {
            bool forced = string.Equals(report.KnowledgeBaseOrigin, "environment", StringComparison.Ordinal);
            string advice = forced ? UiStrings.HomeFolderMissingForced : UiStrings.HomeFolderMissingDetail;
            items.Add(new(AttentionCause.FolderMissing, true, UiStrings.HomeFolderMissingTitle,
                Lines(report.KnowledgeBasePath, advice),
                forced ? UiStrings.HomeRefresh : UiStrings.HomeOpenSettings,
                forced ? null : NavigationPage.Settings, forced ? commands.Refresh : null,
                PageSection.DocumentsFolder));
        }

        if (HasLastUpdateFailed(facts, emptyFolder))
        {
            bool explained = !facts.LastRunSucceeded && facts.LastRun?.Handle.RunKind != SyncRunKind.Confluence;
            items.Add(new(AttentionCause.LastUpdateFailed, true, UiStrings.HomeUpdateFailedTitle,
                explained ? facts.RunResult : string.Empty, UiStrings.HomeTryAgain, null, commands.Update));
        }

        AddConfluence(items, facts);

        if (facts.MissingSections.Count > 0)
        {
            items.Add(new(AttentionCause.SectionFolderMissing, false, UiStrings.HomeSectionMissingTitle,
                Lines(string.Join(UiStrings.ListSeparator, facts.MissingSections), UiStrings.HomeSectionMissingDetail),
                UiStrings.HomeOpenSettings, NavigationPage.Settings, null, PageSection.Sections));
        }

        if (Notice(report, "private_config_copy")?.Detail is { Length: > 0 } copy)
        {
            items.Add(new(AttentionCause.PrivateSettingsCopy, false, UiStrings.HomePrivateCopyTitle,
                UiStrings.FormatHomePrivateCopyDetail(copy), UiStrings.HomeShowFile, null, commands.ShowFile));
        }

        // The detail of the notice is the ignored folder: the one in use is in the report.
        if (HasNotice(report, "environment_override"))
        {
            items.Add(new(AttentionCause.ForcedFolder, false, UiStrings.HomeForcedFolderTitle,
                UiStrings.FormatHomeForcedFolderDetail(report!.KnowledgeBasePath ?? UiStrings.ValueUnknown),
                UiStrings.HomeOpenSettings, NavigationPage.Settings, null, PageSection.DocumentsFolder));
        }

        if (report is { UnreadableCount: > 0 })
        {
            items.Add(new(AttentionCause.UnreadableDocuments, false,
                UiStrings.FormatHomeUnreadableTitle(report.UnreadableCount),
                string.Join(UiStrings.ListSeparator, report.UnreadableSamples.Take(NamedSamples)),
                UiStrings.HomeOpenHistory, NavigationPage.History, null));
        }

        if (facts.CortexVersion is { } cortex && facts.CompanionVersion is { } companion && cortex > companion)
        {
            items.Add(new(AttentionCause.NewerCortex, false,
                UiStrings.FormatHomeNewerCortexTitle(cortex.ToString(), companion.ToString()),
                UiStrings.HomeNewerCortexDetail, UiStrings.UpdateCheck, null, commands.CheckUpdates));
        }

        if (facts.SharedServiceUnavailable)
        {
            items.Add(new(AttentionCause.SharedService, false, UiStrings.HomeSharedServiceTitle,
                facts.SharedServiceReason, UiStrings.HomeOpenSettings, NavigationPage.Settings, null,
                PageSection.SharedService));
        }

        AddAutomaticUpdate(items, facts, commands);
        return [.. items.OrderBy(item => item.Cause)];
    }

    /// <summary>Gets whether the report carries a notice.</summary>
    public static bool HasNotice(CortexStatusSnapshot? report, string code) => Notice(report, code) is not null;

    /// <summary>Gets whether only deleting the index can make search and updates work again.</summary>
    public static bool NeedsNewIndex(CortexStatusSnapshot? report) =>
        report is not null && (report.State == CortexIndexState.RebuildRequired || report.RebuildRequired) &&
        report.RebuildReasons.Contains("embedding", StringComparer.Ordinal);

    private static CortexStatusNotice? Notice(CortexStatusSnapshot? report, string code) =>
        report?.Notices.FirstOrDefault(notice => string.Equals(notice.Code, code, StringComparison.Ordinal));

    private static string Lines(params string?[] lines) =>
        string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrEmpty(line)));

    // The documents may be current: a run cut during the download leaves them so, and is still to be told.
    private static bool CanOfferInterruptedUpdate(AttentionFacts facts, DateTimeOffset interrupted) =>
        !facts.UpdateRunning && !HasNotice(facts.Report, "folder_empty") && !NeedsNewIndex(facts.Report) &&
        !(facts.Report is null && facts.SettingsUnreadable) &&
        facts.Report?.State is not (CortexIndexState.FolderMissing or CortexIndexState.ConfigurationInvalid
            or CortexIndexState.NoFolder) &&
        !(facts.LastUsableUpdate > interrupted);

    private static bool HasLastUpdateFailed(AttentionFacts facts, bool emptyFolder)
    {
        CortexStatusSnapshot? report = facts.Report;
        // Nothing can be tried again without valid settings that name a folder.
        if (facts.UpdateRunning || emptyFolder || NeedsNewIndex(report) || report is null && facts.SettingsUnreadable ||
            report?.State is CortexIndexState.Current or CortexIndexState.FolderMissing
                or CortexIndexState.ConfigurationInvalid or CortexIndexState.NoFolder)
        {
            return false;
        }

        if (facts.Stage == UpdateStage.IndexFailed)
        {
            return true;
        }

        return facts.LastRun is { IsCompleted: true, IsCancelled: false } run &&
            run.Handle.RunKind == SyncRunKind.LocalDocuments &&
            !facts.LastRunSucceeded &&
            run.ExitCode != AppConstants.CliExitLocked &&
            (report?.LastUsableUpdateAt is not { } usable || run.Handle.WorkerStartedAt > usable);
    }

    private static void AddConfluence(List<AttentionItem> items, AttentionFacts facts)
    {
        string? code = facts.Health?.ErrorCode;
        PatBadgeResult? pat = facts.Pat;
        bool refused = code is "credential_expired" or "credential_unavailable" && pat is not null &&
            facts.Health!.AuthExpiresAt == pat.ExpiresAt;
        if (pat?.State == PatBadgeState.Expired || refused)
        {
            items.Add(new(AttentionCause.ConfluenceAccess, false,
                refused && code == "credential_unavailable"
                    ? UiStrings.HomeAccessMissingTitle
                    : UiStrings.HomeAccessExpiredTitle,
                UiStrings.HomeAccessDetail, UiStrings.HomeReconnect, NavigationPage.ConfluencePages, null,
                PageSection.ReconnectConfluence));
        }
        // The code of a download speaks of the access it used, not of one saved since.
        else if ((pat?.State == PatBadgeState.Warning || code == "credential_expires_soon" &&
            (pat?.ExpiresAt is null || facts.Health!.AuthExpiresAt == pat.ExpiresAt)) &&
            (pat?.ExpiresAt ?? facts.Health?.AuthExpiresAt) is { } expiry)
        {
            items.Add(new(AttentionCause.ConfluenceAccessExpiresSoon, false,
                UiStrings.FormatHomeAccessExpiresTitle(expiry), UiStrings.HomeAccessExpiresDetail,
                UiStrings.HomeRenew, NavigationPage.ConfluencePages, null, PageSection.ReconnectConfluence));
        }

        if (code == "partial_failure")
        {
            items.Add(new(AttentionCause.PagesNotRead, false, UiStrings.HomePagesNotReadTitle,
                UiStrings.FormatHomePagesNotReadDetail(facts.Health!.Counts.Failed),
                UiStrings.HomeOpenSynchronization, NavigationPage.LocalKnowledgeBase, null));
        }

        if (code == "space_selection_empty")
        {
            items.Add(new(AttentionCause.EmptySpace, false, UiStrings.HomeEmptySpaceTitle,
                UiStrings.HomeEmptySpaceDetail, UiStrings.HomeOpenSources, NavigationPage.ConfluencePages, null));
        }

        // Without the distinction a wrong date in a Windows variable would be called an unreadable file.
        if (pat is { State: PatBadgeState.Error } &&
            string.Equals(pat.Origin, facts.ConfluenceConfigPath, StringComparison.Ordinal))
        {
            items.Add(new(AttentionCause.ConfluenceSettingsUnreadable, false,
                UiStrings.HomeConfluenceSettingsTitle, UiStrings.HomeConfluenceSettingsDetail,
                UiStrings.HomeOpenSources, NavigationPage.ConfluencePages, null));
        }

        bool failedDownload = code != "attempt_in_progress" &&
            (facts.Stage is UpdateStage.DownloadFailed or UpdateStage.DownloadUnavailable ||
             code is not null && DownloadFailureCodes.Contains(code, StringComparer.Ordinal) ||
             string.Equals(facts.Health?.Status, "error", StringComparison.Ordinal) &&
             (code is null || !OtherCodes.Contains(code, StringComparer.Ordinal)));
        if (failedDownload && !items.Any(item => IsConfluence(item.Cause)))
        {
            items.Add(new(AttentionCause.ConfluenceDownloadFailed, false, UiStrings.HomeDownloadFailedTitle,
                UiStrings.HomeDownloadFailedDetail, UiStrings.HomeOpenSynchronization,
                NavigationPage.LocalKnowledgeBase, null));
        }
    }

    private static bool IsConfluence(AttentionCause cause) => cause is AttentionCause.ConfluenceAccess or
        AttentionCause.ConfluenceDownloadFailed or AttentionCause.PagesNotRead or AttentionCause.EmptySpace or
        AttentionCause.ConfluenceSettingsUnreadable;

    private static void AddAutomaticUpdate(
        List<AttentionItem> items, AttentionFacts facts, AttentionCommands commands)
    {
        if (facts.Schedule is not { Exists: true, IsOwned: true, IsEnabled: true } task ||
            task.DisplayState == ScheduledTaskDisplayState.Disabled)
        {
            return;
        }

        // Saving again is the way out of every failure of an outdated task: one line says it.
        if (task.DisplayState == ScheduledTaskDisplayState.NeedsReconfiguration)
        {
            items.Add(new(AttentionCause.AutomaticUpdateToSave, false, UiStrings.HomeScheduleToSaveTitle,
                UiStrings.SchedulingNeedsSaving, UiStrings.HomeOpenSchedule, NavigationPage.ConfluenceScheduling, null));
            return;
        }

        if (task is not { IsRunning: false, LastRunTime: { } last } ||
            facts.ScheduleFailure == ScheduledRunFailure.None ||
            // The documents step of the same run moves the date of the report, but never that of the download.
            (facts.ScheduleFailure == ScheduledRunFailure.DownloadFailed
                ? facts.Health?.LastSuccessAt > last
                : facts.Report?.LastUsableUpdateAt > last) ||
            items.Any(item => item.Cause == AttentionCause.LastUpdateFailed || IsConfluence(item.Cause)))
        {
            return;
        }

        if (facts.ScheduleFailure == ScheduledRunFailure.Interrupted)
        {
            // The banner of an interrupted update already says it, with the same button.
            if (!HasNotice(facts.Report, "update_interrupted") && CanOfferInterruptedUpdate(facts, last))
            {
                items.Add(new(AttentionCause.AutomaticUpdateFailed, false, UiStrings.HomeInterruptedTitle,
                    Lines(UiStrings.FormatHomeLastTry(UiStrings.FormatHomeDate(last, facts.Now)),
                        UiStrings.HomeInterruptedDetail),
                    UiStrings.ExperienceUpdate, null, commands.Update));
            }

            return;
        }

        bool notStarted = facts.ScheduleFailure == ScheduledRunFailure.NotStarted;
        items.Add(new(AttentionCause.AutomaticUpdateFailed, false, UiStrings.HomeAutomaticFailedTitle,
            Lines(UiStrings.FormatHomeLastTry(UiStrings.FormatHomeDate(last, facts.Now)),
                notStarted ? UiStrings.HomeNotStarted : UiStrings.SchedulingResultFailure),
            notStarted ? UiStrings.HomeOpenSchedule : UiStrings.HomeOpenHistory,
            notStarted ? NavigationPage.ConfluenceScheduling : NavigationPage.History, null));
    }
}
