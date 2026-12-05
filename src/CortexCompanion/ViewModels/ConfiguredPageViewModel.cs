// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;

namespace CortexCompanion.ViewModels;

/// <summary>Projects one configured page with an explicitly stale-or-unknown title label.</summary>
public sealed record ConfiguredPageViewModel(
    string SpaceKey,
    string PageId,
    string? Title,
    DateTimeOffset? LastSyncAt)
{
    /// <summary>Gets the primary title or the explicit unknown-title state.</summary>
    public string DisplayTitle => Title ?? UiStrings.PageTitleUnknown;

    /// <summary>Gets the accessible name of the open-in-Confluence action of this page.</summary>
    public string OpenAccessibleName => UiStrings.FormatPageOpenAccessibleName(DisplayTitle, PageId);

    /// <summary>Gets the accessible name of the remove action of this page.</summary>
    public string RemoveAccessibleName => UiStrings.FormatPageRemoveAccessibleName(DisplayTitle, PageId);

    /// <summary>Gets the page-identifier label and value as one unbreakable run.</summary>
    public string PageIdSummary => UiStrings.FormatLabelledValue(UiStrings.PageIdLabel, PageId);

    /// <summary>Gets the stale-title provenance shown beside a known title.</summary>
    public string TitleProvenance => Title is null
        ? UiStrings.PageTitleUnknownUntilSync
        : UiStrings.FormatPageTitleLastSync(LastSyncAt);
}
