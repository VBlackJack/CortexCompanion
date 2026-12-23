// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Pins how each typed state is decided and which text it shows.</summary>
[TestClass]
public sealed class DocumentsStateRulesTests
{
    // One row per line of the state table, first match first.
    [TestMethod]
    [DataRow(true, true, false, null, false, false, false, DocumentsState.Checking, nameof(UiStrings.HomeCheckingTitle))]
    [DataRow(false, false, false, null, false, false, false, DocumentsState.CortexUnavailable, nameof(UiStrings.HomeCortexUnavailableTitle))]
    [DataRow(false, true, true, null, false, false, false, DocumentsState.Updating, nameof(UiStrings.HomeUpdatingTitle))]
    [DataRow(false, true, false, CortexIndexState.NoFolder, false, false, false, DocumentsState.NoFolder, nameof(UiStrings.HomeNoFolderTitle))]
    [DataRow(false, true, false, null, true, false, false, DocumentsState.NoFolder, nameof(UiStrings.HomeNoFolderTitle))]
    [DataRow(false, true, false, CortexIndexState.ConfigurationInvalid, false, false, false, DocumentsState.NeedsAttention, nameof(UiStrings.ExperienceAttention))]
    [DataRow(false, true, false, CortexIndexState.FolderMissing, false, false, false, DocumentsState.NeedsAttention, nameof(UiStrings.ExperienceAttention))]
    [DataRow(false, true, false, CortexIndexState.Current, false, true, true, DocumentsState.NeedsAttention, nameof(UiStrings.ExperienceAttention))]
    [DataRow(false, true, false, CortexIndexState.Never, false, false, false, DocumentsState.UpdateNeeded, nameof(UiStrings.HomeUpdateNeededTitle))]
    [DataRow(false, true, false, CortexIndexState.Outdated, false, false, false, DocumentsState.UpdateNeeded, nameof(UiStrings.HomeUpdateNeededTitle))]
    [DataRow(false, true, false, CortexIndexState.RebuildRequired, false, false, false, DocumentsState.UpdateNeeded, nameof(UiStrings.HomeUpdateNeededTitle))]
    [DataRow(false, true, false, CortexIndexState.Current, false, false, true, DocumentsState.UpdateNeeded, nameof(UiStrings.HomeUpdateNeededTitle))]
    [DataRow(false, true, false, CortexIndexState.Unknown, false, false, false, DocumentsState.Unconfirmed, nameof(UiStrings.HomeUnconfirmedTitle))]
    [DataRow(false, true, false, CortexIndexState.Current, false, false, false, DocumentsState.Ready, nameof(UiStrings.HomeReadyTitle))]
    [DataRow(false, true, false, null, false, false, false, DocumentsState.Ready, nameof(UiStrings.HomeReadyTitle))]
    // Priority: an update wins over a missing folder, and a report wins over the saved settings.
    [DataRow(false, true, true, CortexIndexState.NoFolder, true, true, true, DocumentsState.Updating, nameof(UiStrings.HomeUpdatingTitle))]
    [DataRow(false, true, false, CortexIndexState.Current, true, false, false, DocumentsState.Ready, nameof(UiStrings.HomeReadyTitle))]
    public void EachDocumentsStateComesFromItsInputs(
        bool isChecking,
        bool cortexReady,
        bool updating,
        CortexIndexState? reading,
        bool noFolder,
        bool attention,
        bool needsUpdate,
        DocumentsState expected,
        string text)
    {
        DocumentsState state = DocumentsStateRules.Evaluate(
            isChecking, cortexReady, updating, reading, noFolder, attention, needsUpdate);

        Assert.AreEqual(expected, state);
        Assert.AreEqual(Text(text), DocumentsStateRules.Describe(state));
    }

    [TestMethod]
    [DataRow(UpdateStage.Checking, nameof(UiStrings.ExperienceChecking))]
    [DataRow(UpdateStage.Downloading, nameof(UiStrings.FlowCollecting))]
    [DataRow(UpdateStage.DownloadUnavailable, nameof(UiStrings.FlowCollectionUnavailable))]
    [DataRow(UpdateStage.DownloadFailed, nameof(UiStrings.FlowCollectionUnconfirmed))]
    [DataRow(UpdateStage.Indexing, nameof(UiStrings.FlowIndexing))]
    [DataRow(UpdateStage.Stopped, nameof(UiStrings.FlowStopped))]
    [DataRow(UpdateStage.IndexFailed, nameof(UiStrings.FlowIndexUnconfirmed))]
    [DataRow(UpdateStage.Done, nameof(UiStrings.FlowSearchReady))]
    [DataRow(UpdateStage.OtherUpdateRunning, nameof(UiStrings.FlowOtherUpdate))]
    public void EachUpdateStageShowsItsText(UpdateStage stage, string text) =>
        Assert.AreEqual(Text(text), DocumentsStateRules.Describe(stage));

    [TestMethod]
    public void NoStageShowsNothing() =>
        Assert.AreEqual(string.Empty, DocumentsStateRules.Describe(UpdateStage.None));

    [TestMethod]
    [DataRow(SyncHealthState.NeverRun, nameof(UiStrings.SyncNeverRun))]
    [DataRow(SyncHealthState.Ok, nameof(UiStrings.SyncHealthOk))]
    [DataRow(SyncHealthState.Degraded, nameof(UiStrings.SyncHealthDegraded))]
    [DataRow(SyncHealthState.Error, nameof(UiStrings.SyncHealthError))]
    [DataRow(SyncHealthState.Busy, nameof(UiStrings.SyncHealthLockedInformation))]
    [DataRow(SyncHealthState.Unreadable, nameof(UiStrings.SyncHealthUnreadable))]
    public void EachHealthStateShowsItsText(SyncHealthState state, string text) =>
        Assert.AreEqual(Text(text), DocumentsStateRules.Describe(state));

    [TestMethod]
    [DataRow(SourceReadinessState.Unknown, nameof(UiStrings.SourcesUnknown))]
    [DataRow(SourceReadinessState.Updating, nameof(UiStrings.SourcesUpdating))]
    [DataRow(SourceReadinessState.Attention, nameof(UiStrings.SourcesAttention))]
    [DataRow(SourceReadinessState.Pending, nameof(UiStrings.SourcesPending))]
    [DataRow(SourceReadinessState.Available, nameof(UiStrings.SourcesAvailable))]
    public void EachReadinessStateShowsItsText(SourceReadinessState state, string text) =>
        Assert.AreEqual(Text(text), DocumentsStateRules.Describe(state));

    [TestMethod]
    [DataRow(IndexFreshnessState.Unknown, nameof(UiStrings.FreshnessUnknown))]
    [DataRow(IndexFreshnessState.Pending, nameof(UiStrings.FreshnessPending))]
    [DataRow(IndexFreshnessState.Current, nameof(UiStrings.FreshnessCurrent))]
    public void EachFreshnessStateShowsItsText(IndexFreshnessState state, string text) =>
        Assert.AreEqual(Text(text), new IndexFreshness("a", "b", "c", state).Status);

    [TestMethod]
    public void RefusalsAScreenReactsToCarryTheirReason()
    {
        Assert.AreEqual(PageMutationRejectionReason.WholeSpaceCovered,
            new PageMutationRejectedException(UiStrings.PagesRejectWholeSpaceCovered).Reason);
        Assert.AreEqual(PageMutationRejectionReason.PageAlreadyConfigured,
            new PageMutationRejectedException(UiStrings.PagesRejectPageAlreadyConfigured).Reason);
        Assert.AreEqual(PageMutationRejectionReason.Other,
            new PageMutationRejectedException(UiStrings.PagesRejectPageNotConfigured).Reason);
    }

    private static string Text(string name) =>
        (string)typeof(UiStrings).GetProperty(name)!.GetValue(null)!;
}
