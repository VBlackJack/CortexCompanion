// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Decides the documents state and gives every typed state its displayed text.</summary>
public static class DocumentsStateRules
{
    /// <summary>Returns the state of the documents, the first matching condition taking priority.</summary>
    /// <param name="isChecking">Nothing is known yet and the first read is running.</param>
    /// <param name="isCortexReady">Cortex is present and accepted.</param>
    /// <param name="isUpdating">An update runs here or elsewhere.</param>
    /// <param name="reading">The state Cortex reports, or null when it gives none.</param>
    /// <param name="hasNoFolder">The saved settings have no folder; only used without a reading.</param>
    /// <param name="requiresAttention">A problem seen by Companion needs the user.</param>
    /// <param name="needsUpdate">Companion knows of work that waits for an update.</param>
    public static DocumentsState Evaluate(
        bool isChecking,
        bool isCortexReady,
        bool isUpdating,
        CortexIndexState? reading,
        bool hasNoFolder,
        bool requiresAttention,
        bool needsUpdate) =>
        isChecking ? DocumentsState.Checking :
        !isCortexReady ? DocumentsState.CortexUnavailable :
        isUpdating ? DocumentsState.Updating :
        reading == CortexIndexState.NoFolder || reading is null && hasNoFolder ? DocumentsState.NoFolder :
        reading is CortexIndexState.ConfigurationInvalid or CortexIndexState.FolderMissing || requiresAttention
            ? DocumentsState.NeedsAttention :
        reading is CortexIndexState.Never or CortexIndexState.Outdated or CortexIndexState.RebuildRequired || needsUpdate
            ? DocumentsState.UpdateNeeded :
        reading == CortexIndexState.Unknown ? DocumentsState.Unconfirmed : DocumentsState.Ready;

    /// <summary>Gets the text shown for a documents state.</summary>
    public static string Describe(DocumentsState state) => state switch
    {
        DocumentsState.Checking => UiStrings.HomeCheckingTitle,
        DocumentsState.CortexUnavailable => UiStrings.HomeCortexUnavailableTitle,
        DocumentsState.NeedsAttention => UiStrings.ExperienceAttention,
        DocumentsState.NoFolder => UiStrings.HomeNoFolderTitle,
        DocumentsState.Updating => UiStrings.HomeUpdatingTitle,
        DocumentsState.UpdateNeeded => UiStrings.HomeUpdateNeededTitle,
        DocumentsState.Unconfirmed => UiStrings.HomeUnconfirmedTitle,
        DocumentsState.Ready => UiStrings.HomeReadyTitle,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    /// <summary>Gets the text shown for an update stage, empty when there is nothing to report.</summary>
    public static string Describe(UpdateStage stage) => stage switch
    {
        UpdateStage.None => string.Empty,
        UpdateStage.Checking => UiStrings.ExperienceChecking,
        UpdateStage.Downloading => UiStrings.FlowCollecting,
        UpdateStage.DownloadUnavailable => UiStrings.FlowCollectionUnavailable,
        UpdateStage.DownloadFailed => UiStrings.FlowCollectionUnconfirmed,
        UpdateStage.Indexing => UiStrings.FlowIndexing,
        UpdateStage.Stopped => UiStrings.FlowStopped,
        UpdateStage.IndexFailed => UiStrings.FlowIndexUnconfirmed,
        UpdateStage.Done => UiStrings.FlowSearchReady,
        UpdateStage.OtherUpdateRunning => UiStrings.FlowOtherUpdate,
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, null),
    };

    /// <summary>Gets the text shown for the latest download attempt.</summary>
    public static string Describe(SyncHealthState state) => state switch
    {
        SyncHealthState.NeverRun => UiStrings.SyncNeverRun,
        SyncHealthState.Ok => UiStrings.SyncHealthOk,
        SyncHealthState.Degraded => UiStrings.SyncHealthDegraded,
        SyncHealthState.Error => UiStrings.SyncHealthError,
        SyncHealthState.Busy => UiStrings.SyncHealthLockedInformation,
        SyncHealthState.Unreadable => UiStrings.SyncHealthUnreadable,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };

    /// <summary>Gets the text shown for the readiness of the Confluence sources.</summary>
    public static string Describe(SourceReadinessState state) => state switch
    {
        SourceReadinessState.Unknown => UiStrings.SourcesUnknown,
        SourceReadinessState.Updating => UiStrings.SourcesUpdating,
        SourceReadinessState.Attention => UiStrings.SourcesAttention,
        SourceReadinessState.Pending => UiStrings.SourcesPending,
        SourceReadinessState.Available => UiStrings.SourcesAvailable,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
