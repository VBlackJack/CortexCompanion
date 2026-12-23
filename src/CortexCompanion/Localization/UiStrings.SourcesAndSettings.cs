// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

/// <content>Texts of My sources and Settings.</content>
public static partial class UiStrings
{
    /// <summary>Gets the SourcesDescription text.</summary>
    public static string SourcesDescription => GetString(nameof(SourcesDescription));

    /// <summary>Gets the SourcesAddFirst text.</summary>
    public static string SourcesAddFirst => GetString(nameof(SourcesAddFirst));

    /// <summary>Gets the SourcesConfluenceTitle text.</summary>
    public static string SourcesConfluenceTitle => GetString(nameof(SourcesConfluenceTitle));

    /// <summary>Gets the SourcesFolderTitle text.</summary>
    public static string SourcesFolderTitle => GetString(nameof(SourcesFolderTitle));

    /// <summary>Gets the SourcesChangeFolder text.</summary>
    public static string SourcesChangeFolder => GetString(nameof(SourcesChangeFolder));

    /// <summary>Gets the SourcesChooseFolder text.</summary>
    public static string SourcesChooseFolder => GetString(nameof(SourcesChooseFolder));

    /// <summary>Formats the SourcesDocumentCount text.</summary>
    public static string FormatSourcesDocumentCount(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SourcesDocumentCount")), value);

    /// <summary>Formats the SourcesDocumentCountMany text.</summary>
    public static string FormatSourcesDocumentCountMany(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SourcesDocumentCountMany")), value);

    /// <summary>Formats the SourcesLastUpdate text.</summary>
    public static string FormatSourcesLastUpdate(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SourcesLastUpdate")), value);

    /// <summary>Gets the SourcesNotUpdatedYet text.</summary>
    public static string SourcesNotUpdatedYet => GetString(nameof(SourcesNotUpdatedYet));

    /// <summary>Gets the SourcesNoFolderYet text.</summary>
    public static string SourcesNoFolderYet => GetString(nameof(SourcesNoFolderYet));

    /// <summary>Gets the SourcesOpenSettings text.</summary>
    public static string SourcesOpenSettings => GetString(nameof(SourcesOpenSettings));

    /// <summary>Formats the SourcesShowPages text.</summary>
    public static string FormatSourcesShowPages(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SourcesShowPages")), value);

    /// <summary>Gets the SourcesChangedNotice text.</summary>
    public static string SourcesChangedNotice => GetString(nameof(SourcesChangedNotice));

    /// <summary>Gets the SourcesAccessSavedNotice text.</summary>
    public static string SourcesAccessSavedNotice => GetString(nameof(SourcesAccessSavedNotice));

    /// <summary>Gets the SourcesFolderNeededNotice text.</summary>
    public static string SourcesFolderNeededNotice => GetString(nameof(SourcesFolderNeededNotice));

    /// <summary>Gets the SourcesReconnectHelp text.</summary>
    public static string SourcesReconnectHelp => GetString(nameof(SourcesReconnectHelp));

    /// <summary>Gets the SourcesReadFailed text.</summary>
    public static string SourcesReadFailed => GetString(nameof(SourcesReadFailed));

    /// <summary>Gets the SourcesActionFailed text.</summary>
    public static string SourcesActionFailed => GetString(nameof(SourcesActionFailed));

    /// <summary>Gets the SourcesBrowserFailed text.</summary>
    public static string SourcesBrowserFailed => GetString(nameof(SourcesBrowserFailed));

    /// <summary>Gets the SourcesTokenFailed text.</summary>
    public static string SourcesTokenFailed => GetString(nameof(SourcesTokenFailed));

    /// <summary>Gets the SettingsConnectionTitle text.</summary>
    public static string SettingsConnectionTitle => GetString(nameof(SettingsConnectionTitle));

    /// <summary>Gets the SettingsFolderHelp text.</summary>
    public static string SettingsFolderHelp => GetString(nameof(SettingsFolderHelp));

    /// <summary>Gets the SettingsTokenChange text.</summary>
    public static string SettingsTokenChange => GetString(nameof(SettingsTokenChange));

    /// <summary>Gets the SettingsTokenExpiryInSources text.</summary>
    public static string SettingsTokenExpiryInSources => GetString(nameof(SettingsTokenExpiryInSources));

    /// <summary>Gets the SettingsHealthCheck text.</summary>
    public static string SettingsHealthCheck => GetString(nameof(SettingsHealthCheck));

    /// <summary>Gets the SettingsHealthNoneFound text.</summary>
    public static string SettingsHealthNoneFound => GetString(nameof(SettingsHealthNoneFound));

    /// <summary>Formats the SettingsHealthRestart text.</summary>
    public static string FormatSettingsHealthRestart(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SettingsHealthRestart")), value);

    /// <summary>Gets the SettingsHealthUnconfirmed text.</summary>
    public static string SettingsHealthUnconfirmed => GetString(nameof(SettingsHealthUnconfirmed));

    /// <summary>Formats the SettingsHealthNotConnected text.</summary>
    public static string FormatSettingsHealthNotConnected(object value) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(GetString("SettingsHealthNotConnected")), value);

    /// <summary>Gets the SettingsDaemonStopConfirmUnknown text.</summary>
    public static string SettingsDaemonStopConfirmUnknown => GetString(nameof(SettingsDaemonStopConfirmUnknown));
}
