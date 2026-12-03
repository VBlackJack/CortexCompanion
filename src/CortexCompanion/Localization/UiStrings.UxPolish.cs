// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    /// <summary>Gets the Settings appearance and language card title.</summary>
    public static string SettingsAppearanceTitle => GetString(nameof(SettingsAppearanceTitle));

    /// <summary>Gets the Settings appearance and language card description.</summary>
    public static string SettingsAppearanceDescription => GetString(nameof(SettingsAppearanceDescription));

    /// <summary>Gets the Settings theme selector label.</summary>
    public static string SettingsThemeLabel => GetString(nameof(SettingsThemeLabel));

    /// <summary>Gets the theme label that follows the Windows personalization setting.</summary>
    public static string SettingsThemeSystem => GetString(nameof(SettingsThemeSystem));

    /// <summary>Gets the light theme display label.</summary>
    public static string SettingsThemeLight => GetString(nameof(SettingsThemeLight));

    /// <summary>Gets the dark theme display label.</summary>
    public static string SettingsThemeDark => GetString(nameof(SettingsThemeDark));

    /// <summary>Gets the save button label for appearance and language preferences.</summary>
    public static string SettingsPreferencesSave => GetString(nameof(SettingsPreferencesSave));

    /// <summary>Gets the confirmation shown when appearance and language settings are saved.</summary>
    public static string SettingsPreferencesSaved => GetString(nameof(SettingsPreferencesSaved));

    /// <summary>Gets the confirmation shown when a language change will take effect at next startup.</summary>
    public static string SettingsPreferencesSavedRestart => GetString(nameof(SettingsPreferencesSavedRestart));

    /// <summary>Gets the Home Getting started step title for connecting AI tools.</summary>
    public static string GuideAiTools => GetString(nameof(GuideAiTools));

    /// <summary>Gets the Home Getting started step guidance for connecting AI tools.</summary>
    public static string GuideAiToolsHelp => GetString(nameof(GuideAiToolsHelp));

    /// <summary>Gets the Home Getting started button text for connecting AI tools.</summary>
    public static string GuideAiToolsAction => GetString(nameof(GuideAiToolsAction));

    /// <summary>Gets the quick start-time preset label on Scheduling.</summary>
    public static string SchedulingQuickTimesLabel => GetString(nameof(SchedulingQuickTimesLabel));
}
