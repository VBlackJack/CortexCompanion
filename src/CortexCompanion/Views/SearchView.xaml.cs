// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>Displays the accessible search form and source excerpts.</summary>
public partial class SearchView : UserControl
{
    private SearchViewModel? _viewModel;

    /// <summary>Loads the themed view.</summary>
    public SearchView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null) { _viewModel.PropertyChanged -= OnViewModelChanged; }
        _viewModel = e.NewValue as SearchViewModel;
        if (_viewModel is not null) { _viewModel.PropertyChanged += OnViewModelChanged; }
    }

    // The button that started the search disappears: the box keeps the focus, so that Escape works.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchViewModel.IsSearching) && _viewModel is { IsSearching: true })
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
            {
                if (IsVisible) { _ = QueryBox.Focus(); }
            });
        }
    }

    private void QueryBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || ResultList.Items.Count == 0) { return; }
        ResultList.SelectedIndex = 0;
        ResultList.ScrollIntoView(ResultList.SelectedItem);
        ResultList.UpdateLayout();
        e.Handled = ResultList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem first && first.Focus();
    }

    private void ResultsListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ResultList.SelectedItem is { } selected) { ResultList.ScrollIntoView(selected); }
    }

    private void ResultsListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SearchViewModel viewModel && viewModel.OpenCommand.CanExecute(null))
        {
            viewModel.OpenCommand.Execute(null);
        }
    }
}
