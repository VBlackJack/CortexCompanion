// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CortexCompanion.Logging;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>
/// Displays the local Pages projection and its explicit mutation commands.
/// </summary>
public partial class PagesView : UserControl
{
    /// <summary>Initializes the Pages view.</summary>
    public PagesView() => InitializeComponent();

    private void AddSourceExpanded(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource)) { return; }
        _ = Dispatcher.BeginInvoke(new Action(() => { AddSourcePanel.BringIntoView(); SourceLinkInput.Focus(); }));
    }

    private void ShowSourceDetailsClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
        { main.NavigateCommand.Execute(CortexCompanion.Models.NavigationPage.LocalKnowledgeBase); }
    }

    private async void StoreSourceCredentialClick(object sender, RoutedEventArgs e) =>
        await StoreSourceCredentialSafelyAsync();

    private async void SourcePatKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) { return; }
        e.Handled = true;
        await StoreSourceCredentialSafelyAsync();
    }

    // Called from async void event handlers: an escaping exception would crash the application.
    private async Task StoreSourceCredentialSafelyAsync()
    {
        try
        {
            await StoreSourceCredentialAsync();
        }
        catch (Exception exception)
        {
            FileLogger.Error("The source credential workflow failed unexpectedly", exception);
            (DataContext as PagesViewModel)?.ReportSourceCredentialFailure();
        }
    }

    private async Task StoreSourceCredentialAsync()
    {
        if (DataContext is not PagesViewModel pages || !pages.CanEditSource ||
            Window.GetWindow(this)?.DataContext is not MainViewModel main ||
            !main.Settings.CanStoreConfluenceCredential) { return; }
        if (!pages.PrepareSourceCredential()) { return; }
        using SecureString token = SourcePatInput.SecurePassword.Copy();
        token.MakeReadOnly();
        bool saved = await main.Settings.StoreConfluenceCredentialAsync(token);
        if (saved)
        {
            SourcePatInput.Clear();
            await pages.CompleteSourceCredentialAsync();
        }
    }
}

