// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using CortexCompanion.Models;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    /// <summary>Gets the spoken word for a neutral message.</summary>
    public static string StatusSeverityInfo => GetString(nameof(StatusSeverityInfo));

    /// <summary>Gets the spoken word for a done message.</summary>
    public static string StatusSeveritySuccess => GetString(nameof(StatusSeveritySuccess));

    /// <summary>Gets the spoken word for a warning message.</summary>
    public static string StatusSeverityWarning => GetString(nameof(StatusSeverityWarning));

    /// <summary>Gets the spoken word for a failure message.</summary>
    public static string StatusSeverityError => GetString(nameof(StatusSeverityError));

    /// <summary>Names a status banner for screen readers: severity word, then message.</summary>
    public static string FormatStatusBannerName(StatusSeverity severity, string message)
    {
        string word = severity switch
        {
            StatusSeverity.Success => StatusSeveritySuccess,
            StatusSeverity.Warning => StatusSeverityWarning,
            StatusSeverity.Error => StatusSeverityError,
            _ => StatusSeverityInfo,
        };
        // Parsed on each call: the separator differs by language and must follow the current one.
        CompositeFormat format = CompositeFormat.Parse(GetString("StatusBannerNameFormat"));
        return string.Format(CultureInfo.CurrentCulture, format, word, message);
    }
}
