// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.RegularExpressions;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Guards that no view model or service takes a decision by reading back a displayed text.</summary>
[TestClass]
public sealed class DisplayedTextComparisonTests
{
    private const int MinimumScannedFiles = 15;

    // Still reads back two refusal texts; it belongs to the sources page, which is being reworked apart.
    private static readonly string[] NotYetTyped = ["PagesMutationService.cs"];

    private const string Comparison =
        @"(==|!=|\bis\b|\bor\b|\bcase\b|Equals\()\s*UiStrings\.|UiStrings\.\w+\s*(==|!=)";

    [TestMethod]
    [DataRow("ViewModels")]
    [DataRow("Services")]
    public void NoViewModelOrServiceComparesADisplayedText(string folder)
    {
        string root = Path.Combine(FindRepositoryRoot(), "src", "CortexCompanion", folder);
        string[] paths = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
        Assert.IsGreaterThan(MinimumScannedFiles, paths.Length, "The scan no longer reaches the files.");
        if (Directory.GetDirectories(root).Length > 0)
        {
            Assert.IsTrue(paths.Any(path => Path.GetDirectoryName(path) != root), "The scan skips the subfolders.");
        }

        List<string> found = [];
        foreach (string path in paths.Where(path => !NotYetTyped.Contains(Path.GetFileName(path))))
        {
            foreach (Match match in Regex.Matches(File.ReadAllText(path), Comparison))
            {
                found.Add($"{Path.GetFileName(path)}: {match.Value}");
            }
        }

        Assert.IsEmpty(found, "Decide on a typed state instead: " + string.Join(", ", found));
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root could not be located.");
    }
}
