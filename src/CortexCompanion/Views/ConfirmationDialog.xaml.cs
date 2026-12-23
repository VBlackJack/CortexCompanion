// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using CortexCompanion.Services;

namespace CortexCompanion.Views;

/// <summary>Presents simple and typed confirmations through one themed window.</summary>
public partial class ConfirmationDialog : Window
{
    private readonly string? _expectedText;

    private ConfirmationDialog(
        string title,
        string message,
        bool usesTypedInput,
        bool showsDestructiveEmphasis,
        string? inputLabel,
        string? expectedText)
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        TypedInputPanel.Visibility = usesTypedInput ? Visibility.Visible : Visibility.Collapsed;
        DestructiveIndicator.Visibility = showsDestructiveEmphasis ? Visibility.Visible : Visibility.Collapsed;
        InputLabelText.Text = inputLabel ?? string.Empty;
        _expectedText = expectedText;
        ConfirmButton.IsEnabled = !usesTypedInput;
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this);
    }

    /// <summary>Creates a two-button confirmation without typed input, optionally with verb labels.</summary>
    public static ConfirmationDialog CreateSimple(
        string title,
        string message,
        bool isDestructive,
        string? confirmLabel = null,
        string? cancelLabel = null)
    {
        ConfirmationDialog dialog = new(title, message, false, isDestructive, null, null);
        ApplyLabel(dialog.ConfirmButton, confirmLabel);
        ApplyLabel(dialog.CancelButton, cancelLabel);
        return dialog;
    }

    /// <summary>Creates a confirmation whose Confirm button stays disabled until the user types the expected text.</summary>
    public static ConfirmationDialog CreateTyped(string title, string message, string inputLabel, string expectedText) =>
        new(title, message, true, false, inputLabel, expectedText);

    /// <summary>Returns whether the typed text equals the expected text exactly (ordinal, case-sensitive).</summary>
    public static bool IsTypedConfirmationSatisfied(string? typed, string? expected) =>
        expected is not null && string.Equals(typed, expected, StringComparison.Ordinal);

    /// <summary>Gets the raw value typed by the user.</summary>
    public string ConfirmationText => ConfirmationInput.Text;

    /// <summary>Maps a modal result so that only explicit confirmation can authorize a mutation.</summary>
    public static bool IsConfirmed(bool? dialogResult) => dialogResult == true;

    private static void ApplyLabel(Button button, string? label)
    {
        if (label is null)
        {
            return;
        }

        button.Content = label;
        AutomationProperties.SetName(button, label);
    }

    private void ConfirmationInputChanged(object sender, TextChangedEventArgs e) =>
        ConfirmButton.IsEnabled = IsTypedConfirmationSatisfied(ConfirmationInput.Text, _expectedText);

    private void ConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
