// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Implements `cortex stats` JSON queries and confirmed resets over the bounded process boundary.</summary>
public sealed class UsageStatsClient : IUsageStatsClient
{
    private const string StatsOperation = "stats";
    private const string ResetOperation = "stats_reset";
    private const string ExpectedPrivacyGuarantee = "local_only_no_content_no_pii";
    private const int MinWindowDays = 1;
    private const int MaxWindowDays = 3650;

    private static readonly JsonSerializerOptions ContractJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
    };

    private readonly IProcessRunner _processRunner;

    /// <summary>Initializes the client with a bounded process runner.</summary>
    public UsageStatsClient(IProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    /// <inheritdoc />
    public async Task<UsageStatsReport> GetStatsAsync(
        string cliPath,
        int? days,
        bool allTime,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (allTime && days is not null)
        {
            throw new ArgumentException("Window days cannot be combined with all-time aggregation.", nameof(days));
        }

        if (days is < MinWindowDays or > MaxWindowDays)
        {
            throw new ArgumentOutOfRangeException(nameof(days), "Window days must fall within Cortex bounds.");
        }

        List<string> arguments = ["stats"];
        if (allTime)
        {
            arguments.Add("--all");
        }
        else if (days is int windowDays)
        {
            arguments.Add("--days");
            arguments.Add(windowDays.ToString(CultureInfo.InvariantCulture));
        }

        arguments.Add("--json");

        ProcessRunResult result = await RunAsync(cliPath, arguments, timeout, cancellationToken);
        if (result.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException(FormatFailure("Cortex stats failed", result));
        }

        StatsReportContract contract = DeserializeContract<StatsReportContract>(result.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, StatsOperation, StringComparison.Ordinal) ||
            !string.Equals(contract.PrivacyGuarantee, ExpectedPrivacyGuarantee, StringComparison.Ordinal) ||
            contract.Window.AllTime != allTime ||
            contract.Storage.SchemaVersion != AppConstants.ConfigContractVersion ||
            contract.Storage.Bytes < 0 ||
            contract.Storage.RecordsTotal < 0 ||
            contract.Storage.RecordsInWindow < 0 ||
            contract.Storage.RecordsSkippedMalformed < 0 ||
            contract.Search.Total < 0 ||
            contract.Search.ZeroHitCount < 0 ||
            contract.Search.DegradedCount < 0 ||
            contract.Sync.Total < 0 ||
            contract.Sync.ErrorTotal < 0 ||
            string.IsNullOrWhiteSpace(contract.Window.ToUtc))
        {
            throw new CortexCliContractException("Cortex stats returned an incompatible or incoherent contract.");
        }

        return new UsageStatsReport(
            contract.Window.Days,
            contract.Window.AllTime,
            contract.Storage.Exists,
            contract.Storage.Bytes,
            contract.Storage.RecordsInWindow,
            contract.Search.Total,
            contract.Search.PerWeek,
            contract.Search.ZeroHitCount,
            contract.Search.ZeroHitRate,
            contract.Search.DegradedCount,
            contract.Search.LatencyMs.P50,
            contract.Search.LatencyMs.P95,
            contract.Sync.Total,
            contract.Sync.ErrorTotal,
            contract.Search.ByMode,
            contract.Search.BySurface);
    }

    /// <inheritdoc />
    public async Task<UsageStatsResetResult> ResetStatsAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ProcessRunResult result = await RunAsync(
            cliPath,
            ["stats", "--reset", "--yes", "--json"],
            timeout,
            cancellationToken);
        if (result.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException(FormatFailure("Cortex stats reset failed", result));
        }

        StatsResetContract contract = DeserializeContract<StatsResetContract>(result.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ResetOperation, StringComparison.Ordinal))
        {
            throw new CortexCliContractException("Cortex stats reset returned an incompatible contract.");
        }

        return new UsageStatsResetResult(contract.Removed);
    }

    private async Task<ProcessRunResult> RunAsync(
        string cliPath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cliPath);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ProcessRequest request = new(
            cliPath,
            arguments,
            timeout,
            AppConstants.MaxProcessOutputCharacters);
        ProcessRunResult result = await _processRunner.RunAsync(request, cancellationToken);
        if (result.TimedOut)
        {
            throw new CortexCliContractException(
                "Cortex stats operation exceeded the configured timeout.",
                outcomeUnknown: true,
                timedOut: true);
        }

        if (result.OutcomeUnknown)
        {
            throw new CortexCliContractException(
                "Cortex stats operation ended without a trustworthy outcome.",
                outcomeUnknown: true);
        }

        if (result.LaunchError is not null || result.ExitCode is null)
        {
            throw new CortexCliContractException("Cortex stats operation could not be started.");
        }

        return result;
    }

    private static string FormatFailure(string prefix, ProcessRunResult result)
    {
        string detail = result.StandardError.Trim();
        return string.IsNullOrEmpty(detail)
            ? $"{prefix} with exit code {result.ExitCode}."
            : $"{prefix} with exit code {result.ExitCode}: {detail}";
    }

    private static T DeserializeContract<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, ContractJsonOptions)
                ?? throw new CortexCliContractException("Cortex stats returned an empty document.");
        }
        catch (JsonException exception)
        {
            throw new CortexCliContractException("Cortex stats returned invalid JSON.", exception);
        }
    }
}
