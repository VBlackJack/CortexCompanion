// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;

namespace CortexCompanion.Controls;

/// <summary>Carries the decorative glyph that a control template draws beside its content.</summary>
public static class Icon
{
    /// <summary>Identifies the glyph attached property.</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph",
        typeof(string),
        typeof(Icon),
        new PropertyMetadata(string.Empty));

    /// <summary>Sets the glyph drawn by the template of an element.</summary>
    public static void SetGlyph(DependencyObject element, string value)
    {
        ArgumentNullException.ThrowIfNull(element);
        element.SetValue(GlyphProperty, value);
    }

    /// <summary>Gets the glyph drawn by the template of an element.</summary>
    public static string GetGlyph(DependencyObject element)
    {
        ArgumentNullException.ThrowIfNull(element);
        return element.GetValue(GlyphProperty) as string ?? string.Empty;
    }
}
