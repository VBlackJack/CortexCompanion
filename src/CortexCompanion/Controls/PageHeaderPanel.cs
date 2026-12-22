// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>Keeps header actions beside the texts, and under them when the page is narrow.</summary>
public sealed class PageHeaderPanel : Panel
{
    /// <summary>Identifies the narrowest width left to the texts beside the actions.</summary>
    public static readonly DependencyProperty TextMinWidthProperty = DependencyProperty.Register(
        nameof(TextMinWidth),
        typeof(double),
        typeof(PageHeaderPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Identifies the space kept between the texts and the actions.</summary>
    public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
        nameof(Gap),
        typeof(double),
        typeof(PageHeaderPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Gets or sets the narrowest width left to the texts beside the actions.</summary>
    public double TextMinWidth
    {
        get => (double)GetValue(TextMinWidthProperty);
        set => SetValue(TextMinWidthProperty, value);
    }

    /// <summary>Gets or sets the space kept between the texts and the actions.</summary>
    public double Gap
    {
        get => (double)GetValue(GapProperty);
        set => SetValue(GapProperty, value);
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2)
        {
            return default;
        }

        UIElement text = InternalChildren[0];
        UIElement actions = InternalChildren[1];
        actions.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        bool stacked = IsStacked(availableSize.Width);
        double actionsWidth = actions.DesiredSize.Width;
        double textWidth = stacked || actionsWidth <= 0
            ? availableSize.Width
            : availableSize.Width - actionsWidth - Gap;
        text.Measure(new Size(textWidth, double.PositiveInfinity));

        Size textSize = text.DesiredSize;
        Size actionSize = actions.DesiredSize;
        return stacked
            ? new Size(
                Math.Max(textSize.Width, actionSize.Width),
                textSize.Height + Gap + actionSize.Height)
            : new Size(
                textSize.Width + (actionSize.Width > 0 ? Gap + actionSize.Width : 0),
                Math.Max(textSize.Height, actionSize.Height));
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2)
        {
            return finalSize;
        }

        UIElement text = InternalChildren[0];
        UIElement actions = InternalChildren[1];
        Size actionSize = actions.DesiredSize;
        if (IsStacked(finalSize.Width))
        {
            text.Arrange(new Rect(0, 0, finalSize.Width, text.DesiredSize.Height));
            actions.Arrange(new Rect(0, text.DesiredSize.Height + Gap, actionSize.Width, actionSize.Height));
            return finalSize;
        }

        double textWidth = actionSize.Width > 0
            ? Math.Max(0, finalSize.Width - actionSize.Width - Gap)
            : finalSize.Width;
        text.Arrange(new Rect(0, 0, textWidth, text.DesiredSize.Height));
        actions.Arrange(new Rect(finalSize.Width - actionSize.Width, 0, actionSize.Width, actionSize.Height));
        return finalSize;
    }

    private bool IsStacked(double availableWidth)
    {
        double actionsWidth = InternalChildren[1].DesiredSize.Width;
        return actionsWidth > 0 && availableWidth - actionsWidth - Gap < TextMinWidth;
    }
}
