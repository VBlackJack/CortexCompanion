// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Implements `cortex profile` validation, export, preview, and apply over the bounded process boundary.</summary>
public sealed class TeamProfileClient : ITeamProfileClient
{
    private const string ValidateOperation = "profile_validate";
    private const string ExportOperation = "profile_export";
    private const string ApplyOperation = "profile_apply";

    private static readonly JsonSerializerOptions ContractJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
    };

    private readonly IProcessRunner _processRunner;

    /// <summary>Initializes the client with a bounded process runner.</summary>
    public TeamProfileClient(IProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    /// <inheritdoc />
    public async Task<TeamProfileValidationResult> ValidateAsync(
        string cliPath,
        string profilePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        ProcessRunResult result = await RunAsync(
            cliPath,
            ["profile", "validate", profilePath, "--json"],
            timeout,
            cancellationToken);
        if (result.ExitCode is not (AppConstants.CliExitSuccess or AppConstants.CliExitInvalidInput))
        {
            throw new CortexCliContractException(FormatFailure("Cortex profile validate failed", result));
        }

        ProfileValidateContract contract = DeserializeContract<ProfileValidateContract>(result.StandardOutput);
        bool expectedValid = result.ExitCode == AppConstants.CliExitSuccess;
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ValidateOperation, StringComparison.Ordinal) ||
            contract.IsValid != expectedValid ||
            string.IsNullOrWhiteSpace(contract.Path) ||
            contract.SectionsCount < 0 ||
            contract.ConfluenceSpacesCount < 0 ||
            (!contract.IsValid && contract.Errors.Count == 0))
        {
            throw new CortexCliContractException("Cortex profile validate returned an incoherent contract.");
        }

        return new TeamProfileValidationResult(
            contract.IsValid,
            contract.Path,
            contract.Name,
            contract.SectionsCount,
            contract.ConfluenceSpacesCount,
            contract.Errors);
    }

    /// <inheritdoc />
    public async Task<TeamProfileExportResult> ExportAsync(
        string cliPath,
        string outputPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ProcessRunResult result = await RunAsync(
            cliPath,
            ["profile", "export", "--output", outputPath, "--json"],
            timeout,
            cancellationToken);
        if (result.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException(FormatFailure("Cortex profile export failed", result));
        }

        ProfileExportContract contract = DeserializeContract<ProfileExportContract>(result.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ExportOperation, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(contract.OutputPath) ||
            contract.Toml is not null)
        {
            throw new CortexCliContractException("Cortex profile export returned an incompatible contract.");
        }

        return new TeamProfileExportResult(
            contract.OutputPath,
            contract.Name,
            contract.IncludedConfluence,
            contract.Warnings);
    }

    /// <inheritdoc />
    public async Task<TeamProfileApplyResult> ApplyAsync(
        string cliPath,
        string profilePath,
        bool dryRun,
        bool replaceSpaces,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profilePath);
        List<string> arguments = ["profile", "apply", profilePath];
        if (dryRun)
        {
            arguments.Add("--dry-run");
        }

        if (replaceSpaces)
        {
            arguments.Add("--replace-spaces");
        }

        arguments.Add("--json");

        ProcessRunResult result = await RunAsync(cliPath, arguments, timeout, cancellationToken);
        if (result.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException(FormatFailure("Cortex profile apply failed", result));
        }

        ProfileApplyContract contract = DeserializeContract<ProfileApplyContract>(result.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ApplyOperation, StringComparison.Ordinal) ||
            contract.DryRun != dryRun ||
            string.IsNullOrWhiteSpace(contract.ProfilePath) ||
            contract.SpacesAdded < 0 ||
            contract.SpacesUpdated < 0 ||
            contract.SpacesPreserved < 0)
        {
            throw new CortexCliContractException("Cortex profile apply returned an incompatible contract.");
        }

        return new TeamProfileApplyResult(
            contract.DryRun,
            contract.ProfilePath,
            contract.ProfileName,
            contract.ConfigChanged,
            contract.ConfluenceChanged,
            contract.SpacesAdded,
            contract.SpacesUpdated,
            contract.SpacesPreserved,
            contract.RestartRequired,
            contract.ReindexRequired,
            contract.NextSteps);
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
                "Cortex profile operation exceeded the configured timeout.",
                outcomeUnknown: true,
                timedOut: true);
        }

        if (result.OutcomeUnknown)
        {
            throw new CortexCliContractException(
                "Cortex profile operation ended without a trustworthy outcome.",
                outcomeUnknown: true);
        }

        if (result.LaunchError is not null || result.ExitCode is null)
        {
            throw new CortexCliContractException("Cortex profile operation could not be started.");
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
                ?? throw new CortexCliContractException("Cortex profile returned an empty document.");
        }
        catch (JsonException exception)
        {
            throw new CortexCliContractException("Cortex profile returned invalid JSON.", exception);
        }
    }
}
