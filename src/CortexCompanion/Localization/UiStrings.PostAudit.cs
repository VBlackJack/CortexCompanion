// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    private static readonly CompositeFormat SettingsCliHandshakeIncompatibleFormat =
        CompositeFormat.Parse(GetString("SettingsCliHandshakeIncompatible"));
    private static readonly CompositeFormat SpaceEditAccessibleNameFormat =
        CompositeFormat.Parse(GetString("SpaceEditAccessibleName"));
    private static readonly CompositeFormat SpaceOpenAccessibleNameFormat =
        CompositeFormat.Parse(GetString("SpaceOpenAccessibleName"));
    private static readonly CompositeFormat SpaceRemoveAccessibleNameFormat =
        CompositeFormat.Parse(GetString("SpaceRemoveAccessibleName"));
    private static readonly CompositeFormat PageOpenAccessibleNameFormat =
        CompositeFormat.Parse(GetString("PageOpenAccessibleName"));
    private static readonly CompositeFormat PageRemoveAccessibleNameFormat =
        CompositeFormat.Parse(GetString("PageRemoveAccessibleName"));
    private static readonly CompositeFormat HistoryOpenAccessibleNameFormat =
        CompositeFormat.Parse(GetString("HistoryOpenAccessibleName"));

    /// <summary>Formats the Settings status shown when the installed Cortex predates the supported minimum.</summary>
    public static string FormatSettingsCliHandshakeIncompatible(string minimumVersion) =>
        string.Format(CultureInfo.CurrentCulture, SettingsCliHandshakeIncompatibleFormat, minimumVersion);

    /// <summary>Gets the notice shown while the previewed theme differs from the saved one.</summary>
    public static string SettingsThemeUnsavedNotice => GetString(nameof(SettingsThemeUnsavedNotice));

    /// <summary>Gets the accessible name of the page tree in the source selection dialog.</summary>
    public static string SourcesTreeAccessibleName => GetString(nameof(SourcesTreeAccessibleName));

    /// <summary>Formats the accessible name of the edit-selection action of one space.</summary>
    public static string FormatSpaceEditAccessibleName(string spaceKey) =>
        string.Format(CultureInfo.CurrentCulture, SpaceEditAccessibleNameFormat, spaceKey);

    /// <summary>Formats the accessible name of the open-in-Confluence action of one space.</summary>
    public static string FormatSpaceOpenAccessibleName(string spaceKey) =>
        string.Format(CultureInfo.CurrentCulture, SpaceOpenAccessibleNameFormat, spaceKey);

    /// <summary>Formats the accessible name of the remove action of one space.</summary>
    public static string FormatSpaceRemoveAccessibleName(string spaceKey) =>
        string.Format(CultureInfo.CurrentCulture, SpaceRemoveAccessibleNameFormat, spaceKey);

    /// <summary>Formats the accessible name of the open-in-Confluence action of one page.</summary>
    public static string FormatPageOpenAccessibleName(string title, string pageId) =>
        string.Format(CultureInfo.CurrentCulture, PageOpenAccessibleNameFormat, title, pageId);

    /// <summary>Formats the accessible name of the remove action of one page.</summary>
    public static string FormatPageRemoveAccessibleName(string title, string pageId) =>
        string.Format(CultureInfo.CurrentCulture, PageRemoveAccessibleNameFormat, title, pageId);

    /// <summary>Formats the accessible name of the view-status action of one history entry.</summary>
    public static string FormatHistoryOpenAccessibleName(string kind, string started) =>
        string.Format(CultureInfo.CurrentCulture, HistoryOpenAccessibleNameFormat, kind, started);
}
