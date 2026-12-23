// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Invokes `cortex doctor --json` and `cortex register --yes --clients all --json` safely.</summary>
public sealed class CortexDoctorClient : ICortexDoctorClient
{
    private readonly IProcessRunner _processRunner;

    /// <summary>Initializes the client with a bounded process runner.</summary>
    public CortexDoctorClient(IProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    /// <inheritdoc />
    public async Task<DoctorReport> RunDoctorAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        // Doctor runs read-only MCP handshake warmup and client probes, so allow at least 30s.
        TimeSpan effectiveTimeout = timeout < AppConstants.MinimumDoctorTimeout ? AppConstants.MinimumDoctorTimeout : timeout;
        ProcessRunResult result = await RunJsonCommandAsync(
            cliPath,
            ["doctor", "--json"],
            effectiveTimeout,
            AppConstants.MaxDoctorOutputCharacters,
            "Cortex doctor",
            cancellationToken);
        return DoctorReport.Parse(result.StandardOutput);
    }

    /// <inheritdoc />
    public async Task<ClientRegistrationReport> RegisterAllClientsAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        // A run stopped halfway leaves only part of the clients connected, so allow at least 90s.
        TimeSpan effectiveTimeout = timeout < AppConstants.MinimumRegistrationTimeout
            ? AppConstants.MinimumRegistrationTimeout
            : timeout;
        ProcessRunResult result = await RunJsonCommandAsync(
            cliPath,
            ["register", "--yes", "--clients", "all", "--json"],
            effectiveTimeout,
            AppConstants.MaxProcessOutputCharacters,
            "Cortex register",
            cancellationToken);
        return ClientRegistrationReport.Parse(result.StandardOutput);
    }

    private async Task<ProcessRunResult> RunJsonCommandAsync(
        string cliPath,
        IReadOnlyList<string> arguments,
        TimeSpan timeout,
        int maxOutputCharacters,
        string label,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cliPath);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        ProcessRequest request = new(
            cliPath,
            arguments,
            timeout,
            maxOutputCharacters);
        ProcessRunResult result = await _processRunner.RunAsync(request, cancellationToken);
        if (result.TimedOut)
        {
            throw new CortexCliContractException(
                $"{label} exceeded the configured timeout.",
                outcomeUnknown: true,
                timedOut: true);
        }

        if (result.OutcomeUnknown)
        {
            throw new CortexCliContractException(
                $"{label} ended without a trustworthy outcome.",
                outcomeUnknown: true);
        }

        if (result.LaunchError is not null || result.ExitCode is null)
        {
            throw new CortexCliContractException($"{label} could not be started.");
        }

        // Both doctor and register return exit code 1 when checks or clients report FAIL
        // while still emitting their structured JSON document on standard output.
        if (result.ExitCode is not (AppConstants.CliExitSuccess or 1))
        {
            string detail = result.StandardError.Trim();
            string message = string.IsNullOrEmpty(detail)
                ? $"{label} failed with exit code {result.ExitCode}."
                : $"{label} failed with exit code {result.ExitCode}: {detail}";
            throw new CortexCliContractException(message);
        }

        return result;
    }
}
