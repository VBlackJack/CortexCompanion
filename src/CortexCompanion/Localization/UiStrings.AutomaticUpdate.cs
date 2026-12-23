// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

public static partial class UiStrings
{
    /// <summary>Gets the sentence under the schedule page title.</summary>
    public static string SchedulingIntro => GetString(nameof(SchedulingIntro));

    /// <summary>Gets what each automatic update does.</summary>
    public static string SchedulingWhatRuns => GetString(nameof(SchedulingWhatRuns));

    /// <summary>Gets the message of an enabled schedule.</summary>
    public static string SchedulingOnTitle => GetString(nameof(SchedulingOnTitle));

    /// <summary>Gets the message of an absent or disabled schedule.</summary>
    public static string SchedulingOffTitle => GetString(nameof(SchedulingOffTitle));

    /// <summary>Gets the button label that saves an already enabled schedule.</summary>
    public static string SchedulingSaveChanges => GetString(nameof(SchedulingSaveChanges));

    /// <summary>Gets the explanation of a task that must be written again.</summary>
    public static string SchedulingNeedsSaving => GetString(nameof(SchedulingNeedsSaving));

    /// <summary>Formats the last run whose outcome cannot be told: its date only.</summary>
    public static string FormatSchedulingLastRunOnly(string lastRun)
    {
        CompositeFormat format = CompositeFormat.Parse(GetString("SchedulingLastRunOnlyFormat"));
        return string.Format(CultureInfo.CurrentCulture, format, lastRun);
    }

    /// <summary>Gets the history status of an update that did not run to its end for a normal reason.</summary>
    public static string HistorySkipped => GetString(nameof(HistorySkipped));

    /// <summary>Says when the next automatic update runs.</summary>
    public static string FormatSchedulingNext(string when)
    {
        CompositeFormat format = CompositeFormat.Parse(GetString("SchedulingNextFormat"));
        return string.Format(CultureInfo.CurrentCulture, format, when);
    }

    /// <summary>Says when the last automatic update ran and how it ended.</summary>
    public static string FormatSchedulingLast(string when, string result)
    {
        CompositeFormat format = CompositeFormat.Parse(GetString("SchedulingLastFormat"));
        return string.Format(CultureInfo.CurrentCulture, format, when, result);
    }
}
