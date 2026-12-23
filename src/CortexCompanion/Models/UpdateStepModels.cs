// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;

namespace CortexCompanion.Models;

/// <summary>Names one of the two steps of a documents update.</summary>
public enum UpdateStepKind
{
    /// <summary>The Confluence pages are downloaded.</summary>
    Download,

    /// <summary>The documents are added to the search.</summary>
    Index,
}

/// <summary>Names how far one step is.</summary>
public enum UpdateStepState
{
    /// <summary>The step has not started.</summary>
    Waiting,

    /// <summary>The step is running.</summary>
    InProgress,

    /// <summary>The step ended well.</summary>
    Done,

    /// <summary>The step failed or could not start.</summary>
    Failed,

    /// <summary>The user stopped the step.</summary>
    Stopped,
}

/// <summary>One step of the update under way, said in words.</summary>
/// <param name="Kind">Which step it is.</param>
/// <param name="State">How far it is.</param>
/// <param name="Number">Its place among the steps, null when it is the only one.</param>
public sealed record UpdateStep(UpdateStepKind Kind, UpdateStepState State, int? Number = null)
{
    /// <summary>Gets the words of the step, numbered when there are two.</summary>
    public string Title
    {
        get
        {
            string words = Kind == UpdateStepKind.Download ? UiStrings.SyncStepDownload : UiStrings.SyncStepIndex;
            return Number is { } number ? UiStrings.FormatSyncStepNumbered(number, words) : words;
        }
    }

    /// <summary>Gets the state in words.</summary>
    public string StateText => State switch
    {
        UpdateStepState.Waiting => UiStrings.SyncStepWaiting,
        UpdateStepState.InProgress => UiStrings.SyncStepInProgress,
        UpdateStepState.Done => UiStrings.SyncStepDone,
        UpdateStepState.Stopped => UiStrings.SyncStepStopped,
        _ => UiStrings.SyncStepFailed,
    };

    /// <summary>Gets whether the progress of the run belongs to this step.</summary>
    public bool IsCurrent => State == UpdateStepState.InProgress;
}
