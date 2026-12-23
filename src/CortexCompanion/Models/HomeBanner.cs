// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Models;

/// <summary>Names what the main button of Home does.</summary>
public enum HomeAction
{
    /// <summary>There is no button.</summary>
    None,

    /// <summary>Starts the documents update.</summary>
    Update,

    /// <summary>Reads everything again.</summary>
    Refresh,

    /// <summary>Opens a page.</summary>
    Open,
}

/// <summary>The one sentence of Home, the facts under it and the one useful action.</summary>
/// <param name="Severity">How the message must be read.</param>
/// <param name="Title">The sentence.</param>
/// <param name="Detail">The facts, one per line, possibly empty.</param>
/// <param name="ActionLabel">The label of the button, empty when there is none.</param>
/// <param name="Action">What the button does.</param>
/// <param name="Destination">The page opened by <see cref="HomeAction.Open"/>.</param>
/// <param name="Section">The place to show on that page.</param>
/// <param name="Cause">The attention item the banner shows, so that the list does not repeat it.</param>
public sealed record HomeBanner(
    StatusSeverity Severity,
    string Title,
    string Detail,
    string ActionLabel = "",
    HomeAction Action = HomeAction.None,
    NavigationPage Destination = NavigationPage.Home,
    PageSection Section = PageSection.None,
    AttentionCause? Cause = null)
{
    /// <summary>Gets whether the banner offers its button.</summary>
    public bool HasAction => ActionLabel.Length > 0;
}
