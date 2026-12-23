// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>Lets a page put forward one of its buttons, chosen by a binding.</summary>
public static class ButtonEmphasis
{
    private const string MainStyleKey = "PrimaryButtonStyle";
    private const string OtherStyleKey = "SecondaryButtonStyle";

    /// <summary>Identifies the IsMain attached property.</summary>
    public static readonly DependencyProperty IsMainProperty = DependencyProperty.RegisterAttached(
        "IsMain",
        typeof(bool),
        typeof(ButtonEmphasis),
        new PropertyMetadata(false, OnIsMainChanged));

    /// <summary>Identifies the Yields attached property.</summary>
    public static readonly DependencyProperty YieldsProperty = DependencyProperty.RegisterAttached(
        "Yields",
        typeof(bool),
        typeof(ButtonEmphasis),
        new PropertyMetadata(false, OnIsMainChanged));

    /// <summary>Gets whether another button takes the place of this one as the main action.</summary>
    public static bool GetYields(DependencyObject button)
    {
        ArgumentNullException.ThrowIfNull(button);
        return (bool)button.GetValue(YieldsProperty);
    }

    /// <summary>Sets whether another button takes the place of this one as the main action.</summary>
    public static void SetYields(DependencyObject button, bool value)
    {
        ArgumentNullException.ThrowIfNull(button);
        button.SetValue(YieldsProperty, value);
    }

    /// <summary>Gets whether the button is the main action of its page.</summary>
    public static bool GetIsMain(DependencyObject button)
    {
        ArgumentNullException.ThrowIfNull(button);
        return (bool)button.GetValue(IsMainProperty);
    }

    /// <summary>Sets whether the button is the main action of its page.</summary>
    public static void SetIsMain(DependencyObject button, bool value)
    {
        ArgumentNullException.ThrowIfNull(button);
        button.SetValue(IsMainProperty, value);
    }

    private static void OnIsMainChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Button button)
        {
            button.SetResourceReference(FrameworkElement.StyleProperty, GetIsMain(button) && !GetYields(button) ? MainStyleKey : OtherStyleKey);
        }
    }
}
