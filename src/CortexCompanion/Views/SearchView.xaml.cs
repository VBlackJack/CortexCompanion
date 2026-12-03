// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Controls;
using System.Windows.Input;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>Displays the accessible search form and source excerpts.</summary>
public partial class SearchView : UserControl
{
    /// <summary>Loads the themed view.</summary>
    public SearchView() => InitializeComponent();

    private void ResultsListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is SearchViewModel viewModel && viewModel.OpenCommand.CanExecute(null))
        {
            viewModel.OpenCommand.Execute(null);
        }
    }
}
