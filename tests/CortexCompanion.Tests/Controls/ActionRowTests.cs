// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;
using CortexCompanion.Controls;

namespace CortexCompanion.Tests.Controls;

/// <summary>Guards the placement of button rows.</summary>
[TestClass]
public sealed class ActionRowTests
{
    private const double Gap = 8;

    [STATestMethod]
    public void ChildrenAreSeparatedByTheGapAndCentredOnTheRow()
    {
        Border first = Box(100, 40);
        Border second = Box(50, 20);
        ActionRow row = Layout(400, first, second);

        Assert.AreEqual(new Point(0, 0), Origin(first, row));
        Assert.AreEqual(new Point(108, 10), Origin(second, row));
        Assert.AreEqual(158, row.DesiredSize.Width, "No gap belongs after the last child.");
        Assert.AreEqual(40, row.DesiredSize.Height);
    }

    [STATestMethod]
    public void ACollapsedChildTakesNoGap()
    {
        Border first = Box(100, 40);
        Border hidden = Box(70, 40);
        hidden.Visibility = Visibility.Collapsed;
        Border last = Box(50, 40);
        ActionRow row = Layout(400, first, hidden, last);

        Assert.AreEqual(108, Origin(last, row).X);
        Assert.AreEqual(158, row.DesiredSize.Width);
    }

    [STATestMethod]
    public void ChildrenThatDoNotFitWrapUnderWithTheSameGap()
    {
        Border first = Box(100, 40);
        Border second = Box(100, 40);
        Border third = Box(100, 30);
        ActionRow row = Layout(208, first, second, third);

        Assert.AreEqual(new Point(108, 0), Origin(second, row));
        Assert.AreEqual(new Point(0, 48), Origin(third, row));
        Assert.AreEqual(78, row.DesiredSize.Height);
        Assert.AreEqual(208, row.DesiredSize.Width);
    }

    private static Border Box(double width, double height) => new() { Width = width, Height = height };

    private static ActionRow Layout(double width, params UIElement[] children)
    {
        ActionRow row = new() { Gap = Gap };
        foreach (UIElement child in children)
        {
            row.Children.Add(child);
        }

        row.Measure(new Size(width, double.PositiveInfinity));
        row.Arrange(new Rect(row.DesiredSize));
        row.UpdateLayout();
        return row;
    }

    private static Point Origin(UIElement child, UIElement row) => child.TranslatePoint(default, row);
}
