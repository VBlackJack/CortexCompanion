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
    [TestMethod]
    [DataRow(false, true, true, true, true, true, DocumentsState.Checking, nameof(UiStrings.ExperienceInitializing))]
    [DataRow(false, false, true, true, true, true, DocumentsState.CortexUnavailable, nameof(UiStrings.ExperienceAttention))]
    [DataRow(true, false, false, true, true, true, DocumentsState.NoFolder, nameof(UiStrings.ExperienceSetup))]
    [DataRow(true, false, true, true, true, true, DocumentsState.Updating, nameof(UiStrings.ExperienceWorking))]
    [DataRow(true, false, true, false, true, true, DocumentsState.NeedsAttention, nameof(UiStrings.ExperienceAttention))]
    [DataRow(true, false, true, false, false, true, DocumentsState.UpdateNeeded, nameof(UiStrings.ExperiencePending))]
    [DataRow(true, false, true, false, false, false, DocumentsState.Ready, nameof(UiStrings.ExperienceReady))]
    public void EachDocumentsStateComesFromItsInputs(
        bool cortexReady,
        bool initializing,
        bool folder,
        bool updating,
        bool attention,
        bool needsUpdate,
        DocumentsState expected,
        string text)
    {
        DocumentsState state = DocumentsStateRules.Evaluate(
            cortexReady, initializing, folder, updating, attention, needsUpdate);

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
