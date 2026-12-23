// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

public sealed partial class PagesViewModel
{
    private string _sourceSearch = string.Empty;
    private bool _showAddSource;
    private bool _isApplyingSources;
    private bool _runtimeBusy;
    private bool _hasOwnError;
    private UpdateProblem? _updateProblem;
    private string _errorContext = string.Empty;
    private SourceStatusContract? _sourceStatus;
    private IndexFreshness? _indexEvidence;
    private Func<Task>? _retryAction;
    private AsyncRelayCommand _applyPendingSourcesCommand = null!;
    private AsyncRelayCommand _undoRemovalCommand = null!;
    private AsyncRelayCommand _retrySourceCommand = null!;
    private AsyncRelayCommand _showAddSourceCommand = null!;
    private AsyncRelayCommand _reconnectSourceCommand = null!;

    private Func<Task>? _applySourcesAsync;
    public Func<Task>? ApplySourcesAsync
    {
        get => _applySourcesAsync;
        set { _applySourcesAsync = value; _applyPendingSourcesCommand?.RaiseCanExecuteChanged(); }
    }
    /// <summary>Gets or sets the search query without modifying any source selection.</summary>
    public string SourceSearch { get => _sourceSearch; set { if (SetProperty(ref _sourceSearch, value)) { NotifySourceList(); } } }
    /// <summary>Returns matching spaces without mutating or hiding stored page selections.</summary>
    public IEnumerable<ConfiguredSpaceViewModel> VisibleSpaces => Spaces.Where(space =>
        space.SpaceKey.Contains(SourceSearch, StringComparison.OrdinalIgnoreCase) ||
        space.Pages.Any(page => page.DisplayTitle.Contains(SourceSearch, StringComparison.OrdinalIgnoreCase)));
    /// <summary>Distinguishes an unsuccessful search from an initially empty source list.</summary>
    public bool NoMatchingSources => !string.IsNullOrWhiteSpace(SourceSearch) && !VisibleSpaces.Any();
    /// <summary>Gets whether a saved source selection was never downloaded.</summary>
    /// <remarks>What Cortex reports wins; the saved change of this session only counts without a report.</remarks>
    public bool HasUncollectedSources => _sourceStatus is null ? SourceAdded : !_sourceStatus.SelectionCurrent;
    /// <summary>Gets whether the configured source list is empty.</summary>
    public bool HasNoSources => _sourcesRead && Spaces.Count == 0;
    /// <summary>Gets whether at least one Confluence space is configured.</summary>
    public bool HasConfiguredSources => Spaces.Count > 0;
    /// <summary>Controls the optional source form without clearing its draft.</summary>
    public bool ShowAddSource { get => _showAddSource; set { if (SetProperty(ref _showAddSource, value)) { OnSourceFormToggled(value); } } }
    /// <summary>Combines this workflow with observed background activity to prevent concurrent edits.</summary>
    public bool IsApplyingSources { get => _isApplyingSources || _runtimeBusy; private set { if (SetProperty(ref _isApplyingSources, value)) { NotifyCommandAvailability(); NotifySourceState(); } } }
    /// <summary>Gets whether the page has an error of its own, or the latest update failed.</summary>
    public bool HasSourceError => _hasOwnError || HasFailedUpdate;
    /// <summary>Identifies the source associated with the current action.</summary>
    public string ErrorContext { get => _errorContext; private set { if (SetProperty(ref _errorContext, value)) { NotifyPresentation(); } } }
    /// <summary>Allows a session undo only while mutations are enabled; CAS is rechecked on use.</summary>
    public bool CanUndoRemoval => _mutations?.CanUndoRemoval == true && CanMutate && !HasOverrides;
    /// <summary>Requires matching selection and indexed generation evidence before declaring availability.</summary>
    public SourceReadinessState ReadinessState => IsApplyingSources ? SourceReadinessState.Updating :
        HasSourceError || _sourceStatus?.Status is "error" or "degraded" ? SourceReadinessState.Attention :
        _sourceStatus is null ? (SourceAdded ? SourceReadinessState.Pending : SourceReadinessState.Unknown) :
        !_sourceStatus.SelectionCurrent ? SourceReadinessState.Pending :
        _sourceStatus.GenerationId is not null && _indexEvidence?.LatestLocalRunSucceeded == true &&
        _sourceStatus.GenerationId == _indexEvidence.Indexed
            ? SourceReadinessState.Available : SourceReadinessState.Pending;
    /// <summary>Gets <see cref="ReadinessState"/> in words.</summary>
    public string SourceReadiness => DocumentsStateRules.Describe(ReadinessState);
    /// <summary>Starts the guarded shared-generation update.</summary>
    public ICommand ApplyPendingSourcesCommand => _applyPendingSourcesCommand;
    /// <summary>Restores the last removal through an exact resulting-hash check.</summary>
    public ICommand UndoRemovalCommand => _undoRemovalCommand;
    /// <summary>Repeats the failed workflow with its normal confirmation gates.</summary>
    public ICommand RetrySourceCommand => _retrySourceCommand;
    /// <summary>Opens the source form while preserving existing sources.</summary>
    public ICommand ShowAddSourceCommand => _showAddSourceCommand;
    /// <summary>Opens credential recovery for the failed operation.</summary>
    public ICommand ReconnectSourceCommand => _reconnectSourceCommand;

    private void InitializeSourceExperience()
    {
        _applyPendingSourcesCommand = new AsyncRelayCommand(async () => { if (ApplySourcesAsync is not null) { await ApplySourcesAsync(); } }, () => !IsBusy && !IsLoading && !IsApplyingSources && !IsReadOnly && ApplySourcesAsync is not null);
        _undoRemovalCommand = new AsyncRelayCommand(() => RunMutationAsync(() => _mutations!.UndoRemovalAsync(IsReadOnly, CancellationToken.None)), () => CanUndoRemoval);
        _retrySourceCommand = new AsyncRelayCommand(async () => { if (_retryAction is not null) { await _retryAction(); } }, () => !IsBusy && !IsApplyingSources && _retryAction is not null);
        _showAddSourceCommand = CreateReportedCommand(() => { _reconnectingExisting = false; NotifyReconnect(); ShowAddSource = true; return Task.CompletedTask; }, () => !IsBusy && !IsApplyingSources);
        _reconnectSourceCommand = CreateReportedCommand(() => { BeginReconnect(); return Task.CompletedTask; }, () => !IsBusy && !IsApplyingSources);
        Spaces.CollectionChanged += (_, _) => NotifySourceList();
        _applyPendingSourcesCommand.ExecutionFailed += (_, _) => RecordFailedUpdate();
        _undoRemovalCommand.ExecutionFailed += (_, _) => SetSourceError(UiStrings.SourcesActionFailed);
        _retrySourceCommand.ExecutionFailed += (_, _) => SetSourceError(UiStrings.SourcesActionFailed);
    }

    private void NotifySourceList() { OnPropertyChanged(nameof(VisibleSpaces)); OnPropertyChanged(nameof(NoMatchingSources)); OnPropertyChanged(nameof(HasNoSources)); OnPropertyChanged(nameof(HasConfiguredSources)); NotifyPresentation(); }
    private void NotifySourceState() { OnPropertyChanged(nameof(ReadinessState)); OnPropertyChanged(nameof(SourceReadiness)); OnPropertyChanged(nameof(CanUndoRemoval)); _undoRemovalCommand?.RaiseCanExecuteChanged(); _retrySourceCommand?.RaiseCanExecuteChanged(); NotifyPresentation(); }
    private void SetSourceError(string message) { SetOwnError(true); StateMessage = message; NotifySourceState(); }
    private void ClearSourceError() => SetOwnError(false);

    // The error of the page itself: a form, a removal or a read. A failed update is kept apart.
    private void SetOwnError(bool failed)
    {
        if (!failed) { _tokenRefused = false; }
        bool before = HasSourceError;
        _hasOwnError = failed;
        if (before != HasSourceError) { OnPropertyChanged(nameof(HasSourceError)); }
        NotifySourceState();
    }

    private void SetUpdateProblem(UpdateProblem? problem)
    {
        bool before = HasSourceError;
        _updateProblem = problem;
        if (before != HasSourceError) { OnPropertyChanged(nameof(HasSourceError)); }
        NotifySourceState();
    }

    private bool HasFailedUpdate => _updateProblem is { Kind: UpdateProblemKind.Failed };

    private void RecordFailedUpdate() =>
        SetUpdateProblem(new(UpdateProblemKind.Failed, UiStrings.SourcesSyncFailure));

    /// <summary>Drops a failed or waiting update once it has ended; a stop stays until the next read.</summary>
    public void ForgetUpdateFailure()
    {
        if (_updateProblem is null or { Kind: UpdateProblemKind.Stopped }) { return; }
        SetUpdateProblem(null);
    }

    /// <summary>Refreshes readiness from durable indexing evidence observed by the shell.</summary>
    public void SetRuntimeBusy(bool busy)
    {
        if (_runtimeBusy == busy) { return; }
        _runtimeBusy = busy;
        OnPropertyChanged(nameof(IsApplyingSources));
        NotifyCommandAvailability();
        NotifySourceState();
        if (!busy) { ReadNewGenerationIfNeeded(); }
    }
    public void SetIndexEvidence(IndexFreshness evidence) { _indexEvidence = evidence; NotifySourceState(); ReadNewGenerationIfNeeded(); }
    /// <summary>Locks source mutation for the complete collection/indexing operation.</summary>
    public void BeginSourceUpdate() { _sourceWork++; ClearSourceError(); SetUpdateProblem(null); ErrorContext = string.Empty; _accessSaved = false; IsApplyingSources = true; }
    /// <summary>Reloads publication evidence after the shell finishes, preserving pending work after failure.</summary>
    public async Task EndSourceUpdateAsync(UpdateStage outcome)
    {
        IsApplyingSources = false;
        await RefreshAsync();
        if (outcome == UpdateStage.Done)
        {
            SetUpdateProblem(null);
        }
        else if (outcome is UpdateStage.Stopped or UpdateStage.OtherUpdateRunning)
        {
            // A stop or another update is no failure. One found while reading the sources stays shown.
            if (!_hasOwnError)
            {
                SetUpdateProblem(new(
                    outcome == UpdateStage.Stopped ? UpdateProblemKind.Stopped : UpdateProblemKind.Waiting,
                    DocumentsStateRules.Describe(outcome)));
            }
        }
        else { RecordFailedUpdate(); }
        NotifySourceState();
        ReadNewGenerationIfNeeded();
    }

    private async Task ApplySavedChangesAsync(bool requested)
    {
        if (requested && ApplySourcesAsync is not null) { await ApplySourcesAsync(); }
    }

    private enum UpdateProblemKind
    {
        Failed,
        Stopped,
        Waiting,
    }

    // What the latest update left behind, apart from the message line and the retry of the page.
    private sealed record UpdateProblem(UpdateProblemKind Kind, string Sentence);
}
