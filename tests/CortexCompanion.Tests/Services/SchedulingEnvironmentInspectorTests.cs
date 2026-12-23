// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Services;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class SchedulingEnvironmentInspectorTests
{
    private static readonly string[] ExpectedBlockedNames =
    [
        "CORTEX_CONFLUENCE_FUTURE_SECRET",
        "CORTEX_INGESTION_DATA_ROOT",
    ];

    [TestMethod]
    public void RecognizedAndUnknownPrefixedNamesBlockWithoutExposingValues()
    {
        Dictionary<string, string?> environment = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CORTEX_INGESTION_DATA_ROOT"] = @"C:\sensitive\root",
            ["CORTEX_CONFLUENCE_FUTURE_SECRET"] = "must-not-leak",
            ["CORTEX_CONFLUENCE_EMPTY"] = " ",
            ["UNRELATED"] = "value",
        };

        IReadOnlyList<string> result = SchedulingEnvironmentInspector.GetActiveVariableNames(environment);

        CollectionAssert.AreEqual(ExpectedBlockedNames, result.ToArray());
        Assert.IsFalse(string.Join("|", result).Contains("must-not-leak", StringComparison.Ordinal));
        Assert.IsFalse(string.Join("|", result).Contains("sensitive", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow(@"C:\Docs", @"C:\Docs", null, false)]
    [DataRow("\"c:\\docs\\\"", @"C:\Docs", null, false)]
    [DataRow(@"C:\Docs", null, @"C:\Docs", false)]
    [DataRow(@"C:\Other", @"C:\Docs", null, true)]
    [DataRow(@"C:\Docs", null, null, true)]
    [DataRow(null, @"C:\Docs", null, true)]
    [DataRow(" ", null, null, false)]
    public void AVariableIsRefusedOnlyWhenItDiffersFromTheSavedOne(
        string? process, string? user, string? machine, bool refused)
    {
        Dictionary<string, string?> environment = new(StringComparer.OrdinalIgnoreCase);
        if (process is not null) { environment["CORTEX_KB_PATH"] = process; }

        IReadOnlyList<string> result = SchedulingEnvironmentInspector.GetDifferingVariableNames(
            environment,
            (name, target) => name != "CORTEX_KB_PATH" ? null : target == EnvironmentVariableTarget.User ? user : machine);

        Assert.AreEqual(refused ? "CORTEX_KB_PATH" : string.Empty, string.Join(",", result));
    }

    [TestMethod]
    public void EverySharedVariableIsCompared()
    {
        Dictionary<string, string?> environment = new(StringComparer.OrdinalIgnoreCase)
        {
            ["CORTEX_KB_PATH"] = "a",
            ["CORTEX_WRITE_LOCK_PATH"] = "b",
            ["CORTEX_MAX_MARKDOWN_FILE_SIZE_BYTES"] = "1",
        };

        Assert.HasCount(3, SchedulingEnvironmentInspector.GetDifferingVariableNames(environment, (_, _) => null));
    }
}
