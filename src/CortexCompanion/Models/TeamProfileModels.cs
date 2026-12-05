// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace CortexCompanion.Models;

/// <summary>Represents the strict `cortex profile validate --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileValidateContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets whether the profile passed strict schema validation.</summary>
    [JsonPropertyName("valid")]
    public required bool IsValid { get; init; }

    /// <summary>Gets the evaluated profile file path.</summary>
    [JsonPropertyName("path")]
    public required string Path { get; init; }

    /// <summary>Gets the optional human-readable profile name.</summary>
    [JsonPropertyName("name")]
    public required string? Name { get; init; }

    /// <summary>Gets the count of included sections declared in the profile.</summary>
    [JsonPropertyName("sections_count")]
    public required int SectionsCount { get; init; }

    /// <summary>Gets the count of Confluence spaces declared in the profile.</summary>
    [JsonPropertyName("confluence_spaces_count")]
    public required int ConfluenceSpacesCount { get; init; }

    /// <summary>Gets validation errors when invalid.</summary>
    [JsonPropertyName("errors")]
    public required IReadOnlyList<string> Errors { get; init; }
}

/// <summary>Represents the strict `cortex profile export --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileExportContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the written file path, or null when exported inline.</summary>
    [JsonPropertyName("output_path")]
    public required string? OutputPath { get; init; }

    /// <summary>Gets the inline TOML payload when no output path was passed.</summary>
    [JsonPropertyName("toml")]
    public required string? Toml { get; init; }

    /// <summary>Gets the optional profile name.</summary>
    [JsonPropertyName("name")]
    public required string? Name { get; init; }

    /// <summary>Gets whether Confluence space settings were exported.</summary>
    [JsonPropertyName("included_confluence")]
    public required bool IncludedConfluence { get; init; }

    /// <summary>Gets non-fatal export warnings (omitted machine mounts or expiry dates).</summary>
    [JsonPropertyName("warnings")]
    public required IReadOnlyList<string> Warnings { get; init; }
}

/// <summary>Represents the strict `cortex profile apply --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileApplyContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets whether the invocation ran in preview (`--dry-run`) mode.</summary>
    [JsonPropertyName("dry_run")]
    public required bool DryRun { get; init; }

    /// <summary>Gets the applied or previewed profile path.</summary>
    [JsonPropertyName("profile_path")]
    public required string ProfilePath { get; init; }

    /// <summary>Gets the optional profile name.</summary>
    [JsonPropertyName("profile_name")]
    public required string? ProfileName { get; init; }

    /// <summary>Gets whether user configuration changes.</summary>
    [JsonPropertyName("config_changed")]
    public required bool ConfigChanged { get; init; }

    /// <summary>Gets whether Confluence configuration changes.</summary>
    [JsonPropertyName("confluence_changed")]
    public required bool ConfluenceChanged { get; init; }

    /// <summary>Gets the count of Confluence spaces added.</summary>
    [JsonPropertyName("spaces_added")]
    public required int SpacesAdded { get; init; }

    /// <summary>Gets the count of existing Confluence spaces updated.</summary>
    [JsonPropertyName("spaces_updated")]
    public required int SpacesUpdated { get; init; }

    /// <summary>Gets the count of untouched Confluence spaces preserved.</summary>
    [JsonPropertyName("spaces_preserved")]
    public required int SpacesPreserved { get; init; }

    /// <summary>Gets whether running MCP clients should restart to apply server changes.</summary>
    [JsonPropertyName("restart_required")]
    public required bool RestartRequired { get; init; }

    /// <summary>Gets whether local reindexing should run to reflect section or filter changes.</summary>
    [JsonPropertyName("reindex_required")]
    public required bool ReindexRequired { get; init; }

    /// <summary>Gets next-step guidance returned by Cortex.</summary>
    [JsonPropertyName("next_steps")]
    public required IReadOnlyList<string> NextSteps { get; init; }

    /// <summary>Gets the Confluence connection fields the profile changes, present only when requested.</summary>
    [JsonPropertyName("connection_changes")]
    public ProfileConnectionChangesContract? ConnectionChanges { get; init; }
}

/// <summary>Represents the strict `connection_changes` object of `cortex profile apply --json`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileConnectionChangesContract
{
    /// <summary>Gets the Confluence base URL change, or null when it is unchanged or not set by the profile.</summary>
    [JsonPropertyName("base_url")]
    public required ProfileConnectionChangeContract? BaseUrl { get; init; }

    /// <summary>Gets the credential target change, or null when it is unchanged or not set by the profile.</summary>
    [JsonPropertyName("credential_target")]
    public required ProfileConnectionChangeContract? CredentialTarget { get; init; }
}

/// <summary>Represents one strict old and new value pair inside `connection_changes`.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ProfileConnectionChangeContract
{
    /// <summary>Gets the stored value before the profile applies, or null when none was stored.</summary>
    [JsonPropertyName("old")]
    public required string? Old { get; init; }

    /// <summary>Gets the value the profile would store.</summary>
    [JsonPropertyName("new")]
    public required string New { get; init; }
}

/// <summary>Represents the domain projection of `cortex profile validate --json`.</summary>
public sealed record TeamProfileValidationResult(
    bool IsValid,
    string Path,
    string? Name,
    int SectionsCount,
    int ConfluenceSpacesCount,
    IReadOnlyList<string> Errors);

/// <summary>Represents the domain projection of `cortex profile export --output ... --json`.</summary>
public sealed record TeamProfileExportResult(
    string? OutputPath,
    string? Name,
    bool IncludedConfluence,
    IReadOnlyList<string> Warnings);

/// <summary>Represents one Confluence connection field a profile would change.</summary>
public sealed record TeamProfileConnectionChange(string? Old, string New);

/// <summary>Represents the Confluence connection fields a profile would change; null means unchanged.</summary>
public sealed record TeamProfileConnectionChanges(
    TeamProfileConnectionChange? BaseUrl,
    TeamProfileConnectionChange? CredentialTarget)
{
    /// <summary>Gets whether at least one connection field changes.</summary>
    public bool HasChanges => BaseUrl is not null || CredentialTarget is not null;
}

/// <summary>Represents the domain projection of `cortex profile apply ... --json`.</summary>
public sealed record TeamProfileApplyResult(
    bool DryRun,
    string ProfilePath,
    string? ProfileName,
    bool ConfigChanged,
    bool ConfluenceChanged,
    int SpacesAdded,
    int SpacesUpdated,
    int SpacesPreserved,
    bool RestartRequired,
    bool ReindexRequired,
    IReadOnlyList<string> NextSteps,
    TeamProfileConnectionChanges? ConnectionChanges = null)
{
    /// <summary>Gets whether the profile changes the Confluence server or the credential entry used to reach it.</summary>
    public bool ChangesConnection => ConnectionChanges?.HasChanges == true;
}
