// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows.Data;
using CortexCompanion.Services;

namespace CortexCompanion.Views;

/// <summary>Names which piece of a search result a binding shows.</summary>
public enum SearchHitPart
{
    /// <summary>Title, path and date, for a screen reader.</summary>
    AccessibleName,

    /// <summary>The folders of the path, which give way when the line is too long.</summary>
    Folder,

    /// <summary>The file name and the date, which stay.</summary>
    FileAndDate,

    /// <summary>The whole path and the date, for the tooltip.</summary>
    PathAndDate,

    /// <summary>The excerpt of the list: clean, on flowing lines, without a repeated title.</summary>
    ListExcerpt,

    /// <summary>The excerpt of the preview: clean, with its paragraphs.</summary>
    PreviewExcerpt,
}

/// <summary>Turns a search result into the text of one of its pieces.</summary>
public sealed class SearchHitConverter : IValueConverter
{
    /// <summary>Gets the converter of the name a screen reader gives a result.</summary>
    public static SearchHitConverter Name { get; } = new() { Part = SearchHitPart.AccessibleName };

    /// <summary>Gets the converter of the folders of a path.</summary>
    public static SearchHitConverter Folder { get; } = new() { Part = SearchHitPart.Folder };

    /// <summary>Gets the converter of the file name and date.</summary>
    public static SearchHitConverter FileAndDate { get; } = new() { Part = SearchHitPart.FileAndDate };

    /// <summary>Gets the converter of the whole path and date.</summary>
    public static SearchHitConverter PathAndDate { get; } = new() { Part = SearchHitPart.PathAndDate };

    /// <summary>Gets the converter of the excerpt shown in the list.</summary>
    public static SearchHitConverter InList { get; } = new() { Part = SearchHitPart.ListExcerpt };

    /// <summary>Gets the converter of the excerpt shown in the preview.</summary>
    public static SearchHitConverter Preview { get; } = new() { Part = SearchHitPart.PreviewExcerpt };

    private const string NameSeparator = ", ";
    private const string DateSeparator = " - ";
    private const string MarkdownExtension = ".md";

    /// <summary>Gets or sets the piece shown.</summary>
    public SearchHitPart Part { get; set; }

    /// <summary>Returns one piece of a result.</summary>
    public static string Format(SearchHit hit, SearchHitPart part)
    {
        ArgumentNullException.ThrowIfNull(hit);
        string date = IsoTimestampConverter.Format(hit.UpdatedAt);
        int cut = hit.Path.LastIndexOfAny(['/', '\\']) + 1;
        return part switch
        {
            SearchHitPart.AccessibleName => Join(NameSeparator, hit.Title, hit.Path, date),
            SearchHitPart.Folder => hit.Path[..cut],
            SearchHitPart.FileAndDate => Join(DateSeparator, hit.Path[cut..], date),
            SearchHitPart.PathAndDate => Join(DateSeparator, hit.Path, date),
            SearchHitPart.ListExcerpt => ListExcerpt(hit),
            SearchHitPart.PreviewExcerpt => Excerpt(hit),
            _ => throw new ArgumentOutOfRangeException(nameof(part), part, null),
        };
    }

    /// <inheritdoc />
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is SearchHit hit ? Format(hit, Part) : string.Empty;

    /// <inheritdoc />
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static string ListExcerpt(SearchHit hit)
    {
        IEnumerable<string> lines = Excerpt(hit)
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0);
        if (string.Equals(lines.FirstOrDefault(), hit.Title.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            lines = lines.Skip(1);
        }

        return string.Join(' ', lines);
    }

    // Only a Markdown note holds signs to remove: any other file is shown as it is.
    private static string Excerpt(SearchHit hit) =>
        hit.Path.EndsWith(MarkdownExtension, StringComparison.OrdinalIgnoreCase)
            ? ExcerptText.ToPlain(hit.Excerpt)
            : hit.Excerpt;

    private static string Join(string separator, params string[] values) =>
        string.Join(separator, values.Where(value => value.Length > 0));
}
