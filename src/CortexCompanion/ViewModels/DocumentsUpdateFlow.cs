// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Runs the one documents update: the optional Confluence download, then the documents folder.</summary>
/// <param name="sync">Returns the synchronization screen in use, which a new runtime replaces.</param>
/// <param name="pages">Returns the sources screen in use, which a new runtime replaces.</param>
/// <param name="savedIndexContext">Returns the configuration an index must match to count.</param>
/// <param name="showProgress">Brings the page showing the progress to the front.</param>
/// <param name="status">Returns the status of the documents in use, or null when Cortex gives none.</param>
public sealed class DocumentsUpdateFlow(
    Func<SyncViewModel> sync,
    Func<PagesViewModel> pages,
    Func<LocalIndexContext?> savedIndexContext,
    Action showProgress,
    Func<CompanionRuntimeStatus?>? status = null)
{
    private UpdateStage _stage;
    private bool _isRunning;
    private bool _isFinishing;
    private int _startsBefore;
    private string? _runBefore;
    private int _startsAtEnd;
    private string? _runAtEnd;

    /// <summary>Raised when <see cref="Stage"/>, <see cref="IsRunning"/> or <see cref="IsFinishing"/> changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Gets the stage reached by the latest update.</summary>
    public UpdateStage Stage
    {
        get => _stage;
        private set
        {
            if (_stage != value)
            {
                _stage = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets whether an update is under way, including the gap between two stages.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (_isRunning != value)
            {
                _isRunning = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets whether no step is left to run, while the update reads what it changed.</summary>
    public bool IsFinishing
    {
        get => _isFinishing;
        private set
        {
            if (_isFinishing != value)
            {
                _isFinishing = value;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>Gets whether no run of the update under way has given a state yet.</summary>
    public bool HasNoRunOfItsOwn => sync().StartCount == _startsBefore || LastRunId == _runBefore;

    /// <summary>Gets whether nothing was started or seen since the latest update ended.</summary>
    public bool IsStillTheLastStart => sync().StartCount == _startsAtEnd && LastRunId == _runAtEnd;

    private string? LastRunId => sync().LastRun?.Handle.RunId;

    /// <summary>Gets how the download of the latest update ended, waiting when it never did.</summary>
    public UpdateStepState DownloadState { get; private set; }

    /// <summary>Gets how the documents step of the latest update ended, waiting when it never did.</summary>
    public UpdateStepState IndexState { get; private set; }

    /// <summary>Gets the sentence of the download that failed in the latest update, null without one.</summary>
    public string? DownloadFailureSentence { get; private set; }

    /// <summary>Gets whether the latest update includes the Confluence download.</summary>
    public bool HasDownloadStep { get; private set; }

    /// <summary>Gets how the download of the latest update failed, null when it did not.</summary>
    /// <remarks><see cref="Stage"/> says it only once the documents step has ended too.</remarks>
    public UpdateStage? DownloadFailure { get; private set; }

    /// <summary>Gets whether the current documents index is confirmed up to date.</summary>
    /// <remarks>The report of Cortex decides; without one, the latest run seen by Companion does.</remarks>
    public bool IsLocalIndexReady => status?.Invoke()?.Snapshot is { } report
        ? report.State == CortexIndexState.Current
        : sync().Freshness.MatchesLocalConfiguration(savedIndexContext());

    /// <summary>Gets what the sources screen may rely on to tell that the sources are searchable.</summary>
    public IndexFreshness Evidence => sync().Freshness with
    {
        Indexed = status?.Invoke()?.Snapshot is { State: CortexIndexState.Current, Confluence.Indexed: string indexed }
            ? indexed
            : sync().Freshness.Indexed,
        LatestLocalRunSucceeded = IsLocalIndexReady,
    };

    /// <summary>Forgets the latest outcome when it no longer describes the saved configuration.</summary>
    public void Reset() => Stage = UpdateStage.None;

    /// <summary>Records that an update ended on an unexpected failure.</summary>
    public void ReportFailure(UpdateStage stage) => Stage = stage;

    /// <summary>Updates the documents, unless an update is already under way.</summary>
    /// <param name="requireDownload">
    /// True when the user asked for the Confluence download: being unable to start it is then a failure.
    /// </param>
    public async Task RunAsync(bool requireDownload)
    {
        PagesViewModel owner = pages();
        if (IsRunning || sync().IsSyncRunning || owner.IsApplyingSources)
        {
            return;
        }

        _startsBefore = sync().StartCount;
        _runBefore = LastRunId;
        DownloadFailure = null;
        DownloadFailureSentence = null;
        DownloadState = UpdateStepState.Waiting;
        IndexState = UpdateStepState.Waiting;
        HasDownloadStep = NeedsDownload(requireDownload);
        IsRunning = true;
        try
        {
            Stage = requireDownload ? UpdateStage.Downloading : UpdateStage.Checking;
            owner.BeginSourceUpdate();
            try
            {
                await RunStagesAsync(requireDownload);
            }
            finally
            {
                owner.SetIndexEvidence(Evidence);
                // A replaced screen cannot be told that the new one is ready.
                await owner.EndSourceUpdateAsync(Stage == UpdateStage.Done && !ReferenceEquals(owner, pages())
                    ? UpdateStage.IndexFailed
                    : Stage);
            }
        }
        finally
        {
            // Told by the change of IsRunning: nothing may see a running update that is finishing no more.
            _isFinishing = false;
            _startsAtEnd = sync().StartCount;
            _runAtEnd = LastRunId;
            IsRunning = false;
        }
    }

    private bool NeedsDownload(bool requireDownload) =>
        requireDownload || sync().CanRunConfluenceActions || pages().HasConfluenceConfiguration;

    // The status is read again before the outcome is announced.
    private async Task FinishAsync(Func<UpdateStage> outcome)
    {
        IsFinishing = true;
        if (status?.Invoke() is { } current)
        {
            await current.ReadAfterChangeAsync();
        }

        Stage = outcome();
    }

    private async Task RunStagesAsync(bool requireDownload)
    {
        SyncViewModel runtime = sync();
        showProgress();
        await ((AsyncRelayCommand)runtime.RefreshCommand).ExecuteAsync(null);
        // A run this first reading found is older than the update too.
        _runBefore = LastRunId;
        if (!ReferenceEquals(runtime, sync()))
        {
            await FinishAsync(() => UpdateStage.IndexFailed);
            return;
        }

        // The refresh found a run of another program that this window now follows.
        if (runtime.IsSyncRunning)
        {
            await FinishAsync(() => UpdateStage.OtherUpdateRunning);
            return;
        }

        // A failed download is remembered: the documents already on disk are still prepared.
        HasDownloadStep = NeedsDownload(requireDownload);
        if (HasDownloadStep)
        {
            if (!runtime.ConfluenceSyncCommand.CanExecute(null))
            {
                if (runtime.IsSyncRunning)
                {
                    await FinishAsync(() => UpdateStage.OtherUpdateRunning);
                    return;
                }

                DownloadFailure = UpdateStage.DownloadUnavailable;
                DownloadState = UpdateStepState.Failed;
            }
            else
            {
                Stage = UpdateStage.Downloading;
                await ((AsyncRelayCommand)runtime.ConfluenceSyncCommand).ExecuteAsync(null);
                // The download goes on, followed by the screen that replaced this one.
                if (!ReferenceEquals(runtime, sync()))
                {
                    await FinishAsync(() => UpdateStage.OtherUpdateRunning);
                    return;
                }

                if (runtime.LastRunCancelled)
                {
                    DownloadState = UpdateStepState.Stopped;
                    await FinishAsync(() => UpdateStage.Stopped);
                    return;
                }

                // The other update prepares the documents itself, and it may be preparing these pages.
                if (runtime.LastRunWasLocked)
                {
                    await FinishAsync(() => UpdateStage.OtherUpdateRunning);
                    return;
                }

                DownloadState = runtime.LastRunSucceeded ? UpdateStepState.Done : UpdateStepState.Failed;
                if (!runtime.LastRunSucceeded)
                {
                    DownloadFailure = UpdateStage.DownloadFailed;
                    // The documents step replaces this sentence on the screen.
                    DownloadFailureSentence = runtime.RunResult;
                }
            }
        }

        Stage = UpdateStage.Indexing;
        if (!runtime.SyncCommand.CanExecute(null))
        {
            IndexState = runtime.IsSyncRunning ? UpdateStepState.Waiting : UpdateStepState.Failed;
            await FinishAsync(() => runtime.IsSyncRunning
                ? UpdateStage.OtherUpdateRunning
                : UpdateStage.IndexFailed);
            return;
        }

        await ((AsyncRelayCommand)runtime.SyncCommand).ExecuteAsync(null);
        if (ReferenceEquals(runtime, sync()) && runtime.LastRunCancelled)
        {
            IndexState = UpdateStepState.Stopped;
            await FinishAsync(() => UpdateStage.Stopped);
            return;
        }

        if (ReferenceEquals(runtime, sync()) && runtime.LastRunWasLocked)
        {
            await FinishAsync(() => UpdateStage.OtherUpdateRunning);
            return;
        }

        bool indexed = ReferenceEquals(runtime, sync()) && runtime.LastRunSucceeded;
        IndexState = indexed ? UpdateStepState.Done : UpdateStepState.Failed;
        if (DownloadFailure is UpdateStage failure)
        {
            await FinishAsync(() => indexed ? failure : UpdateStage.IndexFailed);
            return;
        }

        bool needsEvidence = pages().HasConfluenceConfiguration || runtime.CanRunConfluenceActions;
        await FinishAsync(() =>
        {
            if (indexed && IsSearchable(runtime, needsEvidence))
            {
                return UpdateStage.Done;
            }

            IndexState = UpdateStepState.Failed;
            return UpdateStage.IndexFailed;
        });
    }

    // With a report, only an unusable index contradicts the successful run: a file edited meanwhile
    // makes the documents wait for another update, which is not a failure of this one.
    private bool IsSearchable(SyncViewModel runtime, bool needsEvidence) =>
        status?.Invoke()?.Snapshot is { } report
            ? report.State is CortexIndexState.Current or CortexIndexState.Outdated or CortexIndexState.Unknown
            : IsLocalIndexReady && (!needsEvidence || runtime.Freshness.State == IndexFreshnessState.Current);
}
