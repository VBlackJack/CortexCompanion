// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CortexCompanion.Tests.Localization;

/// <summary>
/// Keeps the user documentation on the interface as it is: in the READMEs and the validation
/// guides, bold marks a label of the interface and nothing else.
/// </summary>
[TestClass]
public sealed class DocumentationLabelGuardTests
{
    private const int MinimumReadmeLabels = 30;
    private const int DeepestHeadingLevel = 6;

    private static readonly Regex CodePattern =
        new("```.*?```|`[^`\r\n]*`", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex LabelPattern =
        new(@"\*\*(.+?)\*\*", RegexOptions.CultureInvariant);

    private static readonly Regex HeadingPattern =
        new("^(#+) ", RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>Ensures every label presented by a document exists in the resources of its language.</summary>
    [TestMethod]
    [DataRow("README.md", "UiStrings.resx")]
    [DataRow("README.fr.md", "UiStrings.fr.resx")]
    [DataRow("docs/validation.md", "UiStrings.resx")]
    [DataRow("docs/validation.fr.md", "UiStrings.fr.resx")]
    public void EveryDocumentedLabelExistsInTheInterface(string document, string resources)
    {
        HashSet<string> texts = XDocument
            .Load(Path.Combine(FindRepositoryRoot(), "src", "CortexCompanion", "Localization", resources))
            .Descendants("data")
            .Select(element => element.Element("value")?.Value ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        string[] labels = Labels(document);
        string[] unknown = labels.Where(label => !texts.Contains(label)).Distinct().ToArray();

        Assert.IsNotEmpty(labels, $"No label found in {document}.");
        Assert.IsEmpty(
            unknown,
            $"{document} presents labels that {resources} does not hold: " + string.Join(" | ", unknown));
    }

    /// <summary>Proves the label search reads both READMEs, so that the guard above has a subject.</summary>
    [TestMethod]
    [DataRow("README.md")]
    [DataRow("README.fr.md")]
    public void TheLabelSearchFindsTheReadmeLabels(string document)
    {
        int count = Labels(document).Length;

        Assert.IsGreaterThan(MinimumReadmeLabels, count, $"Only {count} labels found in {document}.");
    }

    /// <summary>Ensures the two READMEs keep the same structure.</summary>
    [TestMethod]
    public void BothReadmesHaveTheSameHeadings()
    {
        CollectionAssert.AreEqual(
            HeadingCounts("README.md"),
            HeadingCounts("README.fr.md"),
            "The READMEs differ in their number of headings at some level.");
    }

    private static int[] HeadingCounts(string document)
    {
        int[] counts = new int[DeepestHeadingLevel];
        foreach (Match match in HeadingPattern.Matches(Prose(document)))
        {
            counts[match.Groups[1].Length - 1]++;
        }

        return counts;
    }

    private static string[] Labels(string document) =>
        LabelPattern.Matches(Prose(document)).Select(match => match.Groups[1].Value).ToArray();

    // Code is not interface text: a shell variable or a pattern must not be read as a label.
    private static string Prose(string document) =>
        CodePattern.Replace(File.ReadAllText(Path.Combine(FindRepositoryRoot(), document)), string.Empty);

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
