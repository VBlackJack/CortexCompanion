// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>The typed observations from which the steps and the closing line are built.</summary>
/// <param name="FlowRunning">Whether the update started here, with its two steps, is under way.</param>
/// <param name="Stage">The stage that update reached.</param>
/// <param name="HasDownloadStep">Whether that update includes the Confluence download.</param>
/// <param name="DownloadFailure">How its download failed, null when it did not.</param>
/// <param name="RunningKind">The kind of the run this window follows, null when none runs.</param>
/// <param name="InProgress">Whether any update work of this window is under way.</param>
public sealed record UpdateFacts(
    bool FlowRunning,
    UpdateStage Stage,
    bool HasDownloadStep,
    UpdateStage? DownloadFailure,
    SyncRunKind? RunningKind,
    bool InProgress)
{
    /// <summary>Gets whether that update has no step left to run.</summary>
    public bool IsFinishing { get; init; }

    /// <summary>Gets how its download ended, waiting when it never did.</summary>
    public UpdateStepState DownloadState { get; init; }

    /// <summary>Gets how its documents step ended, waiting when it never did.</summary>
    public UpdateStepState IndexState { get; init; }
}

/// <summary>Turns typed observations into the steps of an update and what closing would cost.</summary>
public static class UpdateStepRules
{
    /// <summary>Returns the steps to show, none when no update is followed here.</summary>
    public static IReadOnlyList<UpdateStep> Steps(UpdateFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        List<UpdateStep> steps = [];
        if (facts.FlowRunning && HasNoStepLeft(facts))
        {
            if (facts.HasDownloadStep)
            {
                steps.Add(new(UpdateStepKind.Download, facts.DownloadState));
            }

            steps.Add(new(UpdateStepKind.Index, facts.IndexState));
        }
        else if (facts.FlowRunning)
        {
            switch (facts.Stage)
            {
                case UpdateStage.Checking:
                    if (facts.HasDownloadStep)
                    {
                        steps.Add(new(UpdateStepKind.Download, UpdateStepState.Waiting));
                    }

                    steps.Add(new(UpdateStepKind.Index, UpdateStepState.Waiting));
                    break;
                case UpdateStage.Downloading:
                    steps.Add(new(UpdateStepKind.Download, UpdateStepState.InProgress));
                    steps.Add(new(UpdateStepKind.Index, UpdateStepState.Waiting));
                    break;
                case UpdateStage.Indexing:
                    if (facts.HasDownloadStep)
                    {
                        steps.Add(new(UpdateStepKind.Download, facts.DownloadFailure is null
                            ? UpdateStepState.Done
                            : UpdateStepState.Failed));
                    }

                    steps.Add(new(UpdateStepKind.Index, UpdateStepState.InProgress));
                    break;
            }
        }
        else if (facts.RunningKind is { } kind)
        {
            steps.Add(new(
                kind == SyncRunKind.Confluence ? UpdateStepKind.Download : UpdateStepKind.Index,
                UpdateStepState.InProgress));
        }

        return steps.Count > 1 ? [.. steps.Select((step, index) => step with { Number = index + 1 })] : steps;
    }

    /// <summary>Returns whether closing the window now would keep a step from running.</summary>
    /// <remarks>A run in progress finishes on its own; only the step that would follow it is lost.</remarks>
    public static bool ClosingLosesAStep(UpdateFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.IsFinishing)
        {
            return false;
        }

        bool lastStepRunning = facts.RunningKind is not null &&
            (!facts.FlowRunning || facts.Stage == UpdateStage.Indexing);
        return facts.InProgress && !lastStepRunning;
    }

    /// <summary>Returns the line about closing under the step in progress, empty without one.</summary>
    public static string ClosingLine(UpdateFacts facts) =>
        !Steps(facts).Any(step => step.IsCurrent) ? string.Empty
        : ClosingLosesAStep(facts) ? UiStrings.SyncClosingLosesStep
        : UiStrings.SyncContinuesAfterClose;

    // The stage turns final once the status was read; the steps are final from the start of that reading.
    private static bool HasNoStepLeft(UpdateFacts facts) => facts.IsFinishing || facts.Stage is not
        (UpdateStage.None or UpdateStage.Checking or UpdateStage.Downloading or UpdateStage.Indexing);
}
