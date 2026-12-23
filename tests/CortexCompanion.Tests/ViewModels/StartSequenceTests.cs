// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Reflection;
using System.Security;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers what is asked of Cortex, when, and what Home says meanwhile.</summary>
[TestClass]
public sealed class StartSequenceTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [TestMethod]
    public async Task HomeTellsTheTruthAfterTwoProcessesAndUpdatingIsAlreadyPossible()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        Cortex cortex = shell.Cortex;
        int startedAtPublication = -1;
        shell.Coordinator.RuntimeChanged += (_, _) => startedAtPublication = cortex.Started.Count;

        Task start = shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        await WaitForAsync(() => cortex.Started.Contains("status") && cortex.Started.Contains("config"));

        Assert.AreEqual(1, startedAtPublication);
        Assert.AreEqual(DocumentsState.Checking, shell.Main.DocumentsState);
        Assert.AreEqual(string.Empty, shell.Main.RecommendedAction);
        Assert.IsFalse(shell.ViewModel.NeedsCliSetup);

        cortex.Release("status");
        await WaitForAsync(() => shell.Main.DocumentsState != DocumentsState.Checking);

        Assert.AreEqual(DocumentsState.Ready, shell.Main.DocumentsState);
        Assert.AreEqual(temporary.Path, shell.Main.LocalSourcePath);
        await WaitForAsync(() => shell.Main.UpdateDocumentsCommand.CanExecute(null));
        Assert.IsTrue(shell.ViewModel.IsRefreshing);
        Assert.IsFalse(shell.ViewModel.IsBusy);
        Assert.IsFalse(start.IsCompleted);

        // The settings reads follow one another: the second starts only once the first is answered.
        cortex.Release("config");
        await WaitForAsync(() => cortex.Started.Contains("roots"));
        Assert.IsLessThanOrEqualTo(3, cortex.MostAtOnce, string.Join(' ', cortex.Started));

        cortex.ReleaseEverything();
        await start.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.IsLessThanOrEqualTo(3, cortex.MostAtOnce, string.Join(' ', cortex.Started));
    }

    [TestMethod]
    public async Task TheStartCardLeavesOnceCortexWasCheckedAndNeverForAMomentSaysItIsMissing()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        shell.Cortex.HandshakeGate = new TaskCompletionSource();
        List<DocumentsState> states = [];
        shell.Main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.DocumentsState)) { states.Add(shell.Main.DocumentsState); }
        };

        Task start = shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        await WaitForAsync(() => shell.Cortex.Started.Contains("version"));
        Assert.IsTrue(shell.Main.IsInitializing);
        Assert.AreEqual(DocumentsState.Checking, shell.Main.DocumentsState);

        shell.Cortex.HandshakeGate.SetResult();
        await WaitForAsync(() => !shell.Main.IsInitializing);

        Assert.IsFalse(start.IsCompleted, "The card does not wait for every read.");
        Assert.AreEqual(DocumentsState.Checking, shell.Main.DocumentsState);
        CollectionAssert.DoesNotContain(states, DocumentsState.CortexUnavailable);
        shell.Cortex.ReleaseEverything();
        await start.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [TestMethod]
    public async Task SynchronizationOffersTheUpdateAndRefreshAsksTheStatusOnce()
    {
        using TemporaryDirectory temporary = new();
        DateTimeOffset at = DateTimeOffset.Now.AddHours(-1);
        AppPaths paths = new(temporary.Path);
        await WriteDocumentsRunAsync(paths, at);
        using Shell shell = new(temporary);
        shell.Cortex.LastUsableUpdate = at;
        shell.Cortex.ReleaseEverything();
        await shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));

        shell.Main.NavigateCommand.Execute(NavigationPage.LocalKnowledgeBase);
        await WaitForAsync(() => !shell.Main.IsUpdateInProgress && shell.Main.DocumentsState == DocumentsState.Ready);

        Assert.AreEqual(UiStrings.ExperienceUpdate, shell.Main.SyncActionLabel);
        Assert.AreSame(shell.Main.UpdateDocumentsCommand, shell.Main.SyncActionCommand);
        Assert.IsTrue(shell.Main.ShowsSearchLink);
        Assert.IsTrue(shell.Main.ShowsSyncBanner);
        Assert.AreEqual(UiStrings.ExperienceUpdateHelpLocal, shell.Main.UpdateHelp);
        Assert.IsFalse(shell.Main.ShowsConfluenceSections);
        Assert.IsEmpty(shell.Main.ConfluenceAttention);
        string counts = UiStrings.FormatHistoryCountSentence(UiStrings.FormatHistoryCountChanged(4));
        await WaitForAsync(() => shell.Main.LastUpdateLine.EndsWith(counts, StringComparison.Ordinal));

        int reads = shell.Cortex.Count("status");
        await ExecuteAsync(shell.Main.RefreshUpdateCommand);
        Assert.AreEqual(reads + 1, shell.Cortex.Count("status"));

        // A later update that Companion did not make keeps its date and loses the counts.
        shell.Cortex.LastUsableUpdate = at.AddMinutes(30);
        await ExecuteAsync(shell.Main.RefreshUpdateCommand);
        await WaitForAsync(() => !shell.Main.LastUpdateLine.EndsWith(counts, StringComparison.Ordinal));
        Assert.AreNotEqual(string.Empty, shell.Main.LastUpdateLine);
    }

    private static async Task WriteDocumentsRunAsync(AppPaths paths, DateTimeOffset at)
    {
        string directory = Path.Combine(paths.SyncRunsDirectory, "earlier");
        Directory.CreateDirectory(directory);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "worker.json"),
            new SyncWorkerState
            {
                RunId = "earlier",
                RunKind = SyncRunKind.LocalDocuments,
                WorkerProcessId = 1,
                WorkerStartedAt = at,
            },
            CancellationToken.None);
        await File.WriteAllTextAsync(
            Path.Combine(directory, "stdout.log"),
            "{\"contract_version\":1,\"operation\":\"sync\",\"status\":\"succeeded\",\"counters\":" +
            "{\"published_files\":4,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0,\"errors\":0}," +
            "\"errors\":[],\"errors_truncated\":false}");
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "result.json"),
            new SyncWorkerResult { ExitCode = 0, CompletedAt = at },
            CancellationToken.None);
    }

    [TestMethod]
    public async Task AReplacedRuntimeGetsNothingFromTheReadsStartedBeforeIt()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        Task start = shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        await WaitForAsync(() => shell.Cortex.Started.Contains("config"));

        await shell.Coordinator.ApplyAsync(shell.Settings);
        shell.Cortex.ReleaseEverything();
        await start.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.AreNotEqual(UiStrings.SettingsConfigLoaded, shell.ViewModel.ConfigStateText);
        Assert.IsFalse(shell.Cortex.Started.Contains("roots"));
    }

    [TestMethod]
    public async Task ASaveStartedDuringAReadUsesTheHashOfThatReadAndReadsNeverOverlap()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        shell.Cortex.ReleaseEverything();
        await shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        string newHash = new('b', 64);
        shell.Cortex.ContentHash = newHash;
        shell.Cortex.Hold("config");
        int reads = shell.Cortex.Count("config");

        Task read = ExecuteAsync(shell.ViewModel.RefreshCommand);
        await WaitForAsync(() => shell.Cortex.Count("config") == reads + 1);
        shell.ViewModel.KnowledgeBasePath = Directory.CreateDirectory(Path.Combine(temporary.Path, "other")).FullName;
        Task save = ExecuteAsync(shell.ViewModel.SaveKnowledgeBaseCommand);
        Assert.IsNull(shell.Cortex.SavedWithHash);
        Assert.AreEqual(reads + 1, shell.Cortex.Count("config"));
        shell.Cortex.ReleaseEverything();
        await Task.WhenAll(read, save).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.AreEqual(newHash, shell.Cortex.SavedWithHash);
        Assert.AreEqual(2, shell.Cortex.Count("status"), "A saved setting asks again.");
        Assert.AreEqual(1, shell.Cortex.MostSettingsReadsAtOnce);
    }

    [TestMethod]
    public async Task AFailedSettingsReadKeepsTheLastSettings()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        shell.Cortex.ReleaseEverything();
        await shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        shell.Cortex.FailsConfig = true;

        await ExecuteAsync(shell.ViewModel.RefreshCommand);

        Assert.IsTrue(shell.ViewModel.HasSavedKnowledgeBase);
        Assert.AreEqual(temporary.Path, shell.ViewModel.KnowledgeBasePath);
        Assert.AreEqual(UiStrings.StatusSettingsNotRefreshed, shell.ViewModel.ConfigStateText);
        Assert.AreEqual(UiStrings.StatusSettingsNotRefreshed, shell.ViewModel.StatusMessage);
    }

    [TestMethod]
    public async Task HomeAsksAgainOnlyWhenSomethingChanged()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        shell.Cortex.ReleaseEverything();
        await shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        int settingsReads = shell.Cortex.Count("config");

        for (int visit = 0; visit < 2; visit++)
        {
            shell.Main.NavigateCommand.Execute(NavigationPage.Settings);
            shell.Main.NavigateCommand.Execute(NavigationPage.Home);
        }

        Assert.AreEqual(1, shell.Cortex.Count("status"));
        Assert.AreEqual(settingsReads, shell.Cortex.Count("config"));

        await WaitForAsync(() => shell.Main.UpdateDocumentsCommand.CanExecute(null));
        shell.Cortex.Hold("status");
        Task update = ExecuteAsync(shell.Main.UpdateDocumentsCommand);
        await WaitForAsync(() => shell.Cortex.Count("status") == 2);
        Assert.IsFalse(update.IsCompleted, "The outcome is announced once the status was read.");
        shell.Cortex.ReleaseEverything();
        await update.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.AreEqual(2, shell.Cortex.Count("status"), "An update that ends asks again.");
    }

    [TestMethod]
    public async Task ChangingTheServerModeDoesNotAskForAnUpdate()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);
        shell.Cortex.ReleaseEverything();
        await shell.Main.InitializeAsync(new SettingsLoadResult(shell.Settings, SettingsLoadState.Loaded));
        Assert.AreEqual(DocumentsState.Ready, shell.Main.DocumentsState);

        // Another server mode is written in the same file: only its hash changes.
        shell.Cortex.ContentHash = new string('c', 64);
        await ExecuteAsync(shell.ViewModel.RefreshCommand);

        Assert.AreEqual(DocumentsState.Ready, shell.Main.DocumentsState);
        Assert.AreEqual(string.Empty, shell.Main.RecommendedAction);
    }

    [TestMethod]
    public void AskingForASectionOpensThePageAndIsTakenOnce()
    {
        using TemporaryDirectory temporary = new();
        using Shell shell = new(temporary);

        shell.Main.OpenPageSection(NavigationPage.Settings, PageSection.AiTools);

        Assert.AreEqual(NavigationPage.Settings, shell.Main.CurrentPage);
        Assert.AreEqual(PageSection.AiTools, shell.ViewModel.SectionRequest.Take());
        Assert.AreEqual(PageSection.None, shell.ViewModel.SectionRequest.Take());
    }

    [TestMethod]
    public async Task TheConverterIsProbedOnceForTheSameFile()
    {
        using TemporaryDirectory temporary = new();
        string converter = Path.Combine(temporary.Path, "converter.exe");
        await File.WriteAllTextAsync(converter, "one");
        StubProcessRunner runner = new(ProcessRunResult.Completed(
            0, """{"tool_version":"1","schema_version":1}""", string.Empty));
        ConfluenceConverterProbe probe = new(runner);

        await probe.ValidateAsync(converter, CancellationToken.None);
        await probe.ValidateAsync(converter, CancellationToken.None);
        Assert.AreEqual(1, runner.CallCount);

        await File.WriteAllTextAsync(converter, "another");
        await probe.ValidateAsync(converter, CancellationToken.None);
        Assert.AreEqual(2, runner.CallCount);
    }

    [TestMethod]
    public async Task TwoRuntimesShareTheConverterProbe()
    {
        using TemporaryDirectory temporary = new();
        AppSettings settings = new(temporary.CreateFakeCli());
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, AppConstants.MinSupportedCliVersion, string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(temporary.Path),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new FileDialogService());

        CompanionRuntime first = await factory.CreateAsync(settings);
        CompanionRuntime second = await factory.CreateAsync(settings);

        Assert.IsNotNull(Probe(first));
        Assert.AreSame(Probe(first), Probe(second));
    }

    private static object? Probe(CompanionRuntime runtime) => Field(Field(runtime.Pages, "_setupService")!, "_converterProbe");

    private static object? Field(object owner, string name) =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner);

    private static Task ExecuteAsync(System.Windows.Input.ICommand command) =>
        ((AsyncRelayCommand)command).ExecuteAsync(null);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail("The start sequence condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    /// <summary>The real factory, coordinator and screens over a Cortex whose answers can be held.</summary>
    private sealed class Shell : IDisposable
    {
        public Shell(TemporaryDirectory temporary)
        {
            Cortex = new Cortex(temporary.Path);
            Settings = new AppSettings(temporary.CreateFakeCli());
            CompanionRuntimeFactory factory = new(
                new AppPaths(temporary.Path),
                new CliHandshakeService(new CliVersionPolicy(), Cortex),
                Cortex,
                new FileDialogService());
            Coordinator = new CompanionRuntimeCoordinator(factory);
            ViewModel = new SettingsViewModel(
                new SettingsStore(Path.Combine(temporary.Path, "settings.json")),
                new CliPathDiscovery(temporary.Path, temporary.Path),
                Coordinator, Cortex, Cortex, new FileDialogService(), Cortex,
                new WindowsCredentialManagerStore(), new SectionRootConfirmationService(), Cortex, Cortex);
            Main = new MainViewModel(
                Coordinator, ViewModel, new HistoryViewModel(new OperationHistoryReader(new AppPaths(temporary.Path))));
        }

        public Cortex Cortex { get; }

        public AppSettings Settings { get; }

        public CompanionRuntimeCoordinator Coordinator { get; }

        public SettingsViewModel ViewModel { get; }

        public MainViewModel Main { get; }

        public void Dispose()
        {
            Cortex.ReleaseEverything();
            Main.Sync.StopBackgroundMonitor();
        }
    }

    /// <summary>Stands for every Cortex call, each one counted as a process.</summary>
    private sealed class Cortex(string folder) : IProcessRunner, ICortexConfigClient, ISectionRootsClient,
        IConfluenceCredentialTargetProvider, IServerConfigClient, ICortexDaemonControlClient
    {
        private readonly Dictionary<string, TaskCompletionSource> _gates = [];
        private bool _isOpen;
        private int _running;
        private int _settingsReads;

        public List<string> Started { get; } = [];

        public int MostAtOnce { get; private set; }

        public int MostSettingsReadsAtOnce { get; private set; }

        public string ContentHash { get; set; } = Hash;

        public string? SavedWithHash { get; private set; }

        public bool FailsConfig { get; set; }

        public DateTimeOffset? LastUsableUpdate { get; set; }

        public TaskCompletionSource? HandshakeGate { get; set; }

        public int Count(string name) => Started.Count(item => item == name);

        public void Hold(string name)
        {
            _isOpen = false;
            _gates[name] = new TaskCompletionSource();
            foreach (string other in new[] { "status", "config", "roots", "target", "server", "daemon" })
            {
                if (other != name) { Gate(other).TrySetResult(); }
            }
        }

        public void Release(string name) => Gate(name).TrySetResult();

        public void ReleaseEverything()
        {
            _isOpen = true;
            foreach (TaskCompletionSource gate in _gates.Values.ToArray()) { gate.TrySetResult(); }
        }

        public async Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            if (request.Arguments is ["--version"])
            {
                Started.Add("version");
                if (HandshakeGate is not null) { await HandshakeGate.Task; }
                return ProcessRunResult.Completed(0, AppConstants.MinSupportedCliVersion, string.Empty);
            }

            string name = request.Arguments[0];
            await ProcessAsync(name);
            string json = $$"""
                {"contract_version": 1, "state": "current",
                 "last_usable_update_at": {{System.Text.Json.JsonSerializer.Serialize(LastUsableUpdate)}},
                 "knowledge_base": {"path": {{System.Text.Json.JsonSerializer.Serialize(folder)}}, "exists": true} }
                """;
            return name == "status"
                ? ProcessRunResult.Completed(0, json, string.Empty)
                : ProcessRunResult.Completed(1, string.Empty, "not used");
        }

        public async Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            MostSettingsReadsAtOnce = Math.Max(MostSettingsReadsAtOnce, ++_settingsReads);
            try
            {
                await ProcessAsync("config");
            }
            finally
            {
                _settingsReads--;
            }

            return FailsConfig
                ? throw new CortexCliContractException("Simulated failure.")
                : new CortexConfigSnapshot(true, ContentHash, true, folder, null);
        }

        public async Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath, string knowledgeBasePath, string? expectedContentHash, bool expectAbsent,
            TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            SavedWithHash = expectedContentHash;
            await Task.Yield();
            return new CortexConfigMutationResult(CortexConfigMutationStatus.Succeeded, true, Hash, true, false, null);
        }

        public async Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            await ProcessAsync("roots");
            return new SectionRootsSnapshot(true, Hash, true, folder, false, [], null);
        }

        public async Task<string?> GetTargetAsync(string cliPath, CancellationToken cancellationToken = default)
        {
            await ProcessAsync("target");
            return null;
        }

        public async Task<ServerConfigSnapshot> GetServerConfigAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            await ProcessAsync("server");
            throw new CortexCliContractException("Not needed here.");
        }

        public async Task<DaemonStatusReport> GetDaemonStatusAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            await ProcessAsync("daemon");
            throw new CortexCliContractException("Not needed here.");
        }

        public Task<SectionRootMutationResult> SetSectionRootAsync(string cliPath, string section, string root,
            string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SectionRootMutationResult> ClearSectionRootAsync(string cliPath, string section,
            string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ServerModeMutationResult> SetServerModeAsync(string cliPath, string mode, string expectedContentHash,
            TimeSpan timeout, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<DaemonStopResult> StopDaemonAsync(string cliPath, bool wait, TimeSpan timeout,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private TaskCompletionSource Gate(string name)
        {
            if (!_gates.TryGetValue(name, out TaskCompletionSource? gate))
            {
                _gates[name] = gate = new TaskCompletionSource();
                if (_isOpen) { gate.TrySetResult(); }
            }

            return gate;
        }

        private async Task ProcessAsync(string name)
        {
            Started.Add(name);
            MostAtOnce = Math.Max(MostAtOnce, ++_running);
            try
            {
                await Gate(name).Task;
            }
            finally
            {
                _running--;
            }
        }
    }
}
