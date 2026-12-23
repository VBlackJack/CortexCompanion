// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class SettingsViewModelDoctorTests
{
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [TestMethod]
    public async Task InitializeDoesNotRunDoctorAutomaticallyAndRunsOnDemand()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json"));
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubDoctorClient doctorClient = new();
        StubClipboardService clipboard = new();
        SettingsViewModel settings = CreateViewModel(temporary.Path, cli, store, doctorClient, clipboard);

        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));

        Assert.AreEqual(0, doctorClient.DoctorCalls);
        Assert.AreEqual(UiStrings.SettingsHealthStatusIdle, settings.HealthStatusText);
        Assert.IsFalse(settings.HasDoctorReport);
        Assert.IsFalse(settings.CopySupportReportCommand.CanExecute(null));
        Assert.IsTrue(settings.CheckHealthCommand.CanExecute(null));
        Assert.IsTrue(settings.ConnectAiToolsCommand.CanExecute(null));

        await ExecuteAsync(settings.CheckHealthCommand);

        Assert.AreEqual(1, doctorClient.DoctorCalls);
        Assert.IsTrue(settings.HasDoctorReport);
        Assert.IsTrue(settings.HasDetectedClients);
        Assert.IsTrue(settings.HasHealthRemediation);
        Assert.AreEqual(UiStrings.FormatSettingsHealthAttentionNeeded(1), settings.HealthStatusText);
        Assert.Contains("Cortex Doctor", settings.HealthDetailsText, StringComparison.Ordinal);

        Assert.IsTrue(settings.CopySupportReportCommand.CanExecute(null));
        await ExecuteAsync(settings.CopySupportReportCommand);
        Assert.AreEqual(settings.HealthDetailsText, clipboard.CopiedText);
        Assert.AreEqual(UiStrings.SettingsHealthReportCopied, settings.HealthStatusText);
    }

    [TestMethod]
    public async Task ConnectAiToolsRunsRegistrationThenRefreshesHealthReport()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json"));
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubDoctorClient doctorClient = new();
        StubClipboardService clipboard = new();
        SettingsViewModel settings = CreateViewModel(temporary.Path, cli, store, doctorClient, clipboard);

        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        await ExecuteAsync(settings.ConnectAiToolsCommand);

        Assert.AreEqual(1, doctorClient.RegisterCalls);
        Assert.AreEqual(1, doctorClient.DoctorCalls);
        Assert.AreEqual(UiStrings.FormatSettingsHealthRestart("Claude Desktop"), settings.HealthStatusText);
        Assert.IsTrue(settings.HasDetectedClients);
    }

    [TestMethod]
    public async Task ConnectAiToolsReportsAFailedFollowUpCheckAsAWarningNotAFailedConnection()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json"));
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubDoctorClient doctorClient = new() { DoctorFails = true };
        SettingsViewModel settings = CreateViewModel(
            temporary.Path,
            cli,
            store,
            doctorClient,
            new StubClipboardService());

        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        await ExecuteAsync(settings.ConnectAiToolsCommand);

        string summary = UiStrings.FormatSettingsHealthRestart("Claude Desktop");
        Assert.AreEqual(1, doctorClient.RegisterCalls);
        Assert.AreEqual(1, doctorClient.DoctorCalls);
        Assert.AreEqual(UiStrings.FormatSettingsHealthRecheckFailed(summary), settings.HealthStatusText);
        Assert.AreNotEqual(UiStrings.SettingsHealthConnectFailed, settings.HealthStatusText);
        Assert.Contains(summary, settings.HealthStatusText, StringComparison.Ordinal);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public async Task ConnectAiToolsStillReportsAFailedRegistrationAsFailedConnection()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json"));
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubDoctorClient doctorClient = new() { RegisterFails = true };
        SettingsViewModel settings = CreateViewModel(
            temporary.Path,
            cli,
            store,
            doctorClient,
            new StubClipboardService());

        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        await ExecuteAsync(settings.ConnectAiToolsCommand);

        Assert.AreEqual(UiStrings.SettingsHealthConnectFailed, settings.HealthStatusText);
        Assert.AreEqual(0, doctorClient.DoctorCalls);
    }

    [TestMethod]
    public async Task AFailedSaveAfterAGoodHealthCheckIsNotASuccess()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string settingsPath = Path.Combine(temporary.Path, "settings.json");
        SettingsStore store = new(settingsPath);
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);
        SettingsViewModel settings = CreateViewModel(
            temporary.Path,
            cli,
            store,
            new StubDoctorClient { Healthy = true },
            new StubClipboardService());
        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        StatusSeverity? whileChecking = null;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.StatusMessage) &&
                settings.StatusMessage == UiStrings.SettingsHealthChecking)
            {
                whileChecking = settings.StatusSeverity;
            }
        };

        await ExecuteAsync(settings.CheckHealthCommand);

        Assert.AreEqual(StatusSeverity.Info, whileChecking);
        Assert.AreEqual(StatusSeverity.Success, settings.StatusSeverity);

        // A directory where the file belongs makes the next save fail.
        File.Delete(settingsPath);
        Directory.CreateDirectory(settingsPath);
        await ExecuteAsync(settings.SavePreferencesCommand);

        Assert.IsTrue(settings.IsHealthAllGood);
        Assert.AreEqual(UiStrings.SettingsSaveFailed, settings.StatusMessage);
        Assert.AreEqual(StatusSeverity.Error, settings.StatusSeverity);

        using SecureString empty = new();
        Assert.IsFalse(await settings.StoreConfluenceCredentialAsync(empty));

        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialEmpty, settings.StatusMessage);
        Assert.AreEqual(StatusSeverity.Warning, settings.StatusSeverity);
    }

    [TestMethod]
    public async Task ReloadingKeepsTheLastMessageAndSaysTheResultOnce()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, "settings.json"));
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);
        SettingsViewModel settings = CreateViewModel(
            temporary.Path,
            cli,
            store,
            new StubDoctorClient { Healthy = true },
            new StubClipboardService());
        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
        await ExecuteAsync(settings.SavePreferencesCommand);
        Assert.AreEqual(UiStrings.SettingsPreferencesSaved, settings.StatusMessage);
        List<string> messages = [];
        List<bool> reloading = [];
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.StatusMessage))
            {
                messages.Add(settings.StatusMessage);
            }
            else if (e.PropertyName == nameof(SettingsViewModel.IsRefreshing))
            {
                reloading.Add(settings.IsRefreshing);
            }
        };

        await ExecuteAsync(settings.RefreshCommand);

        string[] announced = [UiStrings.SettingsRefreshed];
        bool[] reloadingThenDone = [true, false];
        CollectionAssert.AreEqual(announced, messages);
        CollectionAssert.AreEqual(reloadingThenDone, reloading);

        messages.Clear();
        await ExecuteAsync(settings.RefreshCommand);

        Assert.IsEmpty(messages, "A reload that changes nothing says nothing.");
    }

    [TestMethod]
    public void EveryStatusMessageIsWrittenWithItsSeverity()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
        {
            root = root.Parent;
        }

        Assert.IsNotNull(root);
        string[] paths = Directory.GetFiles(
            Path.Combine(root.FullName, "src", "CortexCompanion", "ViewModels"),
            "SettingsViewModel*.cs");
        int assignments = paths.Sum(path => System.Text.RegularExpressions.Regex.Count(
            File.ReadAllText(path),
            @"\bStatusMessage\s*=(?!=)"));

        Assert.IsGreaterThan(1, paths.Length);
        Assert.AreEqual(1, assignments, "Only SetStatus may write StatusMessage.");
    }

    private static SettingsViewModel CreateViewModel(
        string root,
        string cli,
        SettingsStore store,
        ICortexDoctorClient doctorClient,
        IClipboardService clipboardService)
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(root),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new StubFileDialogs());
        CompanionRuntime runtime = factory.CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 8, 8, 0)),
            CliPath = cli,
        };

        return new SettingsViewModel(
            store,
            new CliPathDiscovery(Path.GetDirectoryName(cli), root),
            new StubRuntimeCoordinator(runtime),
            new StubConfigClient(root),
            new StubSectionRootsClient(),
            new StubFileDialogs(),
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations(),
            doctorClient: doctorClient,
            clipboardService: clipboardService);
    }

    private static Task ExecuteAsync(ICommand command) => ((AsyncRelayCommand)command).ExecuteAsync(null);

    private sealed class StubDoctorClient : ICortexDoctorClient
    {
        public int DoctorCalls { get; private set; }
        public int RegisterCalls { get; private set; }
        public bool DoctorFails { get; init; }
        public bool RegisterFails { get; init; }
        public bool Healthy { get; init; }

        public Task<DoctorReport> RunDoctorAsync(
            string cliPath,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            DoctorCalls++;
            if (DoctorFails)
            {
                throw new CortexCliContractException("Cortex doctor exceeded the configured timeout.", true, true);
            }

            Dictionary<string, int> counts = new(StringComparer.Ordinal)
            {
                ["OK"] = 2,
                ["WARN"] = 0,
                ["FAIL"] = Healthy ? 0 : 1,
                ["SKIP"] = 0,
                ["UNKNOWN"] = 0,
                ["INFO"] = 0,
            };
            DoctorSection clients = new(
                "clients",
                "Client layers",
                [
                    new DoctorCheck("client.claude-desktop.binary", "OK", "present"),
                    new DoctorCheck("client.claude-desktop.entry", "OK", "present"),
                    new DoctorCheck("client.claude-desktop.paths", "OK", "valid"),
                    new DoctorCheck("client.vscode.binary", "OK", "present"),
                    new DoctorCheck("client.vscode.entry", Healthy ? "OK" : "FAIL", "missing"),
                    new DoctorCheck("client.vscode.paths", "SKIP", "missing"),
                ]);
            return Task.FromResult(new DoctorReport(
                1,
                "2026.1202.1",
                true,
                "2026-12-03T12:00:00+00:00",
                new DoctorSummary(counts, Healthy ? 0 : 1, 1),
                [clients]));
        }

        public Task<ClientRegistrationReport> RegisterAllClientsAsync(
            string cliPath,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            RegisterCalls++;
            if (RegisterFails)
            {
                throw new CortexCliContractException("Cortex register could not be started.");
            }

            return Task.FromResult(new ClientRegistrationReport(
                1,
                true,
                1,
                0,
                1,
                [
                    new ClientRegistrationItem("claude-desktop", "Claude Desktop", "OK", "updated", true),
                    new ClientRegistrationItem("cursor", "Cursor", "SKIP", "absent", true),
                ]));
        }
    }

    private sealed class StubClipboardService : IClipboardService
    {
        public string? CopiedText { get; private set; }

        public void SetText(string text)
        {
            CopiedText = text;
        }
    }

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

    private sealed class StubConfigClient(string folder) : ICortexConfigClient
    {
        public Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CortexConfigSnapshot(true, HashA, true, folder, null));

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath, string knowledgeBasePath, string? expectedContentHash, bool expectAbsent, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubSectionRootsClient : ISectionRootsClient
    {
        public Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SectionRootsSnapshot(true, HashA, true, null, false, [], null));

        public Task<SectionRootMutationResult> SetSectionRootAsync(
            string cliPath, string section, string root, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SectionRootMutationResult> ClearSectionRootAsync(
            string cliPath, string section, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubFileDialogs : IFileDialogService
    {
        public string? SelectCliExecutable(string? currentPath) => null;
        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;
        public string? SelectSectionRootDirectory(string section, string? currentPath) => null;
        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;
        public string? SelectProfileToImport() => null;
        public string? SelectProfileExportPath() => null;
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
