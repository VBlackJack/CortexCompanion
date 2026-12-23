// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using CortexCompanion.Constants;

namespace CortexCompanion.Localization;

/// <summary>Texts of the Search page. Formats are parsed on use, so that they follow the language.</summary>
public static partial class UiStrings
{
    /// <summary>Gets what to do when a search took too long.</summary>
    public static string SearchTimeout => Fill(GetString("SearchTimeout"), AppConstants.MaximumCliTimeoutSeconds);

    /// <summary>Gets the status of a search that found nothing.</summary>
    public static string SearchNoResult => GetString(nameof(SearchNoResult));

    /// <summary>Gets how to replace results that answer an earlier question.</summary>
    public static string SearchStaleHint => GetString(nameof(SearchStaleHint));

    /// <summary>Gets the choice that searches every section.</summary>
    public static string SearchAllSections => GetString(nameof(SearchAllSections));

    /// <summary>Gets the action that removes the active filters.</summary>
    public static string SearchClearFilters => GetString(nameof(SearchClearFilters));

    /// <summary>Gets the advice given when nothing is found and nothing else can be done.</summary>
    public static string SearchTryOtherWords => GetString(nameof(SearchTryOtherWords));

    /// <summary>Gets the warning of a most precise method that could not run.</summary>
    public static string SearchDegradedMethod => GetString(nameof(SearchDegradedMethod));

    /// <summary>Says how many results a search gave and how long it took.</summary>
    public static string FormatSearchResults(int count, TimeSpan elapsed)
    {
        // The decimal sign follows the language of the interface, not the Windows region.
        string seconds = elapsed.TotalSeconds.ToString("0.0", CultureInfo.GetCultureInfo(CultureInfo.CurrentUICulture.Name));
        return count switch
        {
            0 => SearchNoResult,
            1 => Fill(GetString("SearchOneResultFormat"), seconds),
            _ => Fill(GetString("SearchResultsFormat"), count, seconds),
        };
    }

    /// <summary>Says which question the results on screen answer.</summary>
    public static string FormatSearchStale(string question) => Fill(GetString("SearchStaleFormat"), question);

    /// <summary>Gets the header of the filters, with the number of active ones.</summary>
    public static string FormatSearchFilters(int active) =>
        active == 0 ? SearchAdvanced : Fill(GetString("SearchFiltersCountFormat"), active);

    private static string Fill(string format, params object[] values) =>
        string.Format(CultureInfo.CurrentCulture, CompositeFormat.Parse(format), values);
}
