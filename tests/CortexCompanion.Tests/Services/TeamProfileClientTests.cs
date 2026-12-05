// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class TeamProfileClientTests
{
    private const string CliPath = @"C:\Cortex\cortex.exe";
    private const string ProfilePath = @"C:\Profiles\team.toml";
    private static readonly string[] ValidateArguments = ["profile", "validate", ProfilePath, "--json"];
    private static readonly string[] ExportArguments = ["profile", "export", "--output", ProfilePath, "--json"];
    private static readonly string[] ApplyDryRunArguments =
        [
            "profile", "apply", ProfilePath, "--dry-run",
            "--include-connection-changes", "--allow-connection-change", "--json",
        ];
    private static readonly string[] ApplyReplaceArguments =
        ["profile", "apply", ProfilePath, "--replace-spaces", "--json"];
    private static readonly string[] ApplyAllowedArguments =
        ["profile", "apply", ProfilePath, "--allow-connection-change", "--json"];
    private static readonly TimeSpan ConfiguredTimeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public async Task ValidateHandlesValidExit0AndInvalidExit6JsonContracts()
    {
        const string ValidJson = """
            {
              "contract_version": 1,
              "operation": "profile_validate",
              "valid": true,
              "path": "C:\\Profiles\\team.toml",
              "name": "Engineering",
              "sections_count": 2,
              "confluence_spaces_count": 1,
              "errors": []
            }
            """;
        StubProcessRunner validRunner = new(ProcessRunResult.Completed(0, ValidJson, string.Empty));
        TeamProfileValidationResult valid = await new TeamProfileClient(validRunner)
            .ValidateAsync(CliPath, ProfilePath, ConfiguredTimeout);

        Assert.IsTrue(valid.IsValid);
        Assert.AreEqual("Engineering", valid.Name);
        Assert.AreEqual(2, valid.SectionsCount);
        CollectionAssert.AreEqual(ValidateArguments, validRunner.LastRequest!.Arguments.ToArray());

        const string InvalidJson = """
            {
              "contract_version": 1,
              "operation": "profile_validate",
              "valid": false,
              "path": "C:\\Profiles\\team.toml",
              "name": null,
              "sections_count": 0,
              "confluence_spaces_count": 0,
              "errors": ["invalid field"]
            }
            """;
        TeamProfileValidationResult invalid = await new TeamProfileClient(
            new StubProcessRunner(ProcessRunResult.Completed(AppConstants.CliExitInvalidInput, InvalidJson, string.Empty)))
            .ValidateAsync(CliPath, ProfilePath, ConfiguredTimeout);

        Assert.IsFalse(invalid.IsValid);
        Assert.HasCount(1, invalid.Errors);
    }

    [TestMethod]
    public async Task ExportWritesOutputArgumentAndProjectsWarnings()
    {
        const string Json = """
            {
              "contract_version": 1,
              "operation": "profile_export",
              "output_path": "C:\\Profiles\\team.toml",
              "toml": null,
              "name": null,
              "included_confluence": true,
              "warnings": ["Local section mounts omitted"]
            }
            """;
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, Json, string.Empty));

        TeamProfileExportResult exported = await new TeamProfileClient(runner)
            .ExportAsync(CliPath, ProfilePath, ConfiguredTimeout);

        Assert.AreEqual(ProfilePath, exported.OutputPath);
        Assert.IsTrue(exported.IncludedConfluence);
        Assert.HasCount(1, exported.Warnings);
        CollectionAssert.AreEqual(ExportArguments, runner.LastRequest!.Arguments.ToArray());
    }

    [TestMethod]
    public async Task ApplySupportsDryRunAndReplaceSpacesAndRefusesStderrFailures()
    {
        const string DryRunJson = """
            {
              "contract_version": 1,
              "operation": "profile_apply",
              "dry_run": true,
              "profile_path": "C:\\Profiles\\team.toml",
              "profile_name": "Engineering",
              "config_changed": true,
              "confluence_changed": true,
              "spaces_added": 2,
              "spaces_updated": 1,
              "spaces_preserved": 0,
              "restart_required": false,
              "reindex_required": true,
              "next_steps": ["Run cortex sync"],
              "connection_changes": { "base_url": null, "credential_target": null }
            }
            """;
        StubProcessRunner dryRunner = new(ProcessRunResult.Completed(0, DryRunJson, string.Empty));
        TeamProfileApplyResult dry = await new TeamProfileClient(dryRunner)
            .ApplyAsync(
                CliPath, ProfilePath, dryRun: true, replaceSpaces: false, allowConnectionChange: false, ConfiguredTimeout);

        Assert.IsTrue(dry.DryRun);
        Assert.AreEqual(2, dry.SpacesAdded);
        CollectionAssert.AreEqual(ApplyDryRunArguments, dryRunner.LastRequest!.Arguments.ToArray());

        const string ReplaceJson = """
            {
              "contract_version": 1,
              "operation": "profile_apply",
              "dry_run": false,
              "profile_path": "C:\\Profiles\\team.toml",
              "profile_name": "Engineering",
              "config_changed": false,
              "confluence_changed": true,
              "spaces_added": 1,
              "spaces_updated": 0,
              "spaces_preserved": 0,
              "restart_required": true,
              "reindex_required": false,
              "next_steps": []
            }
            """;
        StubProcessRunner applyRunner = new(ProcessRunResult.Completed(0, ReplaceJson, string.Empty));
        TeamProfileApplyResult applied = await new TeamProfileClient(applyRunner)
            .ApplyAsync(
                CliPath, ProfilePath, dryRun: false, replaceSpaces: true, allowConnectionChange: false, ConfiguredTimeout);

        Assert.IsFalse(applied.DryRun);
        Assert.IsTrue(applied.RestartRequired);
        CollectionAssert.AreEqual(ApplyReplaceArguments, applyRunner.LastRequest!.Arguments.ToArray());

        TeamProfileClient conflictClient = new(new StubProcessRunner(
            ProcessRunResult.Completed(AppConstants.CliExitConflict, string.Empty, "Cortex profile conflict")));

        CortexCliContractException thrown = await Assert.ThrowsAsync<CortexCliContractException>(
            () => conflictClient.ApplyAsync(
                CliPath, ProfilePath, dryRun: false, replaceSpaces: false, allowConnectionChange: false, ConfiguredTimeout));

        Assert.Contains("conflict", thrown.Message, StringComparison.Ordinal);
        Assert.AreEqual(AppConstants.CliExitConflict, thrown.Data[AppConstants.ProfileFailureExitCodeKey]);
        Assert.AreEqual(
            "Cortex profile conflict",
            thrown.Data[AppConstants.ProfileFailureStandardErrorKey]);
    }

    [TestMethod]
    public async Task DryRunParsesNullConnectionChangesAsUnchanged()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": null, \"credential_target\": null }"), string.Empty));

        TeamProfileApplyResult preview = await new TeamProfileClient(runner)
            .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout);

        Assert.IsNotNull(preview.ConnectionChanges);
        Assert.IsFalse(preview.ConnectionChanges.HasChanges);
        Assert.IsFalse(preview.ChangesConnection);
    }

    [TestMethod]
    public async Task DryRunParsesFreshConfigWithNullOldValue()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": { \"old\": null, \"new\": \"https://wiki-b.example\" }, \"credential_target\": null }"),
            string.Empty));

        TeamProfileApplyResult preview = await new TeamProfileClient(runner)
            .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout);

        Assert.IsTrue(preview.ChangesConnection);
        Assert.IsNull(preview.ConnectionChanges!.BaseUrl!.Old);
        Assert.AreEqual("https://wiki-b.example", preview.ConnectionChanges.BaseUrl.New);
        Assert.IsNull(preview.ConnectionChanges.CredentialTarget);
    }

    [TestMethod]
    public async Task DryRunParsesBothChangedFields()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": { \"old\": \"https://wiki-a.example\", \"new\": \"https://wiki-b.example\" }, " +
            "\"credential_target\": { \"old\": \"personal-pat\", \"new\": \"git:https://github.com\" } }"),
            string.Empty));

        TeamProfileApplyResult preview = await new TeamProfileClient(runner)
            .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout);

        Assert.IsTrue(preview.ChangesConnection);
        Assert.AreEqual(
            new TeamProfileConnectionChange("https://wiki-a.example", "https://wiki-b.example"),
            preview.ConnectionChanges!.BaseUrl);
        Assert.AreEqual(
            new TeamProfileConnectionChange("personal-pat", "git:https://github.com"),
            preview.ConnectionChanges.CredentialTarget);
    }

    [TestMethod]
    public async Task DryRunWithoutConnectionChangesKeyIsRefused()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(null), string.Empty));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => new TeamProfileClient(runner)
                .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout));
    }

    [TestMethod]
    public async Task DryRunRefusesUnknownKeyInsideConnectionChanges()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": null, \"credential_target\": null, \"extra\": 1 }"), string.Empty));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => new TeamProfileClient(runner)
                .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout));
    }

    [TestMethod]
    public async Task DryRunRefusesChangeWithoutNewValue()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": { \"old\": \"https://wiki-a.example\" }, \"credential_target\": null }"),
            string.Empty));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => new TeamProfileClient(runner)
                .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout));
    }

    [TestMethod]
    public async Task DryRunPassesBothConnectionFlagsEvenWhenConsentIsFalse()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, DryRunDocument(
            "{ \"base_url\": null, \"credential_target\": null }"), string.Empty));

        await new TeamProfileClient(runner)
            .ApplyAsync(CliPath, ProfilePath, true, false, false, ConfiguredTimeout);

        CollectionAssert.AreEqual(ApplyDryRunArguments, runner.LastRequest!.Arguments.ToArray());
    }

    [TestMethod]
    public async Task RealApplyPassesAllowFlagOnlyAfterConfirmedChange()
    {
        StubProcessRunner allowed = new(ProcessRunResult.Completed(0, ApplyDocument(), string.Empty));
        await new TeamProfileClient(allowed)
            .ApplyAsync(CliPath, ProfilePath, false, false, true, ConfiguredTimeout);
        CollectionAssert.AreEqual(ApplyAllowedArguments, allowed.LastRequest!.Arguments.ToArray());

        StubProcessRunner plain = new(ProcessRunResult.Completed(0, ApplyDocument(), string.Empty));
        await new TeamProfileClient(plain)
            .ApplyAsync(CliPath, ProfilePath, false, false, false, ConfiguredTimeout);
        CollectionAssert.DoesNotContain(plain.LastRequest!.Arguments.ToArray(), "--allow-connection-change");
        CollectionAssert.DoesNotContain(plain.LastRequest.Arguments.ToArray(), "--include-connection-changes");
    }

    [TestMethod]
    public async Task RealApplyRefusesUnrequestedConnectionChanges()
    {
        string json = ApplyDocument().Replace(
            "\"next_steps\": []",
            "\"next_steps\": [], \"connection_changes\": { \"base_url\": null, \"credential_target\": null }",
            StringComparison.Ordinal);
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, json, string.Empty));

        await Assert.ThrowsAsync<CortexCliContractException>(
            () => new TeamProfileClient(runner)
                .ApplyAsync(CliPath, ProfilePath, false, false, false, ConfiguredTimeout));
    }

    [TestMethod]
    public async Task RefusalExitCarriesExitCodeAndStandardErrorForTheLocalizedMapping()
    {
        const string Refusal = "Cortex profile error: Profile changes the Confluence connection";
        StubProcessRunner runner = new(ProcessRunResult.Completed(AppConstants.CliExitInvalidInput, string.Empty, Refusal));

        CortexCliContractException thrown = await Assert.ThrowsAsync<CortexCliContractException>(
            () => new TeamProfileClient(runner)
                .ApplyAsync(CliPath, ProfilePath, false, false, false, ConfiguredTimeout));

        Assert.AreEqual(AppConstants.CliExitInvalidInput, thrown.Data[AppConstants.ProfileFailureExitCodeKey]);
        Assert.AreEqual(Refusal, thrown.Data[AppConstants.ProfileFailureStandardErrorKey]);
    }

    private static string DryRunDocument(string? connectionChanges) =>
        $$"""
        {
          "contract_version": 1,
          "operation": "profile_apply",
          "dry_run": true,
          "profile_path": "C:\\Profiles\\team.toml",
          "profile_name": "Engineering",
          "config_changed": false,
          "confluence_changed": true,
          "spaces_added": 0,
          "spaces_updated": 0,
          "spaces_preserved": 0,
          "restart_required": false,
          "reindex_required": false,
          "next_steps": []{{(connectionChanges is null ? string.Empty : $", \"connection_changes\": {connectionChanges}")}}
        }
        """;

    private static string ApplyDocument() =>
        """
        {
          "contract_version": 1,
          "operation": "profile_apply",
          "dry_run": false,
          "profile_path": "C:\\Profiles\\team.toml",
          "profile_name": "Engineering",
          "config_changed": false,
          "confluence_changed": true,
          "spaces_added": 0,
          "spaces_updated": 0,
          "spaces_preserved": 0,
          "restart_required": false,
          "reindex_required": false,
          "next_steps": []
        }
        """;
}
