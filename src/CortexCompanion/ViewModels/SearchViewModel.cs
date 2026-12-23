// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Searches only the current runtime and never retains results after a failed request.</summary>
public sealed class SearchViewModel : ViewModelBase
{
    private const string VectorOnlyMode = "vector-only";

    private readonly SearchClient? _client;
    private readonly CompanionRuntimeStatus? _runtimeStatus;
    private readonly SearchServiceStarter? _starter;
    private readonly SearchServiceTarget? _service;
    private readonly AsyncRelayCommand _search;
    private readonly AsyncRelayCommand _open;
    private readonly AsyncRelayCommand _cancel;
    private readonly AsyncRelayCommand _copy;
    private readonly AsyncRelayCommand _clearFilters;
    private readonly AsyncRelayCommand _clearFiltersAndSearch;
    private readonly Action<string> _copyText;
    private IReadOnlyList<SectionChoice> _sectionChoices = [];
    private ServerConfigValues? _serverConfig;
    private DocumentsState _documentsState = DocumentsState.Checking;
    private SourceChoice _source = Choices[0];
    private RetrievalModeChoice _retrievalMode = RetrievalModes[0];
    private long _criteriaRevision;
    private bool _hasExecuted;
    private bool _hasReport;
    private bool _isPageVisible;
    private bool _lastSearchSucceeded;
    private bool _isStale;
    private string _answeredQuery = string.Empty;
    private string _degradedNote = string.Empty;
    private string _actionNotice = string.Empty;
    private string _query = string.Empty;
    private string _section = string.Empty;
    private string _status = UiStrings.SearchReady;
    private SearchHit? _selected;
    private Task _runningSearch = Task.CompletedTask;
    private CancellationTokenSource? _cancellation;

    /// <summary>Creates a disabled screen until the compatible runtime is available.</summary>
    public SearchViewModel(
        SearchClient? client,
        Action<string>? copyText = null,
        bool isChecking = false,
        CompanionRuntimeStatus? status = null,
        SearchServiceStarter? starter = null,
        SearchServiceTarget? service = null)
    {
        _client = client;
        _runtimeStatus = status;
        _starter = starter;
        _service = service;
        _clearFilters = CreateReportedCommand(() =>
        {
            ClearFilters();
            return Task.CompletedTask;
        });
        _copyText = copyText ?? System.Windows.Clipboard.SetText;
        _copy = new AsyncRelayCommand(() =>
        {
            if (Selected is SearchHit hit)
            {
                _copyText(string.Join(Environment.NewLine + Environment.NewLine,
                    hit.Excerpt, hit.Title, hit.OpenTarget ?? hit.Path));
                // Cleared first: a second copy is announced again.
                ActionNotice = string.Empty;
                ActionNotice = UiStrings.SearchCopied;
            }
            return Task.CompletedTask;
        }, () => Selected is not null);
        _copy.ExecutionFailed += (_, _) => ActionNotice = UiStrings.SearchCopyFailed;
        _status = client is not null ? UiStrings.SearchReady :
            isChecking ? UiStrings.StatusChecking : UiStrings.SearchUnavailable;
        _search = new AsyncRelayCommand(() => _runningSearch = SearchAsync(),
            () => _client is not null && !string.IsNullOrWhiteSpace(Query) && Query.Length <= SearchClient.QueryLimit);
        _search.ExecutionFailed += (_, _) => SetStatus(UiStrings.SearchFailed);
        _clearFiltersAndSearch = CreateReportedCommand(async () =>
        {
            ClearFilters();
            await _search.ExecuteAsync(null);
        });
        _open = CreateReportedCommand(OpenAsync, () => IsSafeTarget(Selected?.OpenTarget));
        _cancel = CreateReportedCommand(() => { Stop(); return Task.CompletedTask; }, () => _cancellation is not null);
        if (status is not null)
        {
            status.Changed += (_, _) => FollowStatus();
            FollowStatus();
        }
    }

    /// <summary>Gets the bounded natural-language query.</summary>
    public string Query
    {
        get => _query;
        set { if (SetProperty(ref _query, value)) { CriteriaChanged(); _search.RaiseCanExecuteChanged(); } }
    }

    /// <summary>Gets an optional exact section filter, empty for all sections.</summary>
    public string Section
    {
        get => _section;
        // A list that is being replaced writes null through its binding: the choice stays.
        set { if (value is not null && SetProperty(ref _section, value)) { FiltersChanged(); } }
    }

    /// <summary>Gets the selected source domain filter.</summary>
    public SourceChoice Source { get => _source; set { if (SetProperty(ref _source, value)) { FiltersChanged(); } } }

    /// <summary>Gets the selected retrieval strategy.</summary>
    public RetrievalModeChoice SelectedRetrievalMode
    {
        get => _retrievalMode;
        set { if (SetProperty(ref _retrievalMode, value)) { FiltersChanged(); } }
    }

    /// <summary>Gets localized domain choices.</summary>
    public static IReadOnlyList<SourceChoice> Choices { get; } =
        [new("", UiStrings.SearchAll), new("note", UiStrings.SearchNotes), new("doc", UiStrings.SearchDocuments)];

    /// <summary>Gets localized retrieval strategy choices.</summary>
    public static IReadOnlyList<RetrievalModeChoice> RetrievalModes { get; } =
    [
        new(SearchClient.RetrievalModeAuto, UiStrings.SearchModeAuto),
        new(SearchClient.RetrievalModeVector, UiStrings.SearchModeVector),
        new(SearchClient.RetrievalModeHybrid, UiStrings.SearchModeHybrid),
        new(SearchClient.RetrievalModeRerank, UiStrings.SearchModeRerank),
    ];

    /// <summary>Gets "All sections" and the indexed sections, empty when there is nothing to choose.</summary>
    public IReadOnlyList<SectionChoice> SectionChoices => _sectionChoices;

    /// <summary>Gets whether the section filter exists: only chosen sections are indexed.</summary>
    public bool HasSections => _sectionChoices.Count > 0;

    /// <summary>Gets how many filters narrow the search.</summary>
    public int ActiveFilterCount =>
        (Section.Length > 0 ? 1 : 0) +
        (Source is { Kind.Length: > 0 } ? 1 : 0) +
        (SelectedRetrievalMode is { Mode.Length: > 0 } ? 1 : 0);

    /// <summary>Gets whether a filter narrows the search.</summary>
    public bool HasActiveFilters => ActiveFilterCount > 0;

    /// <summary>Gets the header of the filters.</summary>
    public string FiltersHeader => UiStrings.FormatSearchFilters(ActiveFilterCount);

    /// <summary>Gets whether a search request is currently running.</summary>
    public bool IsSearching => _cancellation is not null;

    /// <summary>Gets whether no search is running.</summary>
    public bool IsIdle => !IsSearching;

    /// <summary>Gets the result list for the most recent successful request.</summary>
    public ObservableCollection<SearchHit> Results { get; } = [];

    /// <summary>Gets the selected result, opened only on an explicit user command.</summary>
    public SearchHit? Selected
    {
        get => _selected;
        set { if (SetProperty(ref _selected, value)) { ActionNotice = string.Empty; _open.RaiseCanExecuteChanged(); _copy.RaiseCanExecuteChanged(); OnPropertyChanged(nameof(OpenStatus)); } }
    }

    /// <summary>Gets the accessible operation status.</summary>
    public string Status { get => _status; private set { if (SetProperty(ref _status, value)) { OnPropertyChanged(nameof(HasNoResults)); } } }

    /// <summary>Gets what the latest action on the selected result did, empty when there is nothing to say.</summary>
    public string ActionNotice
    {
        get => _actionNotice;
        private set
        {
            if (_actionNotice != value)
            {
                _actionNotice = value;
                // The line is shown before its text is announced.
                OnPropertyChanged(nameof(HasActionNotice));
                OnPropertyChanged(nameof(ActionNotice));
            }
        }
    }

    /// <summary>Gets whether the line about the latest action is shown.</summary>
    public bool HasActionNotice => ActionNotice.Length > 0;

    /// <summary>Gets whether the status says that the results answer an earlier question.</summary>
    public bool IsStale { get => _isStale; private set => SetProperty(ref _isStale, value); }

    /// <summary>Gets the warning about the order of the results, empty when there is none.</summary>
    public string DegradedNote
    {
        get => _degradedNote;
        private set { if (SetProperty(ref _degradedNote, value)) { OnPropertyChanged(nameof(HasDegradedNote)); } }
    }

    /// <summary>Gets whether the order of the results deserves a warning.</summary>
    public bool HasDegradedNote => DegradedNote.Length > 0;

    /// <summary>Distinguishes an empty successful search from an error or initial state.</summary>
    public bool HasNoResults => _hasExecuted && _lastSearchSucceeded && Results.Count == 0;

    /// <summary>Gets or sets the typed state of the documents, given by the window.</summary>
    public DocumentsState DocumentsState
    {
        get => _documentsState;
        set { if (SetProperty(ref _documentsState, value)) { RaiseActions(); } }
    }

    /// <summary>Gets whether updating the documents is worth offering.</summary>
    public bool OffersUpdate =>
        DocumentsState is DocumentsState.UpdateNeeded or DocumentsState.Unconfirmed &&
        !AttentionItems.HasNotice(_runtimeStatus?.Snapshot, "folder_empty");

    /// <summary>Gets whether neither the filters nor the documents explain an empty answer.</summary>
    public bool SuggestsOtherWords => !HasActiveFilters && !OffersUpdate;

    /// <summary>Clears filters without submitting a new query.</summary>
    public ICommand ClearFiltersCommand => _clearFilters;

    /// <summary>Clears filters and asks the same question again.</summary>
    public ICommand ClearFiltersAndSearchCommand => _clearFiltersAndSearch;

    /// <summary>Gets the query submission command.</summary>
    public ICommand SearchCommand => _search;

    /// <summary>Gets the explicit source-opening command.</summary>
    public ICommand OpenCommand => _open;

    /// <summary>Copies the selected excerpt and its reference after an explicit action.</summary>
    public ICommand CopyCommand => _copy;

    /// <summary>Gets the action that cancels only the current search.</summary>
    public ICommand CancelCommand => _cancel;

    /// <summary>Explains why the selected source cannot be opened without relaxing target restrictions.</summary>
    public string OpenStatus
    {
        get
        {
            string? target = Selected?.OpenTarget;
            if (Selected is null) { return string.Empty; }
            if (string.IsNullOrWhiteSpace(target)) { return UiStrings.SearchSourceUnavailable; }
            if (IsSafeTarget(target)) { return string.Empty; }
            if (Path.IsPathFullyQualified(target) && !target.StartsWith(@"\\", StringComparison.Ordinal) &&
                Path.GetExtension(target).ToLowerInvariant() is ".md" or ".pdf" or ".txt")
            {
                return UiStrings.SearchSourceMissing;
            }
            return UiStrings.SearchSourceBlocked;
        }
    }

    /// <summary>Takes the server settings and the visibility of the page, and prepares the service when visible.</summary>
    public void UseServerConfig(ServerConfigValues? configuration, bool isPageVisible)
    {
        _serverConfig = configuration;
        _isPageVisible = isPageVisible;
        PrepareShownPage();
    }

    /// <summary>Cancels an obsolete runtime query when settings change.</summary>
    public void Stop() => _cancellation?.Cancel();

    /// <summary>Replaces whatever is shown by one search for a text typed elsewhere.</summary>
    public async Task OpenWithAsync(string text)
    {
        Stop();
        // The command reports the failure of the search it ran: only its end matters here.
        await _runningSearch.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext |
            ConfigureAwaitOptions.SuppressThrowing);
        ClearFilters();
        Query = text;
        await _search.ExecuteAsync(null);
    }

    private void ClearFilters()
    {
        Section = string.Empty;
        Source = Choices[0];
        SelectedRetrievalMode = RetrievalModes[0];
    }

    private void FiltersChanged()
    {
        OnPropertyChanged(nameof(ActiveFilterCount));
        OnPropertyChanged(nameof(HasActiveFilters));
        OnPropertyChanged(nameof(FiltersHeader));
        RaiseActions();
        CriteriaChanged();
    }

    private void RaiseActions()
    {
        OnPropertyChanged(nameof(OffersUpdate));
        OnPropertyChanged(nameof(SuggestsOtherWords));
    }

    // The list follows the latest reading; a section that is no longer listed stops filtering.
    private void FollowStatus()
    {
        CortexStatusSnapshot? report = _runtimeStatus?.Snapshot;
        IReadOnlyList<SectionChoice> next =
            report is { Sections.Count: > 0, KnowledgeBaseMode: AppConstants.SectionsIndexingMode }
                ? [new(string.Empty, UiStrings.SearchAllSections), .. report.Sections.Select(name => new SectionChoice(name, name))]
                : [];
        if (!next.SequenceEqual(_sectionChoices))
        {
            _sectionChoices = next;
            OnPropertyChanged(nameof(SectionChoices));
            OnPropertyChanged(nameof(HasSections));
            if (!next.Any(choice => choice.Value == Section)) { Section = string.Empty; }
            OnPropertyChanged(nameof(Section));
        }

        RaiseActions();

        // A page opened before the first good report could not decide: it decides now.
        if (!_hasReport && report is not null)
        {
            _hasReport = true;
            PrepareShownPage();
        }
    }

    private void PrepareShownPage()
    {
        if (_isPageVisible) { PrepareService(SearchServiceTrigger.PageShown); }
    }

    // Results stay on screen while the question is edited; an empty answer or a failure does not.
    private void CriteriaChanged()
    {
        _criteriaRevision++;
        ActionNotice = string.Empty;
        if (!_hasExecuted || IsSearching) { return; }
        if (Results.Count > 0)
        {
            ShowStale();
            return;
        }

        _lastSearchSucceeded = false;
        SetStatus(UiStrings.SearchReady);
    }

    private void ShowStale()
    {
        Status = string.IsNullOrWhiteSpace(Query)
            ? UiStrings.FormatSearchStale(_answeredQuery)
            : $"{UiStrings.FormatSearchStale(_answeredQuery)} {UiStrings.SearchStaleHint}";
        IsStale = true;
    }

    private void SetStatus(string text)
    {
        IsStale = false;
        Status = text;
    }

    private void ClearResults()
    {
        Results.Clear();
        Selected = null;
        DegradedNote = string.Empty;
        OnPropertyChanged(nameof(HasNoResults));
    }

    private void Fail(string reason)
    {
        ClearResults();
        SetStatus(reason);
    }

    private async Task SearchAsync()
    {
        _lastSearchSucceeded = false;
        _hasExecuted = true;
        ActionNotice = string.Empty;
        SetStatus(UiStrings.SearchRunning);
        OnPropertyChanged(nameof(HasNoResults));
        long revision = _criteriaRevision;
        string query = Query;
        string requestedMode = SelectedRetrievalMode?.Mode ?? SearchClient.RetrievalModeAuto;
        using CancellationTokenSource cancellation = new();
        _cancellation = cancellation;
        RaiseSearching();
        Stopwatch stopwatch = Stopwatch.StartNew();
        bool answered = false;
        try
        {
            SearchResponse response = await _client!.SearchAsync(
                query, Section, Source.Kind, requestedMode, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            stopwatch.Stop();
            ClearResults();
            foreach (SearchHit hit in response.Results) { Results.Add(hit); }
            Selected = Results.Count > 0 ? Results[0] : null;
            _answeredQuery = query;
            _lastSearchSucceeded = true;
            DegradedNote = !response.Degraded || Results.Count == 0 ? string.Empty
                : response.Mode == VectorOnlyMode ? UiStrings.SearchDegraded : UiStrings.SearchDegradedMethod;
            SetStatus(UiStrings.FormatSearchResults(Results.Count, stopwatch.Elapsed));
            if (revision != _criteriaRevision)
            {
                if (Results.Count > 0) { ShowStale(); }
                else { _lastSearchSucceeded = false; SetStatus(UiStrings.SearchReady); }
            }

            OnPropertyChanged(nameof(HasNoResults));
            answered = true;
        }
        catch (OperationCanceledException) { Fail(UiStrings.SearchCancelled); }
        catch (TimeoutException) { Fail(UiStrings.SearchTimeout); }
        catch (Exception exception) when (exception is IOException or InvalidDataException or
            System.Text.Json.JsonException or ArgumentException)
        {
            FileLogger.Error("Search response could not be read", exception);
            Fail(UiStrings.SearchFailed);
        }
        finally
        {
            _cancellation = null;
            RaiseSearching();
        }

        if (answered) { PrepareService(SearchServiceTrigger.SearchAnswered); }
    }

    private void RaiseSearching()
    {
        _cancel.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsSearching));
        OnPropertyChanged(nameof(IsIdle));
    }

    // Not awaited: the starter never throws and nothing is shown.
    private void PrepareService(SearchServiceTrigger trigger)
    {
        if (_starter is not null && _service is not null)
        {
            _ = _starter.EnsureStartedAsync(_service, _serverConfig, trigger);
        }
    }

    internal static bool IsSafeTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target)) { return false; }
        if (Uri.TryCreate(target, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            return !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo);
        }

        return Path.IsPathFullyQualified(target) && !target.StartsWith(@"\\", StringComparison.Ordinal) &&
            Path.GetExtension(target).ToLowerInvariant() is ".md" or ".pdf" or ".txt" && File.Exists(target);
    }

    private Task OpenAsync()
    {
        if (IsSafeTarget(Selected?.OpenTarget))
        {
            try { Process.Start(ShellLauncher.CreateStartInfo(Selected!.OpenTarget!)); }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
            {
                FileLogger.Error("Search source could not be opened", exception);
                ActionNotice = UiStrings.SearchOpenFailed;
            }
        }

        return Task.CompletedTask;
    }
}

/// <summary>Pairs a stable source kind with its localized label.</summary>
public sealed record SourceChoice(string Kind, string Label);

/// <summary>Pairs a Cortex CLI/daemon retrieval mode token with its localized label.</summary>
public sealed record RetrievalModeChoice(string Mode, string Label);

/// <summary>Pairs a section, empty for all of them, with its label.</summary>
public sealed record SectionChoice(string Value, string Label);
