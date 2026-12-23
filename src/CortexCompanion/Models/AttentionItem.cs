// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Localization;

namespace CortexCompanion.Models;

/// <summary>Names what deserves a look, in the order the items are shown.</summary>
public enum AttentionCause
{
    /// <summary>The Cortex settings cannot be read.</summary>
    ConfigurationInvalid,

    /// <summary>The documents folder cannot be found.</summary>
    FolderMissing,

    /// <summary>The last update did not finish.</summary>
    LastUpdateFailed,

    /// <summary>The Confluence access has expired or cannot be used.</summary>
    ConfluenceAccess,

    /// <summary>The Confluence pages could not be downloaded.</summary>
    ConfluenceDownloadFailed,

    /// <summary>The last automatic update failed.</summary>
    AutomaticUpdateFailed,

    /// <summary>The automatic update must be saved again.</summary>
    AutomaticUpdateToSave,

    /// <summary>A section folder cannot be found.</summary>
    SectionFolderMissing,

    /// <summary>An AI tool uses an old copy of the settings.</summary>
    PrivateSettingsCopy,

    /// <summary>A Windows variable forces another documents folder.</summary>
    ForcedFolder,

    /// <summary>Some Confluence pages could not be read.</summary>
    PagesNotRead,

    /// <summary>A Confluence space brought no page.</summary>
    EmptySpace,

    /// <summary>Some files or folders could not be read.</summary>
    UnreadableDocuments,

    /// <summary>The Confluence access expires soon.</summary>
    ConfluenceAccessExpiresSoon,

    /// <summary>Cortex is newer than Companion.</summary>
    NewerCortex,

    /// <summary>The Confluence settings cannot be read.</summary>
    ConfluenceSettingsUnreadable,

    /// <summary>The shared service does not answer.</summary>
    SharedService,
}

/// <summary>One thing that deserves a look, with its own words and its own way out.</summary>
/// <param name="Cause">What it is about.</param>
/// <param name="IsBlocking">Whether it keeps the documents from being usable or up to date.</param>
/// <param name="Title">The short statement.</param>
/// <param name="Detail">The explanation, possibly empty.</param>
/// <param name="ActionLabel">The label of its button.</param>
/// <param name="Destination">The page to open when there is no command.</param>
/// <param name="Command">What the button runs, or null when it opens a page.</param>
/// <param name="Section">The place to show on that page.</param>
public sealed record AttentionItem(
    AttentionCause Cause,
    bool IsBlocking,
    string Title,
    string Detail,
    string ActionLabel,
    NavigationPage? Destination,
    ICommand? Command,
    PageSection Section = PageSection.None)
{
    /// <summary>Gets the name of the button, which says what the item is about.</summary>
    public string AccessibleName => UiStrings.FormatHomeActionName(ActionLabel, Title);
}
