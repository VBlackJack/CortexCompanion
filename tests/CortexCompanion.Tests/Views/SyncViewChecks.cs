// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Views;

/// <summary>
/// Checks Synchronization on its real view. Run from the shell smoke test: a process holds one
/// application.
/// </summary>
internal static class SyncViewChecks
{
    public static void Verify(Window owner, string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "sync-view")).FullName;
        string health = Path.Combine(folder, "health.json");
        IngestionPathResolution path = new("config", IngestionPathOrigin.Default, "default", folder,
            IngestionPathOrigin.Default, "default", health);
        string cli = Path.Combine(folder, "cortex.exe");
        File.WriteAllText(cli, string.Empty);
        FinishingRuns runs = new();
        SyncViewModel sync = new(runs, cli, null, path, [], new Accepting());
        SyncView view = new() { DataContext = sync };
        Shell shell = new() { UpdateSteps = [new(UpdateStepKind.Download, UpdateStepState.InProgress)] };
        Window window = new() { Content = view, Owner = owner, ShowInTaskbar = false, Width = 900, Height = 900 };
        window.DataContext = shell;
        view.DataContext = sync;
        try
        {
            window.Show();
            window.Activate();
            Await(window, sync.InitializeAsync(false, CancellationToken.None));
            VerifyFocusStaysOnThePage(window, view, sync, shell, runs);
            VerifyTheFolderButton(window, view, sync, health);
            VerifyThePagesAreSaidToBeCopies(owner, folder, cli);
        }
        finally
        {
            window.Close();
            Await(owner, sync.DisposeAsync().AsTask());
        }
    }

    // Stop leaves the window while it has the keyboard focus: the focus must stay on the page.
    private static void VerifyFocusStaysOnThePage(
        Window window, SyncView view, SyncViewModel sync, Shell shell, FinishingRuns runs)
    {
        Button stop = Buttons(view).Single(button => Equals(button.Content, UiStrings.SyncCancel));
        Assert.IsTrue(stop.IsVisible, "Precondition: a run can be stopped.");
        Assert.IsTrue(stop.Focus());
        Settle(window);
        Assert.AreSame(stop, Keyboard.FocusedElement, "Precondition: Stop has the focus.");

        runs.Ended = true;
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (sync.IsSyncRunning && DateTimeOffset.UtcNow < deadline) { Settle(window); }
        Assert.IsFalse(sync.IsSyncRunning);
        Settle(window);
        AssertFocusOnThePage(view, "the run ended");

        shell.ShowsUpdateSteps = false;
        shell.UpdateSteps = [];
        Settle(window);
        AssertFocusOnThePage(view, "the steps left");
    }

    private static void AssertFocusOnThePage(SyncView view, string moment)
    {
        DependencyObject? focused = Keyboard.FocusedElement as DependencyObject;
        Assert.IsTrue(view.IsKeyboardFocusWithin,
            $"When {moment}, the focus left the page for {focused?.GetType().Name ?? "nothing"}.");
    }

    private static void VerifyTheFolderButton(Window window, SyncView view, SyncViewModel sync, string health)
    {
        foreach (Expander expander in Descendants(view).OfType<Expander>()) { expander.IsExpanded = true; }
        Settle(window);
        Button folder = Buttons(view).Single(button => Equals(button.Content, UiStrings.OpenCurrentGeneration));
        Assert.IsFalse(folder.IsVisible, "Nothing was downloaded.");

        File.WriteAllText(health, Services.IngestionHealthReaderTests.ValidJson("ok", null));
        Await(window, ((CortexCompanion.Commands.AsyncRelayCommand)sync.RefreshCommand).ExecuteAsync(null));
        Settle(window);
        Assert.IsTrue(folder.IsVisible);
    }

    // Beside the button that opens them, in each language and in the narrowest window.
    private static void VerifyThePagesAreSaidToBeCopies(Window owner, string root, string cli)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        List<string> said = [];
        try
        {
            foreach (string language in new[] { "fr", "en" })
            {
                CultureInfo.CurrentUICulture = new CultureInfo(language);
                string folder = Directory.CreateDirectory(Path.Combine(root, language)).FullName;
                string health = Path.Combine(folder, "health.json");
                IngestionPathResolution path = new("config", IngestionPathOrigin.Default, "default", folder,
                    IngestionPathOrigin.Default, "default", health);
                SyncViewModel sync = new(new FinishingRuns { Ended = true }, cli, null, path, [], new Accepting());
                SyncView view = new() { DataContext = sync };
                double narrowest = (double)owner.FindResource("WindowMinWidth") -
                    ((GridLength)owner.FindResource("NavigationPaneWidth")).Value;
                Window window = new()
                {
                    Content = view,
                    Owner = owner,
                    ShowInTaskbar = false,
                    Width = narrowest,
                    Height = 900,
                };
                window.DataContext = new Shell();
                view.DataContext = sync;
                try
                {
                    window.Show();
                    Await(window, sync.InitializeAsync(false, CancellationToken.None));
                    foreach (Expander expander in Descendants(view).OfType<Expander>()) { expander.IsExpanded = true; }
                    Settle(window);
                    string expected = UiStrings.OpenCurrentGenerationHelp;
                    said.Add(expected);
                    TextBlock help = Descendants(view).OfType<TextBlock>().Single(text => text.Text == expected);
                    Assert.IsFalse(help.IsVisible, $"{language}: nothing was downloaded.");

                    File.WriteAllText(health, Services.IngestionHealthReaderTests.ValidJson("ok", null));
                    Await(window, ((CortexCompanion.Commands.AsyncRelayCommand)sync.RefreshCommand).ExecuteAsync(null));
                    Settle(window);

                    Button button = Buttons(view).Single(
                        candidate => Equals(candidate.Content, UiStrings.OpenCurrentGeneration));
                    Assert.IsTrue(button.IsVisible, language);
                    Assert.IsTrue(help.IsVisible, language);
                    Assert.AreEqual(expected, AutomationProperties.GetHelpText(button), language);
                    help.BringIntoView();
                    Settle(window);
                    Assert.IsNull(LayoutInformation.GetLayoutClip(help), $"{language}: the text is cut.");
                    double right = help.TranslatePoint(new Point(help.ActualWidth, 0), view).X;
                    Assert.IsLessThanOrEqualTo(view.ActualWidth, right, $"{language}: the text leaves the page.");
                    double below = help.TranslatePoint(default, button).Y;
                    Assert.IsGreaterThanOrEqualTo(button.ActualHeight, below, $"{language}: the text is under the button.");
                }
                finally
                {
                    window.Close();
                    Await(owner, sync.DisposeAsync().AsTask());
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }

        Assert.AreNotEqual(said[0], said[1], "Each language has its own sentence.");
    }

    private static IEnumerable<Button> Buttons(DependencyObject parent) => Descendants(parent).OfType<Button>();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) { yield return descendant; }
        }
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    private static void Await(Window window, Task work)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!work.IsCompleted && DateTimeOffset.UtcNow < deadline) { Settle(window); }
        Assert.IsTrue(work.IsCompleted, "The work did not end in time.");
        work.GetAwaiter().GetResult();
        Settle(window);
    }

    /// <summary>What the view reads from the shell window.</summary>
    private sealed class Shell : ViewModelBase
    {
        private IReadOnlyList<UpdateStep> _updateSteps = [];
        private bool _showsUpdateSteps = true;

        public IReadOnlyList<UpdateStep> UpdateSteps
        {
            get => _updateSteps;
            set => SetProperty(ref _updateSteps, value);
        }

        public bool ShowsUpdateSteps
        {
            get => _showsUpdateSteps;
            set => SetProperty(ref _showsUpdateSteps, value);
        }
    }

    private sealed class Accepting : IRunInterruptionConfirmationService
    {
        public bool ConfirmStop(SyncRunKind runKind) => true;

        public bool ConfirmCloseWhileRunning() => true;
    }

    /// <summary>One run that goes on until the check ends it.</summary>
    private sealed class FinishingRuns : ISyncRunCoordinator
    {
        private readonly SyncRunHandle _handle = new(
            "run", Path.GetTempPath(), Environment.ProcessId, DateTimeOffset.UtcNow, SyncRunKind.Confluence);

        public bool Ended { get; set; }

        public Task<SyncRunHandle> StartLocalDocumentsAsync(string cliPath, CancellationToken cancellationToken) =>
            Task.FromResult(_handle);

        public Task<SyncRunHandle> StartConfluenceAsync(
            string cliPath, string confluenceConfigPath, bool force, CancellationToken cancellationToken) =>
            Task.FromResult(_handle);

        public Task<SyncRunSnapshot?> GetLatestAsync(CancellationToken cancellationToken) =>
            Task.FromResult<SyncRunSnapshot?>(Snapshot());

        public Task<SyncRunSnapshot> ObserveAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            Task.FromResult(Snapshot());

        public Task<bool> CancelAsync(SyncRunHandle handle, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private SyncRunSnapshot Snapshot() => new(_handle, string.Empty, string.Empty, !Ended, Ended, false,
            Ended ? 0 : null, null);
    }
}
