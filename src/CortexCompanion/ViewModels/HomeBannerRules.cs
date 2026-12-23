// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>The typed observations from which the main banner of Home is built.</summary>
public sealed record BannerFacts
{
    /// <summary>Gets the state of the documents.</summary>
    public DocumentsState State { get; init; }

    /// <summary>Gets the latest report of Cortex, or null without one.</summary>
    public CortexStatusSnapshot? Report { get; init; }

    /// <summary>Gets the attention items, whatever the state.</summary>
    public IReadOnlyList<AttentionItem> Items { get; init; } = [];

    /// <summary>Gets what the buttons of the items run.</summary>
    public required AttentionCommands Commands { get; init; }

    /// <summary>Gets why Cortex cannot be used.</summary>
    public string CortexProblem { get; init; } = string.Empty;

    /// <summary>Gets the sentence of the update under way.</summary>
    public string Activity { get; init; } = string.Empty;

    /// <summary>Gets the numeric progress of the update under way, empty when there is none.</summary>
    public string Progress { get; init; } = string.Empty;

    /// <summary>Gets when the documents were last updated, when known.</summary>
    public DateTimeOffset? LastUpdate { get; init; }

    /// <summary>Gets the line about the automatic update, empty when nothing is known.</summary>
    public string Schedule { get; init; } = string.Empty;

    /// <summary>Gets whether saved sources wait for a download.</summary>
    public bool HasSourcesToCollect { get; init; }

    /// <summary>Gets when the report shown was received, only when a later check did not succeed.</summary>
    public DateTimeOffset? OutdatedSince { get; init; }

    /// <summary>Gets the current time.</summary>
    public DateTimeOffset Now { get; init; }
}

/// <summary>Turns typed observations into the one sentence, facts and action of Home.</summary>
public static class HomeBannerRules
{
    /// <summary>Returns the banner of a state, the first matching row taking priority.</summary>
    public static HomeBanner Build(BannerFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        HomeBanner banner = BuildState(facts);
        if (facts.OutdatedSince is not { } since || facts.Report is null || facts.State == DocumentsState.Updating)
        {
            return banner;
        }

        // What an old report says is not promised as true now.
        return banner with
        {
            Severity = banner.Severity == StatusSeverity.Success ? StatusSeverity.Info : banner.Severity,
            Detail = Lines(banner.Detail,
                UiStrings.FormatHomeLastCheckFailed(UiStrings.FormatHomeDate(since, facts.Now))),
        };
    }

    private static HomeBanner BuildState(BannerFacts facts)
    {
        string title = DocumentsStateRules.Describe(facts.State);
        string lastUpdate = facts.LastUpdate is { } at
            ? UiStrings.FormatHomeLastUpdate(UiStrings.FormatHomeDate(at, facts.Now))
            : string.Empty;
        return facts.State switch
        {
            DocumentsState.Checking => new(StatusSeverity.Info, title, lastUpdate),
            DocumentsState.CortexUnavailable => new(StatusSeverity.Error, title, facts.CortexProblem,
                UiStrings.HomeOpenSettings, HomeAction.Open, NavigationPage.Settings, PageSection.CortexConnection),
            DocumentsState.NoFolder => new(StatusSeverity.Info, title, UiStrings.HomeNoFolderDetail,
                UiStrings.HomeChooseFolder, HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder),
            DocumentsState.Updating => new(StatusSeverity.Info, title, Lines(facts.Activity, facts.Progress),
                UiStrings.HomeSeeProgress, HomeAction.Open, NavigationPage.LocalKnowledgeBase),
            DocumentsState.NeedsAttention when facts.Items.FirstOrDefault(item => item.IsBlocking) is { } item =>
                FromItem(item, StatusSeverity.Error, facts.Commands),
            DocumentsState.NeedsAttention => new(StatusSeverity.Error, title, string.Empty),
            DocumentsState.UpdateNeeded => UpdateNeeded(facts, lastUpdate),
            DocumentsState.Unconfirmed => Unconfirmed(facts),
            _ => Ready(facts, lastUpdate),
        };
    }

    private static HomeBanner UpdateNeeded(BannerFacts facts, string lastUpdate)
    {
        CortexStatusSnapshot? report = facts.Report;
        if (report?.State == CortexIndexState.Never)
        {
            return Update(StatusSeverity.Info, UiStrings.HomeNeverTitle, UiStrings.HomeNeverDetail);
        }

        if (AttentionItems.NeedsNewIndex(report))
        {
            return new(StatusSeverity.Error, UiStrings.HomeIndexRenewTitle, UiStrings.HomeIndexRenewDetail,
                UiStrings.HomeRefresh, HomeAction.Refresh);
        }

        if (report is not null && (report.State == CortexIndexState.RebuildRequired || report.RebuildRequired))
        {
            return new(StatusSeverity.Warning, UiStrings.HomeRebuildTitle,
                Lines(UiStrings.FormatHomeRebuildDetail(report.RebuildDocuments), Interruption(report)),
                UiStrings.HomeReadAgain, HomeAction.Update);
        }

        if (report?.Changes is { } changes && changes.Added + changes.Modified + changes.Removed > 0)
        {
            return Update(StatusSeverity.Warning,
                UiStrings.FormatHomeChangesTitle(changes.Added + changes.Modified + changes.Removed, changes.Complete),
                Lines(UiStrings.FormatHomeChanges(changes.Added, changes.Modified, changes.Removed), lastUpdate,
                    Interruption(report)));
        }

        string generic = DocumentsStateRules.Describe(DocumentsState.UpdateNeeded);
        if (report is null)
        {
            return Update(StatusSeverity.Warning, generic, lastUpdate);
        }

        if (report.ConfigurationChanged)
        {
            return Update(StatusSeverity.Warning, generic, Lines(UiStrings.HomeReasonSettings, lastUpdate, Interruption(report)));
        }

        if (AttentionItems.HasNotice(report, "update_interrupted"))
        {
            return Update(StatusSeverity.Warning, UiStrings.HomeInterruptedTitle, UiStrings.HomeInterruptedDetail);
        }

        string reason = report.Confluence?.Pending == true ? UiStrings.HomeReasonDownloaded
            : facts.HasSourcesToCollect ? UiStrings.HomeReasonSources
            : UiStrings.HomeReasonUnclean;
        return Update(StatusSeverity.Warning, generic, Lines(reason, lastUpdate));
    }

    // Said as one more line where another reason already gives the title.
    private static string? Interruption(CortexStatusSnapshot? report) =>
        AttentionItems.HasNotice(report, "update_interrupted") ? UiStrings.HomeInterruptedTry : null;

    private static HomeBanner Unconfirmed(BannerFacts facts)
    {
        CortexStatusSnapshot? report = facts.Report;
        string title = DocumentsStateRules.Describe(DocumentsState.Unconfirmed);
        if (AttentionItems.HasNotice(report, "folder_empty"))
        {
            return new(StatusSeverity.Warning, UiStrings.HomeEmptyFolderTitle,
                Lines(report!.KnowledgeBasePath, UiStrings.HomeEmptyFolderDetail),
                UiStrings.HomeOpenSettings, HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder);
        }

        if (report?.Changes is { Complete: false })
        {
            return new(StatusSeverity.Info, title, UiStrings.HomeSlowFolder, UiStrings.HomeRefresh, HomeAction.Refresh);
        }

        if (report?.LastUsableUpdateAt is not null &&
            facts.Items.FirstOrDefault(item => item.Cause is AttentionCause.SectionFolderMissing
                or AttentionCause.UnreadableDocuments) is { } item)
        {
            return FromItem(item, StatusSeverity.Warning, facts.Commands);
        }

        return Update(StatusSeverity.Info, title, UiStrings.HomeUpdateWillTell);
    }

    private static HomeBanner Ready(BannerFacts facts, string lastUpdate)
    {
        // An unknown number is not zero: only a counted zero says that nothing was found.
        if (facts.Report is { Documents: 0 } empty)
        {
            return new(StatusSeverity.Info, UiStrings.HomeNoDocumentTitle,
                Lines(empty.KnowledgeBasePath, UiStrings.HomeNoDocumentDetail),
                UiStrings.HomeChooseFolder, HomeAction.Open, NavigationPage.Settings, PageSection.DocumentsFolder);
        }

        string documents = facts.Report?.Documents is { } count ? UiStrings.FormatHomeDocuments(count) : string.Empty;
        return new(StatusSeverity.Success, DocumentsStateRules.Describe(DocumentsState.Ready),
            Lines(documents, lastUpdate, facts.Schedule));
    }

    private static HomeBanner Update(StatusSeverity severity, string title, string detail) =>
        new(severity, title, detail, UiStrings.ExperienceUpdate, HomeAction.Update);

    private static HomeBanner FromItem(AttentionItem item, StatusSeverity severity, AttentionCommands commands) =>
        new(severity, item.Title, item.Detail, item.ActionLabel,
            ReferenceEquals(item.Command, commands.Update) ? HomeAction.Update
                : ReferenceEquals(item.Command, commands.Refresh) ? HomeAction.Refresh
                : HomeAction.Open,
            item.Destination ?? NavigationPage.Home, item.Section, item.Cause);

    private static string Lines(params string?[] lines) =>
        string.Join(Environment.NewLine, lines.Where(line => !string.IsNullOrEmpty(line)));
}
