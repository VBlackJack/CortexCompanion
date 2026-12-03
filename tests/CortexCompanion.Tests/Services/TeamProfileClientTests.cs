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
        ["profile", "apply", ProfilePath, "--dry-run", "--json"];
    private static readonly string[] ApplyReplaceArguments =
        ["profile", "apply", ProfilePath, "--replace-spaces", "--json"];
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
              "next_steps": ["Run cortex sync"]
            }
            """;
        StubProcessRunner dryRunner = new(ProcessRunResult.Completed(0, DryRunJson, string.Empty));
        TeamProfileApplyResult dry = await new TeamProfileClient(dryRunner)
            .ApplyAsync(CliPath, ProfilePath, dryRun: true, replaceSpaces: false, ConfiguredTimeout);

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
            .ApplyAsync(CliPath, ProfilePath, dryRun: false, replaceSpaces: true, ConfiguredTimeout);

        Assert.IsFalse(applied.DryRun);
        Assert.IsTrue(applied.RestartRequired);
        CollectionAssert.AreEqual(ApplyReplaceArguments, applyRunner.LastRequest!.Arguments.ToArray());

        TeamProfileClient conflictClient = new(new StubProcessRunner(
            ProcessRunResult.Completed(AppConstants.CliExitConflict, string.Empty, "Cortex profile conflict")));

        CortexCliContractException thrown = await Assert.ThrowsAsync<CortexCliContractException>(
            () => conflictClient.ApplyAsync(CliPath, ProfilePath, dryRun: false, replaceSpaces: false, ConfiguredTimeout));

        Assert.Contains("conflict", thrown.Message, StringComparison.Ordinal);
    }
}
