// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>Displays the accessible home destination and places the keyboard on it.</summary>
public partial class HomeView : UserControl
{
    private MainViewModel? _viewModel;
    private bool _hasOfferedFocus;

    /// <summary>Loads the themed view.</summary>
    public HomeView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        IsVisibleChanged += (_, _) => QueueFirstFocus();
        MainButton.IsVisibleChanged += OnMainButtonVisibleChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
            _viewModel.VersionsRequested -= OnVersionsRequested;
        }

        _viewModel = e.NewValue as MainViewModel;
        if (_viewModel is null) { return; }
        _viewModel.PropertyChanged += OnViewModelChanged;
        _viewModel.VersionsRequested += OnVersionsRequested;
        QueueFirstFocus();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Banner)) { QueueFirstFocus(); }
    }

    private void OnVersionsRequested(object? sender, EventArgs e) =>
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => VersionsExpander.BringIntoView());

    private void QueueFirstFocus()
    {
        if (!_hasOfferedFocus) { _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, OfferFirstFocus); }
    }

    // Once per window, when the answer is known, and never taken from something else.
    private void OfferFirstFocus()
    {
        if (_hasOfferedFocus || !IsVisible ||
            _viewModel is null || _viewModel.DocumentsState == DocumentsState.Checking)
        {
            return;
        }

        _hasOfferedFocus = true;
        if (Keyboard.FocusedElement is null or Window)
        {
            if (!(MainButton.IsVisible && MainButton.Focus()) && QueryBox.IsVisible) { _ = QueryBox.Focus(); }
        }
    }

    // Raised before the command: the lines counted here are the ones already shown.
    private void OnShowAllClick(object sender, RoutedEventArgs e)
    {
        if (!ShowAllButton.IsKeyboardFocused) { return; }
        int shown = AttentionList.Items.Count;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (AttentionList.ItemContainerGenerator.ContainerFromIndex(shown) is UIElement line)
            {
                _ = line.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        });
    }

    private void OnMainButtonVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if ((bool)e.NewValue || !IsVisible || !MainButton.IsKeyboardFocused) { return; }
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!(QueryBox.IsVisible && QueryBox.Focus())) { _ = MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); }
        });
    }
}
