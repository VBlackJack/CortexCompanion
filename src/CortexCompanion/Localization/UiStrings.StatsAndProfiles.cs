// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    private static readonly CompositeFormat HistoryStatsSummaryFormat =
        CompositeFormat.Parse(GetString("HistoryStatsSummary"));
    private static readonly CompositeFormat HistoryStatsLatencyFormat =
        CompositeFormat.Parse(GetString("HistoryStatsLatency"));
    private static readonly CompositeFormat HistoryStatsBreakdownFormat =
        CompositeFormat.Parse(GetString("HistoryStatsBreakdown"));
    private static readonly CompositeFormat SettingsProfilesInvalidFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesInvalid"));
    private static readonly CompositeFormat SettingsProfilesPreviewFailedFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesPreviewFailed"));
    private static readonly CompositeFormat SettingsProfilesApplyConfirmFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesApplyConfirm"));
    private static readonly CompositeFormat SettingsProfilesApplyConfirmReplaceFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesApplyConfirmReplace"));
    private static readonly CompositeFormat SettingsProfilesAppliedFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesApplied"));
    private static readonly CompositeFormat SettingsProfilesAppliedWithActionsFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesAppliedWithActions"));
    private static readonly CompositeFormat SettingsProfilesApplyFailedFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesApplyFailed"));
    private static readonly CompositeFormat SettingsProfilesExportedFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesExported"));
    private static readonly CompositeFormat SettingsProfilesExportedWarningsFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesExportedWarnings"));
    private static readonly CompositeFormat SettingsProfilesExportFailedFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesExportFailed"));
    private static readonly CompositeFormat SettingsProfilesConnectionChangeFormat =
        CompositeFormat.Parse(GetString("SettingsProfilesConnectionChange"));

    /// <summary>Gets the History usage-statistics heading.</summary>
    public static string HistoryStatsTitle => GetString(nameof(HistoryStatsTitle));

    /// <summary>Gets the collapsible heading hiding raw telemetry details.</summary>
    public static string TechnicalDetailsHeader => GetString(nameof(TechnicalDetailsHeader));

    /// <summary>Gets the privacy-preserving description of local usage statistics.</summary>
    public static string HistoryStatsDescription => GetString(nameof(HistoryStatsDescription));

    /// <summary>Gets the timeframe selector label in History.</summary>
    public static string HistoryStatsWindowLabel => GetString(nameof(HistoryStatsWindowLabel));

    /// <summary>Gets the 30-day rolling window display label.</summary>
    public static string HistoryStatsWindow30Days => GetString(nameof(HistoryStatsWindow30Days));

    /// <summary>Gets the all-time window display label.</summary>
    public static string HistoryStatsWindowAllTime => GetString(nameof(HistoryStatsWindowAllTime));

    /// <summary>Gets the unavailable placeholder before Cortex connects.</summary>
    public static string HistoryStatsUnavailable => GetString(nameof(HistoryStatsUnavailable));

    /// <summary>Gets the loading status shown while querying `cortex stats`.</summary>
    public static string HistoryStatsLoading => GetString(nameof(HistoryStatsLoading));

    /// <summary>Gets the empty-state message when no stats records exist in the window.</summary>
    public static string HistoryStatsEmpty => GetString(nameof(HistoryStatsEmpty));

    /// <summary>Gets the error status when reading local statistics fails.</summary>
    public static string HistoryStatsReadFailed => GetString(nameof(HistoryStatsReadFailed));

    /// <summary>Formats the aggregated search and sync counts line.</summary>
    public static string FormatHistoryStatsSummary(
        int searchTotal,
        string perWeek,
        int zeroHitCount,
        int degradedCount,
        int syncTotal,
        int syncErrorTotal) =>
        string.Format(
            CultureInfo.CurrentCulture,
            HistoryStatsSummaryFormat,
            searchTotal,
            perWeek,
            zeroHitCount,
            degradedCount,
            syncTotal,
            syncErrorTotal);

    /// <summary>Formats p50 and p95 search latencies.</summary>
    public static string FormatHistoryStatsLatency(int p50Ms, int p95Ms) =>
        string.Format(CultureInfo.CurrentCulture, HistoryStatsLatencyFormat, p50Ms, p95Ms);

    /// <summary>Gets the placeholder when latency percentiles are unavailable.</summary>
    public static string HistoryStatsLatencyUnavailable => GetString(nameof(HistoryStatsLatencyUnavailable));

    /// <summary>Formats the search mode and surface breakdown summary.</summary>
    public static string FormatHistoryStatsBreakdown(string modes, string surfaces) =>
        string.Format(CultureInfo.CurrentCulture, HistoryStatsBreakdownFormat, modes, surfaces);

    /// <summary>Gets the empty label for a map breakdown.</summary>
    public static string HistoryStatsNoBreakdown => GetString(nameof(HistoryStatsNoBreakdown));

    /// <summary>Gets the refresh action label for local statistics.</summary>
    public static string HistoryStatsRefresh => GetString(nameof(HistoryStatsRefresh));

    /// <summary>Gets the reset action label for local statistics.</summary>
    public static string HistoryStatsReset => GetString(nameof(HistoryStatsReset));

    /// <summary>Gets the title of the statistics reset confirmation dialog.</summary>
    public static string HistoryStatsResetConfirmTitle => GetString(nameof(HistoryStatsResetConfirmTitle));

    /// <summary>Gets the confirmation prompt for resetting local usage statistics.</summary>
    public static string HistoryStatsResetConfirmMessage => GetString(nameof(HistoryStatsResetConfirmMessage));

    /// <summary>Gets the status after local statistics were removed.</summary>
    public static string HistoryStatsResetDone => GetString(nameof(HistoryStatsResetDone));

    /// <summary>Gets the status when no statistics file existed to delete.</summary>
    public static string HistoryStatsResetAbsent => GetString(nameof(HistoryStatsResetAbsent));

    /// <summary>Gets the status when statistics reset was cancelled.</summary>
    public static string HistoryStatsResetCancelled => GetString(nameof(HistoryStatsResetCancelled));

    /// <summary>Gets the error status when deleting local statistics fails.</summary>
    public static string HistoryStatsResetFailed => GetString(nameof(HistoryStatsResetFailed));

    /// <summary>Gets the Team Profiles Settings card heading.</summary>
    public static string SettingsProfilesTitle => GetString(nameof(SettingsProfilesTitle));

    /// <summary>Gets the Team Profiles Settings card description.</summary>
    public static string SettingsProfilesDescription => GetString(nameof(SettingsProfilesDescription));

    /// <summary>Gets the idle prompt in the Team Profiles card.</summary>
    public static string SettingsProfilesStatusIdle => GetString(nameof(SettingsProfilesStatusIdle));

    /// <summary>Gets the placeholder when Cortex is not connected.</summary>
    public static string SettingsProfilesUnavailable => GetString(nameof(SettingsProfilesUnavailable));

    /// <summary>Gets the import team profile button label.</summary>
    public static string SettingsProfilesImport => GetString(nameof(SettingsProfilesImport));

    /// <summary>Gets the export team profile button label.</summary>
    public static string SettingsProfilesExport => GetString(nameof(SettingsProfilesExport));

    /// <summary>Gets the replace-spaces checkbox label.</summary>
    public static string SettingsProfilesReplaceSpaces => GetString(nameof(SettingsProfilesReplaceSpaces));

    /// <summary>Gets the open profile dialog title.</summary>
    public static string ProfileOpenDialogTitle => GetString(nameof(ProfileOpenDialogTitle));

    /// <summary>Gets the save profile dialog title.</summary>
    public static string ProfileSaveDialogTitle => GetString(nameof(ProfileSaveDialogTitle));

    /// <summary>Gets the profile file picker filter.</summary>
    public static string ProfileFileDialogFilter => GetString(nameof(ProfileFileDialogFilter));

    /// <summary>Gets the suggested filename when exporting a team profile.</summary>
    public static string ProfileDefaultExportFileName => GetString(nameof(ProfileDefaultExportFileName));

    /// <summary>Gets the busy message while validating and previewing a team profile.</summary>
    public static string SettingsProfilesValidating => GetString(nameof(SettingsProfilesValidating));

    /// <summary>Formats the validation failure summary.</summary>
    public static string FormatSettingsProfilesInvalid(string reason) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesInvalidFormat, reason);

    /// <summary>Formats the dry-run preview failure summary.</summary>
    public static string FormatSettingsProfilesPreviewFailed(string reason) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesPreviewFailedFormat, reason);

    /// <summary>Gets the team profile confirmation dialog title.</summary>
    public static string SettingsProfilesApplyConfirmTitle => GetString(nameof(SettingsProfilesApplyConfirmTitle));

    /// <summary>Formats the confirmation prompt for merging a team profile.</summary>
    public static string FormatSettingsProfilesApplyConfirm(
        string profileName,
        string userChanged,
        string confluenceChanged,
        int added,
        int updated,
        int preserved) =>
        string.Format(
            CultureInfo.CurrentCulture,
            SettingsProfilesApplyConfirmFormat,
            profileName,
            userChanged,
            confluenceChanged,
            added,
            updated,
            preserved);

    /// <summary>Formats the confirmation prompt for replacing Confluence spaces from a profile.</summary>
    public static string FormatSettingsProfilesApplyConfirmReplace(
        string profileName,
        string userChanged,
        string confluenceChanged,
        int added) =>
        string.Format(
            CultureInfo.CurrentCulture,
            SettingsProfilesApplyConfirmReplaceFormat,
            profileName,
            userChanged,
            confluenceChanged,
            added);

    /// <summary>Gets the busy status while applying a profile.</summary>
    public static string SettingsProfilesApplying => GetString(nameof(SettingsProfilesApplying));

    /// <summary>Gets the cancelled status when the user declines profile application.</summary>
    public static string SettingsProfilesApplyCancelled => GetString(nameof(SettingsProfilesApplyCancelled));

    /// <summary>Formats the post-apply summary without follow-up steps.</summary>
    public static string FormatSettingsProfilesApplied(string userChanged, string confluenceChanged) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesAppliedFormat, userChanged, confluenceChanged);

    /// <summary>Formats the post-apply summary with follow-up steps.</summary>
    public static string FormatSettingsProfilesAppliedWithActions(
        string userChanged,
        string confluenceChanged,
        string actions) =>
        string.Format(
            CultureInfo.CurrentCulture,
            SettingsProfilesAppliedWithActionsFormat,
            userChanged,
            confluenceChanged,
            actions);

    /// <summary>Gets the post-apply hint when restart is required.</summary>
    public static string SettingsProfilesRestartHint => GetString(nameof(SettingsProfilesRestartHint));

    /// <summary>Gets the post-apply hint when reindexing is required.</summary>
    public static string SettingsProfilesReindexHint => GetString(nameof(SettingsProfilesReindexHint));

    /// <summary>Formats the profile apply failure status.</summary>
    public static string FormatSettingsProfilesApplyFailed(string reason) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesApplyFailedFormat, reason);

    /// <summary>Gets the busy status while exporting a profile.</summary>
    public static string SettingsProfilesExporting => GetString(nameof(SettingsProfilesExporting));

    /// <summary>Formats the export success status.</summary>
    public static string FormatSettingsProfilesExported(string outputPath) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesExportedFormat, outputPath);

    /// <summary>Formats the export success status with warnings.</summary>
    public static string FormatSettingsProfilesExportedWarnings(string outputPath, string warnings) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesExportedWarningsFormat, outputPath, warnings);

    /// <summary>Formats the export failure status.</summary>
    public static string FormatSettingsProfilesExportFailed(string reason) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesExportFailedFormat, reason);

    /// <summary>Gets the label of the Confluence server address in a connection change.</summary>
    public static string SettingsProfilesConnectionBaseUrl => GetString(nameof(SettingsProfilesConnectionBaseUrl));

    /// <summary>Gets the label of the credential entry name in a connection change.</summary>
    public static string SettingsProfilesConnectionCredentialTarget =>
        GetString(nameof(SettingsProfilesConnectionCredentialTarget));

    /// <summary>Gets the placeholder shown when no previous connection value was stored.</summary>
    public static string SettingsProfilesConnectionNoPreviousValue =>
        GetString(nameof(SettingsProfilesConnectionNoPreviousValue));

    /// <summary>Gets the warning that a profile redirects the stored credential to another server.</summary>
    public static string SettingsProfilesConnectionWarning => GetString(nameof(SettingsProfilesConnectionWarning));

    /// <summary>Formats one connection change as label, old value, and new value.</summary>
    public static string FormatSettingsProfilesConnectionChange(string label, string oldValue, string newValue) =>
        string.Format(CultureInfo.CurrentCulture, SettingsProfilesConnectionChangeFormat, label, oldValue, newValue);

    /// <summary>Gets the refusal shown when the previewed profile file changed before it was applied.</summary>
    public static string SettingsProfilesPinChanged => GetString(nameof(SettingsProfilesPinChanged));

    /// <summary>Gets the refusal shown when the profile file could not be copied for review.</summary>
    public static string SettingsProfilesPinFailed => GetString(nameof(SettingsProfilesPinFailed));

    /// <summary>Gets the stable sentence for a profile command refused because a lock is held.</summary>
    public static string SettingsProfilesCliLocked => GetString(nameof(SettingsProfilesCliLocked));

    /// <summary>Gets the stable sentence for a profile command refused for its input.</summary>
    public static string SettingsProfilesCliInvalidInput => GetString(nameof(SettingsProfilesCliInvalidInput));

    /// <summary>Gets the stable sentence for a profile command that lost a concurrent-change check.</summary>
    public static string SettingsProfilesCliConflict => GetString(nameof(SettingsProfilesCliConflict));

    /// <summary>Gets the stable sentence for any other failed profile command.</summary>
    public static string SettingsProfilesCliError => GetString(nameof(SettingsProfilesCliError));

    /// <summary>Gets localized lowercase yes label.</summary>
    public static string BooleanYes => GetString(nameof(BooleanYes));

    /// <summary>Gets localized lowercase no label.</summary>
    public static string BooleanNo => GetString(nameof(BooleanNo));
}
