// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;

namespace CortexCompanion.Localization;

/// <summary>Texts of a source workflow or an automatic update that cannot go on.</summary>
public static partial class UiStrings
{
    /// <summary>Gets the PagesCortexBusy text.</summary>
    public static string PagesCortexBusy => GetString(nameof(PagesCortexBusy));

    /// <summary>Formats the refusal for variables the automatic update would read differently.</summary>
    public static string FormatSchedulingEnvironmentDiffers(string names) =>
        string.Format(CultureInfo.CurrentCulture,
            CompositeFormat.Parse(GetString("SchedulingEnvironmentDiffersFormat")), names);
}
