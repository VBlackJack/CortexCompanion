// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Reflection;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Guards the single notice shown when an action fails without a message of its own.</summary>
[TestClass]
public sealed class MainViewModelFailureNoticeTests
{
    [TestMethod]
    public async Task AFailedCommandRaisesTheNoticeUntilItIsDismissed()
    {
        using TemporaryDirectory temporary = new();
        Shell shell = new(temporary.Path);
        Assert.IsFalse(shell.Main.HasFailureNotice);

        await FailScheduleCommandAsync(shell.Main.Scheduling, "08:00");

        Assert.AreEqual(UiStrings.UnexpectedFailureNotice, shell.Main.FailureNotice);
        Assert.IsTrue(shell.Main.HasFailureNotice);

        await ExecuteAsync(shell.Main.DismissFailureNoticeCommand);

        Assert.AreEqual(string.Empty, shell.Main.FailureNotice);
        Assert.IsFalse(shell.Main.HasFailureNotice);
    }

    [TestMethod]
    public void EveryChildScreenReachesTheNotice()
    {
        using TemporaryDirectory temporary = new();
        Shell shell = new(temporary.Path);
        MainViewModel main = shell.Main;

        foreach (ViewModelBase child in new ViewModelBase[]
        {
            main, main.Settings, main.History, main.Updates, main.Pages, main.Sync, main.Scheduling, main.Search,
        })
        {
            main.DismissFailureNoticeCommand.Execute(null);

            RaiseFailure(child);

            Assert.IsTrue(main.HasFailureNotice, child.GetType().Name);
        }
    }

    [TestMethod]
    public void AReplacedChildNoLongerRaisesTheNoticeAndItsSuccessorDoes()
    {
        using TemporaryDirectory temporary = new();
        Shell shell = new(temporary.Path);
        ViewModelBase[] replaced =
        [
            shell.Main.Pages, shell.Main.Sync, shell.Main.Scheduling, shell.Main.Search,
        ];

        shell.Coordinator.Replace();

        foreach (ViewModelBase child in replaced)
        {
            RaiseFailure(child);
            Assert.IsFalse(shell.Main.HasFailureNotice, child.GetType().Name);
        }

        RaiseFailure(shell.Main.Pages);
        Assert.IsTrue(shell.Main.HasFailureNotice);
    }

    [TestMethod]
    public void ANavigationClearsTheNotice()
    {
        using TemporaryDirectory temporary = new();
        Shell shell = new(temporary.Path);
        RaiseFailure(shell.Main.Updates);

        shell.Main.NavigateCommand.Execute(NavigationPage.Search);

        Assert.IsFalse(shell.Main.HasFailureNotice);
    }

    [TestMethod]
    public async Task TheLogFolderIsOpenedAndAFailureToOpenItIsReported()
    {
        using TemporaryDirectory temporary = new();
        Shell shell = new(temporary.Path);
        List<string> opened = [];
        shell.Main.LogFolderPath = temporary.Path;
        shell.Main.OpenFolder = opened.Add;

        await ExecuteAsync(shell.Main.OpenLogFolderCommand);

        Assert.AreEqual(temporary.Path, opened.Single());
        Assert.IsFalse(shell.Main.HasFailureNotice);

        shell.Main.OpenFolder = _ => throw new InvalidOperationException("Explorer is unavailable.");
        await ExecuteAsync(shell.Main.OpenLogFolderCommand);

        Assert.IsTrue(shell.Main.HasFailureNotice);
    }

    /// <summary>Makes a real command of the screen fail through its own change notification.</summary>
    private static Task FailScheduleCommandAsync(SchedulingViewModel scheduling, string time)
    {
        scheduling.PropertyChanged += (_, _) => throw new InvalidOperationException("Simulated failure.");
        return ((AsyncRelayCommand<string>)scheduling.SelectStartTimeCommand).ExecuteAsync(time);
    }

    private static void RaiseFailure(ViewModelBase source)
    {
        FieldInfo field = typeof(ViewModelBase).GetField(
            nameof(ViewModelBase.CommandFailed),
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((EventHandler?)field.GetValue(source))?.Invoke(source, EventArgs.Empty);
    }

    private static Task ExecuteAsync(ICommand command) => ((AsyncRelayCommand)command).ExecuteAsync(null);

    private sealed class Shell
    {
        public Shell(string root)
        {
            StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
            CompanionRuntimeFactory factory = new(
                new AppPaths(root),
                new CliHandshakeService(new CliVersionPolicy(), runner),
                runner,
                new FileDialogService());
            Coordinator = new ReplaceableCoordinator(factory);
            CortexConfigClient configClient = new(runner);
            SettingsViewModel settings = new(
                new SettingsStore(Path.Combine(root, "settings.json")),
                new CliPathDiscovery(root, root),
                Coordinator,
                configClient,
                configClient,
                new FileDialogService(),
                new ConfluenceCredentialTargetProvider(),
                new WindowsCredentialManagerStore(),
                new SectionRootConfirmationService());
            Main = new MainViewModel(
                Coordinator,
                settings,
                new HistoryViewModel(new OperationHistoryReader(new AppPaths(root))));
        }

        public ReplaceableCoordinator Coordinator { get; }

        public MainViewModel Main { get; }
    }

    private sealed class ReplaceableCoordinator(CompanionRuntimeFactory factory) : ICompanionRuntimeCoordinator
    {
        public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;

        public CompanionRuntime Current { get; private set; } = factory.CreatePending();

        public void Replace()
        {
            Current = factory.CreatePending() with { Search = new SearchViewModel(null) };
            RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(Current));
        }

        public Task<CompanionRuntime> ApplyAsync(
            AppSettings settings,
            CancellationToken cancellationToken = default) => Task.FromResult(Current);
    }
}
