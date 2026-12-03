// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Implements the `[server]` configuration JSON contract on the bounded process boundary.</summary>
public sealed partial class CortexConfigClient
{
    private const string ServerConfigOperation = "config_server";
    private const string SetServerModeOperation = "config_set_server_mode";

    /// <inheritdoc />
    public async Task<ServerConfigSnapshot> GetServerConfigAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ProcessRunResult processResult = await RunAsync(
            cliPath,
            ["config", "server", "--json"],
            timeout,
            cancellationToken);
        if (processResult.ExitCode != AppConstants.CliExitSuccess)
        {
            throw new CortexCliContractException("Cortex config server returned a nonzero exit code.");
        }

        ServerConfigContract contract =
            DeserializeSectionRootDocument<ServerConfigContract>(processResult.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, ServerConfigOperation, StringComparison.Ordinal) ||
            !string.Equals(contract.Status, SucceededStatus, StringComparison.Ordinal))
        {
            throw new CortexCliContractException("Cortex returned an incompatible server-config contract.");
        }

        CortexCliError? error = ProjectSectionRootError(contract.Error);
        bool validValues = contract.Values is not null &&
            ServerModeNames.IsValid(contract.Values.Mode) &&
            contract.Values.IdleTimeoutSeconds >= 0;
        bool consistent = contract.IsValid
            ? error is null && validValues &&
              (contract.Present ? contract.ContentHash is not null : contract.ContentHash is null)
            : error is not null && contract.Values is null;
        if (!consistent || (contract.ContentHash is not null && !IsLowercaseSha256(contract.ContentHash)))
        {
            throw new CortexCliContractException("Cortex config server returned an inconsistent payload.");
        }

        ServerConfigValues? values = contract.Values is null
            ? null
            : new ServerConfigValues(contract.Values.Mode, contract.Values.IdleTimeoutSeconds);
        return new ServerConfigSnapshot(contract.Present, contract.ContentHash, contract.IsValid, values, error);
    }

    /// <inheritdoc />
    public async Task<ServerModeMutationResult> SetServerModeAsync(
        string cliPath,
        string mode,
        string expectedContentHash,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (!ServerModeNames.IsValid(mode))
        {
            throw new ArgumentException("Unsupported server mode.", nameof(mode));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(expectedContentHash);

        ProcessRunResult processResult = await RunAsync(
            cliPath,
            ["config", "set-server-mode", mode, "--json", "--expected-hash", expectedContentHash],
            timeout,
            cancellationToken);
        ServerModeMutationContract contract =
            DeserializeSectionRootDocument<ServerModeMutationContract>(processResult.StandardOutput);
        if (contract.ContractVersion != AppConstants.ConfigContractVersion ||
            !string.Equals(contract.Operation, SetServerModeOperation, StringComparison.Ordinal))
        {
            throw new CortexCliContractException("Cortex returned an incompatible server-mode contract.");
        }

        CortexConfigMutationStatus status = contract.Status switch
        {
            "succeeded" => CortexConfigMutationStatus.Succeeded,
            "unchanged" => CortexConfigMutationStatus.Unchanged,
            "conflict" => CortexConfigMutationStatus.Conflict,
            "locked" => CortexConfigMutationStatus.Locked,
            "failed" => CortexConfigMutationStatus.Failed,
            _ => throw new CortexCliContractException("Cortex server-mode mutation returned an unsupported status."),
        };
        CortexCliError? error = ProjectSectionRootError(contract.Error);
        if (!ExitCodeMatches(status, error, processResult.ExitCode) ||
            !ServerModeEnvelopeMatches(status, mode, contract, error) ||
            (contract.PreviousContentHash is not null && !IsLowercaseSha256(contract.PreviousContentHash)) ||
            (contract.ContentHash is not null && !IsLowercaseSha256(contract.ContentHash)))
        {
            throw new CortexCliContractException("Cortex server-mode mutation returned an incoherent result envelope.");
        }

        ServerConfigValues? values = contract.Values is null
            ? null
            : new ServerConfigValues(contract.Values.Mode, contract.Values.IdleTimeoutSeconds);
        return new ServerModeMutationResult(
            status,
            contract.Changed,
            contract.ContentHash,
            contract.RestartRequired,
            values,
            error);
    }

    private static bool ServerModeEnvelopeMatches(
        CortexConfigMutationStatus status,
        string requestedMode,
        ServerModeMutationContract contract,
        CortexCliError? error)
    {
        if (contract.Values is not null &&
            (!ServerModeNames.IsValid(contract.Values.Mode) || contract.Values.IdleTimeoutSeconds < 0))
        {
            return false;
        }

        bool sameHash = string.Equals(contract.PreviousContentHash, contract.ContentHash, StringComparison.Ordinal);
        return status switch
        {
            CortexConfigMutationStatus.Succeeded =>
                contract.Changed &&
                contract.ContentHash is not null &&
                !sameHash &&
                contract.BackupWritten == (contract.PreviousContentHash is not null) &&
                contract.RestartRequired &&
                error is null &&
                contract.Values is not null &&
                string.Equals(contract.Values.Mode, requestedMode, StringComparison.Ordinal),
            CortexConfigMutationStatus.Unchanged =>
                !contract.Changed &&
                contract.PreviousContentHash is not null &&
                sameHash &&
                !contract.BackupWritten &&
                !contract.RestartRequired &&
                error is null &&
                contract.Values is not null &&
                string.Equals(contract.Values.Mode, requestedMode, StringComparison.Ordinal),
            CortexConfigMutationStatus.Conflict or
            CortexConfigMutationStatus.Locked or
            CortexConfigMutationStatus.Failed =>
                !contract.Changed &&
                sameHash &&
                !contract.BackupWritten &&
                !contract.RestartRequired &&
                error is not null,
            _ => false,
        };
    }
}
