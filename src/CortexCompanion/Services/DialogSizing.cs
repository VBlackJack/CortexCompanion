// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;

namespace CortexCompanion.Services;

/// <summary>Keeps a tall dialog, and the buttons at its bottom, above the taskbar.</summary>
internal static class DialogSizing
{
    /// <summary>Gets or sets how the height left by the taskbar is read (seam for tests).</summary>
    internal static Func<double> WorkAreaHeightReader { get; set; } = () => SystemParameters.WorkArea.Height;

    /// <summary>
    /// Limits the height of a dialog to the work area of the main screen. Call it in the constructor:
    /// once the window handle exists, its position is computed from the unlimited height.
    /// </summary>
    public static void LimitToWorkArea(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.MaxHeight = WorkAreaHeightReader();
    }
}
