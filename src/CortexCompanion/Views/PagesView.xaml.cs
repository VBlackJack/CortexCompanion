// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>
/// Displays the local Pages projection and its explicit mutation commands.
/// </summary>
public partial class PagesView : UserControl
{
    /// <summary>Initializes the Pages view.</summary>
    public PagesView()
    {
        InitializeComponent();
        DataContextChanged += OnPagesChanged;
    }

    // The window replaces the view model on reconnect: follow the one that is shown.
    private void OnPagesChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is PagesViewModel previous)
        {
            previous.SectionRequest.Requested -= OnSectionRequested;
        }

        if (e.NewValue is PagesViewModel current)
        {
            current.SectionRequest.Requested += OnSectionRequested;
            OpenRequestedSection();
        }
    }

    private void OnSectionRequested(object? sender, EventArgs e) => OpenRequestedSection();

    private void OpenRequestedSection()
    {
        if (DataContext is not PagesViewModel pages)
        {
            return;
        }

        PageSection section = pages.SectionRequest.Take();
        if (section != PageSection.None)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => ShowSection(pages, section)));
        }
    }

    private void ShowSection(PagesViewModel pages, PageSection section)
    {
        if (pages.NeedsCortex)
        {
            return;
        }

        switch (section)
        {
            case PageSection.AddConfluencePages:
                pages.ShowAddSourceCommand.Execute(null);
                break;
            case PageSection.ReconnectConfluence:
                pages.ReconnectSourceCommand.Execute(null);
                break;
            default:
                return;
        }

        // A form that was already open raises no Expanded event.
        FocusSourceForm();
    }

    private void AddSourceExpanded(object sender, RoutedEventArgs e)
    {
        if (!ReferenceEquals(sender, e.OriginalSource)) { return; }
        FocusSourceForm();
    }

    private void FocusSourceForm() => _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
    {
        AddSourcePanel.BringIntoView();
        if (DataContext is PagesViewModel { ShowSourceLink: false }) { SourceExpiryInput.Focus(); }
        else { SourceLinkInput.Focus(); }
    }));

    private void AddSourceCollapsed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, e.OriginalSource)) { SourcePatInput.Clear(); }
    }

    private void OpenSettingsClick(object sender, RoutedEventArgs e) => OpenSettings(PageSection.CortexConnection);

    private void ChooseFolderClick(object sender, RoutedEventArgs e) => OpenSettings(PageSection.DocumentsFolder);

    private void OpenSettings(PageSection section)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
        {
            main.OpenPageSection(NavigationPage.Settings, section);
        }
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
        if (DataContext is not PagesViewModel pages ||
            Window.GetWindow(this)?.DataContext is not MainViewModel main) { return; }
        using SecureString token = SourcePatInput.SecurePassword.Copy();
        token.MakeReadOnly();
        bool reconnected = await pages.SubmitSourceCredentialAsync(
            token,
            main.Settings.CanStoreConfluenceCredential,
            async typed =>
            {
                bool saved = await main.Settings.StoreConfluenceCredentialAsync(typed);
                if (saved) { SourcePatInput.Clear(); }
                return saved;
            },
            () => PagesViewModel.DescribeStoreRefusal(main.Settings));
        if (reconnected)
        {
            // The connection state read by the other pages follows the new expiry date.
            main.Sync.RefreshCommand.Execute(null);
        }
    }
}

