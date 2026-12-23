// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>What the Synchronization page says differently from Home.</summary>
public sealed partial class MainViewModel
{
    private string? _syncBannerTitle;
    private string _syncBannerAnnouncement = string.Empty;
    private (SyncViewModel Screen, int Start)? _refusedStep;
    private bool _isLookingAfterRefusal;

    /// <summary>Gets the facts of the banner without the date, which the line below the banner gives.</summary>
    public string SyncBannerDetail =>
        HomeBannerRules.Build(CurrentBannerFacts with { LastUpdate = null }).Detail;

    /// <summary>Gets the title of the banner once it changed in front of the user.</summary>
    public string SyncBannerAnnouncement
    {
        get => _syncBannerAnnouncement;
        private set => SetProperty(ref _syncBannerAnnouncement, value);
    }

    /// <summary>Gets whether the banner has the update as a second button, next to its own action.</summary>
    public bool ShowsSecondUpdate => OffersUpdateHere && !UpdateReplacesRefresh;

    /// <summary>Gets the sentence of the latest update.</summary>
    /// <remarks>
    /// A failed download keeps its sentence after the documents step, whose success would replace it, until
    /// something else is started or seen. The line is empty while the result at hand is an older one, and
    /// nothing says that an update runs when none is seen running.
    /// </remarks>
    public string ResultLine => IsStepRefused ? UiStrings.SyncStepRefused
        : Sync.IsAwaitingRunState || _isLookingAfterRefusal && !IsSeenRunning ||
            !IsSeenRunning && Sync.RunResultSaysLocked ? string.Empty
        : _updateFlow.IsRunning
            ? _updateFlow.HasNoRunOfItsOwn || _updateFlow.DownloadFailure is not null &&
                Sync.LastRun is { IsRunning: false, Handle.RunKind: SyncRunKind.LocalDocuments }
                ? string.Empty
                : Sync.RunResult
            : _updateFlow.Stage switch
            {
                UpdateStage.DownloadFailed when _updateFlow.IsStillTheLastStart =>
                    _updateFlow.DownloadFailureSentence ?? DocumentsStateRules.Describe(_updateFlow.Stage),
                UpdateStage.DownloadUnavailable when _updateFlow.IsStillTheLastStart =>
                    DocumentsStateRules.Describe(_updateFlow.Stage),
                _ => Sync.RunResult,
            };

    // A single step refused while nothing is seen running, until the next start or until the page is left.
    private bool IsStepRefused => _refusedStep is { } refused && ReferenceEquals(refused.Screen, Sync) &&
        refused.Start == Sync.StartCount;

    // The update started here reports its own refusals.
    private void OnStartRefused(object? sender, EventArgs eventArgs)
    {
        if (!_updateFlow.IsRunning && sender is SyncViewModel screen)
        {
            _ = FollowRefusedStepAsync(screen);
        }
    }

    // Looks at everything that may run, so that the page follows it or says that the step did not start.
    private async Task FollowRefusedStepAsync(SyncViewModel screen)
    {
        int start = screen.StartCount;
        // What these readings find of older runs is not the answer to this step.
        _isLookingAfterRefusal = true;
        try
        {
            await ReadTaskAsync();
            if (screen.RefreshCommand.CanExecute(null))
            {
                await ((AsyncRelayCommand)screen.RefreshCommand).ExecuteAsync(null);
            }

            if (_status is { } status)
            {
                await status.ReadAfterChangeAsync();
            }
        }
        catch (Exception exception)
        {
            // The step was refused whatever stopped these readings.
            FileLogger.Error("What runs could not be read after a refused step", exception);
        }

        _isLookingAfterRefusal = false;
        if (ReferenceEquals(screen, Sync) && screen.StartCount == start && IsLocalKnowledgeBaseVisible &&
            !_updateFlow.IsRunning && !IsSeenRunning)
        {
            _refusedStep = (screen, start);
        }

        RaiseUpdateSteps();
    }

    // The same rule as Search, on the page that exists to update.
    private bool OffersUpdateHere => DocumentsState == DocumentsState.Unconfirmed &&
        !AttentionItems.HasNotice(Report, "folder_empty") && Banner.Action != HomeAction.Update;

    // The header of the page already refreshes.
    private bool UpdateReplacesRefresh => OffersUpdateHere && Banner.Action == HomeAction.Refresh;

    private bool BannerSaysTheResult =>
        Banner is { Cause: AttentionCause.LastUpdateFailed, Detail.Length: > 0 };

    private bool IsDownloadStepOpen => _updateSteps.Any(step => step.Kind == UpdateStepKind.Download &&
        step.State is UpdateStepState.Waiting or UpdateStepState.InProgress);

    // What the previous download found; a card about the access or the settings stays.
    private static bool IsDownloadOutcomeCause(AttentionCause cause) => cause is
        AttentionCause.ConfluenceDownloadFailed or AttentionCause.PagesNotRead or AttentionCause.EmptySpace;

    // The title read on opening the page is not a change. The steps speak for themselves.
    private void AnnounceSyncBanner()
    {
        if (!IsLocalKnowledgeBaseVisible)
        {
            _syncBannerTitle = null;
            return;
        }

        string title = Banner.Title;
        if (_syncBannerTitle is null)
        {
            SyncBannerAnnouncement = string.Empty;
        }
        else if (title != _syncBannerTitle && !ShowsUpdateSteps)
        {
            SyncBannerAnnouncement = title;
        }

        _syncBannerTitle = title;
    }
}
