// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Localization;

namespace CortexCompanion.Models;

/// <summary>One visual theme option offered in the settings screen.</summary>
/// <param name="Theme">The persisted theme token, or null to follow Windows.</param>
/// <param name="Label">The localized label shown in the list.</param>
public sealed record UiThemeOption(string? Theme, string Label)
{
    /// <summary>Builds the offered themes, with the Windows default first.</summary>
    public static IReadOnlyList<UiThemeOption> Build() =>
    [
        new(null, UiStrings.SettingsThemeSystem),
        new(AppConstants.ThemeLight, UiStrings.SettingsThemeLight),
        new(AppConstants.ThemeDark, UiStrings.SettingsThemeDark),
    ];

    /// <summary>Returns the option matching one stored theme, or the Windows default.</summary>
    public static UiThemeOption Resolve(IReadOnlyList<UiThemeOption> options, string? theme) =>
        options.FirstOrDefault(option => string.Equals(option.Theme, theme, StringComparison.OrdinalIgnoreCase))
        ?? options[0];
}
