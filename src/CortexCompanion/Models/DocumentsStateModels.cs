// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Models;

/// <summary>Names the stage reached by the latest documents update.</summary>
public enum UpdateStage
{
    /// <summary>No update to report.</summary>
    None,

    /// <summary>The current state is being read before the update.</summary>
    Checking,

    /// <summary>Confluence pages are being downloaded.</summary>
    Downloading,

    /// <summary>The download could not be started; the documents folder was still updated.</summary>
    DownloadUnavailable,

    /// <summary>The download failed or was not confirmed.</summary>
    DownloadFailed,

    /// <summary>The documents folder is being indexed.</summary>
    Indexing,

    /// <summary>The user stopped the update.</summary>
    Stopped,

    /// <summary>Indexing failed or was not confirmed.</summary>
    IndexFailed,

    /// <summary>The documents are confirmed ready for search.</summary>
    Done,

    /// <summary>Another program holds the update; this one stopped without a failure.</summary>
    OtherUpdateRunning,
}

/// <summary>Names the overall state of the documents, in the order the states take priority.</summary>
public enum DocumentsState
{
    /// <summary>Cortex is still being checked at start-up.</summary>
    Checking,

    /// <summary>Cortex cannot be used.</summary>
    CortexUnavailable,

    /// <summary>No documents folder is saved.</summary>
    NoFolder,

    /// <summary>An update is running.</summary>
    Updating,

    /// <summary>A problem needs the user.</summary>
    NeedsAttention,

    /// <summary>The documents are waiting for an update.</summary>
    UpdateNeeded,

    /// <summary>Cortex cannot confirm that the documents are up to date.</summary>
    Unconfirmed,

    /// <summary>The documents are ready for search.</summary>
    Ready,
}

/// <summary>Compares the current publication with what was last indexed.</summary>
public enum IndexFreshnessState
{
    /// <summary>There is not enough evidence to compare.</summary>
    Unknown,

    /// <summary>The publication is not confirmed as indexed.</summary>
    Pending,

    /// <summary>The publication is indexed.</summary>
    Current,
}

/// <summary>Names the outcome of the latest persisted download attempt.</summary>
public enum SyncHealthState
{
    /// <summary>No attempt was recorded.</summary>
    NeverRun,

    /// <summary>The attempt succeeded.</summary>
    Ok,

    /// <summary>The attempt succeeded only in part.</summary>
    Degraded,

    /// <summary>The attempt failed.</summary>
    Error,

    /// <summary>The attempt was refused because another one was running.</summary>
    Busy,

    /// <summary>The record cannot be read.</summary>
    Unreadable,
}

/// <summary>Names how far the configured Confluence sources are from being searchable.</summary>
public enum SourceReadinessState
{
    /// <summary>Nothing was observed yet.</summary>
    Unknown,

    /// <summary>An update is running.</summary>
    Updating,

    /// <summary>A source needs the user.</summary>
    Attention,

    /// <summary>Saved sources are waiting for an update.</summary>
    Pending,

    /// <summary>The sources are searchable.</summary>
    Available,
}
