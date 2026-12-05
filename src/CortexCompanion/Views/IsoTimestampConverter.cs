// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows.Data;

namespace CortexCompanion.Views;

/// <summary>Shows an ISO 8601 / RFC 3339 timestamp as a local short date and time, or as-is when unparseable.</summary>
[ValueConversion(typeof(string), typeof(string))]
public sealed class IsoTimestampConverter : IValueConverter
{
    /// <summary>Gets the shared stateless instance referenced from XAML.</summary>
    public static IsoTimestampConverter Instance { get; } = new();

    /// <summary>Formats one timestamp string for display in the current culture.</summary>
    /// <param name="value">The raw timestamp text; a null value yields an empty string.</param>
    /// <returns>The localized local date and time, or the original text when it cannot be parsed.</returns>
    public static string Format(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value ?? string.Empty;
        }

        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out DateTimeOffset parsed)
            ? parsed.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : value;
    }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Format(value as string);

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
