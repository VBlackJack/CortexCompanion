// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using CortexCompanion.Accessibility;
using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.Controls;

/// <summary>Shows one state with an icon, a colour and words, and announces its changes.</summary>
public sealed class StatusBanner : Control
{
    /// <summary>Identifies how the message must be read.</summary>
    public static readonly DependencyProperty SeverityProperty = DependencyProperty.Register(
        nameof(Severity),
        typeof(StatusSeverity),
        typeof(StatusBanner),
        new PropertyMetadata(StatusSeverity.Info, MessageChanged));

    /// <summary>Identifies the message.</summary>
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title),
        typeof(string),
        typeof(StatusBanner),
        new PropertyMetadata(string.Empty, MessageChanged));

    /// <summary>Identifies the optional explanation.</summary>
    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(
        nameof(Detail),
        typeof(string),
        typeof(StatusBanner),
        new PropertyMetadata(string.Empty, MessageChanged));

    /// <summary>Identifies the optional action offered with the message.</summary>
    public static readonly DependencyProperty ActionProperty = DependencyProperty.Register(
        nameof(Action),
        typeof(object),
        typeof(StatusBanner),
        new PropertyMetadata(null, ActionChanged));

    /// <summary>Identifies whether the message is left for the reader to discover.</summary>
    public static readonly DependencyProperty IsQuietProperty = DependencyProperty.Register(
        nameof(IsQuiet),
        typeof(bool),
        typeof(StatusBanner),
        new PropertyMetadata(false, IsQuietChanged));

    private const string ActionSitePart = "ActionSite";

    // The message keeps the other half: past this, the actions wrap under one another.
    private const double MaximumActionShare = 0.5;

    private bool _isAnnouncementPending;

    /// <summary>Gets or sets whether the message is not announced when it appears or changes.</summary>
    public bool IsQuiet
    {
        get => (bool)GetValue(IsQuietProperty);
        set => SetValue(IsQuietProperty, value);
    }

    /// <summary>Gets or sets how the message must be read.</summary>
    public StatusSeverity Severity
    {
        get => (StatusSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    /// <summary>Gets or sets the message.</summary>
    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Gets or sets the optional explanation.</summary>
    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    /// <summary>Gets or sets the optional action offered with the message.</summary>
    public object? Action
    {
        get => GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    /// <inheritdoc />
    protected override IEnumerator LogicalChildren => (Action is null ? [] : new[] { Action }).GetEnumerator();

    /// <inheritdoc />
    protected override Size MeasureOverride(Size constraint)
    {
        if (GetTemplateChild(ActionSitePart) is FrameworkElement actionSite && double.IsFinite(constraint.Width))
        {
            actionSite.MaxWidth = constraint.Width * MaximumActionShare;
        }

        return base.MeasureOverride(constraint);
    }

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new StatusBannerAutomationPeer(this);

    private string ComposeAccessibleName()
    {
        if (string.IsNullOrEmpty(Title) && string.IsNullOrEmpty(Detail))
        {
            return string.Empty;
        }

        string message = string.IsNullOrEmpty(Detail) ? Title ?? string.Empty : $"{Title} {Detail}";
        return UiStrings.FormatStatusBannerName(Severity, message);
    }

    private static void MessageChanged(DependencyObject target, DependencyPropertyChangedEventArgs eventArgs)
    {
        ((StatusBanner)target).QueueAnnouncement();
    }

    private static void IsQuietChanged(DependencyObject target, DependencyPropertyChangedEventArgs eventArgs)
    {
        if ((bool)eventArgs.NewValue)
        {
            AutomationProperties.SetLiveSetting(target, AutomationLiveSetting.Off);
        }
        else
        {
            target.ClearValue(AutomationProperties.LiveSettingProperty);
        }
    }

    private void QueueAnnouncement()
    {
        if (_isAnnouncementPending)
        {
            return;
        }

        _isAnnouncementPending = true;
        // Below data binding and rendering: one change of state has reached every property by then.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Announce);
    }

    private void Announce()
    {
        _isAnnouncementPending = false;
        if (!IsQuiet)
        {
            LiveRegionBehavior.SetAnnouncement(this, ComposeAccessibleName());
        }
    }

    private static void ActionChanged(DependencyObject target, DependencyPropertyChangedEventArgs eventArgs)
    {
        StatusBanner banner = (StatusBanner)target;
        if (eventArgs.OldValue is not null)
        {
            banner.RemoveLogicalChild(eventArgs.OldValue);
        }

        if (eventArgs.NewValue is not null)
        {
            banner.AddLogicalChild(eventArgs.NewValue);
        }
    }

    private sealed class StatusBannerAutomationPeer(StatusBanner owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetClassNameCore() => nameof(StatusBanner);

        protected override string GetNameCore() => ((StatusBanner)Owner).ComposeAccessibleName();
    }
}
