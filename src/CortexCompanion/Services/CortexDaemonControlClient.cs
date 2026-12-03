// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Implements `cortex daemon status --json` and `cortex daemon stop --json` over the bounded process boundary.</summary>
public sealed class CortexDaemonControlClient : ICortexDaemonControlClient
{
    private const string StatusOperation = "daemon_status";
    private const string StopOperation = "daemon_stop";

    private static readonly JsonSerializerOptions ContractJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
    };

    private readonly IProcessRunner _processRunner;

    /// <summary>Initializes the client with a bounded process runner.</summary>
    public CortexDaemonControlClient(IProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    /// <inheritdoc />
    public async Task<DaemonStatusReport> GetDaemonStatusAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ProcessRunResult processResult = await RunAsync(
            cliPath,
            ["daemon", "status", "--json"],
            timeout,
            cancellationToken);
        if (processResult.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException("Cortex daemon status returned a nonzero exit code.");
        }

        DaemonStatusContract contract = DeserializeContract<DaemonStatusContract>(processResult.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, StatusOperation, StringComparison.Ordinal) ||
            contract.ProtocolVersion != AppConstants.DaemonProtocolVersion ||
            string.IsNullOrWhiteSpace(contract.Endpoint))
        {
            throw new CortexCliContractException("Cortex returned an incompatible daemon status contract.");
        }

        DaemonStateKind state = contract.State switch
        {
            "running" => DaemonStateKind.Running,
            "stopped" => DaemonStateKind.Stopped,
            "unavailable" => DaemonStateKind.Unavailable,
            _ => throw new CortexCliContractException("Cortex daemon status returned an unsupported state."),
        };

        if (contract.ConfiguredMode is not null && !ServerModeNames.IsValid(contract.ConfiguredMode))
        {
            throw new CortexCliContractException("Cortex daemon status returned an unsupported server mode.");
        }

        bool validRunningFields = state == DaemonStateKind.Running
            ? contract.Reason is null &&
              contract.Pid is > 0 &&
              !string.IsNullOrWhiteSpace(contract.ProductVersion) &&
              !string.IsNullOrWhiteSpace(contract.StartedAt) &&
              contract.UptimeSeconds is >= 0.0 &&
              contract.Sessions is >= 0 &&
              contract.InFlight is >= 0 &&
              contract.SyncRunning is not null &&
              contract.Draining is not null &&
              contract.IdleTimeoutSeconds is >= 0
            : contract.Pid is null &&
              contract.ProductVersion is null &&
              contract.StartedAt is null &&
              contract.UptimeSeconds is null &&
              contract.Sessions is null &&
              contract.InFlight is null &&
              contract.SyncRunning is null &&
              contract.Draining is null &&
              contract.IdleTimeoutSeconds is null &&
              (state == DaemonStateKind.Stopped
                  ? contract.Reason is null
                  : !string.IsNullOrWhiteSpace(contract.Reason));

        if (!validRunningFields)
        {
            throw new CortexCliContractException("Cortex daemon status returned an inconsistent payload.");
        }

        return new DaemonStatusReport(
            state,
            contract.State,
            contract.Reason,
            contract.Endpoint,
            contract.ConfiguredMode,
            contract.ProtocolVersion,
            contract.Pid,
            contract.ProductVersion,
            contract.StartedAt,
            contract.UptimeSeconds,
            contract.Sessions,
            contract.InFlight,
            contract.SyncRunning,
            contract.Draining,
            contract.IdleTimeoutSeconds);
    }

    /// <inheritdoc />
    public async Task<DaemonStopResult> StopDaemonAsync(
        string cliPath,
        bool wait,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> arguments = wait
            ? ["daemon", "stop", "--wait", "--json"]
            : ["daemon", "stop", "--json"];
        ProcessRunResult processResult = await RunAsync(cliPath, arguments, timeout, cancellationToken);
        DaemonStopContract contract = DeserializeContract<DaemonStopContract>(processResult.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, StopOperation, StringComparison.Ordinal) ||
            contract.Waited != wait ||
            string.IsNullOrWhiteSpace(contract.Endpoint))
        {
            throw new CortexCliContractException("Cortex returned an incompatible daemon stop contract.");
        }

        DaemonStopOutcomeKind outcome = contract.Outcome switch
        {
            "stopped" => DaemonStopOutcomeKind.Stopped,
            "stopping" => DaemonStopOutcomeKind.Stopping,
            "not_running" => DaemonStopOutcomeKind.NotRunning,
            "timeout" => DaemonStopOutcomeKind.Timeout,
            "unavailable" => DaemonStopOutcomeKind.Unavailable,
            _ => throw new CortexCliContractException("Cortex daemon stop returned an unsupported outcome."),
        };

        int expectedExitCode = outcome is DaemonStopOutcomeKind.Timeout or DaemonStopOutcomeKind.Unavailable
            ? AppConstants.CliExitError
            : AppConstants.CliExitSuccess;
        bool validReason = outcome is DaemonStopOutcomeKind.Timeout or DaemonStopOutcomeKind.Unavailable
            ? !string.IsNullOrWhiteSpace(contract.Reason)
            : contract.Reason is null;
        bool validWaitOutcome = !(wait && outcome == DaemonStopOutcomeKind.Stopping) &&
            !(!wait && outcome is DaemonStopOutcomeKind.Stopped or DaemonStopOutcomeKind.Timeout);
        if (processResult.ExitCode != expectedExitCode || !validReason || !validWaitOutcome)
        {
            throw new CortexCliContractException("Cortex daemon stop returned an incoherent outcome envelope.");
        }

        return new DaemonStopResult(outcome, contract.Outcome, contract.Reason, contract.Waited, contract.Endpoint);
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
                "Cortex daemon operation exceeded the configured timeout.",
                outcomeUnknown: true,
                timedOut: true);
        }

        if (result.OutcomeUnknown)
        {
            throw new CortexCliContractException(
                "Cortex daemon operation ended without a trustworthy outcome.",
                outcomeUnknown: true);
        }

        if (result.LaunchError is not null || result.ExitCode is null)
        {
            throw new CortexCliContractException("Cortex daemon operation could not be started.");
        }

        return result;
    }

    private static T DeserializeContract<T>(string json)
        where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(json, ContractJsonOptions)
                ?? throw new CortexCliContractException("Cortex returned an empty daemon document.");
        }
        catch (JsonException exception)
        {
            throw new CortexCliContractException("Cortex returned invalid daemon JSON.", exception);
        }
    }
}
