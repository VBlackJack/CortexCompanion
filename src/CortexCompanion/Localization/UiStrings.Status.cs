// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Localization;

/// <summary>Exposes the texts of the states that are not known yet or cannot be confirmed.</summary>
public static partial class UiStrings
{
    /// <summary>Gets the text shown while something is still being read.</summary>
    public static string StatusChecking => GetString(nameof(StatusChecking));

    /// <summary>Gets the state shown when Cortex cannot confirm that the documents are up to date.</summary>
    public static string StatusUnconfirmed => GetString(nameof(StatusUnconfirmed));

    /// <summary>Gets the message shown when a settings read failed and the last values are kept.</summary>
    public static string StatusSettingsNotRefreshed => GetString(nameof(StatusSettingsNotRefreshed));
}
