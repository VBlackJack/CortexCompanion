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
    private const string AllowConnectionChangeFlag = "--allow-connection-change";
    private const string IncludeConnectionChangesFlag = "--include-connection-changes";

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
            throw CreateFailure("Cortex profile validate failed", result);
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
            throw CreateFailure("Cortex profile export failed", result);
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
        bool allowConnectionChange,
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

        if (dryRun)
        {
            // The preview must report a connection change instead of failing on it: the real
            // apply, run only after the user confirmed, is the call that decides consent.
            arguments.Add(IncludeConnectionChangesFlag);
            arguments.Add(AllowConnectionChangeFlag);
        }
        else if (allowConnectionChange)
        {
            arguments.Add(AllowConnectionChangeFlag);
        }

        arguments.Add("--json");

        ProcessRunResult result = await RunAsync(cliPath, arguments, timeout, cancellationToken);
        if (result.ExitCode != AppConstants.CliExitSuccess)
        {
            throw CreateFailure("Cortex profile apply failed", result);
        }

        ProfileApplyContract contract = DeserializeContract<ProfileApplyContract>(result.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ApplyOperation, StringComparison.Ordinal) ||
            contract.DryRun != dryRun ||
            string.IsNullOrWhiteSpace(contract.ProfilePath) ||
            contract.SpacesAdded < 0 ||
            contract.SpacesUpdated < 0 ||
            contract.SpacesPreserved < 0 ||
            (dryRun && contract.ConnectionChanges is null) ||
            (!dryRun && contract.ConnectionChanges is not null))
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
            contract.NextSteps,
            ProjectConnectionChanges(contract.ConnectionChanges));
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

    private static TeamProfileConnectionChanges? ProjectConnectionChanges(ProfileConnectionChangesContract? contract)
    {
        if (contract is null)
        {
            return null;
        }

        return new TeamProfileConnectionChanges(
            ProjectConnectionChange(contract.BaseUrl),
            ProjectConnectionChange(contract.CredentialTarget));
    }

    private static TeamProfileConnectionChange? ProjectConnectionChange(ProfileConnectionChangeContract? contract)
    {
        if (contract is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(contract.New))
        {
            throw new CortexCliContractException("Cortex profile apply returned an incompatible contract.");
        }

        return new TeamProfileConnectionChange(contract.Old, contract.New);
    }

    private static CortexCliContractException CreateFailure(string prefix, ProcessRunResult result)
    {
        string detail = result.StandardError.Trim();
        string message = string.IsNullOrEmpty(detail)
            ? $"{prefix} with exit code {result.ExitCode}."
            : $"{prefix} with exit code {result.ExitCode}: {detail}";
        CortexCliContractException exception = new(message);

        // The message is English and carries raw CLI text, so it only reaches the log. The
        // exit code and the standard error travel separately for the localized mapping.
        exception.Data[AppConstants.ProfileFailureExitCodeKey] = result.ExitCode;
        exception.Data[AppConstants.ProfileFailureStandardErrorKey] = result.StandardError;
        return exception;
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
