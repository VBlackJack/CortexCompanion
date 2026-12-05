// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class SettingsViewModelServerModeTests
{
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string HashB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [TestMethod]
    public async Task ApplyServerModeDisabledWithoutSavedKnowledgeBaseAndEnabledWhenSaved()
    {
        using TemporaryDirectory temporary = new();
        Harness absentHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: null,
            serverConfig: new ServerConfigSnapshot(false, null, true, new ServerConfigValues(ServerModeNames.PerClient, 300), null),
            daemonStatus: StoppedStatus());

        Assert.IsFalse(absentHarness.Settings.HasSavedKnowledgeBase);
        Assert.IsFalse(absentHarness.Settings.ApplyServerModeCommand.CanExecute(null));
        Assert.AreEqual(UiStrings.SettingsServerConfigRequiresSavedFolder, absentHarness.Settings.ServerConfigStateText);

        Harness savedHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.PerClient, 300), null),
            daemonStatus: StoppedStatus());

        Assert.IsTrue(savedHarness.Settings.HasSavedKnowledgeBase);
        Assert.IsTrue(savedHarness.Settings.ApplyServerModeCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task ConfirmedSwitchCallsSetServerModeAndReloadsSettingsWhileCancelDoesNothing()
    {
        using TemporaryDirectory temporary = new();
        Harness cancelHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.PerClient, 300), null),
            daemonStatus: StoppedStatus(),
            acceptConfirmations: false);

        cancelHarness.Settings.SelectedServerMode = cancelHarness.Settings.ServerModeOptions
            .First(option => option.WireValue == ServerModeNames.Shared);
        await ExecuteAsync(cancelHarness.Settings.ApplyServerModeCommand);

        Assert.AreEqual(0, cancelHarness.ServerConfigClient.WriteCount);
        Assert.AreEqual(UiStrings.SettingsServerModeChangeCancelled, cancelHarness.Settings.StatusMessage);

        Harness acceptHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.PerClient, 300), null),
            daemonStatus: RunningStatus(sessions: 1, inFlight: 0, syncRunning: false),
            acceptConfirmations: true);

        acceptHarness.Settings.SelectedServerMode = acceptHarness.Settings.ServerModeOptions
            .First(option => option.WireValue == ServerModeNames.Shared);
        await ExecuteAsync(acceptHarness.Settings.ApplyServerModeCommand);

        Assert.AreEqual(1, acceptHarness.Confirmations.ModeConfirmCount);
        Assert.IsTrue(acceptHarness.Confirmations.LastDaemonRunning);
        Assert.AreEqual(1, acceptHarness.ServerConfigClient.WriteCount);
        Assert.AreEqual(ServerModeNames.Shared, acceptHarness.ServerConfigClient.LastRequestedMode);
        Assert.AreEqual(HashA, acceptHarness.ServerConfigClient.LastExpectedHash);
        Assert.AreEqual(ServerModeNames.Shared, acceptHarness.Settings.SelectedServerMode.WireValue);
    }

    [TestMethod]
    public async Task StopDaemonIsGatedOnRunningStateWarnsOnActiveSessionsAndRefreshesStatus()
    {
        using TemporaryDirectory temporary = new();
        Harness stoppedHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: StoppedStatus(),
            acceptConfirmations: true);

        Assert.IsFalse(stoppedHarness.Settings.StopDaemonCommand.CanExecute(null));
        Assert.IsFalse(stoppedHarness.Settings.HasDaemonAttention);

        Harness runningHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: RunningStatus(sessions: 2, inFlight: 1, syncRunning: true),
            acceptConfirmations: true);

        Assert.IsTrue(runningHarness.Settings.StopDaemonCommand.CanExecute(null));
        Assert.IsFalse(runningHarness.Settings.HasDaemonAttention);

        await ExecuteAsync(runningHarness.Settings.StopDaemonCommand);

        Assert.AreEqual(1, runningHarness.Confirmations.StopConfirmCount);
        Assert.AreEqual(2, runningHarness.Confirmations.LastSessions);
        Assert.AreEqual(1, runningHarness.Confirmations.LastInFlight);
        Assert.AreEqual(true, runningHarness.Confirmations.LastSyncRunning);
        Assert.AreEqual(1, runningHarness.DaemonControlClient.StopCount);
        Assert.IsFalse(runningHarness.Settings.StopDaemonCommand.CanExecute(null));
        Assert.AreEqual(UiStrings.SettingsDaemonStoppedOutcome, runningHarness.Settings.StatusMessage);
    }

    [TestMethod]
    public async Task StopDaemonWaitsAtLeastAsLongAsCortexDoesEvenWithTheDefaultTimeout()
    {
        using TemporaryDirectory temporary = new();
        Harness harness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: RunningStatus(sessions: 0, inFlight: 0, syncRunning: false),
            acceptConfirmations: true);

        await ExecuteAsync(harness.Settings.StopDaemonCommand);

        Assert.IsNotNull(harness.DaemonControlClient.LastStopTimeout);
        Assert.IsTrue(
            harness.DaemonControlClient.LastStopTimeout >= AppConstants.MinimumDaemonStopTimeout,
            "The stop must outlast the Cortex drain wait.");
        Assert.IsTrue(AppConstants.MinimumDaemonStopTimeout > TimeSpan.FromSeconds(AppConstants.DaemonStopWaitSeconds));
    }

    [TestMethod]
    public async Task RunningDaemonShowsThePidInTheDetailsOnly()
    {
        using TemporaryDirectory temporary = new();
        Harness harness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: RunningStatus(sessions: 0, inFlight: 0, syncRunning: false),
            acceptConfirmations: true);

        Assert.Contains("4242", harness.Settings.DaemonDetailsText, StringComparison.Ordinal);
        Assert.DoesNotContain("4242", harness.Settings.DaemonStateText, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow("endpoint_foreign")]
    [DataRow("connection_error")]
    [DataRow("malformed_reply")]
    [DataRow("a_reason_cortex_may_add_later")]
    public async Task StopDaemonRefusalNeverShowsTheRawReasonToken(string reason)
    {
        using TemporaryDirectory temporary = new();
        Harness harness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: RunningStatus(sessions: 0, inFlight: 0, syncRunning: false),
            acceptConfirmations: true);
        harness.DaemonControlClient.StopResult = new DaemonStopResult(
            DaemonStopOutcomeKind.Unavailable, "unavailable", reason, true, @"\\.\pipe\cortex-daemon-test");

        await ExecuteAsync(harness.Settings.StopDaemonCommand);

        Assert.AreEqual(
            UiStrings.FormatSettingsDaemonStopUnavailableOutcome(UiStrings.DaemonStopReasonText(reason)),
            harness.Settings.StatusMessage);
        Assert.IsFalse(harness.Settings.StatusMessage.Contains(reason, StringComparison.Ordinal));
    }

    [TestMethod]
    public void UnknownStopReasonFallsBackToTheGenericSentence()
    {
        Assert.AreEqual(UiStrings.SettingsDaemonStopReasonUnknown, UiStrings.DaemonStopReasonText("anything_else"));
        Assert.AreEqual(UiStrings.SettingsDaemonStopReasonUnknown, UiStrings.DaemonStopReasonText(null));
        Assert.AreEqual(
            UiStrings.SettingsDaemonStopReasonEndpointForeign,
            UiStrings.DaemonStopReasonText(AppConstants.DaemonReasonEndpointForeign));
    }

    [TestMethod]
    public async Task HomeDaemonAttentionAppearsOnlyWhenDaemonEndpointIsUnavailable()
    {
        using TemporaryDirectory temporary = new();
        Harness unavailableHarness = await CreateHarnessAsync(
            temporary,
            knowledgeBasePath: temporary.Path,
            serverConfig: new ServerConfigSnapshot(true, HashA, true, new ServerConfigValues(ServerModeNames.Shared, 300), null),
            daemonStatus: UnavailableStatus("endpoint_foreign"));
        MainViewModel main = new(unavailableHarness.Coordinator, unavailableHarness.Settings);

        Assert.IsTrue(unavailableHarness.Settings.HasDaemonAttention);
        Assert.IsTrue(main.HasDaemonAttention);
        Assert.DoesNotContain("endpoint_foreign", main.DaemonAttentionNotice, StringComparison.Ordinal);
        Assert.Contains(
            UiStrings.DaemonStopReasonText("endpoint_foreign"),
            main.DaemonAttentionNotice,
            StringComparison.Ordinal);
        Assert.DoesNotContain("endpoint_foreign", unavailableHarness.Settings.DaemonStateText, StringComparison.Ordinal);
        Assert.Contains(
            UiStrings.DaemonStopReasonText("endpoint_foreign"),
            unavailableHarness.Settings.DaemonStateText,
            StringComparison.Ordinal);

        unavailableHarness.DaemonControlClient.NextStatus = StoppedStatus();
        await ExecuteAsync(unavailableHarness.Settings.RefreshDaemonStatusCommand);

        Assert.IsFalse(unavailableHarness.Settings.HasDaemonAttention);
        Assert.IsFalse(main.HasDaemonAttention);
    }

    private static async Task<Harness> CreateHarnessAsync(
        TemporaryDirectory temporary,
        string? knowledgeBasePath,
        ServerConfigSnapshot serverConfig,
        DaemonStatusReport daemonStatus,
        bool acceptConfirmations = true)
    {
        string cli = temporary.CreateFakeCli();
        string settingsPath = Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json");
        SettingsStore store = new(settingsPath);
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubRuntimeCoordinator coordinator = new(CreateCompatibleRuntime(temporary.Path, cli));
        StubServerConfigClient serverClient = new(serverConfig);
        StubDaemonControlClient daemonClient = new(daemonStatus);
        StubConfirmations confirmations = new(acceptConfirmations);

        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(Path.GetDirectoryName(cli), temporary.Path),
            coordinator,
            new StubConfigClient(knowledgeBasePath),
            new StubSectionRootsClient(),
            new NullFileDialogs(),
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations(),
            serverClient,
            daemonClient,
            confirmations);
        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        return new Harness(settings, coordinator, serverClient, daemonClient, confirmations);
    }

    private static CompanionRuntime CreateCompatibleRuntime(string root, string cliPath)
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(root),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new NullFileDialogs());
        return factory.CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 8, 8, 0)),
            CliPath = cliPath,
        };
    }

    private static DaemonStatusReport RunningStatus(int sessions, int inFlight, bool syncRunning) => new(
        DaemonStateKind.Running,
        "running",
        null,
        @"\\.\pipe\cortex-daemon-test",
        ServerModeNames.Shared,
        1,
        4242,
        "2026.1202.01",
        "2026-12-03T12:00:00Z",
        10.0,
        sessions,
        inFlight,
        syncRunning,
        false,
        300);

    private static DaemonStatusReport StoppedStatus() => new(
        DaemonStateKind.Stopped,
        "stopped",
        null,
        @"\\.\pipe\cortex-daemon-test",
        ServerModeNames.Shared,
        1,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        null);

    private static DaemonStatusReport UnavailableStatus(string reason) => new(
        DaemonStateKind.Unavailable,
        "unavailable",
        reason,
        @"\\.\pipe\cortex-daemon-test",
        ServerModeNames.Shared,
        1,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        null,
        null);

    private static Task ExecuteAsync(ICommand command) =>
        ((AsyncRelayCommand)command).ExecuteAsync(null);

    private sealed record Harness(
        SettingsViewModel Settings,
        StubRuntimeCoordinator Coordinator,
        StubServerConfigClient ServerConfigClient,
        StubDaemonControlClient DaemonControlClient,
        StubConfirmations Confirmations);

    private sealed class StubRuntimeCoordinator(CompanionRuntime current) : ICompanionRuntimeCoordinator
    {
        public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;
        public CompanionRuntime Current { get; private set; } = current;

        public Task<CompanionRuntime> ApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            Current = Current with { CliPath = settings.CliPath };
            RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(Current));
            return Task.FromResult(Current);
        }
    }

    private sealed class StubConfigClient(string? folder) : ICortexConfigClient
    {
        public Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CortexConfigSnapshot(
                folder is not null,
                folder is not null ? HashA : null,
                folder is not null,
                folder,
                folder is null ? new CortexCliError("invalid_configuration", "validate") : null));

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath,
            string knowledgeBasePath,
            string? expectedContentHash,
            bool expectAbsent,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new CortexConfigMutationResult(
                CortexConfigMutationStatus.Succeeded, true, HashB, true, true, null));
    }

    private sealed class StubSectionRootsClient : ISectionRootsClient
    {
        public Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SectionRootsSnapshot(true, HashA, true, null, false, [], null));

        public Task<SectionRootMutationResult> SetSectionRootAsync(string cliPath, string section, string root, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SectionRootMutationResult> ClearSectionRootAsync(string cliPath, string section, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubServerConfigClient(ServerConfigSnapshot initial) : IServerConfigClient
    {
        private ServerConfigSnapshot _current = initial;
        public int WriteCount { get; private set; }
        public string? LastRequestedMode { get; private set; }
        public string? LastExpectedHash { get; private set; }

        public Task<ServerConfigSnapshot> GetServerConfigAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(_current);

        public Task<ServerModeMutationResult> SetServerModeAsync(
            string cliPath,
            string mode,
            string expectedContentHash,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            WriteCount++;
            LastRequestedMode = mode;
            LastExpectedHash = expectedContentHash;
            ServerConfigValues values = new(mode, 300);
            _current = new ServerConfigSnapshot(true, HashB, true, values, null);
            return Task.FromResult(new ServerModeMutationResult(
                CortexConfigMutationStatus.Succeeded, true, HashB, true, values, null));
        }
    }

    private sealed class StubDaemonControlClient(DaemonStatusReport initial) : ICortexDaemonControlClient
    {
        public DaemonStatusReport NextStatus { get; set; } = initial;
        public int StopCount { get; private set; }
        public TimeSpan? LastStopTimeout { get; private set; }
        public DaemonStopResult? StopResult { get; set; }

        public Task<DaemonStatusReport> GetDaemonStatusAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(NextStatus);

        public Task<DaemonStopResult> StopDaemonAsync(string cliPath, bool wait, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            StopCount++;
            LastStopTimeout = timeout;
            if (StopResult is not null)
            {
                return Task.FromResult(StopResult);
            }

            NextStatus = StoppedStatus();
            return Task.FromResult(new DaemonStopResult(
                DaemonStopOutcomeKind.Stopped, "stopped", null, wait, @"\\.\pipe\cortex-daemon-test"));
        }
    }

    private sealed class StubConfirmations(bool accept) : IServerModeConfirmationService
    {
        public int ModeConfirmCount { get; private set; }
        public bool LastDaemonRunning { get; private set; }
        public int StopConfirmCount { get; private set; }
        public int? LastSessions { get; private set; }
        public int? LastInFlight { get; private set; }
        public bool? LastSyncRunning { get; private set; }

        public bool ConfirmModeChange(string targetModeLabel, bool daemonRunning)
        {
            ModeConfirmCount++;
            LastDaemonRunning = daemonRunning;
            return accept;
        }

        public bool ConfirmStopDaemon(int? sessions, int? inFlight, bool? syncRunning)
        {
            StopConfirmCount++;
            LastSessions = sessions;
            LastInFlight = inFlight;
            LastSyncRunning = syncRunning;
            return accept;
        }
    }

    private sealed class NullFileDialogs : IFileDialogService
    {
        public string? SelectCliExecutable(string? currentPath) => null;
        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;
        public string? SelectSectionRootDirectory(string section, string? currentPath) => null;
        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;
    }

    private sealed class StubCredentialTargetProvider : IConfluenceCredentialTargetProvider
    {
        public Task<string?> GetTargetAsync(string cliPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class StubCredentialStore : IConfluenceCredentialStore
    {
        public Task StoreAsync(string targetName, SecureString personalAccessToken, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubSectionRootConfirmations : ISectionRootConfirmationService
    {
        public bool ConfirmMount(string section, string root) => true;
        public bool ConfirmUseDefault(string section, string defaultRoot) => true;
    }
}
