// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>Opens a page with its title, an optional description and its page-level actions.</summary>
public sealed class PageHeader : Control
{
    /// <summary>Identifies the page title.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(PageHeader),
        new PropertyMetadata(string.Empty));

    /// <summary>Identifies the optional sentence shown under the title.</summary>
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(PageHeader),
        new PropertyMetadata(string.Empty));

    /// <summary>Identifies the page-level actions.</summary>
    public static readonly DependencyProperty ActionsProperty = DependencyProperty.Register(
        nameof(Actions),
        typeof(object),
        typeof(PageHeader),
        new PropertyMetadata(null, ActionsChanged));

    /// <summary>Gets or sets the page title.</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Gets or sets the optional sentence shown under the title.</summary>
    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>Gets or sets the page-level actions.</summary>
    public object? Actions
    {
        get => GetValue(ActionsProperty);
        set => SetValue(ActionsProperty, value);
    }

    /// <inheritdoc />
    protected override IEnumerator LogicalChildren => (Actions is null ? [] : new[] { Actions }).GetEnumerator();

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new PageHeaderAutomationPeer(this);

    private static void ActionsChanged(DependencyObject target, DependencyPropertyChangedEventArgs eventArgs)
    {
        PageHeader header = (PageHeader)target;
        if (eventArgs.OldValue is not null)
        {
            header.RemoveLogicalChild(eventArgs.OldValue);
        }

        if (eventArgs.NewValue is not null)
        {
            header.AddLogicalChild(eventArgs.NewValue);
        }
    }

    private sealed class PageHeaderAutomationPeer(PageHeader owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(PageHeader);

        protected override string GetNameCore() => ((PageHeader)Owner).Title ?? string.Empty;

        protected override AutomationHeadingLevel GetHeadingLevelCore() => AutomationHeadingLevel.Level1;
    }
}
