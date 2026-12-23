// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Projects one allowlisted space and its collection mode.</summary>
public sealed record ConfiguredSpaceViewModel(
    string SpaceKey,
    string Target,
    string Classification,
    ConfluenceSelection Selection,
    IReadOnlyList<ConfiguredPageViewModel> Pages,
    ScopeSummaryContract? ScopeSummary = null)
{
    /// <summary>Above this number of pages the list of a card is closed at first.</summary>
    public const int CollapsedPageListThreshold = 5;

    /// <summary>Gets the pages shown directly on the card.</summary>
    public IReadOnlyList<ConfiguredPageViewModel> InlinePages => HasLongPageList ? [] : Pages;

    /// <summary>Gets the pages shown once the list is opened.</summary>
    public IReadOnlyList<ConfiguredPageViewModel> CollapsedPages => HasLongPageList ? Pages : [];

    /// <summary>Gets whether the page list is closed at first.</summary>
    public bool HasLongPageList => Pages.Count > CollapsedPageListThreshold;

    /// <summary>Gets the header that opens the closed page list.</summary>
    public string ShowPagesHeader => UiStrings.FormatSourcesShowPages(Pages.Count);

    /// <summary>Gets the localized mode name.</summary>
    public string SelectionName => Selection switch
    {
        ConfluenceSelection.Pages => UiStrings.PagesModeName,
        ConfluenceSelection.Subtree => UiStrings.SubtreeModeName,
        _ => UiStrings.WholeSpaceModeName,
    };

    /// <summary>Gets the accessible name of the edit-selection action of this space.</summary>
    public string EditAccessibleName => UiStrings.FormatSpaceEditAccessibleName(SpaceKey);

    /// <summary>Gets the accessible name of the open-in-Confluence action of this space.</summary>
    public string OpenAccessibleName => UiStrings.FormatSpaceOpenAccessibleName(SpaceKey);

    /// <summary>Gets the accessible name of the remove action of this space.</summary>
    public string RemoveAccessibleName => UiStrings.FormatSpaceRemoveAccessibleName(SpaceKey);

    /// <summary>Gets what the last collection actually covered for this space.</summary>
    public string CoverageSummary => ScopeSummary is null
        ? string.Empty
        : UiStrings.FormatSpaceCoverage(ScopeSummary.SelectedPageCount);

    /// <summary>Gets whether the last collection measured this space.</summary>
    public bool HasCoverage => ScopeSummary is not null;

    /// <summary>Gets whether an explicit page list is meaningful.</summary>
    public bool IsPagesSelection => Selection != ConfluenceSelection.WholeSpace;

    /// <summary>Gets whether the explicit page selection contains zero pages.</summary>
    public bool IsEmptyPagesSelection => IsPagesSelection && Pages.Count == 0;

    /// <summary>Gets whether the last collection measured excluded descendants.</summary>
    public bool HasScopeWarning => Selection == ConfluenceSelection.Pages &&
        ScopeSummary?.ExcludedDescendantCount > 0 &&
        ScopeSummary.AvailablePageCount.HasValue;

    /// <summary>Gets the localized last-run narrow-scope warning.</summary>
    public string ScopeWarning => HasScopeWarning
        ? UiStrings.FormatScopeAnomaly(
            ScopeSummary!.SelectedPageCount,
            ScopeSummary.AvailablePageCount!.Value,
            ScopeSummary.ExcludedDescendantCount!.Value)
        : string.Empty;

    /// <summary>Gets the exact mode consequence shown in the card.</summary>
    public string SelectionDescription => Selection switch
    {
        ConfluenceSelection.Pages => UiStrings.PagesModeDescription,
        ConfluenceSelection.Subtree => UiStrings.SubtreeModeDescription,
        _ => UiStrings.WholeSpaceModeDescription,
    };
}
