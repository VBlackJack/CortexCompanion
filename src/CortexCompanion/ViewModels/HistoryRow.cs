// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>One line of the "What happened" list: a file or folder, when there is one, and the reason.</summary>
/// <param name="Name">The name of the file or folder, null when the reason concerns none.</param>
/// <param name="Reason">The reason in words.</param>
/// <param name="Path">The path as the report gives it, null when no name is shown.</param>
public sealed record HistoryLine(string? Name, string Reason, string? Path)
{
    /// <summary>Gets the whole line.</summary>
    public string Text => Name is null ? Reason : UiStrings.FormatLabelledValue(Name, Reason);
}

/// <summary>Says one retained operation in words and offers the one action that still makes sense.</summary>
public sealed class HistoryRow : ViewModelBase
{
    private const int ShownProblems = 20;
    private const string IndexFileName = "lexical.db";
    private const string PagesFolderName = "markdown";
    private const string PageExtension = ".md";
    private const string TechnicalSeparator = " | ";
    private const string IndexKindPrefix = "Index";
    private const string HandshakeKindPrefix = "Handshake";
    private const string CliMissingKindPrefix = "CliMissing";
    private const string IndexNotSavedKind = "IndexOutputPersistenceFailed";
    private const string IndexVanishedKind = "IndexVanished";
    private const string IndexUnreadableKind = "IndexUnreadable";
    private string _copyNotice = string.Empty;

    /// <summary>Initializes the texts of one record.</summary>
    /// <param name="entry">The record.</param>
    /// <param name="isNewest">Only the newest record offers an action: an older problem may be solved.</param>
    /// <param name="now">The current time, for the date said in words.</param>
    /// <param name="followsNewestDocumentsRun">
    /// Whether this record is directly under a newest record of kind documents: the same update may
    /// have failed its download first, which only a new access token repairs.
    /// </param>
    public HistoryRow(
        OperationHistoryEntry entry,
        bool isNewest,
        DateTimeOffset now,
        bool followsNewestDocumentsRun = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Entry = entry;
        bool readable = entry.Outcome != HistoryOutcome.Unreadable;
        KindText = entry.Kind switch
        {
            HistoryKind.Documents => UiStrings.HistoryLocal,
            HistoryKind.Confluence => UiStrings.HistoryConfluence,
            HistoryKind.Automatic => UiStrings.HistoryScheduled,
            _ => UiStrings.HistoryManual,
        };
        DateText = entry.StartedAt is { } started ? UiStrings.FormatHomeDate(started, now) : string.Empty;
        (ResultText, Severity) = entry.Outcome switch
        {
            HistoryOutcome.Succeeded => (UiStrings.HistorySucceeded, StatusSeverity.Success),
            HistoryOutcome.Partial => (UiStrings.HistoryPartial, StatusSeverity.Warning),
            HistoryOutcome.Failed => (UiStrings.HistoryFailed, StatusSeverity.Error),
            HistoryOutcome.Locked => (UiStrings.HistoryLocked, StatusSeverity.Info),
            HistoryOutcome.Skipped => (UiStrings.HistorySkipped, StatusSeverity.Info),
            HistoryOutcome.Cancelled => (UiStrings.HistoryCancelled, StatusSeverity.Info),
            HistoryOutcome.Unconfirmed => (UiStrings.HistoryUnconfirmed, StatusSeverity.Info),
            _ => (UiStrings.HistoryUnreadable, StatusSeverity.Warning),
        };
        CountsText = readable ? HistoryText.CountsSentence(entry.Counts, entry.Outcome == HistoryOutcome.Succeeded) : string.Empty;
        HasDetails = entry.Outcome is HistoryOutcome.Partial or HistoryOutcome.Failed;
        AccessibleKind = DateText.Length == 0 ? KindText : $"{KindText}{UiStrings.ListSeparator}{DateText}";
        if (!HasDetails)
        {
            return;
        }

        (Lines, MoreText) = BuildLines(entry);
        TechnicalDetails = BuildTechnicalDetails(entry);
        if (isNewest)
        {
            ChooseAction(entry);
        }
        else if (followsNewestDocumentsRun && entry.Kind == HistoryKind.Confluence)
        {
            // The same update: its failed download is as recent as the documents above it.
            _ = TryChooseDownloadAction(entry);
        }
    }

    /// <summary>Gets or sets what the last copy of the technical details did, empty when none is shown.</summary>
    public string CopyNotice { get => _copyNotice; set => SetProperty(ref _copyNotice, value); }

    /// <summary>Gets the record behind this row.</summary>
    public OperationHistoryEntry Entry { get; }

    /// <summary>Gets what the operation did: documents, Confluence or automatic update.</summary>
    public string KindText { get; }

    /// <summary>Gets when it started, empty when unknown.</summary>
    public string DateText { get; }

    /// <summary>Gets how it ended, in words.</summary>
    public string ResultText { get; }

    /// <summary>Gets the icon and colour of the result.</summary>
    public StatusSeverity Severity { get; }

    /// <summary>Gets the sentence of counts, empty when there is nothing to say.</summary>
    public string CountsText { get; }

    /// <summary>Gets whether something went wrong that the row can explain.</summary>
    public bool HasDetails { get; }

    /// <summary>Gets the problems, one line each.</summary>
    public IReadOnlyList<HistoryLine> Lines { get; } = [];

    /// <summary>Gets the number of problems not listed, in words, empty when all are.</summary>
    public string MoreText { get; } = string.Empty;

    /// <summary>Gets the codes of the problems, copied on request and never shown.</summary>
    public string TechnicalDetails { get; } = string.Empty;

    /// <summary>Gets the settings or sources section the action opens, or none.</summary>
    public PageSection Section { get; private set; } = PageSection.None;

    /// <summary>Gets the label of the button that opens <see cref="Section"/>.</summary>
    public string SectionActionLabel { get; private set; } = string.Empty;

    /// <summary>Gets whether trying the update again is useful.</summary>
    public bool ShowsRetry { get; private set; }

    /// <summary>Gets whether a section button exists.</summary>
    public bool HasSectionAction => Section != PageSection.None;

    /// <summary>Gets the kind and date that tell the rows apart for a screen reader.</summary>
    public string AccessibleKind { get; }

    /// <summary>Gets the accessible name of the details expander.</summary>
    public string DetailsAccessibleName => UiStrings.FormatLabelledValue(UiStrings.HistoryDetails, AccessibleKind);

    /// <summary>Gets the accessible name of the copy button.</summary>
    public string CopyAccessibleName => UiStrings.FormatLabelledValue(UiStrings.HistoryCopy, AccessibleKind);

    private static (IReadOnlyList<HistoryLine> Lines, string More) BuildLines(OperationHistoryEntry entry)
    {
        List<HistoryLine> lines = [];
        if (entry.DownloadExitCode is { } download)
        {
            lines.Add(Sentence(SyncViewModel.FormatExitCode(SyncRunKind.Confluence, download, entry.LaunchError)));
        }

        bool downloadNotDone = IsDownloadNotDone(entry);
        if (downloadNotDone)
        {
            lines.Add(Sentence(UiStrings.SyncDownloadFailed));
        }

        if (entry.PagesNotRead is { } pages)
        {
            lines.Add(new(UiStrings.HomePagesNotReadTitle, UiStrings.FormatHomePagesNotReadDetail(pages), null));
        }

        HistoryProblem[] problems = [.. entry.Problems.Where(problem => problem.Code != HistoryText.LockUnavailable)];
        lines.AddRange(problems.Take(ShownProblems).Select(problem => Describe(problem, entry.Counts)));
        string more = string.Empty;
        if (problems.Length > 0)
        {
            int hidden = Math.Max(entry.ErrorCount ?? problems.Length, problems.Length) -
                Math.Min(problems.Length, ShownProblems);
            more = hidden > 0 ? UiStrings.FormatHistoryMore(hidden) : string.Empty;
        }
        else if (entry.DownloadExitCode is null)
        {
            if (entry.DocumentsExitCode is { } documents)
            {
                lines.Add(Sentence(SyncViewModel.FormatExitCode(SyncRunKind.LocalDocuments, documents, entry.LaunchError)));
            }
            else if (entry.LaunchError is { } launch)
            {
                lines.Add(Sentence(SyncViewModel.FormatExitCode(SyncRunKind.LocalDocuments, null, launch)));
            }
            else if (entry.HasOtherFailure && !downloadNotDone)
            {
                lines.Add(Sentence(entry.FailureKind switch
                {
                    IndexNotSavedKind => UiStrings.SyncOutputPersistenceFailed,
                    IndexVanishedKind or IndexUnreadableKind => UiStrings.HistoryInspect,
                    _ => UiStrings.SyncLaunchFailed,
                }));
            }
        }

        if (lines.Count == 0)
        {
            lines.Add(Sentence(UiStrings.HistoryInspect));
        }

        return (lines, more);
    }

    private static HistoryLine Sentence(string reason) => new(null, reason, null);

    // A failure outside the two steps that is not about indexing or the program is the download's.
    private static bool IsDownloadNotDone(OperationHistoryEntry entry) =>
        entry is { HasOtherFailure: true, FailureKind: { } kind } &&
        !kind.StartsWith(IndexKindPrefix, StringComparison.Ordinal) &&
        !kind.StartsWith(HandshakeKindPrefix, StringComparison.Ordinal) &&
        !kind.StartsWith(CliMissingKindPrefix, StringComparison.Ordinal);

    private static bool IsTokenRefused(OperationHistoryEntry entry) =>
        entry.DownloadExitCode is { } code && ConfluenceCliClient.MapExitCode(code) == CortexExitCode.Auth;

    private static HistoryLine Describe(HistoryProblem problem, HistoryCounts? counts)
    {
        string reason = HistoryText.Reason(problem.Code, counts);
        if (string.IsNullOrWhiteSpace(problem.Path) || problem.Code is HistoryText.InconsistentGeneration or
            HistoryText.LexicalPreparationFailed or HistoryText.UnexpectedError or HistoryText.DataMigrationRequired)
        {
            return Sentence(reason);
        }

        string[] parts = problem.Path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        string name = parts.Length == 0 ? problem.Path : parts[^1];
        if (problem.Code == HistoryText.LexicalPublicationFailed &&
            string.Equals(name, IndexFileName, StringComparison.OrdinalIgnoreCase))
        {
            return Sentence(reason);
        }

        // A downloaded Confluence page is a file named after its number.
        if (parts.Length > 1 && string.Equals(parts[^2], PagesFolderName, StringComparison.OrdinalIgnoreCase) &&
            name.EndsWith(PageExtension, StringComparison.OrdinalIgnoreCase) &&
            name.Length > PageExtension.Length && name[..^PageExtension.Length].All(char.IsAsciiDigit))
        {
            name = UiStrings.FormatHistoryConfluencePage(name[..^PageExtension.Length]);
        }

        return new HistoryLine(name, reason, problem.Path);
    }

    private static string BuildTechnicalDetails(OperationHistoryEntry entry)
    {
        StringBuilder details = new();
        details.AppendLine(string.Join(TechnicalSeparator, entry.Id, entry.Kind, entry.Outcome,
            entry.StartedAt?.ToString("O", CultureInfo.InvariantCulture)));
        string?[] failure =
        [
            entry.FailureKind,
            entry.LaunchError,
            entry.DownloadExitCode is { } download ? $"download exit {download}" : null,
            entry.DocumentsExitCode is { } documents ? $"documents exit {documents}" : null,
        ];
        if (failure.Any(value => value is not null))
        {
            details.AppendLine(string.Join(TechnicalSeparator, failure.Where(value => value is not null)));
        }

        foreach (HistoryProblem problem in entry.Problems)
        {
            details.AppendLine(string.Join(TechnicalSeparator,
                new[] { problem.Path, problem.Code, problem.Phase }.Where(value => !string.IsNullOrWhiteSpace(value))));
        }

        return details.ToString();
    }

    private void ChooseAction(OperationHistoryEntry entry)
    {
        bool Has(params string[] codes) => entry.Problems.Any(problem => codes.Contains(problem.Code));

        // No page of Companion holds these settings, and another try reads them again.
        if (entry.Problems.Any(problem => HistoryText.ConcernsDownloadedPages(problem.Code, entry.Counts)))
        {
            return;
        }

        if (entry.Outcome == HistoryOutcome.Partial)
        {
            if (Has(HistoryText.SectionUnavailable))
            {
                OpenSection(PageSection.Sections, UiStrings.HomeOpenSettings);
            }
            else
            {
                _ = TryChooseDownloadAction(entry);
            }

            return;
        }

        if (Has(HistoryText.VaultUnavailable, HistoryText.VaultEmpty, HistoryText.InvalidConfiguration,
            HistoryText.InvalidSection))
        {
            OpenSection(PageSection.DocumentsFolder, UiStrings.HomeOpenSettings);
        }
        else if (!TryChooseDownloadAction(entry) && !NeedsMoreThanAnotherTry(entry))
        {
            ShowsRetry = true;
        }
    }

    // An index to delete or to move: trying again changes nothing.
    private static bool NeedsMoreThanAnotherTry(OperationHistoryEntry entry) => entry.Problems.Any(problem =>
        problem.Code is HistoryText.IncompatibleIndex or HistoryText.DataMigrationRequired);

    // The one button a download that was not done calls for; false when the download needs none.
    private bool TryChooseDownloadAction(OperationHistoryEntry entry)
    {
        if (IsTokenRefused(entry))
        {
            OpenSection(PageSection.ReconnectConfluence, UiStrings.HomeReconnect);
        }
        else if (entry.DownloadExitCode is { } code &&
            ConfluenceCliClient.MapExitCode(code) == CortexExitCode.InvalidInput)
        {
            OpenSection(PageSection.AddConfluencePages, UiStrings.HomeOpenSources);
        }
        else if ((entry.DownloadExitCode is not null || IsDownloadNotDone(entry)) && !NeedsMoreThanAnotherTry(entry))
        {
            ShowsRetry = true;
        }
        else
        {
            return false;
        }

        return true;
    }

    private void OpenSection(PageSection section, string label)
    {
        Section = section;
        SectionActionLabel = label;
    }
}
