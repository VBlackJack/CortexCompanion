// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.RegularExpressions;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Guards that no view model command can fail without saying so.</summary>
[TestClass]
public sealed class CommandFailureContractTests
{
    private const string FactoryFile = "ViewModelBase.cs";
    private const string CommandType = @"AsyncRelayCommand(?:<[^<>]+>)?";

    /// <summary>View models whose commands are converted by a separate change.</summary>
    private static readonly string[] FilesConvertedLater = ["MainViewModel.Overview.cs", "SyncViewModel.cs"];

    [TestMethod]
    public void EveryCommandHasAFailureMessage()
    {
        Assert.AreEqual("MainViewModel.Overview.cs,SyncViewModel.cs", string.Join(',', FilesConvertedLater));
        string[] paths = Directory.GetFiles(
            Path.Combine(FindRepositoryRoot(), "src", "CortexCompanion", "ViewModels"),
            "*.cs",
            SearchOption.AllDirectories);
        CollectionAssert.IsSubsetOf(
            FilesConvertedLater.Append(FactoryFile).ToArray(),
            paths.Select(path => Path.GetFileName(path)).ToArray());

        List<string> silent = [];
        int handledConstructions = 0;
        foreach (string path in paths)
        {
            string fileName = Path.GetFileName(path);
            if (fileName == FactoryFile || FilesConvertedLater.Contains(fileName))
            {
                continue;
            }

            string source = File.ReadAllText(path);
            foreach (string? name in ConstructedCommands(source))
            {
                if (name is not null && Regex.IsMatch(source, $@"\b{name}\.ExecutionFailed\s*\+="))
                {
                    handledConstructions++;
                    continue;
                }

                silent.Add($"{fileName}: {name ?? "(unnamed command)"}");
            }
        }

        Assert.IsGreaterThan(0, handledConstructions, "The scan no longer recognizes any command.");
        Assert.IsEmpty(silent, "Commands without a failure message: " + string.Join(", ", silent));
    }

    /// <summary>Lists the variable receiving each directly built command, or null when there is none.</summary>
    private static IEnumerable<string?> ConstructedCommands(string source)
    {
        foreach (Match match in Regex.Matches(source, $@"(?:(\w+)\s*=\s*)?new\s+{CommandType}\s*\("))
        {
            yield return match.Groups[1].Success ? match.Groups[1].Value : null;
        }

        // Target-typed forms: a declared local or field, built with a bare "new(".
        foreach (Match match in Regex.Matches(source, $@"{CommandType}\??\s+(\w+)\s*=\s*new\s*\("))
        {
            yield return match.Groups[1].Value;
        }

        foreach (Match field in Regex.Matches(source, $@"{CommandType}\??\s+(_\w+)\s*;"))
        {
            string name = field.Groups[1].Value;
            if (Regex.IsMatch(source, $@"\b{name}\s*=\s*new\s*\("))
            {
                yield return name;
            }
        }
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
