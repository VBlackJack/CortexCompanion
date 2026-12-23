// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.Views;

/// <summary>Presents the measured page, subtree, and whole-space consequences.</summary>
public partial class ScopeSelectionDialog : Window
{
    private readonly ScopePreviewContract _preview;

    /// <summary>Initializes a mandatory explicit scope choice with the measured recommendation.</summary>
    public ScopeSelectionDialog(ScopePreviewContract preview)
        : this(preview, alreadyCovered: false)
    {
    }

    /// <summary>Initializes the choice, saying whether the source already collects the page.</summary>
    public ScopeSelectionDialog(ScopePreviewContract preview, bool alreadyCovered)
    {
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        InitializeComponent();
        AlreadyCovered.Visibility = alreadyCovered ? Visibility.Visible : Visibility.Collapsed;
        RootDetails.Text = UiStrings.FormatFlowScopeIdentity(preview.Title, preview.SpaceKey);
        PageOnlyDetails.Text = UiStrings.FormatScopeChoice(
            preview.PageOnly.PageCount,
            preview.PageOnly.EstimatedBytes);
        SubtreeDetails.Text = UiStrings.FormatScopeChoice(
            preview.Subtree.PageCount,
            preview.Subtree.EstimatedBytes);
        WholeSpaceLabel.Text = UiStrings.FormatScopeWholeSpace(preview.SpaceKey);
        WholeSpaceDetails.Text = UiStrings.FormatScopeChoice(
            preview.WholeSpace.PageCount,
            preview.WholeSpace.EstimatedBytes);
        StorageDetails.Text = UiStrings.FormatScopeStorage(
            preview.StorageRoot,
            preview.RetentionGenerations);
        SubtreeOption.IsChecked = string.Equals(
            preview.RecommendedSelection,
            "subtree",
            StringComparison.Ordinal);
        PageOnlyOption.IsChecked = !SubtreeOption.IsChecked;
        Visibility pageRecommendationVisibility = PageOnlyOption.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        Visibility subtreeRecommendationVisibility = SubtreeOption.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        PageOnlyRecommended.Visibility = pageRecommendationVisibility;
        PageOnlyRecommendedLabel.Visibility = pageRecommendationVisibility;
        SubtreeRecommended.Visibility = subtreeRecommendationVisibility;
        SubtreeRecommendedLabel.Visibility = subtreeRecommendationVisibility;
        PageOnlyOption.Checked += SelectionChanged;
        SubtreeOption.Checked += SelectionChanged;
        WholeSpaceOption.Checked += SelectionChanged;
        UpdateConfirmation();
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this);
    }

    /// <summary>Gets the explicit selected mode after confirmation.</summary>
    public ConfluenceSelection SelectedSelection => WholeSpaceOption.IsChecked == true
        ? ConfluenceSelection.WholeSpace
        : SubtreeOption.IsChecked == true
            ? ConfluenceSelection.Subtree
            : ConfluenceSelection.Pages;

    /// <summary>Gets whether the caller should update search after saving this scope.</summary>
    public bool UpdateNow { get; private set; }

    private void ConfirmClick(object sender, RoutedEventArgs e) { UpdateNow = true; DialogResult = true; }
    private void SaveLaterClick(object sender, RoutedEventArgs e) { UpdateNow = false; DialogResult = true; }

    private void SelectionChanged(object sender, RoutedEventArgs e) => UpdateConfirmation();

    private void UpdateConfirmation()
    {
        int count = SelectedSelection switch
        {
            ConfluenceSelection.WholeSpace => _preview.WholeSpace.PageCount,
            ConfluenceSelection.Subtree => _preview.Subtree.PageCount,
            _ => _preview.PageOnly.PageCount,
        };
        AddSelectionButton.Content = UiStrings.SourcesSaveUpdate;
        AddSelectionButton.ToolTip = UiStrings.FormatFlowConfirmCount(count);
        System.Windows.Automation.AutomationProperties.SetName(AddSelectionButton, UiStrings.SourcesSaveUpdate);
    }
}
