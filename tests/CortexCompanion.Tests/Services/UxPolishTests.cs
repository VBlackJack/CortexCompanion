// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Net;
using System.Net.Http;
using System.Security;
using System.Text.Json;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.Services;

/// <summary>Covers theme resolution, search ergonomics, direct preference saving, and UI polish helpers.</summary>
[TestClass]
public sealed class UxPolishTests
{
    private const string SearchJson = """
        {"contract_version":1,"operation":"search","status":"succeeded","mode":"hybrid",
         "degraded":false,"results":[
           {"id":"a","title":"First","excerpt":"One","path":"a.md","section":"ops","source_kind":"note","updated_at":"2026-12-03T00:00:00Z","open_target":null},
           {"id":"b","title":"Second","excerpt":"Two","path":"b.md","section":"ops","source_kind":"note","updated_at":"2026-12-03T00:00:00Z","open_target":null}
         ]}
        """;

    [TestMethod]
    [DataRow("light", null, "light")]
    [DataRow("LIGHT", null, "light")]
    [DataRow("dark", true, "dark")]
    [DataRow(null, true, "light")]
    [DataRow(null, false, "dark")]
    [DataRow(null, null, "dark")]
    [DataRow("unknown", true, "light")]
    public void ThemeServiceResolvesExplicitAndSystemThemes(string? configured, bool? windowsLight, string expected)
    {
        string resolved = ThemeService.ResolveEffectiveTheme(configured, () => windowsLight);
        Assert.AreEqual(expected, resolved);
    }

    [TestMethod]
    public void AppSettingsWithoutUiThemeRemainsBackwardCompatible()
    {
        AppSettings? parsed = JsonSerializer.Deserialize<AppSettings>("""{"CliPath":"c:/cortex.exe","UiLanguage":"fr"}""");
        Assert.IsNotNull(parsed);
        Assert.AreEqual("fr", parsed.EffectiveUiLanguage);
        Assert.IsNull(parsed.EffectiveUiTheme);
    }

    [TestMethod]
    public async Task SearchViewModelAutoSelectsFirstHitAfterSuccessfulSearch()
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, SearchJson, string.Empty));
        SearchViewModel viewModel = new(new SearchClient(runner, "cortex.exe", TimeSpan.FromSeconds(30)))
        {
            Query = "deployment",
        };

        await ((AsyncRelayCommand)viewModel.SearchCommand).ExecuteAsync(null);

        Assert.HasCount(2, viewModel.Results);
        Assert.IsNotNull(viewModel.Selected);
        Assert.AreEqual("a", viewModel.Selected.Id);
        Assert.IsFalse(viewModel.IsSearching);
    }

    [TestMethod]
    public async Task UpdatesViewModelTracksHasUpdateAvailable()
    {
        using SingleResponseHandler handler = new("""{"tag_name":"v2099.0101.00","draft":false,"prerelease":false}""");
        using HttpClient http = new(handler);
        UpdatesViewModel updates = new(new ReleaseUpdateClient(http)) { CortexVersion = AppConstants.MinSupportedCliVersion };

        Assert.IsFalse(updates.HasUpdateAvailable);
        await ((AsyncRelayCommand)updates.CheckCommand).ExecuteAsync(null);

        Assert.IsTrue(updates.HasUpdateAvailable);
        Assert.AreEqual(UiStrings.UpdateAvailable, updates.Status);
    }

    [TestMethod]
    public void SchedulingQuickTimePresetUpdatesStartTimeText()
    {
        using TemporaryDirectory temporary = new();
        SchedulingViewModel scheduling = new(
            new UnusedScheduler(),
            new UnusedConfirmation(),
            new ScheduledRunPersistence(temporary.Path),
            null,
            []);

        scheduling.SelectStartTimeCommand.Execute("12:30");

        Assert.AreEqual("12:30", scheduling.StartTimeText);
    }

    [TestMethod]
    public async Task SettingsSavePreferencesPersistsThemeAndLanguageWithoutReconnectingCli()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, "settings.json"));
        AppSettings initial = new(cli, AppConstants.DefaultCliTimeoutSeconds, "fr", AppConstants.ThemeDark);
        await store.SaveAsync(initial);

        StubProcessRunner runner = new(ProcessRunResult.Completed(0, AppConstants.MinSupportedCliVersion, string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(temporary.Path),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new StubFileDialogs());
        CompanionRuntime runtime = factory.CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 12, 2, 1)),
            CliPath = cli,
        };
        CountingCoordinator coordinator = new(runtime);
        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(),
            coordinator,
            new StubConfigClient(temporary.Path),
            new StubSectionRootsClient(),
            new StubFileDialogs(),
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations());

        await settings.InitializeAsync(new SettingsLoadResult(initial, SettingsLoadState.Loaded));
        int runtimeCallsAfterInit = coordinator.ApplyCalls;

        settings.SelectedUiTheme = UiThemeOption.Resolve(settings.UiThemeOptions, AppConstants.ThemeLight);
        settings.SelectedUiLanguage = UiLanguageOption.Resolve(settings.UiLanguageOptions, "en");
        await ((AsyncRelayCommand)settings.SavePreferencesCommand).ExecuteAsync(null);

        Assert.AreEqual(runtimeCallsAfterInit, coordinator.ApplyCalls);
        Assert.IsTrue(settings.IsPreferencesSaved);
        Assert.AreEqual(UiStrings.SettingsPreferencesSavedRestart, settings.PreferencesStatusText);
        SettingsLoadResult reloaded = await store.LoadAsync();
        Assert.AreEqual(AppConstants.ThemeLight, reloaded.Settings.EffectiveUiTheme);
        Assert.AreEqual("en", reloaded.Settings.EffectiveUiLanguage);
    }

    [TestMethod]
    public async Task ThemePreviewRaisesUnsavedNoticeUntilPreferencesAreSaved()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        SettingsStore store = new(Path.Combine(temporary.Path, "settings.json"));
        AppSettings initial = new(cli, AppConstants.DefaultCliTimeoutSeconds, "fr", AppConstants.ThemeDark);
        await store.SaveAsync(initial);

        StubProcessRunner runner = new(ProcessRunResult.Completed(0, AppConstants.MinSupportedCliVersion, string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(temporary.Path),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new StubFileDialogs());
        CompanionRuntime runtime = factory.CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 12, 2, 1)),
            CliPath = cli,
        };
        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(),
            new CountingCoordinator(runtime),
            new StubConfigClient(temporary.Path),
            new StubSectionRootsClient(),
            new StubFileDialogs(),
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations());
        List<string?> raised = [];
        settings.PropertyChanged += (_, args) => raised.Add(args.PropertyName);

        await settings.InitializeAsync(new SettingsLoadResult(initial, SettingsLoadState.Loaded));
        Assert.IsFalse(settings.HasUnsavedThemeChange);

        settings.SelectedUiTheme = UiThemeOption.Resolve(settings.UiThemeOptions, AppConstants.ThemeLight);

        Assert.IsTrue(settings.HasUnsavedThemeChange);
        Assert.Contains(nameof(SettingsViewModel.HasUnsavedThemeChange), raised);
        SettingsLoadResult beforeSave = await store.LoadAsync();
        Assert.AreEqual(AppConstants.ThemeDark, beforeSave.Settings.EffectiveUiTheme);

        await ((AsyncRelayCommand)settings.SavePreferencesCommand).ExecuteAsync(null);

        Assert.IsFalse(settings.HasUnsavedThemeChange);
        SettingsLoadResult afterSave = await store.LoadAsync();
        Assert.AreEqual(AppConstants.ThemeLight, afterSave.Settings.EffectiveUiTheme);

        settings.SelectedUiTheme = UiThemeOption.Resolve(settings.UiThemeOptions, AppConstants.ThemeLight);
        Assert.IsFalse(settings.HasUnsavedThemeChange);
    }

    private sealed class SingleResponseHandler(string payload) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
    }

    private sealed class UnusedScheduler : ITaskSchedulerService
    {
        public Task<ScheduledTaskSnapshot> ReadAsync(
            ScheduledTaskContract? expectedContract,
            CancellationToken cancellationToken) =>
            Task.FromResult(ScheduledTaskSnapshot.Absent);

        public Task CreateOrUpdateAsync(ScheduledTaskRegistration registration, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class UnusedConfirmation : ISchedulingConfirmationService
    {
        public bool ConfirmDelete() => true;
    }

    private sealed class CountingCoordinator(CompanionRuntime current) : ICompanionRuntimeCoordinator
    {
        public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;
        public int ApplyCalls { get; private set; }
        public CompanionRuntime Current { get; private set; } = current;

        public Task<CompanionRuntime> ApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            ApplyCalls++;
            Current = Current with { CliPath = settings.CliPath };
            RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(Current));
            return Task.FromResult(Current);
        }
    }

    private sealed class StubConfigClient(string folder) : ICortexConfigClient
    {
        private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        public Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CortexConfigSnapshot(true, Hash, true, folder, null));

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath, string knowledgeBasePath, string? expectedContentHash, bool expectAbsent, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class StubSectionRootsClient : ISectionRootsClient
    {
        private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

        public Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SectionRootsSnapshot(true, Hash, true, null, false, [], null));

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
