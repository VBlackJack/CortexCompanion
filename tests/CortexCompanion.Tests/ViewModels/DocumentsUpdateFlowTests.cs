// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers the documents update on its own, without the application shell.</summary>
[TestClass]
public sealed class DocumentsUpdateFlowTests
{
    [TestMethod]
    [DataRow(0, 0, UpdateStage.Done)]
    [DataRow(5, 0, UpdateStage.DownloadFailed)]
    [DataRow(0, 5, UpdateStage.IndexFailed)]
    [DataRow(5, 5, UpdateStage.IndexFailed)]
    public async Task TheOutcomeFollowsBothStages(int downloadExit, int indexExit, UpdateStage expected)
    {
        using TemporaryDirectory temporary = new();
        await using Harness harness = await Harness.CreateAsync(temporary,
            new(Path.Combine(temporary.Path, "runs"), downloadExit) { LocalExit = indexExit });

        await harness.Flow.RunAsync(requireDownload: false);

        Assert.AreEqual(expected, harness.Flow.Stage);
        Assert.IsFalse(harness.Flow.IsRunning);
        Assert.AreEqual(1, harness.Runs.Indexes);
    }

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public async Task AStopInEitherStageEndsTheUpdateAsStopped(bool duringDownload, bool duringIndex)
    {
        using TemporaryDirectory temporary = new();
        await using Harness harness = await Harness.CreateAsync(temporary,
            new(Path.Combine(temporary.Path, "runs"), 0)
            { CollectionCancelled = duringDownload, IndexCancelled = duringIndex });

        await harness.Flow.RunAsync(requireDownload: false);

        Assert.AreEqual(UpdateStage.Stopped, harness.Flow.Stage);
        Assert.AreEqual(duringIndex ? 1 : 0, harness.Runs.Indexes);
        Assert.IsFalse(harness.Pages.HasSourceError);
    }

    [TestMethod]
    public async Task ARequiredDownloadThatCannotStartIsAFailure()
    {
        using TemporaryDirectory temporary = new();
        await using Harness harness = await Harness.CreateAsync(temporary,
            new(Path.Combine(temporary.Path, "runs"), 0), configured: false);

        await harness.Flow.RunAsync(requireDownload: true);

        Assert.AreEqual(UpdateStage.DownloadUnavailable, harness.Flow.Stage);
        Assert.AreEqual(1, harness.Runs.Indexes);
        Assert.IsTrue(harness.Pages.HasSourceError);
    }

    [TestMethod]
    public async Task WithoutConfluenceOnlyTheDocumentsFolderIsUpdated()
    {
        using TemporaryDirectory temporary = new();
        await using Harness harness = await Harness.CreateAsync(temporary,
            new(Path.Combine(temporary.Path, "runs"), 0), configured: false);
        List<UpdateStage> stages = [];
        harness.Flow.Changed += (_, _) => stages.Add(harness.Flow.Stage);

        await harness.Flow.RunAsync(requireDownload: false);

        Assert.AreEqual(UpdateStage.Done, harness.Flow.Stage);
        Assert.AreEqual(0, harness.Runs.Collections);
        CollectionAssert.AreEqual(
            // The second Indexing is the change telling that the update is finishing.
            new[]
            {
                UpdateStage.None, UpdateStage.Checking, UpdateStage.Indexing, UpdateStage.Indexing,
                UpdateStage.Done, UpdateStage.Done,
            },
            stages);
    }

    [TestMethod]
    public async Task ASecondStartIsRefusedEvenOnReplacedScreens()
    {
        using TemporaryDirectory temporary = new();
        await using Harness harness = await Harness.CreateAsync(temporary,
            new(Path.Combine(temporary.Path, "runs"), 0) { CollectionGate = new TaskCompletionSource() });
        SyncViewModel original = harness.Sync;

        Task first = harness.Flow.RunAsync(requireDownload: false);
        await WaitForAsync(() => original.IsSyncRunning);
        // The new screens know nothing of the update: only the flow itself can refuse.
        harness.Replace();
        await harness.Flow.RunAsync(requireDownload: true).WaitAsync(TimeSpan.FromSeconds(10));
        await harness.Flow.RunAsync(requireDownload: false).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.IsTrue(harness.Flow.IsRunning);
        harness.Runs.CollectionGate!.SetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.AreEqual(1, harness.Runs.Collections);
        // The download goes on, followed by the screen that replaced the first one: it did not fail.
        Assert.AreEqual(UpdateStage.OtherUpdateRunning, harness.Flow.Stage);
        Assert.AreEqual(0, harness.Runs.Indexes);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail("The asynchronous update condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class Harness : IAsyncDisposable
    {
        private readonly List<SyncViewModel> _screens = [];
        private Func<SyncViewModel> _createSync = null!;

        public SettingsViewModelTests.GuidedRunCoordinator Runs { get; private set; } = null!;
        public SyncViewModel Sync { get; private set; } = null!;
        public PagesViewModel Pages { get; private set; } = new(null, null, null, null, null, []);
        public DocumentsUpdateFlow Flow { get; private set; } = null!;

        public static async Task<Harness> CreateAsync(
            TemporaryDirectory temporary,
            SettingsViewModelTests.GuidedRunCoordinator runs,
            bool configured = true)
        {
            string runRoot = Path.Combine(temporary.Path, "runs");
            Directory.CreateDirectory(Path.Combine(temporary.Path, "doc", "generations", "published", "documents"));
            await File.WriteAllTextAsync(Path.Combine(temporary.Path, "doc", "current.json"),
                """{"schema_version":1,"generation_id":"published"}""");
            IngestionPathResolution publication = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
                IngestionPathOrigin.Default, "default", Path.Combine(temporary.Path, "health.json"));
            string config = Path.Combine(temporary.Path, "confluence.toml");
            if (configured)
            {
                await File.WriteAllTextAsync(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n");
            }

            string cli = temporary.CreateFakeCli();
            LocalIndexContext context = new(cli, "knowledge", "hash");
            runs.LocalContext = context;
            Harness harness = new() { Runs = runs };
            harness._createSync = () =>
            {
                SyncViewModel sync = new(runs, cli, config, null, [])
                { FreshnessReader = new IndexFreshnessReader(runRoot, publication) };
                harness._screens.Add(sync);
                return sync;
            };
            harness.Sync = harness._createSync();
            await harness.Sync.InitializeAsync(false, CancellationToken.None);
            harness.Flow = new DocumentsUpdateFlow(() => harness.Sync, () => harness.Pages, () => context, () => { });
            return harness;
        }

        public void Replace()
        {
            Sync.StopBackgroundMonitor();
            Sync = _createSync();
            Pages = new(null, null, null, null, null, []);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (SyncViewModel screen in _screens)
            {
                await screen.DisposeAsync();
            }
        }
    }
}
