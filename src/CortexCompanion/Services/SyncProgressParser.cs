// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace CortexCompanion.Services;

/// <summary>Extracts only the latest stable Cortex progress record from stderr.</summary>
public static class SyncProgressParser
{
    /// <summary>Gets the marker every machine progress record carries on standard error.</summary>
    public const string Prefix = "CORTEX_PROGRESS ";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    /// <summary>Parses one stderr line into a validated progress record, or returns null.</summary>
    public static SyncProgressRecord? TryParseLine(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        string trimmed = line.TrimEnd('\r');
        if (!trimmed.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            SyncProgressRecord? progress = JsonSerializer.Deserialize<SyncProgressRecord>(
                trimmed[Prefix.Length..],
                JsonOptions);
            if (progress is not null &&
                progress.ContractVersion == 1 &&
                progress.Phase is "enumeration" or "staging" or "conversion" or "publication"
                    or "indexation" &&
                progress.Current >= 0 &&
                progress.Total >= 0 &&
                progress.Current <= progress.Total)
            {
                return progress;
            }
        }
        catch (JsonException)
        {
            // A concurrently written partial line is ignored until the next poll.
        }

        return null;
    }

    /// <summary>Returns the latest complete and validated progress record.</summary>
    public static SyncProgressRecord? ReadLatest(string standardError)
    {
        ArgumentNullException.ThrowIfNull(standardError);
        string[] lines = standardError.Split('\n');
        for (int index = lines.Length - 1; index >= 0; index--)
        {
            SyncProgressRecord? progress = TryParseLine(lines[index]);
            if (progress is not null)
            {
                return progress;
            }
        }

        return null;
    }
}

/// <summary>Represents one strict Cortex progress record.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SyncProgressRecord
{
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    [JsonPropertyName("phase")]
    public required string Phase { get; init; }

    [JsonPropertyName("current")]
    public required int Current { get; init; }

    [JsonPropertyName("total")]
    public required int Total { get; init; }
}
