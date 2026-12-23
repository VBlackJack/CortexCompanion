// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>
/// Puts two children side by side and serves the second one first, so that the first one is
/// the one that gets trimmed when the line is too narrow.
/// </summary>
/// <remarks>Used for a path: its folders give way, its file name stays.</remarks>
public sealed class TrailingPriorityPanel : Panel
{
    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2)
        {
            return default;
        }

        UIElement leading = InternalChildren[0];
        UIElement trailing = InternalChildren[1];
        trailing.Measure(availableSize);
        leading.Measure(availableSize with
        {
            Width = Math.Max(0, availableSize.Width - trailing.DesiredSize.Width),
        });
        return new Size(
            leading.DesiredSize.Width + trailing.DesiredSize.Width,
            Math.Max(leading.DesiredSize.Height, trailing.DesiredSize.Height));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2)
        {
            return finalSize;
        }

        UIElement leading = InternalChildren[0];
        UIElement trailing = InternalChildren[1];
        double trailingWidth = Math.Min(finalSize.Width, trailing.DesiredSize.Width);
        double leadingWidth = Math.Min(leading.DesiredSize.Width, finalSize.Width - trailingWidth);
        leading.Arrange(new Rect(0, 0, leadingWidth, finalSize.Height));
        trailing.Arrange(new Rect(leadingWidth, 0, trailingWidth, finalSize.Height));
        return finalSize;
    }
}
