// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Tests.Localization;

/// <summary>Guards every tracked text file against banned typographic substitutes.</summary>
[TestClass]
public sealed class RepositoryTypographyGuardTests
{
    private static readonly HashSet<string> ScannedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md",
        ".cs",
        ".xaml",
        ".resx",
        ".yml",
        ".yaml",
        ".ps1",
        ".props",
        ".json",
    };

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git",
        ".vs",
        "artifacts",
        "bin",
        "local",
        "obj",
    };

    // Exact banned set matching the repository typography policy (same 20 code points as Cortex):
    // dashes, Unicode hyphens, minus sign, curly/low quotes, guillemets, ellipsis, non-breaking /
    // zero-width spaces, BOM, and oe/ae ligatures. Accented letters stay allowed.
    private static readonly char[] BannedCharacters =
    [
        '\u00A0',
        '\u00AB',
        '\u00BB',
        '\u00C6',
        '\u00E6',
        '\u0152',
        '\u0153',
        '\u200B',
        '\u2010',
        '\u2011',
        '\u2013',
        '\u2014',
        '\u2018',
        '\u2019',
        '\u201C',
        '\u201D',
        '\u201E',
        '\u2026',
        '\u202F',
        '\u2212',
        '\uFEFF',
    ];

    /// <summary>Proves recursive traversal reaches documentation, source, tests, and workflows.</summary>
    [TestMethod]
    public void TypographyGuardReachesAllTrackedSubdirectories()
    {
        string root = FindRepositoryRoot();
        string[] relatives = ScannedFiles(root)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .ToArray();

        Assert.IsTrue(relatives.Any(path => path.StartsWith("docs/", StringComparison.Ordinal)), "Did not reach docs/.");
        Assert.IsTrue(relatives.Any(path => path.StartsWith("src/CortexCompanion/Views/", StringComparison.Ordinal)), "Did not reach src/CortexCompanion/Views/.");
        Assert.IsTrue(relatives.Any(path => path.StartsWith("tests/CortexCompanion.Tests/", StringComparison.Ordinal)), "Did not reach tests/CortexCompanion.Tests/.");
        Assert.IsTrue(relatives.Any(path => path.StartsWith(".github/workflows/", StringComparison.Ordinal)), "Did not reach .github/workflows/.");
    }

    /// <summary>Ensures no scanned repository file contains a banned typographic substitute.</summary>
    [TestMethod]
    public void RepositoryFilesContainNoBannedTypographicSubstitutes()
    {
        string root = FindRepositoryRoot();
        List<string> offences = [];

        foreach (string filePath in ScannedFiles(root))
        {
            string relative = Path.GetRelativePath(root, filePath).Replace('\\', '/');
            string[] lines = File.ReadAllLines(filePath);
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                string line = lines[lineIndex];
                for (int charIndex = 0; charIndex < line.Length; charIndex++)
                {
                    char ch = line[charIndex];
                    if (Array.IndexOf(BannedCharacters, ch) >= 0)
                    {
                        offences.Add($"{relative}:{lineIndex + 1}: U+{(int)ch:X4}");
                    }
                }
            }
        }

        Assert.IsEmpty(
            offences,
            "Banned typographic substitutes found:\n" + string.Join("\n", offences));
    }

    private static IEnumerable<string> ScannedFiles(string root)
    {
        Stack<string> pending = new();
        pending.Push(root);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            foreach (string directory in Directory.EnumerateDirectories(current))
            {
                string name = Path.GetFileName(directory);
                if (!ExcludedDirectories.Contains(name))
                {
                    pending.Push(directory);
                }
            }

            foreach (string filePath in Directory.EnumerateFiles(current))
            {
                if (ScannedExtensions.Contains(Path.GetExtension(filePath)))
                {
                    yield return filePath;
                }
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CortexCompanion.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root containing CortexCompanion.sln was not found.");
    }
}
