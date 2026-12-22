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
public sealed class DocumentsUpdateFlow(
    Func<SyncViewModel> sync,
    Func<PagesViewModel> pages,
    Func<LocalIndexContext?> savedIndexContext,
    Action showProgress)
{
    private UpdateStage _stage;
    private bool _isRunning;

    /// <summary>Raised when <see cref="Stage"/> or <see cref="IsRunning"/> changes.</summary>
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

    /// <summary>Gets whether the current documents index matches the saved configuration.</summary>
    public bool IsLocalIndexReady => sync().Freshness.MatchesLocalConfiguration(savedIndexContext());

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
                owner.SetIndexEvidence(sync().Freshness with { LatestLocalRunSucceeded = IsLocalIndexReady });
                // A replaced screen cannot be told that the new one is ready.
                await owner.EndSourceUpdateAsync(Stage == UpdateStage.Done && !ReferenceEquals(owner, pages())
                    ? UpdateStage.IndexFailed
                    : Stage);
            }
        }
        finally
        {
            IsRunning = false;
        }
    }

    private async Task RunStagesAsync(bool requireDownload)
    {
        SyncViewModel runtime = sync();
        showProgress();
        await ((AsyncRelayCommand)runtime.RefreshCommand).ExecuteAsync(null);
        if (!ReferenceEquals(runtime, sync()))
        {
            Stage = UpdateStage.IndexFailed;
            return;
        }

        // A failed download is remembered: the documents already on disk are still prepared.
        UpdateStage? downloadFailure = null;
        if (requireDownload || runtime.CanRunConfluenceActions || pages().HasConfluenceConfiguration)
        {
            if (!runtime.ConfluenceSyncCommand.CanExecute(null))
            {
                downloadFailure = UpdateStage.DownloadUnavailable;
            }
            else
            {
                Stage = UpdateStage.Downloading;
                await ((AsyncRelayCommand)runtime.ConfluenceSyncCommand).ExecuteAsync(null);
                if (!ReferenceEquals(runtime, sync()))
                {
                    Stage = UpdateStage.DownloadFailed;
                    return;
                }

                if (runtime.LastRunCancelled)
                {
                    Stage = UpdateStage.Stopped;
                    return;
                }

                if (!runtime.LastRunSucceeded)
                {
                    downloadFailure = UpdateStage.DownloadFailed;
                }
            }
        }

        Stage = UpdateStage.Indexing;
        if (!runtime.SyncCommand.CanExecute(null))
        {
            Stage = UpdateStage.IndexFailed;
            return;
        }

        await ((AsyncRelayCommand)runtime.SyncCommand).ExecuteAsync(null);
        if (ReferenceEquals(runtime, sync()) && runtime.LastRunCancelled)
        {
            Stage = UpdateStage.Stopped;
            return;
        }

        bool indexed = ReferenceEquals(runtime, sync()) && runtime.LastRunSucceeded;
        if (downloadFailure is UpdateStage failure)
        {
            Stage = indexed ? failure : UpdateStage.IndexFailed;
            return;
        }

        bool needsEvidence = pages().HasConfluenceConfiguration || runtime.CanRunConfluenceActions;
        Stage = indexed && IsLocalIndexReady &&
            (!needsEvidence || runtime.Freshness.State == IndexFreshnessState.Current)
            ? UpdateStage.Done
            : UpdateStage.IndexFailed;
    }
}
