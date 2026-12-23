// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CortexCompanion.Commands;
using CortexCompanion.Controls;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Views;

/// <summary>Guards runtime composition of the complete WPF shell.</summary>
[TestClass]
[DoNotParallelize]
public sealed class MainWindowSmokeTests
{
    [STATestMethod]
    public void MainWindowCanBeShownWithThePendingRuntime()
    {
        using TemporaryDirectory temporary = new();
        App application = new();
        application.InitializeComponent();
        application.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        MainWindow? window = null;
        try
        {
            AppPaths paths = new(temporary.Path);
            IProcessRunner processRunner = new ProcessRunner();
            IFileDialogService fileDialogs = new FileDialogService();
            ICompanionRuntimeFactory runtimeFactory = new CompanionRuntimeFactory(
                paths,
                new CliHandshakeService(new CliVersionPolicy(), processRunner),
                processRunner,
                fileDialogs);
            ICompanionRuntimeCoordinator runtimeCoordinator = new CompanionRuntimeCoordinator(runtimeFactory);
            CortexConfigClient configClient = new(processRunner);
            SettingsViewModel settings = new(
                new SettingsStore(paths.SettingsPath),
                new CliPathDiscovery(),
                runtimeCoordinator,
                configClient,
                configClient,
                fileDialogs,
                new ConfluenceCredentialTargetProvider(),
                new WindowsCredentialManagerStore(),
                new SectionRootConfirmationService());
            MainViewModel viewModel = new(runtimeCoordinator, settings, new HistoryViewModel(new OperationHistoryReader(paths)));
            RefusingInterruption interruption = new();
            bool applicationEnding = false;
            window = new MainWindow(viewModel, interruption, () => applicationEnding)
            {
                ShowInTaskbar = false,
            };
            application.MainWindow = window;

            window.Show();

            Assert.IsTrue(window.IsVisible);
            IReadOnlyList<string> unreadableCalendarText = ThemeRenderProbe.FindUnreadableCalendarText(window);
            Assert.IsEmpty(unreadableCalendarText, string.Join(Environment.NewLine, unreadableCalendarText));
            IReadOnlyList<string> withoutFocusRing = ThemeRenderProbe.FindControlsWithoutAppFocusVisual(window);
            Assert.IsEmpty(withoutFocusRing, "Default focus visual on: " + string.Join(", ", withoutFocusRing));
            IReadOnlyList<string> unreadableSelection = ThemeRenderProbe.FindUnreadableSelectedListText(window);
            Assert.IsEmpty(unreadableSelection, string.Join(Environment.NewLine, unreadableSelection));
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            Capture(window, "home");
            Assert.IsTrue(viewModel.IsHomeVisible);
            HomeView home = Descendants(window).OfType<HomeView>().Single();
            Button next = Descendants(home).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.ContinueSetupCommand));
            Assert.IsTrue(next.IsEnabled);
            Button refresh = Descendants(home).OfType<Button>().Single(button => ReferenceEquals(button.Command, viewModel.RefreshOverviewCommand));
            OnDispatcherContext(window, () => VerifyFailureNotice(window, viewModel, refresh));
            next.Command.Execute(next.CommandParameter);
            Assert.IsTrue(viewModel.IsSettingsVisible);
            viewModel.NavigateCommand.Execute(NavigationPage.Search);
            Assert.IsTrue(viewModel.IsSearchVisible);
            viewModel.Search.Results.Add(new SearchHit("fixture", "Document de validation graphique",
                string.Join(" ", Enumerable.Repeat("Extrait lisible avec accents et contenu long.", 30)),
                "operations/document.md", "operations", "note", "2026-09-05T00:00:00Z", null));
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.UpdateLayout();
            SearchView search = Descendants(window).OfType<SearchView>().Single();
            TextBox query = Descendants(search).OfType<TextBox>().Single(control =>
                AutomationProperties.GetName(control) == UiStrings.SearchQuery);
            Assert.IsTrue(query.Focus());
            viewModel.Search.Query = "validation";
            window.UpdateLayout();
            Assert.IsTrue(query.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
            Assert.IsInstanceOfType<System.Windows.Controls.Primitives.ToggleButton>(Keyboard.FocusedElement);
            Expander advanced = Descendants(search).OfType<Expander>().Single();
            Assert.IsFalse(advanced.IsExpanded);
            advanced.IsExpanded = true;
            window.UpdateLayout();
            query.Focus();
            query.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            ((UIElement)Keyboard.FocusedElement).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            Assert.IsInstanceOfType<ComboBox>(Keyboard.FocusedElement);
            Assert.AreEqual(UiStrings.SearchSource,
                AutomationProperties.GetName((DependencyObject)Keyboard.FocusedElement));
            viewModel.Search.Selected = viewModel.Search.Results[0];
            advanced.IsExpanded = false;
            query.Focus();
            window.UpdateLayout();
            GridSplitter splitter = Descendants(search).OfType<GridSplitter>().Single();
            Assert.IsTrue(splitter.Focusable);
            Assert.AreEqual(UiStrings.ExperienceResize, AutomationProperties.GetName(splitter));
            Capture(window, "search");
            ListBox results = Descendants(search).OfType<ListBox>().Single();
            Assert.IsGreaterThanOrEqualTo(80.0, results.ActualHeight, "Search results must retain a usable viewport at minimum window size.");
            Assert.IsTrue(Descendants(search).OfType<TextBlock>().Any(text => text.Text == viewModel.DocumentsStatus));
            VerifySearchPage(window, viewModel, search);
            viewModel.NavigateCommand.Execute(NavigationPage.History);
            Assert.IsTrue(viewModel.IsHistoryVisible);
            OnDispatcherContext(window, () => VerifyHistoryAndUpdatePages(window, viewModel));
            viewModel.NavigateCommand.Execute(NavigationPage.ConfluencePages);
            viewModel.Pages.SourceUrl = "https://wiki.example.test/spaces/DOC/overview";
            window.UpdateLayout();
            Capture(window, "confluence");
            viewModel.Pages.Spaces.Add(new ConfiguredSpaceViewModel("DOC", "confluence/DOC", "pro-confidentiel",
                ConfluenceSelection.Subtree, [new ConfiguredPageViewModel("DOC", "100", "Installation et administration des serveurs Windows", null)]));
            window.UpdateLayout();
            PagesView pagesView = Descendants(window).OfType<PagesView>().Single();
            ScrollViewer sourceScroll = Descendants(pagesView).OfType<ScrollViewer>().First();
            sourceScroll.ScrollToTop();
            window.UpdateLayout();
            Assert.IsTrue(Descendants(pagesView).OfType<Button>().Any(button => Equals(button.Content, UiStrings.ManageEdit)));
            Capture(window, "my-sources");
            SourceSelectionDialog editor = new(new ConfluenceSpaceConfiguration("DOC", "confluence/DOC", "pro-confidentiel",
                ConfluenceSelection.Subtree, ["100"]), [new ConfiguredPageContract { PageId = "100", Title = "Installation et administration des serveurs Windows" }], _ => Task.FromResult(
                    new ConfluenceCliResult<SourceCatalogContract>(CortexExitCode.Ok, new SourceCatalogContract
                    {
                        ContractVersion = 1,
                        SpaceKey = "DOC",
                        Pages = [
                            new CatalogPageContract { PageId = "100", Title = "Installation et administration des serveurs Windows", AncestorIds = [] },
                            new CatalogPageContract { PageId = "101", Title = "Configurer WinRM", AncestorIds = ["100"] },
                            new CatalogPageContract { PageId = "102", Title = "Tester la connexion", AncestorIds = ["100", "101"] }],
                    }, string.Empty, false, null)))
            { Owner = window, ShowInTaskbar = false };
            try
            {
                editor.Show();
                editor.UpdateLayout();
                Assert.IsTrue(((RadioButton)editor.FindName("SubtreeOption")).IsChecked);
                Assert.IsTrue(Descendants(editor).OfType<CheckBox>().Single().IsChecked);
                ((Button)editor.FindName("LoadTreeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                editor.UpdateLayout();
                Assert.HasCount(1, Descendants(editor).OfType<CheckBox>());
                ((TextBox)editor.FindName("TreeSearch")).Text = "Tester";
                editor.UpdateLayout();
                TreeView filteredTree = (TreeView)editor.FindName("PageChoices");
                SourceTreeNode[] filteredNodes = SourceTreeNode.Flatten((IReadOnlyList<SourceTreeNode>)filteredTree.ItemsSource).ToArray();
                Assert.HasCount(3, filteredNodes);
                Assert.IsTrue(filteredNodes.Single(node => node.PageId == "101").IsExpanded);
                Descendants(filteredTree).OfType<ScrollViewer>().First().ScrollToEnd();
                editor.UpdateLayout();
                ((TextBox)editor.FindName("TreeSearch")).Clear();
                Assert.AreEqual(UiStrings.ExperienceNoChanges, ((TextBlock)editor.FindName("DraftSummary")).Text);
                StringAssert.Contains(((TextBlock)editor.FindName("SelectionSummary")).Text, "2");
                ((TextBox)editor.FindName("AdditionalLink")).Text = "new-draft";
                Assert.AreEqual(UiStrings.ExperienceDraft, ((TextBlock)editor.FindName("DraftSummary")).Text);
                ((TextBox)editor.FindName("AdditionalLink")).Clear();
                Capture(editor, "source-editor");
                ((TextBox)editor.FindName("TreeSearch")).Text = "Tester";
                editor.UpdateLayout();
                Capture(editor, "source-tree-filtered");
            }
            finally { editor.Close(); }
            string[] largeIds = Enumerable.Range(1, 10000).Select(index => index.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            SourceSelectionDialog largeEditor = new(new ConfluenceSpaceConfiguration("TEST", "docs", "pro-confidentiel", ConfluenceSelection.Pages, largeIds), [])
            { Owner = window, ShowInTaskbar = false };
            try
            {
                largeEditor.Show(); largeEditor.UpdateLayout();
                TreeView tree = (TreeView)largeEditor.FindName("PageChoices");
                Assert.HasCount(10000, tree.Items);
                Assert.IsLessThan(100, Descendants(tree).OfType<TreeViewItem>().Count());
                ScrollViewer viewport = Descendants(tree).OfType<ScrollViewer>().First();
                viewport.ScrollToEnd(); largeEditor.UpdateLayout();
                Assert.IsLessThan(100, Descendants(tree).OfType<TreeViewItem>().Count());
                Assert.IsTrue(((IReadOnlyList<SourceTreeNode>)tree.ItemsSource).All(node => node.IsSelected));
                Capture(largeEditor, "source-large-virtualized");
            }
            finally { largeEditor.Close(); }
            SourceChangeReview review = SourceChangeReview.Create(
                new ConfluenceSpaceConfiguration("DOC", "doc", "pro-confidentiel", ConfluenceSelection.WholeSpace, []),
                new ConfluenceSpaceConfiguration("DOC", "doc", "pro-confidentiel", ConfluenceSelection.Pages, ["100"]),
                new SourceCatalogContract
                {
                    ContractVersion = 1,
                    SpaceKey = "DOC",
                    Pages = [
                    new CatalogPageContract { PageId = "100", Title = "Documentation Windows", AncestorIds = [] },
                    new CatalogPageContract { PageId = "101", Title = "Configurer WinRM", AncestorIds = ["100"] }]
                }, []);
            SourceChangeReviewDialog reviewDialog = new(review) { Owner = window, ShowInTaskbar = false };
            try { reviewDialog.Show(); reviewDialog.UpdateLayout(); Capture(reviewDialog, "source-review"); }
            finally { reviewDialog.Close(); }
            ConfluenceSpaceConfiguration covering = new("DOC", "doc", "pro-confidentiel", ConfluenceSelection.Subtree, ["100"]);
            SourceCatalogContract mergeCatalog = new()
            {
                ContractVersion = 1,
                SpaceKey = "DOC",
                Pages = [
                    new CatalogPageContract { PageId = "100", Title = "Documentation Windows", AncestorIds = [] },
                    new CatalogPageContract { PageId = "101", Title = "Configurer WinRM", AncestorIds = ["100"] },
                    new CatalogPageContract { PageId = "102", Title = "Tester la connexion", AncestorIds = ["100", "101"] }],
            };
            SourceMergeReview merge = new(
                new ScopePreviewContract
                {
                    ContractVersion = 2,
                    PageId = "101",
                    Title = "Configurer WinRM",
                    SpaceKey = "DOC",
                    RecommendedSelection = "subtree",
                    Coverage = "subtree",
                    CoveringRoot = "100",
                    StorageRoot = temporary.Path,
                    RetentionGenerations = 2,
                    PageOnly = new() { PageCount = 1, EstimatedBytes = 393216 },
                    Subtree = new() { PageCount = 2, EstimatedBytes = 786432 },
                    WholeSpace = new() { PageCount = 200, EstimatedBytes = 78643200 },
                },
                covering,
                SourceChangeReview.Create(covering, SourceMergeReview.WidenCandidate(covering, ConfluenceSelection.Subtree, "101")!, mergeCatalog, []),
                SourceChangeReview.Create(covering, SourceMergeReview.ReplaceCandidate(covering, ConfluenceSelection.Subtree, "101")!, mergeCatalog, []))
            { CoveringRootTitle = "Documentation Windows" };
            SourceMergeReviewDialog mergeDialog = new(merge) { Owner = window, ShowInTaskbar = false };
            try
            {
                mergeDialog.Show();
                mergeDialog.UpdateLayout();
                Assert.IsTrue(((Button)mergeDialog.FindName("WidenButton")).IsEnabled);
                Assert.IsTrue(((Button)mergeDialog.FindName("ReplaceButton")).IsEnabled);
                Capture(mergeDialog, "source-merge");
            }
            finally { mergeDialog.Close(); }
            ScopeSelectionDialog scope = new(new ScopePreviewContract
            {
                ContractVersion = 2,
                PageId = "100",
                Title = "Documentation de l'équipe",
                SpaceKey = "DOC",
                RecommendedSelection = "subtree",
                Coverage = "none",
                CoveringRoot = null,
                StorageRoot = temporary.Path,
                RetentionGenerations = 2,
                PageOnly = new() { PageCount = 1, EstimatedBytes = 393216 },
                Subtree = new() { PageCount = 12, EstimatedBytes = 4718592 },
                WholeSpace = new() { PageCount = 200, EstimatedBytes = 78643200 },
            })
            { Owner = window, ShowInTaskbar = false };
            try
            {
                scope.Show();
                scope.UpdateLayout();
                Button confirm = (Button)scope.FindName("AddSelectionButton");
                Assert.AreEqual(UiStrings.SourcesSaveUpdate, confirm.Content);
                Assert.AreEqual(UiStrings.FormatFlowConfirmCount(12), confirm.ToolTip);
                ((RadioButton)scope.FindName("WholeSpaceOption")).IsChecked = true;
                Assert.AreEqual(UiStrings.FormatFlowConfirmCount(200), confirm.ToolTip);
                scope.UpdateLayout();
                Capture(scope, "confluence-scope");
            }
            finally { scope.Close(); }
            CancellationToken observedToken = default;
            TaskCompletionSource<ConfluenceCliResult<SourceCatalogContract>> pending = new();
            SourceSelectionEdit draft = new(ConfluenceSelection.Subtree, ["123"], "invalid-link");
            SourceSelectionDialog cancellable = new(new ConfluenceSpaceConfiguration("DOC", "docs", "internal", ConfluenceSelection.Pages, []), [], token =>
            {
                observedToken = token;
                token.Register(() => pending.TrySetCanceled(token));
                return pending.Task;
            }, draft)
            { Owner = window, ShowInTaskbar = false };
            try
            {
                cancellable.Show();
                Assert.AreEqual("invalid-link", ((TextBox)cancellable.FindName("AdditionalLink")).Text);
                Assert.IsTrue(((RadioButton)cancellable.FindName("SubtreeOption")).IsChecked);
                ((Button)cancellable.FindName("LoadTreeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Button cancelRead = (Button)cancellable.FindName("CancelEditorButton");
                Assert.IsTrue(cancelRead.IsEnabled);
                cancelRead.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.IsTrue(observedToken.IsCancellationRequested);
                Assert.IsTrue(cancellable.IsVisible);
                Assert.AreEqual("invalid-link", ((TextBox)cancellable.FindName("AdditionalLink")).Text);
                Assert.IsNull(cancellable.SelectionEdit);
                cancellable.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Assert.IsTrue(((Button)cancellable.FindName("SaveLaterButton")).IsEnabled);
                pending = new();
                ((Button)cancellable.FindName("LoadTreeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                cancellable.Close();
                Assert.IsTrue(observedToken.IsCancellationRequested);
            }
            finally { cancellable.Close(); }
            viewModel.NavigateCommand.Execute(NavigationPage.Settings);
            window.UpdateLayout();
            Capture(window, "settings-progressive");
            SettingsView progressiveSettings = Descendants(window).OfType<SettingsView>().Single();
            Button setupConnection = Descendants(progressiveSettings).OfType<Button>().Single(button => Equals(button.Content, UiStrings.SettingsCliTitle));
            setupConnection.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.IsTrue(((Expander)progressiveSettings.FindName("TechnicalSettings")).IsExpanded);
            Assert.IsTrue(((TextBox)progressiveSettings.FindName("CliPathInput")).IsFocused);
            Capture(window, "settings-connection");
            viewModel.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
            window.UpdateLayout();
            Capture(window, "update-documents");
            SettingsView settingsView = Descendants(window).OfType<SettingsView>().Single();
            TextBox folder = Descendants(settingsView).OfType<TextBox>().Single(control =>
                control.InputBindings.OfType<KeyBinding>().Any(binding => ReferenceEquals(binding.Command, settings.SaveKnowledgeBaseCommand)));
            Assert.IsTrue(folder.InputBindings.OfType<KeyBinding>().Any(binding => binding.Key == Key.S && binding.Modifiers == ModifierKeys.Control && ReferenceEquals(binding.Command, settings.SaveKnowledgeBaseCommand)));

            viewModel.NavigateCommand.Execute(NavigationPage.Settings);
            OnDispatcherContext(window, () => VerifySettingsBanner(window, settingsView, settings, paths.SettingsPath));
            OnDispatcherContext(window, () => VerifySchedulePage(window, temporary.Path));
            OnDispatcherContext(window, () => SourcesAndSettingsViewChecks.Verify(window, temporary.Path));
            OnDispatcherContext(window, () => SyncViewChecks.Verify(window, temporary.Path));
            OnDispatcherContext(window, () => HomeViewChecks.Verify(Pump));

            viewModel.Pages.BeginSourceUpdate();
            Assert.IsTrue(viewModel.IsUpdateInProgress);
            window.Close();
            Assert.IsTrue(window.IsVisible, "The user answered no: the window stays.");
            Assert.AreEqual(1, interruption.Questions);
            applicationEnding = true;
            window.Close();
            Assert.IsFalse(window.IsVisible);
            Assert.AreEqual(1, interruption.Questions, "Nothing is asked while the application ends.");
        }
        finally
        {
            window?.Close();
            application.Shutdown();
        }
    }

    private static void VerifySearchPage(Window window, MainViewModel viewModel, SearchView search)
    {
        SearchHit hit = viewModel.Search.Results[0];
        ListBox results = Descendants(search).OfType<ListBox>().Single();
        ListBoxItem item = (ListBoxItem)results.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.AreEqual(
            SearchHitConverter.Format(hit, SearchHitPart.AccessibleName),
            new ListBoxItemWrapperAutomationPeer(item).GetName());
        Assert.IsFalse(Descendants(search).OfType<Button>().Any(button =>
            button.IsVisible && AutomationProperties.GetName(button) == UiStrings.SettingsNavigation));

        TextBox query = (TextBox)search.FindName("QueryBox");
        Assert.IsTrue(query.Focus());
        query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(query), 0, Key.Down)
        { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Assert.AreSame(item, Keyboard.FocusedElement, "Down goes to the first result.");

        VerifyPreviewFollowsSelection(window, viewModel, search);

        // The update is offered only when the documents need one.
        viewModel.Search.DocumentsState = DocumentsState.UpdateNeeded;
        window.UpdateLayout();
        Assert.AreEqual(1, Descendants(search).OfType<Button>().Count(button =>
            button.IsVisible && Equals(button.Content, UiStrings.ExperienceUpdate)));
        viewModel.Search.DocumentsState = DocumentsState.Ready;
        window.UpdateLayout();
        Assert.IsFalse(Descendants(search).OfType<Button>().Any(button =>
            button.IsVisible && Equals(button.Content, UiStrings.ExperienceUpdate)));
    }

    private static void VerifyPreviewFollowsSelection(Window window, MainViewModel viewModel, SearchView search)
    {
        Button open = Descendants(search).OfType<Button>().Single(button =>
            AutomationProperties.GetName(button) == UiStrings.SearchOpen);
        System.Windows.Controls.Primitives.ToggleButton filters = Descendants(Descendants(search).OfType<Expander>().Single())
            .OfType<System.Windows.Controls.Primitives.ToggleButton>().Single();
        SearchHit hit = viewModel.Search.Results[0];
        Assert.IsTrue(open.IsVisible);
        Assert.IsTrue(filters.Focus());
        Assert.IsTrue(filters.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        Assert.IsInstanceOfType<ListBoxItem>(Keyboard.FocusedElement);
        DependencyObject ancestor = open;
        while (ancestor is not ScrollViewer) { ancestor = VisualTreeHelper.GetParent(ancestor); }
        ScrollViewer preview = (ScrollViewer)ancestor;
        double width = preview.ActualWidth;

        viewModel.Search.Results.Clear();
        viewModel.Search.Selected = null;
        window.UpdateLayout();

        Assert.IsFalse(open.IsVisible, "No action without a result.");
        Assert.AreEqual(width, preview.ActualWidth, "The pane keeps its place for the first answer.");
        Assert.IsFalse(Descendants(search).OfType<TextBox>().Any(box =>
            box.IsVisible && AutomationProperties.GetName(box) == UiStrings.SearchPreview));
        Assert.IsTrue(filters.Focus());
        Assert.IsTrue(filters.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        Assert.IsTrue(((UIElement)Keyboard.FocusedElement).IsVisible, "Tab never reaches a hidden part.");

        viewModel.Search.Results.Add(hit);
        viewModel.Search.Selected = hit;
        window.UpdateLayout();
        Assert.IsTrue(open.IsVisible);
    }

    // History lists what happened before the search activity, and only a problem brings a button.
    private static void VerifyHistoryAndUpdatePages(Window window, MainViewModel viewModel)
    {
        Pump(window);
        Assert.IsTrue(viewModel.History.IsEmpty);
        Assert.IsTrue(Descendants(Descendants(window).OfType<HistoryView>().Single()).OfType<Button>().Any(button =>
            button.IsVisible && ReferenceEquals(button.Command, viewModel.UpdateDocumentsCommand)),
            "An empty history proposes the first update.");
        viewModel.History.Entries.Add(new OperationHistoryEntry(
            "problem", DateTimeOffset.UtcNow, HistoryKind.Documents, HistoryOutcome.Failed)
        {
            Counts = new HistoryCounts(3, 0, 7, 0, 25),
            ErrorCount = 25,
            Problems = [.. Enumerable.Range(1, 25).Select(index =>
                new HistoryProblem($"operations/document-{index}.pdf", "extraction_failed", "extract"))],
        });
        viewModel.History.Entries.Add(new OperationHistoryEntry(
            "fine", DateTimeOffset.UtcNow.AddHours(-1), HistoryKind.Documents, HistoryOutcome.Succeeded)
        {
            Counts = new HistoryCounts(0, 0, 0, 0, 0),
        });
        window.UpdateLayout();
        HistoryView view = Descendants(window).OfType<HistoryView>().Single();

        Expander activity = (Expander)view.FindName("SearchActivity");
        Assert.IsFalse(activity.IsExpanded);
        ItemsControl rows = Descendants(view).OfType<ItemsControl>().First(control => ReferenceEquals(control.ItemsSource, viewModel.History.Rows));
        Assert.IsTrue(
            rows.TranslatePoint(new Point(), view).Y < activity.TranslatePoint(new Point(), view).Y,
            "The list comes before the search activity.");

        DependencyObject fine = rows.ItemContainerGenerator.ContainerFromIndex(1);
        Assert.IsEmpty(Descendants(fine).OfType<Button>().Where(button => button.IsVisible).ToArray());
        Assert.IsEmpty(Descendants(fine).OfType<Expander>().Where(expander => expander.IsVisible).ToArray());

        DependencyObject problem = rows.ItemContainerGenerator.ContainerFromIndex(0);
        Button retry = Descendants(problem).OfType<Button>().Single(button => button.IsVisible && Equals(button.Content, UiStrings.HomeTryAgain));
        Assert.IsTrue(ReferenceEquals(retry.Command, viewModel.UpdateDocumentsCommand));
        Expander details = Descendants(problem).OfType<Expander>().Single();
        details.IsExpanded = true;
        window.UpdateLayout();
        Assert.HasCount(20, Descendants(details).OfType<TextBlock>().Where(text => text.DataContext is HistoryLine).ToArray());
        Assert.IsTrue(Descendants(details).OfType<TextBlock>().Any(text => text.Text == UiStrings.FormatHistoryMore(5)));
        Button copy = Descendants(details).OfType<Button>().Single();
        Assert.IsTrue(ReferenceEquals(copy.Command, viewModel.History.CopyCommand));
        Capture(window, "history");

        viewModel.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        window.UpdateLayout();
        SyncView sync = Descendants(window).OfType<SyncView>().Single();
        KeyBinding refresh = sync.InputBindings.OfType<KeyBinding>().Single(binding => binding.Key == Key.F5);
        Assert.IsTrue(ReferenceEquals(refresh.Command, viewModel.RefreshUpdateCommand), "F5 refreshes as the button does.");

        viewModel.NavigateCommand.Execute(NavigationPage.ConfluenceScheduling);
        window.UpdateLayout();
        TextBlock message = Descendants(Descendants(window).OfType<SchedulingView>().Single()).OfType<TextBlock>().Single(text =>
            System.Windows.Data.BindingOperations.GetBinding(text, TextBlock.TextProperty)?.Path.Path == "OperationMessage");
        Assert.AreEqual(string.Empty, message.Text);
        Assert.AreEqual(0.0, message.DesiredSize.Height, "An empty message takes no room.");
    }

    private static void VerifyFailureNotice(MainWindow window, MainViewModel viewModel, Button pageButton)
    {
        StatusBanner banner = (StatusBanner)window.FindName("FailureBanner");
        Assert.IsFalse(banner.IsVisible);
        Pump(window);
        Assert.IsTrue(pageButton.Focus());
        Pump(window);
        Assert.AreSame(pageButton, Keyboard.FocusedElement, "Precondition: the page has the focus.");
        viewModel.OpenFolder = _ => throw new InvalidOperationException("Simulated failure.");

        Fail(window, viewModel);

        Assert.IsTrue(banner.IsVisible);
        Assert.AreEqual(StatusSeverity.Error, banner.Severity);
        Assert.AreEqual(UiStrings.UnexpectedFailureNotice, banner.Title);
        Assert.AreEqual(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(banner));
        Assert.AreSame(pageButton, Keyboard.FocusedElement, $"The notice never takes the focus: {Keyboard.FocusedElement} {(Keyboard.FocusedElement as Button)?.Content}.");
        Button[] actions = [.. Descendants(banner).OfType<Button>()];
        CollectionAssert.AreEqual(
            new object[] { UiStrings.UnexpectedFailureOpenLogs, UiStrings.UnexpectedFailureDismiss },
            actions.Select(button => button.Content).ToArray());
        Assert.IsTrue(actions.All(button => button.IsVisible && button.IsEnabled));
        ActionRow row = Descendants(banner).OfType<ActionRow>().Single();
        Assert.IsLessThanOrEqualTo(banner.ActualWidth / 2, row.ActualWidth, "The actions must leave half to the message.");
        Capture(window, "failure-notice");

        Assert.IsTrue(actions[1].Focus());
        ((IInvokeProvider)new ButtonAutomationPeer(actions[1])).Invoke();
        Pump(window);

        Assert.IsFalse(banner.IsVisible);
        Assert.AreSame(pageButton, Keyboard.FocusedElement, "Closing gives the focus back to the page.");

        Fail(window, viewModel);
        Assert.IsTrue(banner.IsVisible);
        viewModel.NavigateCommand.Execute(NavigationPage.Search);
        Pump(window);
        Assert.IsFalse(banner.IsVisible);
        viewModel.NavigateCommand.Execute(NavigationPage.Home);
        Pump(window);
    }

    private static void Fail(Window window, MainViewModel viewModel)
    {
        viewModel.OpenLogFolderCommand.Execute(null);
        window.UpdateLayout();
        Pump(window);
    }

    private static void VerifySettingsBanner(Window window, SettingsView view, SettingsViewModel settings, string settingsPath)
    {
        window.UpdateLayout();
        StatusBanner banner = Descendants(view).OfType<StatusBanner>().Single();
        Assert.IsTrue(settings.HasStatusMessage);
        Assert.IsFalse(settings.HasBanner);
        Assert.IsFalse(banner.IsVisible, "A progress message is not worth a banner.");

        // A directory where the file belongs makes the save fail.
        Directory.CreateDirectory(settingsPath);
        Await(window, ((AsyncRelayCommand)settings.SavePreferencesCommand).ExecuteAsync(null));

        Assert.IsTrue(banner.IsVisible);
        Assert.AreEqual(StatusSeverity.Error, banner.Severity);
        Assert.AreEqual(UiStrings.SettingsSaveFailed, banner.Title);
        Capture(window, "settings-failed-save");
    }

    private static void VerifySchedulePage(Window owner, string root)
    {
        ScheduledTaskSnapshot on = new(ScheduledTaskDisplayState.Active, true, true, true, false,
            DateTimeOffset.Now.AddHours(1), DateTimeOffset.Now.AddHours(-23), 0, SchedulingPreset.Daily, new TimeOnly(12, 30));
        ScheduledTaskContract contract = new(
            Path.Combine(root, "CortexCompanion.exe"), Path.Combine(root, "cortex.exe"), Path.Combine(root, "ingestion.toml"),
            Path.Combine(root, "confluence.toml"), Path.Combine(root, "scheduled-runs"), "confluence", "user");
        (string Name, ScheduledTaskSnapshot Snapshot, StatusSeverity Severity)[] states =
        [
            ("off", ScheduledTaskSnapshot.Absent, StatusSeverity.Info),
            ("on", on, StatusSeverity.Success),
            ("failed", on with { LastTaskResult = 1 }, StatusSeverity.Warning),
            ("outdated", on with { DisplayState = ScheduledTaskDisplayState.NeedsReconfiguration }, StatusSeverity.Warning),
        ];
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string language in new[] { "fr", "en" })
            {
                CultureInfo.CurrentUICulture = new CultureInfo(language);
                foreach ((string name, ScheduledTaskSnapshot snapshot, StatusSeverity severity) in states)
                {
                    SchedulingViewModel scheduling = new(new FixedScheduler(snapshot), new RefusingDeletion(),
                        new ScheduledRunPersistence(Path.Combine(root, "scheduled-runs")), contract, []);
                    SchedulingView view = new() { DataContext = scheduling };
                    Window host = new() { Content = view, Owner = owner, ShowInTaskbar = false, Width = 900, Height = 900 };
                    host.SetResourceReference(Control.BackgroundProperty, "BackgroundBrush");
                    host.SetResourceReference(Control.ForegroundProperty, "TextPrimaryBrush");
                    try
                    {
                        host.Show();
                        Await(host, scheduling.InitializeAsync(false, CancellationToken.None));

                        StatusBanner banner = (StatusBanner)view.FindName("ScheduleBanner");
                        Assert.IsTrue(banner.IsVisible);
                        Assert.AreEqual(severity, banner.Severity, $"{language} {name}");
                        Assert.AreEqual(scheduling.BannerTitle, banner.Title);
                        Assert.AreEqual(scheduling.BannerDetail, banner.Detail);
                        Button save = (Button)view.FindName("SaveScheduleButton");
                        Assert.AreEqual(scheduling.PrimaryActionText, save.Content);
                        Assert.AreEqual(save.Content, AutomationProperties.GetName(save));
                        Assert.IsTrue(save.IsEnabled);
                        Button turnOff = (Button)view.FindName("TurnOffScheduleButton");
                        Assert.AreEqual(snapshot.Exists, turnOff.IsVisible, $"{language} {name}");
                        Assert.AreEqual(UiStrings.SchedulingDelete, turnOff.Content);
                        Expander details = (Expander)view.FindName("TaskDetails");
                        Assert.IsFalse(details.IsExpanded);
                        Capture(host, $"schedule-{name}-{language}");
                    }
                    finally
                    {
                        host.Close();
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private sealed class FixedScheduler(ScheduledTaskSnapshot snapshot) : ITaskSchedulerService
    {
        public Task<ScheduledTaskSnapshot> ReadAsync(ScheduledTaskContract? expectedContract, CancellationToken cancellationToken) =>
            Task.FromResult(snapshot);

        public Task CreateOrUpdateAsync(ScheduledTaskRegistration registration, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RefusingDeletion : ISchedulingConfirmationService
    {
        public bool ConfirmDelete() => false;
    }

    /// <summary>Makes awaited work resume on the window's thread, as it does in the running application.</summary>
    private static void OnDispatcherContext(Window window, Action verify)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        try
        {
            verify();
            Pump(window);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static void Pump(Window window) =>
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Keeps the dispatcher running until the work ends, within the runner's own time limit.</summary>
    private static void Await(Window window, Task work)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!work.IsCompleted && DateTimeOffset.UtcNow < deadline)
        {
            Pump(window);
        }

        Assert.IsTrue(work.IsCompleted, "The command did not end in time.");
        work.GetAwaiter().GetResult();
        window.UpdateLayout();
        Pump(window);
    }

    private sealed class RefusingInterruption : IRunInterruptionConfirmationService
    {
        public int Questions { get; private set; }

        public bool ConfirmStop(SyncRunKind runKind) => false;

        public bool ConfirmCloseWhileRunning()
        {
            Questions++;
            return false;
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) { yield return descendant; }
        }
    }

    private static void Capture(Window window, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("CORTEX_VISUAL_ARTIFACTS");
        if (string.IsNullOrEmpty(directory)) { return; }
        Directory.CreateDirectory(directory);
        foreach (double scale in new[] { 1.0, 1.5, 2.0 })
        {
            RenderTargetBitmap bitmap = new((int)(window.ActualWidth * scale),
                (int)(window.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(window);
            PngBitmapEncoder encoder = new();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using FileStream stream = File.Create(Path.Combine(directory, $"{name}-{scale * 100:0}.png"));
            encoder.Save(stream);
        }
    }
}
