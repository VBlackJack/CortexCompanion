// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CortexCompanion.Interfaces;
using CortexCompanion.Services;
using CortexCompanion.ViewModels;

namespace CortexCompanion;

/// <summary>
/// Hosts the persistent navigation shell.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly IRunInterruptionConfirmationService _interruptionConfirmation;
    private readonly Func<bool> _isApplicationEnding;
    private IInputElement? _focusBeforeNotice;

    /// <summary>Initializes the window with its composed view model.</summary>
    /// <param name="viewModel">The composed shell.</param>
    /// <param name="interruptionConfirmation">Asks before the window abandons a running update.</param>
    /// <param name="isApplicationEnding">States that the application ends whatever the user answers.</param>
    public MainWindow(
        MainViewModel viewModel,
        IRunInterruptionConfirmationService interruptionConfirmation,
        Func<bool>? isApplicationEnding = null)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        _isApplicationEnding = isApplicationEnding ?? (() => false);
        _viewModel = viewModel;
        _interruptionConfirmation = interruptionConfirmation
            ?? throw new ArgumentNullException(nameof(interruptionConfirmation));
        InitializeComponent();
        DataContext = viewModel;
        SourceInitialized += (_, _) => DarkTitleBarService.Apply(
            this,
            ThemeService.ResolveEffectiveTheme(viewModel.Settings.SelectedUiTheme?.Theme) ==
                Constants.AppConstants.ThemeDark);
    }

    /// <summary>
    /// Warns before the window abandons a detached worker.
    /// </summary>
    /// <remarks>
    /// The worker survives the window, so closing does not stop the operation; it
    /// only ends the observation. The user has to be told that before it happens.
    /// Nothing is asked when the application is already ending: nobody can keep it open.
    /// </remarks>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (e.Cancel || !_viewModel.IsUpdateInProgress || _isApplicationEnding())
        {
            return;
        }

        e.Cancel = !_interruptionConfirmation.ConfirmCloseWhileRunning();
    }

    /// <summary>Stops a read-only query when its owning window closes.</summary>
    protected override void OnClosed(EventArgs e)
    {
        _viewModel.Search.Stop();
        _viewModel.StopWatching();
        base.OnClosed(e);
    }

    /// <summary>Stops looking at the documents while nobody can see the window.</summary>
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        _viewModel.SetMinimized(WindowState == WindowState.Minimized);
    }

    /// <summary>Remembers where the keyboard was before it entered the failure notice.</summary>
    private void FailureBannerGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.OldFocus is Visual previous && !FailureBanner.IsAncestorOf(previous))
        {
            _focusBeforeNotice = e.OldFocus;
        }
    }

    private void DismissFailureClick(object sender, RoutedEventArgs e) =>
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ReturnFocusToPage);

    /// <summary>Gives the keyboard back to the page once the closed notice is gone.</summary>
    private void ReturnFocusToPage()
    {
        if (FailureBanner.IsVisible)
        {
            return;
        }

        if (_focusBeforeNotice is UIElement { IsVisible: true, IsEnabled: true } previous && previous.Focus())
        {
            return;
        }

        PageHost.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
