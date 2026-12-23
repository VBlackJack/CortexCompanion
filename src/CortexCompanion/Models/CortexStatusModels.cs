// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Models;

/// <summary>Names what came of one `cortex status` call.</summary>
public enum CortexStatusOutcome
{
    /// <summary>A report was read, whatever it says.</summary>
    Available,

    /// <summary>This Cortex has no status command, or answers with another contract.</summary>
    Unsupported,

    /// <summary>The call timed out, could not start or returned a damaged report.</summary>
    Failed,
}

/// <summary>Names the state of the index as Cortex reports it.</summary>
public enum CortexIndexState
{
    /// <summary>Cortex cannot tell, or uses a state this build does not know.</summary>
    Unknown,

    /// <summary>The index is up to date.</summary>
    Current,

    /// <summary>Something changed since the last update.</summary>
    Outdated,

    /// <summary>Nothing was indexed yet.</summary>
    Never,

    /// <summary>The index cannot be updated in place.</summary>
    RebuildRequired,

    /// <summary>No documents folder is configured.</summary>
    NoFolder,

    /// <summary>The configured folder cannot be reached.</summary>
    FolderMissing,

    /// <summary>The settings file is invalid.</summary>
    ConfigurationInvalid,
}

/// <summary>Carries the outcome of one status call and its report, when there is one.</summary>
public sealed record CortexStatusReading(CortexStatusOutcome Outcome, CortexStatusSnapshot? Snapshot);

/// <summary>Projects the status contract of Cortex. Dates are in UTC.</summary>
public sealed record CortexStatusSnapshot(CortexIndexState State)
{
    /// <summary>Gets when Cortex looked.</summary>
    public DateTimeOffset? CheckedAt { get; init; }

    /// <summary>Gets the version of the Cortex that answered.</summary>
    public string? CortexVersion { get; init; }

    /// <summary>Gets the effective documents folder, null when none is configured.</summary>
    public string? KnowledgeBasePath { get; init; }

    /// <summary>Gets whether that folder can be reached.</summary>
    public bool KnowledgeBaseExists { get; init; }

    /// <summary>Gets where the folder comes from: config, environment or none.</summary>
    public string? KnowledgeBaseOrigin { get; init; }

    /// <summary>Gets the indexing mode: whole_folder or sections.</summary>
    public string? KnowledgeBaseMode { get; init; }

    /// <summary>Gets the included sections in sections mode.</summary>
    public IReadOnlyList<string> Sections { get; init; } = [];

    /// <summary>Gets whether an index exists.</summary>
    public bool IndexPresent { get; init; }

    /// <summary>Gets the number of indexed documents, null when the index cannot tell.</summary>
    public int? Documents { get; init; }

    /// <summary>Gets the number of indexed passages.</summary>
    public int? Passages { get; init; }

    /// <summary>Gets the record of the latest update.</summary>
    public CortexStatusLastUpdate? LastUpdate { get; init; }

    /// <summary>Gets the start of the latest usable update.</summary>
    public DateTimeOffset? LastUsableUpdateAt { get; init; }

    /// <summary>Gets whether a program is updating the index right now.</summary>
    public bool UpdateInProgress { get; init; }

    /// <summary>Gets the changes found in the folder.</summary>
    public CortexStatusChanges? Changes { get; init; }

    /// <summary>Gets how many files or folders could not be read.</summary>
    public int UnreadableCount { get; init; }

    /// <summary>Gets a few of the names that could not be read.</summary>
    public IReadOnlyList<string> UnreadableSamples { get; init; } = [];

    /// <summary>Gets the configured sections whose folder is missing.</summary>
    public IReadOnlyList<string> MissingSections { get; init; } = [];

    /// <summary>Gets whether the settings changed since the last update.</summary>
    public bool ConfigurationChanged { get; init; }

    /// <summary>Gets whether the index must be rebuilt.</summary>
    public bool RebuildRequired { get; init; }

    /// <summary>Gets why the index must be rebuilt.</summary>
    public IReadOnlyList<string> RebuildReasons { get; init; } = [];

    /// <summary>Gets how many documents a rebuild would index.</summary>
    public int RebuildDocuments { get; init; }

    /// <summary>Gets the state of the collected Confluence pages.</summary>
    public CortexStatusConfluence? Confluence { get; init; }

    /// <summary>Gets the fingerprint of the settings a shared service would need.</summary>
    public string? ServiceConfiguration { get; init; }

    /// <summary>Gets the notices, unknown codes included.</summary>
    public IReadOnlyList<CortexStatusNotice> Notices { get; init; } = [];
}

/// <summary>Describes the latest recorded update.</summary>
public sealed record CortexStatusLastUpdate(
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? Result,
    string? Section,
    string? Recommendation);

/// <summary>Counts what differs between the folder and the index.</summary>
public sealed record CortexStatusChanges(
    bool Complete,
    int Added,
    int Modified,
    int Removed,
    IReadOnlyList<string> Samples);

/// <summary>Compares the collected Confluence pages with the indexed ones.</summary>
public sealed record CortexStatusConfluence(string? Published, string? Indexed, bool Pending);

/// <summary>Carries one notice; readers ignore the codes they do not know.</summary>
public sealed record CortexStatusNotice(string Code, string? Detail);
