// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Interfaces;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

public sealed partial class SettingsViewModelTests
{
    // A day before now or a day after: the settings file of the test is written now.
    [TestMethod]
    [DataRow(1, SourceNotice.None)]
    [DataRow(-1, SourceNotice.SourcesChanged)]
    public async Task MySourcesFollowsTheRuleOfHomeAfterAPartialDownload(int attemptDays, SourceNotice expected)
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new()
        {
            Pages = () => Task.FromResult(SourcesStubs.Read("100")),
            Status = new() { ContractVersion = 1, SelectionCurrent = false, Status = "degraded" },
        };
        (PagesViewModel pages, _, string config) =
            await SourcesStubs.PagesAsync(temporary.Path, client, initialize: false);
        string health = Path.Combine(temporary.Path, "health.json");
        string attempt = DateTimeOffset.UtcNow.AddDays(attemptDays)
            .ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
        await File.WriteAllTextAsync(health, $$"""
            {"schema_version":1,"source_kind":"doc","last_attempt_at":"{{attempt}}",
            "last_success_at":"{{attempt}}","remote_cursor":null,"auth_expires_at":"2090-01-01T00:00:00+00:00",
            "status":"degraded","error_code":"partial_failure","action_required":null,
            "counts":{"seen":5,"converted":4,"failed":1,"carry_forward":0,"tombstones":0}
            }
            """);
        IngestionPathResolution publication = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
            IngestionPathOrigin.Default, "default", health);
        string cli = temporary.CreateFakeCli();
        await using SyncViewModel sync = new(new GuidedRunCoordinator(temporary.Path, 0), cli, config, publication, []);
        TestContext context = await CreateInitializedContextAsync(temporary, cli, sync, pages: pages);
        MainViewModel main = new(context.Coordinator, context.ViewModel);
        await sync.InitializeAsync(false, CancellationToken.None);
        Assert.IsNotNull(sync.LastHealth, "The health record of the test is read.");

        await main.Pages.InitializeAsync(isReadOnly: false);

        Assert.AreEqual(expected, main.Pages.Notice, main.Pages.NoticeText);
    }

    [TestMethod]
    public void ANewHealthRecordRaisesTheNoticeAgain()
    {
        PagesViewModel pages = new(null, null, null, null, null, []);
        typeof(PagesViewModel)
            .GetField("_settingsWrittenAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(pages, (DateTimeOffset?)DateTimeOffset.UnixEpoch);
        List<string?> raised = [];
        pages.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        pages.SetLastDownload(new IngestionHealthSnapshot
        {
            SchemaVersion = 1,
            SourceKind = "doc",
            LastAttemptAt = DateTimeOffset.UtcNow,
            Status = "degraded",
            ErrorCode = "partial_failure",
            Counts = new() { Seen = 1, Converted = 0, Failed = 1, CarryForward = 0, Tombstones = 0 },
        });

        CollectionAssert.Contains(raised, nameof(PagesViewModel.Notice));
    }

    [TestMethod]
    public async Task AGoodReadOfMySourcesReadsTheTokenPlaceAgain()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new() { Pages = () => Task.FromResult(SourcesStubs.Failure()) };
        (PagesViewModel pages, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client, initialize: false);
        RepairedTargets targets = new();
        TestContext context = await CreateInitializedContextAsync(
            temporary, temporary.CreateFakeCli(), pages: pages, targets: targets);
        SettingsViewModel settings = context.ViewModel;
        Assert.IsFalse(settings.CanStoreConfluenceCredential, "The damaged file names no place.");
        targets.Target = "cortex-confluence";
        int reads = targets.Reads;

        await pages.InitializeAsync(isReadOnly: false);
        await settings.CredentialTargetRead;
        Assert.AreEqual(reads, targets.Reads, "A read with an error of its own changes nothing.");

        client.Pages = () => Task.FromResult(SourcesStubs.Read("100"));
        await SourcesStubs.ExecuteAsync(pages.RefreshCommand);
        await settings.CredentialTargetRead;
        Assert.IsTrue(settings.CanStoreConfluenceCredential);

        await SourcesStubs.ExecuteAsync(pages.RefreshCommand);
        await settings.CredentialTargetRead;
        Assert.AreEqual(reads + 1, targets.Reads, "A known place is not read again.");
    }

    private sealed class RepairedTargets : IConfluenceCredentialTargetProvider
    {
        public string? Target { get; set; }

        public int Reads { get; private set; }

        public Task<string?> GetTargetAsync(string cliPath, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(Target);
        }
    }
}
