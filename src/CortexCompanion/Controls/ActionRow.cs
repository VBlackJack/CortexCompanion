// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>Places visible children on vertically centred rows, separated by one gap.</summary>
public sealed class ActionRow : Panel
{
    /// <summary>Identifies the space kept between two children and between two rows.</summary>
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap),
        typeof(double),
        typeof(ActionRow),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Gets or sets the space kept between two children and between two rows.</summary>
    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        Size childConstraint = new(availableSize.Width, double.PositiveInfinity);
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(childConstraint);
        }

        List<Row> rows = BuildRows(availableSize.Width);
        double width = rows.Count == 0 ? 0 : rows.Max(row => row.Width);
        double height = rows.Sum(row => row.Height) + (Math.Max(0, rows.Count - 1) * Gap);
        return new Size(width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        double top = 0;
        foreach (Row row in BuildRows(finalSize.Width))
        {
            double left = 0;
            foreach (UIElement child in row.Children)
            {
                Size desired = child.DesiredSize;
                child.Arrange(new Rect(left, top + ((row.Height - desired.Height) / 2), desired.Width, desired.Height));
                left += desired.Width + Gap;
            }

            top += row.Height + Gap;
        }

        return finalSize;
    }

    private List<Row> BuildRows(double availableWidth)
    {
        List<Row> rows = [];
        Row? current = null;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            Size desired = child.DesiredSize;

            // Layout rounding can leave a sum a fraction above the width it was measured in.
            if (current is null || current.Width + Gap + desired.Width > availableWidth + 0.5)
            {
                current = new Row { Width = desired.Width };
                rows.Add(current);
            }
            else
            {
                current.Width += Gap + desired.Width;
            }

            current.Height = Math.Max(current.Height, desired.Height);
            current.Children.Add(child);
        }

        return rows;
    }

    private sealed class Row
    {
        public List<UIElement> Children { get; } = [];

        public double Width { get; set; }

        public double Height { get; set; }
    }
}
