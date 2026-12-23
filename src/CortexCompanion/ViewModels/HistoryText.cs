// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Says in words what a documents report holds as codes and counters.</summary>
internal static class HistoryText
{
    internal const string ExtractionFailed = "extraction_failed";
    internal const string FolderUnreadable = "folder_unreadable";
    internal const string VaultEmpty = "vault_empty";
    internal const string VaultUnavailable = "vault_unavailable";
    internal const string SectionUnavailable = "section_unavailable";
    internal const string InvalidConfiguration = "invalid_configuration";
    internal const string InvalidSection = "invalid_section";
    internal const string ChromaPublicationFailed = "chroma_publication_failed";
    internal const string LexicalPublicationFailed = "lexical_publication_failed";
    internal const string LexicalPreparationFailed = "lexical_preparation_failed";
    internal const string IncompatibleIndex = "incompatible_index";
    internal const string InconsistentGeneration = "inconsistent_generation";
    internal const string UnexpectedError = "unexpected_error";
    internal const string DataMigrationRequired = "data_migration_required";

    // Reported when another update holds the lock: the result of the run already says it.
    internal const string LockUnavailable = "lock_unavailable";

    /// <summary>Gives the reason behind one error code of a report.</summary>
    internal static string Reason(string code) => code switch
    {
        ExtractionFailed => UiStrings.HistoryReasonExtraction,
        FolderUnreadable => UiStrings.HistoryReasonFolderUnreadable,
        VaultEmpty => UiStrings.HistoryReasonVaultEmpty,
        VaultUnavailable => UiStrings.HistoryReasonVaultUnavailable,
        SectionUnavailable => UiStrings.HistoryReasonSectionUnavailable,
        InvalidConfiguration or InvalidSection => UiStrings.HistoryReasonInvalidSettings,
        ChromaPublicationFailed or LexicalPublicationFailed or LexicalPreparationFailed =>
            UiStrings.HistoryReasonNotSaved,
        IncompatibleIndex => UiStrings.HistoryReasonIncompatibleIndex,
        InconsistentGeneration => UiStrings.HistoryReasonInconsistentGeneration,
        UnexpectedError => UiStrings.HistoryReasonUnexpected,
        DataMigrationRequired => UiStrings.HistoryReasonDataMigration,
        _ => UiStrings.FormatHistoryReasonOther(code),
    };

    /// <summary>Says in one sentence what a documents run did, empty when there is nothing to say.</summary>
    /// <param name="counts">The counters of the report, null without one.</param>
    /// <param name="succeeded">Whether the run succeeded.</param>
    internal static string CountsSentence(HistoryCounts? counts, bool succeeded)
    {
        if (counts is null)
        {
            return string.Empty;
        }

        bool nothingDone = counts is { Published: 0, Removed: 0, Skipped: 0, Empty: 0 };
        if (nothingDone)
        {
            return succeeded && counts.Errors == 0 ? UiStrings.HistoryCountNothing : string.Empty;
        }

        // A document that became empty counts in "empty" and in "removed", not in "skipped".
        (int Count, Func<int, string> Format)[] parts =
        [
            (counts.Published, UiStrings.FormatHistoryCountChanged),
            (counts.Removed, UiStrings.FormatHistoryCountRemoved),
            (Math.Max(0, counts.Skipped - counts.Empty), UiStrings.FormatHistoryCountCurrent),
            (counts.Empty, UiStrings.FormatHistoryCountLeftOut),
            (counts.Errors, UiStrings.FormatHistoryCountProblem),
        ];
        string joined = string.Join(
            UiStrings.ListSeparator,
            parts.Where(part => part.Count > 0).Select(part => part.Format(part.Count)));
        return joined.Length == 0 ? string.Empty : UiStrings.FormatHistoryCountSentence(joined);
    }
}
