// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Presents bounded historical evidence, anonymized local usage metrics, and recovery navigation.</summary>
public sealed class HistoryViewModel : ViewModelBase
{
    private readonly OperationHistoryReader _reader;
    private readonly IUsageStatsClient? _statsClient;
    private readonly IUsageStatsConfirmationService? _statsConfirmations;
    private readonly IReadOnlyList<StatsWindowOption> _statsWindowOptions = CreateStatsWindowOptions();
    private readonly AsyncRelayCommand _refreshStatsCommand;
    private readonly AsyncRelayCommand _resetStatsCommand;
    private StatsWindowOption _selectedStatsWindow;
    private UsageStatsReport? _statsReport;
    private string? _cliPath;
    private bool _isCliReady;
    private TimeSpan _cliTimeout = TimeSpan.FromSeconds(AppConstants.DefaultCliTimeoutSeconds);
    private bool _isStatsBusy;
    private bool _hasStatsDetails;
    private bool _isLoaded;
    private DateTime _shownOn;
    private string _status = string.Empty;
    private string _statsStatusText = UiStrings.HistoryStatsUnavailable;
    private string _statsLatencyText = string.Empty;
    private string _statsBreakdownText = string.Empty;

    /// <summary>Creates a history view model backed by local logs and optional CLI stats queries.</summary>
    public HistoryViewModel(
        OperationHistoryReader reader,
        IUsageStatsClient? statsClient = null,
        IUsageStatsConfirmationService? statsConfirmations = null,
        IClipboardService? clipboard = null)
    {
        IClipboardService copier = clipboard ?? new WpfClipboardService();
        CopyCommand = CreateReportedCommand<HistoryRow>(row =>
        {
            Copy(copier, row);
            return Task.CompletedTask;
        });
        Entries.CollectionChanged += OnEntriesChanged;
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _statsClient = statsClient;
        _statsConfirmations = statsConfirmations ?? new UsageStatsConfirmationService();
        _selectedStatsWindow = _statsWindowOptions[0];
        AsyncRelayCommand refresh = new(RefreshAsync);
        refresh.ExecutionFailed += (_, _) =>
        {
            _isLoaded = false;
            Entries.Clear();
            Status = UiStrings.HistoryReadFailed;
        };
        RefreshCommand = refresh;
        _refreshStatsCommand = CreateReportedCommand(RefreshStatsAsync, CanRefreshStats);
        _resetStatsCommand = CreateReportedCommand(ResetStatsAsync, CanResetStats);
    }

    /// <summary>Gets retained records, newest first.</summary>
    public ObservableCollection<OperationHistoryEntry> Entries { get; } = [];

    /// <summary>Gets the records said in words, in the same order.</summary>
    public ObservableCollection<HistoryRow> Rows { get; } = [];

    /// <summary>Gets whether the history was read and holds nothing.</summary>
    public bool IsEmpty => _isLoaded && Entries.Count == 0;

    /// <summary>Gets the command that copies the technical details of one row.</summary>
    public ICommand CopyCommand { get; }

    /// <summary>Gets or sets the clock of the dates said in words.</summary>
    internal Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.Now;

    /// <summary>Reads the newest documents run started by Companion, or null without a readable one.</summary>
    internal Task<OperationHistoryEntry?> ReadNewestDocumentsRunAsync(CancellationToken cancellationToken) =>
        _reader.ReadNewestDocumentsRunAsync(cancellationToken);

    private void Copy(IClipboardService copier, HistoryRow row)
    {
        ClearCopyNotices();
        try
        {
            copier.SetText(row.TechnicalDetails);
            row.CopyNotice = UiStrings.HistoryCopied;
        }
        catch (Exception exception) when (exception is ExternalException or InvalidOperationException)
        {
            FileLogger.Error("The technical details could not be copied", exception);
            row.CopyNotice = UiStrings.SearchCopyFailed;
        }
    }

    // Emptied first, also on the same row: a second copy is announced again.
    private void ClearCopyNotices()
    {
        foreach (HistoryRow row in Rows) { row.CopyNotice = string.Empty; }
    }

    private HistoryRow CreateRow(OperationHistoryEntry entry, int index) =>
        new(entry, index == 0, Clock(), index == 1 && Entries[0].Kind == HistoryKind.Documents);

    // What a row says of one record. The problems are an array, compared by reference, so only counted.
    private static (HistoryOutcome, DateTimeOffset?, DateTimeOffset?, int, int?, HistoryCounts?, int?) ContentOf(
        OperationHistoryEntry entry) =>
        (entry.Outcome, entry.StartedAt, entry.CompletedAt, entry.Problems.Count, entry.ErrorCount,
            entry.Counts, entry.PagesNotRead);

    // Rows stay when they can: an open "What happened" stays open and the focus stays where it is.
    private void Show(IReadOnlyList<OperationHistoryEntry> entries)
    {
        ClearCopyNotices();
        DateTime today = Clock().Date;
        // The dates are said in words, so another day rewrites them all.
        bool sameRuns = today == _shownOn && entries.Count == Entries.Count &&
            entries.Zip(Entries).All(pair => pair.First.Id == pair.Second.Id && pair.First.Kind == pair.Second.Kind);
        _shownOn = today;
        if (!sameRuns)
        {
            Entries.Clear();
            foreach (OperationHistoryEntry entry in entries) { Entries.Add(entry); }
            return;
        }

        for (int index = 0; index < entries.Count; index++)
        {
            if (ContentOf(entries[index]) != ContentOf(Entries[index])) { Entries[index] = entries[index]; }
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs eventArgs)
    {
        if (eventArgs is { Action: NotifyCollectionChangedAction.Add, NewItems: [OperationHistoryEntry added] } &&
            eventArgs.NewStartingIndex == Rows.Count)
        {
            Rows.Add(CreateRow(added, Rows.Count));
        }
        else if (eventArgs is { Action: NotifyCollectionChangedAction.Replace, NewItems: [OperationHistoryEntry changed] })
        {
            Rows[eventArgs.NewStartingIndex] = CreateRow(changed, eventArgs.NewStartingIndex);
        }
        else
        {
            Rows.Clear();
            foreach (OperationHistoryEntry entry in Entries) { Rows.Add(CreateRow(entry, Rows.Count)); }
        }

        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Gets the coverage or failure message for retained operation runs.</summary>
    public string Status { get => _status; private set => SetProperty(ref _status, value); }

    /// <summary>Reloads historical records and usage metrics without running a synchronization.</summary>
    public ICommand RefreshCommand { get; }

    /// <summary>Gets selectable look-back windows for local usage metrics.</summary>
    public IReadOnlyList<StatsWindowOption> StatsWindowOptions => _statsWindowOptions;

    /// <summary>Gets or sets the active look-back window and reloads usage metrics when changed.</summary>
    public StatsWindowOption SelectedStatsWindow
    {
        get => _selectedStatsWindow;
        set
        {
            if (SetProperty(ref _selectedStatsWindow, value) && CanRefreshStats())
            {
                RefreshStatsCommand.Execute(null);
            }
        }
    }

    /// <summary>Gets the live status or aggregated summary of local usage metrics.</summary>
    public string StatsStatusText { get => _statsStatusText; private set => SetProperty(ref _statsStatusText, value); }

    /// <summary>Gets formatted p50/p95 search latency text when measured.</summary>
    public string StatsLatencyText { get => _statsLatencyText; private set => SetProperty(ref _statsLatencyText, value); }

    /// <summary>Gets formatted mode and surface count breakdown when measured.</summary>
    public string StatsBreakdownText { get => _statsBreakdownText; private set => SetProperty(ref _statsBreakdownText, value); }

    /// <summary>Gets whether detailed usage metric counters are currently displayed.</summary>
    public bool HasStatsDetails { get => _hasStatsDetails; private set => SetProperty(ref _hasStatsDetails, value); }

    /// <summary>Gets whether a local statistics CLI operation is currently active.</summary>
    public bool IsStatsBusy
    {
        get => _isStatsBusy;
        private set
        {
            if (SetProperty(ref _isStatsBusy, value))
            {
                _refreshStatsCommand.RaiseCanExecuteChanged();
                _resetStatsCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Gets the command that refreshes local usage statistics on demand.</summary>
    public ICommand RefreshStatsCommand => _refreshStatsCommand;

    /// <summary>Gets the command that resets the local metrics file after explicit confirmation.</summary>
    public ICommand ResetStatsCommand => _resetStatsCommand;

    /// <summary>Updates the active verified Cortex CLI runtime used by local statistics queries.</summary>
    public void UpdateRuntime(string? cliPath, bool isCliReady, TimeSpan cliTimeout)
    {
        _cliPath = cliPath;
        _isCliReady = isCliReady && !string.IsNullOrWhiteSpace(cliPath);
        _cliTimeout = cliTimeout > TimeSpan.Zero
            ? cliTimeout
            : TimeSpan.FromSeconds(AppConstants.DefaultCliTimeoutSeconds);
        if (!_isCliReady)
        {
            ApplyStatsReport(null, UiStrings.HistoryStatsUnavailable);
        }

        _refreshStatsCommand.RaiseCanExecuteChanged();
        _resetStatsCommand.RaiseCanExecuteChanged();
    }

    private bool CanRefreshStats() =>
        !IsStatsBusy && _isCliReady && _statsClient is not null && !string.IsNullOrWhiteSpace(_cliPath);

    private bool CanResetStats() =>
        !IsStatsBusy &&
        _isCliReady &&
        _statsClient is not null &&
        !string.IsNullOrWhiteSpace(_cliPath) &&
        _statsReport is { StorageExists: true };

    private async Task RefreshAsync()
    {
        Status = UiStrings.HistoryLoading;
        IReadOnlyList<OperationHistoryEntry> entries = await _reader.ReadAsync(CancellationToken.None);
        Show(entries);
        _isLoaded = true;
        OnPropertyChanged(nameof(IsEmpty));
        Status = entries.Count == 0 ? UiStrings.HistoryEmpty : string.Empty;

        if (CanRefreshStats())
        {
            await RefreshStatsCoreAsync(CancellationToken.None);
        }
    }

    private async Task RefreshStatsAsync()
    {
        if (!CanRefreshStats())
        {
            return;
        }

        await RefreshStatsCoreAsync(CancellationToken.None);
    }

    private async Task RefreshStatsCoreAsync(CancellationToken cancellationToken)
    {
        if (_statsClient is null || string.IsNullOrWhiteSpace(_cliPath))
        {
            ApplyStatsReport(null, UiStrings.HistoryStatsUnavailable);
            return;
        }

        IsStatsBusy = true;
        StatsStatusText = UiStrings.HistoryStatsLoading;
        try
        {
            UsageStatsReport report = await _statsClient.GetStatsAsync(
                _cliPath,
                SelectedStatsWindow.Days,
                SelectedStatsWindow.AllTime,
                _cliTimeout,
                cancellationToken);
            ApplyStatsReport(report, null);
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex usage stats query failed", exception);
            ApplyStatsReport(null, exception.TimedOut ? UiStrings.SettingsConfigTimedOut : UiStrings.HistoryStatsReadFailed);
        }
        finally
        {
            IsStatsBusy = false;
        }
    }

    private async Task ResetStatsAsync()
    {
        if (!CanResetStats() || _statsClient is null || string.IsNullOrWhiteSpace(_cliPath))
        {
            return;
        }

        if (_statsConfirmations is not null && !_statsConfirmations.ConfirmReset())
        {
            StatsStatusText = UiStrings.HistoryStatsResetCancelled;
            return;
        }

        IsStatsBusy = true;
        try
        {
            UsageStatsResetResult resetResult = await _statsClient.ResetStatsAsync(
                _cliPath,
                _cliTimeout,
                CancellationToken.None);
            await RefreshStatsCoreAsync(CancellationToken.None);
            StatsStatusText = resetResult.Removed
                ? UiStrings.HistoryStatsResetDone
                : UiStrings.HistoryStatsResetAbsent;
        }
        catch (CortexCliContractException exception)
        {
            FileLogger.Error("Cortex usage stats reset failed", exception);
            StatsStatusText = UiStrings.HistoryStatsResetFailed;
        }
        finally
        {
            IsStatsBusy = false;
        }
    }

    private void ApplyStatsReport(UsageStatsReport? report, string? message)
    {
        _statsReport = report;
        if (report is null)
        {
            HasStatsDetails = false;
            StatsStatusText = message ?? UiStrings.HistoryStatsUnavailable;
            StatsLatencyText = string.Empty;
            StatsBreakdownText = string.Empty;
        }
        else if (report.RecordsInWindow == 0 && report.SearchTotal == 0 && report.SyncTotal == 0)
        {
            HasStatsDetails = false;
            StatsStatusText = UiStrings.HistoryStatsEmpty;
            StatsLatencyText = string.Empty;
            StatsBreakdownText = string.Empty;
        }
        else
        {
            HasStatsDetails = true;
            StatsStatusText = UiStrings.FormatHistoryStatsSummary(
                report.SearchTotal,
                report.SearchPerWeek.ToString("0.##", CultureInfo.CurrentCulture),
                report.ZeroHitCount,
                report.DegradedCount,
                report.SyncTotal,
                report.SyncErrorTotal);
            StatsLatencyText = report.SearchLatencyP50Ms is int p50 && report.SearchLatencyP95Ms is int p95
                ? UiStrings.FormatHistoryStatsLatency(p50, p95)
                : UiStrings.HistoryStatsLatencyUnavailable;
            StatsBreakdownText = UiStrings.FormatHistoryStatsBreakdown(
                FormatCountMap(report.SearchesByMode, DescribeMode),
                FormatCountMap(report.SearchesBySurface, DescribeSurface));
        }

        _resetStatsCommand.RaiseCanExecuteChanged();
    }

    private static string DescribeMode(string mode) => mode switch
    {
        "vector-only" => UiStrings.HistoryStatsModeVector,
        "hybrid" => UiStrings.HistoryStatsModeHybrid,
        "hybrid+rerank" => UiStrings.HistoryStatsModeRerank,
        _ => mode,
    };

    private static string DescribeSurface(string surface) => surface switch
    {
        "mcp" => UiStrings.HistoryStatsSurfaceMcp,
        "desktop" => UiStrings.HistoryStatsSurfaceDesktop,
        "cli" => UiStrings.HistoryStatsSurfaceCli,
        _ => surface,
    };

    private static string FormatCountMap(IReadOnlyDictionary<string, int> counts, Func<string, string> describe)
    {
        if (counts.Count == 0)
        {
            return UiStrings.HistoryStatsNoBreakdown;
        }

        return string.Join(
            UiStrings.ListSeparator,
            counts.Select(pair => UiStrings.FormatLabelledValue(
                describe(pair.Key),
                pair.Value.ToString(CultureInfo.CurrentCulture))));
    }

    private static IReadOnlyList<StatsWindowOption> CreateStatsWindowOptions() =>
    [
        new(false, 30, UiStrings.HistoryStatsWindow30Days),
        new(true, null, UiStrings.HistoryStatsWindowAllTime),
    ];
}
