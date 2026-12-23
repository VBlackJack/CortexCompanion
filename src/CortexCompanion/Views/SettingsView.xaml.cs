// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CortexCompanion.Models;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Views;

/// <summary>Displays novice-safe Cortex, knowledge-base, and Confluence credential settings.</summary>
public partial class SettingsView : UserControl
{
    /// <summary>Initializes the settings view.</summary>
    public SettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is SettingsViewModel previous)
        {
            previous.SectionRequest.Requested -= OnSectionRequested;
        }

        if (e.NewValue is SettingsViewModel current)
        {
            current.SectionRequest.Requested += OnSectionRequested;
            OpenRequestedSection();
        }
    }

    private void OnSectionRequested(object? sender, EventArgs e) => OpenRequestedSection();

    private void OpenRequestedSection()
    {
        if (DataContext is not SettingsViewModel viewModel)
        {
            return;
        }

        PageSection section = viewModel.SectionRequest.Take();
        if (section != PageSection.None)
        {
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => ShowSection(viewModel, section)));
        }
    }

    private void ShowSection(SettingsViewModel viewModel, PageSection section)
    {
        switch (section)
        {
            case PageSection.DocumentsFolder:
                ShowCard(FolderCard);
                break;
            case PageSection.AiTools:
                ShowCard(AiToolsCard);
                break;
            case PageSection.ConfluenceToken:
                ShowCard(TokenSection);
                break;
            case PageSection.Sections:
                // A whole-folder search has no section to place: the folder is what can be changed.
                ShowCard(viewModel.ShowSections ? SectionsSection : FolderCard);
                break;
            case PageSection.SharedService:
                ShowCard(ServerSection);
                break;
            case PageSection.CortexConnection:
                OpenConnection();
                break;
            default:
                break;
        }
    }

    private void ShowCard(FrameworkElement card)
    {
        card.BringIntoView();
        if (!card.IsEnabled)
        {
            // Nothing in the card can be used before Cortex is connected.
            ConnectCortexButton.Focus();
            return;
        }

        if (card is Expander expander)
        {
            expander.SetCurrentValue(Expander.IsExpandedProperty, true);
        }

        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            card.BringIntoView();
            FrameworkElement content = card is Expander { Content: FrameworkElement body } ? body : card;
            content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }));
    }

    private void OpenConnection()
    {
        TechnicalSettings.SetCurrentValue(Expander.IsExpandedProperty, true);
        // The section may have just opened: the field takes the focus only once it is laid out.
        _ = Dispatcher.BeginInvoke(
            DispatcherPriority.Loaded,
            new Action(() => { CliPathInput.BringIntoView(); CliPathInput.Focus(); }));
    }

    private void ConfigureCortexClick(object sender, RoutedEventArgs e) => OpenConnection();

    private void ChangeTokenClick(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is MainViewModel main)
        {
            main.OpenPageSection(NavigationPage.ConfluencePages, PageSection.ReconnectConfluence);
        }
    }

    private async void StoreConfluenceCredentialClick(object sender, RoutedEventArgs eventArgs) =>
        await StoreConfluenceCredentialAsync();

    /// <summary>
    /// Enter in the PAT field submits it, like the button, when the field is usable.
    /// </summary>
    private async void ConfluencePatKeyDown(object sender, KeyEventArgs eventArgs)
    {
        if (eventArgs.Key != Key.Enter ||
            DataContext is not SettingsViewModel { CanStoreConfluenceCredential: true })
        {
            return;
        }

        eventArgs.Handled = true;
        await StoreConfluenceCredentialAsync();
    }

    private async Task StoreConfluenceCredentialAsync()
    {
        if (DataContext is not SettingsViewModel viewModel)
        {
            return;
        }

        using SecureString personalAccessToken = ConfluencePatInput.SecurePassword.Copy();
        personalAccessToken.MakeReadOnly();
        bool stored = await viewModel.StoreConfluenceCredentialAsync(personalAccessToken);
        if (stored)
        {
            ConfluencePatInput.Clear();
        }
    }
}
