// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class HistoryViewModelStatsTests
{
    [TestMethod]
    public async Task RefreshLoadsWindowStatsSwitchesToAllTimeAndConfirmsReset()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        StubStatsClient statsClient = new();
        StubResetConfirmation confirmations = new(accept: true);
        HistoryViewModel viewModel = new(
            new OperationHistoryReader(new AppPaths(temporary.Path)),
            statsClient,
            confirmations);

        Assert.IsFalse(viewModel.RefreshStatsCommand.CanExecute(null));
        Assert.IsFalse(viewModel.ResetStatsCommand.CanExecute(null));
        Assert.AreEqual(UiStrings.HistoryStatsUnavailable, viewModel.StatsStatusText);

        viewModel.UpdateRuntime(cli, isCliReady: true, TimeSpan.FromSeconds(10));
        Assert.IsTrue(viewModel.RefreshStatsCommand.CanExecute(null));

        await ((AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);

        Assert.AreEqual(1, statsClient.GetCount);
        Assert.IsFalse(statsClient.LastAllTime);
        Assert.AreEqual(30, statsClient.LastDays);
        Assert.IsTrue(viewModel.HasStatsDetails);
        Assert.IsTrue(viewModel.ResetStatsCommand.CanExecute(null));
        Assert.Contains(UiStrings.FormatLabelledValue(UiStrings.HistoryStatsModeHybrid, "4"), viewModel.StatsBreakdownText, StringComparison.Ordinal);

        viewModel.SelectedStatsWindow = viewModel.StatsWindowOptions.First(option => option.AllTime);
        await Task.Delay(50);

        Assert.IsTrue(statsClient.GetCount >= 2);
        Assert.IsTrue(statsClient.LastAllTime);
        Assert.IsNull(statsClient.LastDays);

        await ((AsyncRelayCommand)viewModel.ResetStatsCommand).ExecuteAsync(null);

        Assert.AreEqual(1, confirmations.Count);
        Assert.AreEqual(1, statsClient.ResetCount);
        Assert.IsFalse(viewModel.ResetStatsCommand.CanExecute(null));
        Assert.AreEqual(UiStrings.HistoryStatsResetDone, viewModel.StatsStatusText);
    }

    private sealed class StubStatsClient : IUsageStatsClient
    {
        private bool _exists = true;
        public int GetCount { get; private set; }
        public int ResetCount { get; private set; }
        public int? LastDays { get; private set; }
        public bool LastAllTime { get; private set; }

        public Task<UsageStatsReport> GetStatsAsync(
            string cliPath,
            int? days,
            bool allTime,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            GetCount++;
            LastDays = days;
            LastAllTime = allTime;
            if (!_exists)
            {
                return Task.FromResult(new UsageStatsReport(
                    days, allTime, false, 0, 0, 0, 0.0, 0, null, 0, null, null, 0, 0,
                    new Dictionary<string, int>(), new Dictionary<string, int>()));
            }

            return Task.FromResult(new UsageStatsReport(
                days,
                allTime,
                true,
                512,
                allTime ? 8 : 5,
                allTime ? 7 : 4,
                1.5,
                1,
                0.25,
                0,
                32,
                91,
                1,
                0,
                new Dictionary<string, int> { ["hybrid"] = 4 },
                new Dictionary<string, int> { ["companion"] = 4 }));
        }

        public Task<UsageStatsResetResult> ResetStatsAsync(
            string cliPath,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            ResetCount++;
            _exists = false;
            return Task.FromResult(new UsageStatsResetResult(true));
        }
    }

    private sealed class StubResetConfirmation(bool accept) : IUsageStatsConfirmationService
    {
        public int Count { get; private set; }

        public bool ConfirmReset()
        {
            Count++;
            return accept;
        }
    }
}
