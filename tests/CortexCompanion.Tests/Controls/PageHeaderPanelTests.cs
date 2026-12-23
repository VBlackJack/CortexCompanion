// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;
using CortexCompanion.Controls;

namespace CortexCompanion.Tests.Controls;

/// <summary>Guards where the header actions go when the page narrows.</summary>
[TestClass]
public sealed class PageHeaderPanelTests
{
    [STATestMethod]
    public void ActionsStandOnTheRightWhenTheTextsKeepTheirWidth()
    {
        (Border text, Border actions, PageHeaderPanel panel) = Layout(600);

        Assert.AreEqual(new Point(500, 0), actions.TranslatePoint(default, panel));
        Assert.AreEqual(new Point(0, 0), text.TranslatePoint(default, panel));
    }

    [STATestMethod]
    public void ActionsGoUnderTheTextsWhenThePageIsNarrow()
    {
        (Border text, Border actions, PageHeaderPanel panel) = Layout(300);

        Assert.AreEqual(new Point(0, text.ActualHeight + 12), actions.TranslatePoint(default, panel));
    }

    private static (Border Text, Border Actions, PageHeaderPanel Panel) Layout(double width)
    {
        Border text = new() { Height = 40 };
        Border actions = new() { Width = 100, Height = 36 };
        PageHeaderPanel panel = new() { Gap = 12, TextMinWidth = 240 };
        panel.Children.Add(text);
        panel.Children.Add(actions);
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        panel.UpdateLayout();
        return (text, actions, panel);
    }
}
