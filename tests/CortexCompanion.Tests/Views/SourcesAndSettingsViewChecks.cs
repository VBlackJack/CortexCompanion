// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Views;

/// <summary>
/// Checks My sources and Settings on their real views. Run from the shell smoke test: a process
/// holds one application.
/// </summary>
internal static class SourcesAndSettingsViewChecks
{
    public static void Verify(Window owner, string root)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "sources-and-settings")).FullName;
        VerifyOneMainButton(owner, folder);
        VerifySettingsControls(owner, folder);
        VerifySectionRequests(owner, folder);
    }

    private static void VerifyOneMainButton(Window owner, string root)
    {
        SettingsViewModel noFolder = Await(owner, SourcesStubs.SettingsAsync(root, new SourcesStubs.ConfigClient(null))).Settings;
        SettingsViewModel withFolder = Await(owner, SourcesStubs.SettingsAsync(root)).Settings;
        SourcesStubs.PagesClient empty = new();
        SourcesStubs.PagesClient filled = new()
        {
            Pages = () => Task.FromResult(SourcesStubs.Read("100")),
            Status = new SourceStatusContract { ContractVersion = 1, SelectionCurrent = true, GenerationId = "new", Status = "ok" },
        };
        PagesViewModel nothing = Await(owner, SourcesStubs.PagesAsync(root, empty)).Model;
        PagesViewModel sources = Await(owner, SourcesStubs.PagesAsync(root, filled)).Model;
        sources.SetIndexEvidence(new IndexFreshness("new", "new", "today", IndexFreshnessState.Current) { LatestLocalRunSucceeded = true });

        PagesView view = new() { DataContext = nothing };
        using Host host = Host.Show(owner, view, new Shell(noFolder));
        AssertOneMainButton(host, view, "no folder");
        AssertMain(view, UiStrings.SourcesChooseFolder);
        Assert.IsTrue(Named(view, UiStrings.SourcesAddFirst).IsVisible, "Adding pages stays possible.");
        nothing.ShowAddSourceCommand.Execute(null);
        AssertOneMainButton(host, view, "no folder, form open");
        AssertMain(view, UiStrings.FlowInspect);
        nothing.ShowAddSource = false;
        host.Window.DataContext = new Shell(withFolder);
        AssertOneMainButton(host, view, "folder only");
        AssertMain(view, UiStrings.SourcesAddFirst);
        view.DataContext = sources;
        AssertOneMainButton(host, view, "sources up to date");
        filled.Status = filled.Status with { SelectionCurrent = false };
        Await(owner, SourcesStubs.ExecuteAsync(sources.RefreshCommand));
        Assert.IsTrue(sources.HasNotice, "Precondition: changes wait for an update.");
        AssertOneMainButton(host, view, "changes to apply");
        sources.ShowAddSourceCommand.Execute(null);
        AssertOneMainButton(host, view, "form open");
        sources.ReconnectSourceCommand.Execute(null);
        AssertOneMainButton(host, view, "reconnecting");
    }

    private static void AssertOneMainButton(Host host, FrameworkElement view, string state)
    {
        host.Settle();
        Button[] main = MainButtons(view);
        Assert.HasCount(1, main, $"{state}: {string.Join(", ", main.Select(button => button.Content))}");
    }

    private static void AssertMain(FrameworkElement view, string label) =>
        Assert.AreEqual(label, AutomationProperties.GetName(MainButtons(view).Single()));

    private static Button[] MainButtons(FrameworkElement view) =>
        [.. Descendants(view).OfType<Button>().Where(button =>
            button.IsVisible && ReferenceEquals(button.Style, button.TryFindResource("PrimaryButtonStyle")))];

    private static void VerifySettingsControls(Window owner, string root)
    {
        SettingsViewModel settings = Await(owner, SourcesStubs.SettingsAsync(root)).Settings;
        SettingsView view = new() { DataContext = settings };
        using Host host = Host.Show(owner, view, new Shell(settings));
        Button save = Named(view, UiStrings.SettingsSaveKnowledgeBase);
        Button connect = Named(view, UiStrings.SettingsHealthConnectAiTools);
        Expander sections = (Expander)view.FindName("SectionsSection");

        Assert.IsFalse(save.IsVisible, "The chosen folder is the saved one.");
        Assert.IsFalse(sections.IsVisible, "A whole-folder search has no section.");
        Assert.IsTrue(connect.IsVisible, "Never checked.");
        string saved = settings.KnowledgeBasePath;
        settings.KnowledgeBasePath = Path.Combine(root, "elsewhere");
        host.Settle();
        Assert.IsTrue(save.IsVisible);
        settings.CancelFolderCommand.Execute(null);
        host.Settle();
        Assert.AreEqual(saved, settings.KnowledgeBasePath);
        Assert.IsFalse(save.IsVisible);

        Await(owner, SourcesStubs.ExecuteAsync(settings.CheckHealthCommand));
        host.Settle();
        Assert.AreEqual(AiToolsState.AllConnected, settings.AiToolsState);
        Assert.IsFalse(connect.IsVisible, "Every tool is connected.");
    }

    private static void VerifySectionRequests(Window owner, string root)
    {
        HashSet<PageSection> handled = [];
        PagesViewModel first = Await(owner, SourcesStubs.PagesAsync(root)).Model;
        PagesViewModel second = Await(owner, SourcesStubs.PagesAsync(root)).Model;
        SettingsViewModel settings = Await(owner, SourcesStubs.SettingsAsync(root, wholeFolder: false)).Settings;

        // Asked before the view exists.
        first.SectionRequest.Request(PageSection.AddConfluencePages);
        PagesView pages = new() { DataContext = first };
        using (Host host = Host.Show(owner, pages, new Shell(settings)))
        {
            host.Settle();
            AssertFocus((TextBox)pages.FindName("SourceLinkInput"), PageSection.AddConfluencePages, handled);

            // The window replaces the view model on reconnect.
            first.ShowAddSource = false;
            pages.DataContext = second;
            host.Settle();
            second.SectionRequest.Request(PageSection.ReconnectConfluence);
            host.Settle();
            Assert.IsTrue(second.ShowAddSource, "The view follows the view model it shows.");
            AssertFocus((DatePicker)pages.FindName("SourceExpiryInput"), PageSection.ReconnectConfluence, handled);
        }

        settings.SectionRequest.Request(PageSection.DocumentsFolder);
        SettingsView view = new() { DataContext = settings };
        using (Host host = Host.Show(owner, view, new Shell(settings)))
        {
            host.Settle();
            AssertFocus((FrameworkElement)view.FindName("FolderCard"), PageSection.DocumentsFolder, handled);
            foreach ((PageSection section, string target) in new[]
            {
                (PageSection.AiTools, "AiToolsCard"),
                (PageSection.ConfluenceToken, "TokenSection"),
                (PageSection.Sections, "SectionsSection"),
                (PageSection.SharedService, "ServerSection"),
                (PageSection.CortexConnection, "CliPathInput"),
            })
            {
                Keyboard.ClearFocus();
                settings.SectionRequest.Request(section);
                host.Settle();
                AssertFocus((FrameworkElement)view.FindName(target), section, handled);
            }
        }

        CollectionAssert.AreEquivalent(
            Enum.GetValues<PageSection>().Where(section => section != PageSection.None).ToArray(),
            handled.ToArray());
    }

    private static void AssertFocus(FrameworkElement target, PageSection section, HashSet<PageSection> handled)
    {
        Assert.IsTrue(target.IsKeyboardFocusWithin, $"{section}: focus on {Keyboard.FocusedElement}.");
        handled.Add(section);
    }

    private static Button Named(DependencyObject view, string name) =>
        Descendants(view).OfType<Button>().Single(button => AutomationProperties.GetName(button) == name);

    private static T Await<T>(Window window, Task<T> work)
    {
        Await(window, (Task)work);
        return work.Result;
    }

    private static void Await(Window window, Task work)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!work.IsCompleted && DateTimeOffset.UtcNow < deadline)
        {
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        Assert.IsTrue(work.IsCompleted, "The work did not end in time.");
        work.GetAwaiter().GetResult();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>What the views read from the window that holds them.</summary>
    private sealed record Shell(SettingsViewModel Settings);

    private sealed class Host : IDisposable
    {
        private Host(Window window) => Window = window;

        public Window Window { get; }

        public static Host Show(Window owner, FrameworkElement view, Shell shell)
        {
            Window window = new() { Content = view, Owner = owner, ShowInTaskbar = false, Width = 900, Height = 900 };
            object model = view.DataContext;
            window.DataContext = shell;
            view.DataContext = model;
            window.Show();
            Host host = new(window);
            host.Settle();
            return host;
        }

        // A request is served in two passes of the loaded queue: idle comes after both.
        public void Settle()
        {
            Window.UpdateLayout();
            Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Window.UpdateLayout();
            Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        }

        public void Dispose() => Window.Close();
    }
}
