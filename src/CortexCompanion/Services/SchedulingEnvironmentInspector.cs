// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Services;

/// <summary>Detects every active Cortex ingestion or Confluence environment name without reading it into the UI.</summary>
public static class SchedulingEnvironmentInspector
{
    private static readonly string[] BlockedPrefixes =
    [
        "CORTEX_INGESTION_",
        "CORTEX_CONFLUENCE_",
    ];

    /// <summary>Returns sorted active names across both prefixes, including unknown future names.</summary>
    public static IReadOnlyList<string> GetActiveVariableNames(
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        IReadOnlyDictionary<string, string?> values = environment ?? ReadEnvironment();
        return values
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value) &&
                           BlockedPrefixes.Any(prefix => pair.Key.StartsWith(
                               prefix,
                               StringComparison.OrdinalIgnoreCase)))
            .Select(pair => pair.Key)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // These change what the documents step reads or writes. A value saved in Windows reaches the task.
    private static readonly string[] SharedPathNames = ["CORTEX_KB_PATH", "CORTEX_WRITE_LOCK_PATH"];
    private static readonly string[] SharedValueNames = ["CORTEX_MAX_MARKDOWN_FILE_SIZE_BYTES"];

    /// <summary>Returns the names whose value in this window is not the one saved in Windows.</summary>
    /// <param name="environment">The variables of this process; read from Windows by default.</param>
    /// <param name="savedValue">Reads a value saved in Windows; the registry by default.</param>
    public static IReadOnlyList<string> GetDifferingVariableNames(
        IReadOnlyDictionary<string, string?>? environment = null,
        Func<string, EnvironmentVariableTarget, string?>? savedValue = null)
    {
        IReadOnlyDictionary<string, string?> values = environment ?? ReadEnvironment();
        Func<string, EnvironmentVariableTarget, string?> saved = savedValue ?? Environment.GetEnvironmentVariable;
        return SharedPathNames.Concat(SharedValueNames)
            .Where(name =>
            {
                bool isPath = SharedPathNames.Contains(name);
                string? current = Normalize(values.GetValueOrDefault(name), isPath);
                string? kept = Normalize(saved(name, EnvironmentVariableTarget.User), isPath) ??
                               Normalize(saved(name, EnvironmentVariableTarget.Machine), isPath);
                return !string.Equals(
                    current,
                    kept,
                    isPath ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
            })
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    // Blank counts as absent; two writings of one path are one value.
    private static string? Normalize(string? value, bool isPath)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return isPath ? Path.TrimEndingDirectorySeparator(trimmed.Trim('"')) : trimmed;
    }

    private static Dictionary<string, string?> ReadEnvironment()
    {
        Dictionary<string, string?> values = new(StringComparer.OrdinalIgnoreCase);
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            values[(string)entry.Key] = entry.Value?.ToString();
        }

        return values;
    }
}
