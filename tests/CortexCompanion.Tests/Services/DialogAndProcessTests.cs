// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

/// <summary>Guards the frame of the dialogs, the programs opened and the end of a worker.</summary>
[TestClass]
[DoNotParallelize]
public sealed class DialogAndProcessTests
{
    [TestMethod]
    [DataRow(AppConstants.ThemeLight, false)]
    [DataRow(AppConstants.ThemeDark, true)]
    public void ADialogAsksForTheTitleBarOfTheThemeShown(string theme, bool dark)
    {
        Action<Window, bool> painter = ThemeService.TitleBarPainter;
        List<bool> asked = [];
        ThemeService.TitleBarPainter = (_, useDark) => asked.Add(useDark);
        try
        {
            RunOnStaThread(() =>
            {
                ThemeService.ApplyTheme(null, theme);
                ThemeService.ApplyTitleBar(new Window());
            });

            CollectionAssert.AreEqual(new[] { dark }, asked);
        }
        finally
        {
            ThemeService.TitleBarPainter = painter;
            ThemeService.ApplyTheme(null, null);
        }
    }

    [TestMethod]
    [DataRow("ConfirmationDialog", false)]
    [DataRow("ScopeSelectionDialog", false)]
    [DataRow("SourceChangeReviewDialog", true)]
    [DataRow("SourceMergeReviewDialog", true)]
    [DataRow("SourceSelectionDialog", true)]
    public void EveryDialogAsksForItsTitleBarAndTheTallOnesFitTheScreen(string dialog, bool tall)
    {
        string source = ReadSource("Views", dialog + ".xaml.cs");

        StringAssert.Contains(source, "ThemeService.ApplyTitleBar(this)");

        // Before the window has a handle: in the constructor, right after its content.
        Assert.AreEqual(
            tall,
            Regex.IsMatch(source, @"InitializeComponent\(\);\s+DialogSizing\.LimitToWorkArea\(this\);"));
    }

    [TestMethod]
    public void ADialogIsNeverTallerThanTheWorkArea()
    {
        Func<double> reader = DialogSizing.WorkAreaHeightReader;
        DialogSizing.WorkAreaHeightReader = () => 600;
        try
        {
            double actual = 0;
            RunOnStaThread(() =>
            {
                Window window = new() { Height = 760 };
                DialogSizing.LimitToWorkArea(window);
                actual = window.MaxHeight;
            });

            Assert.AreEqual(600, actual);
        }
        finally
        {
            DialogSizing.WorkAreaHeightReader = reader;
        }
    }

    [TestMethod]
    public void AnOpenedProgramStartsInTheUserProfile()
    {
        ProcessStartInfo startInfo = ShellLauncher.CreateStartInfo("explorer.exe");

        Assert.IsTrue(startInfo.UseShellExecute);
        Assert.AreEqual(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), startInfo.WorkingDirectory);
    }

    [TestMethod]
    public void OnlyTheSharedHelperStartsProgramsThroughTheShell()
    {
        string root = Path.Combine(FindRepositoryRoot(), "src", "CortexCompanion");
        string[] offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => Regex.IsMatch(File.ReadAllText(path), @"UseShellExecute\s*=\s*true"))
            .Select(path => Path.GetFileName(path)!)
            .ToArray();

        Assert.AreEqual("ShellLauncher.cs", string.Join(", ", offenders));
    }

    [TestMethod]
    public async Task AWorkerEndedBeforeItsWorkIsDoneReadsAsStopped()
    {
        using TemporaryDirectory temporary = new();
        string runDirectory = Directory.CreateDirectory(Path.Combine(temporary.Path, "run")).FullName;
        WorkerModeExit exit = new();
        exit.Begin(runDirectory);

        Assert.AreEqual(3, exit.Resolve(0));

        SyncWorkerResult? result = await SyncRunPersistence.ReadJsonAsync<SyncWorkerResult>(
            Path.Combine(runDirectory, "result.json"),
            CancellationToken.None);
        Assert.IsTrue(result?.Cancelled);
    }

    [TestMethod]
    public void AWorkerThatReturnedKeepsItsOwnExitCode()
    {
        using TemporaryDirectory temporary = new();
        WorkerModeExit exit = new();
        Assert.AreEqual(0, exit.Resolve(0), "The window is not a worker.");
        exit.Begin(temporary.Path);
        exit.Complete();

        Assert.AreEqual(0, exit.Resolve(0));
        Assert.AreEqual(1, exit.Resolve(1));
        Assert.IsFalse(File.Exists(Path.Combine(temporary.Path, "result.json")));
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(30)), "The interface thread did not finish.");
        if (failure is not null)
        {
            Assert.Fail(failure.ToString());
        }
    }

    private static string ReadSource(string folder, string file) =>
        File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "CortexCompanion", folder, file));

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CortexCompanion.sln")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
    }
}
