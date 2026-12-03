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
public sealed class SettingsViewModelProfilesTests
{
    private const string HashA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [TestMethod]
    public async Task ImportProfileValidatesPreviewsConfirmsAndRefreshesPages()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string settingsPath = Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json");
        SettingsStore store = new(settingsPath);
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubFileDialogs dialogs = new()
        {
            ImportPath = Path.Combine(temporary.Path, "team.toml"),
            ExportPath = Path.Combine(temporary.Path, "exported.toml"),
        };
        StubProfileClient profileClient = new();
        StubProfileConfirmations confirmations = new(accept: true);

        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(Path.GetDirectoryName(cli), temporary.Path),
            new StubRuntimeCoordinator(CreateCompatibleRuntime(temporary.Path, cli)),
            new StubConfigClient(temporary.Path),
            new StubSectionRootsClient(),
            dialogs,
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations(),
            serverConfigClient: null,
            daemonControlClient: null,
            serverModeConfirmations: null,
            teamProfileClient: profileClient,
            profileConfirmations: confirmations);

        bool? refreshedConfluence = null;
        settings.TeamProfileAppliedAsync += confluenceChanged =>
        {
            refreshedConfluence = confluenceChanged;
            return Task.CompletedTask;
        };

        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));

        Assert.IsTrue(settings.ImportProfileCommand.CanExecute(null));
        Assert.IsTrue(settings.ExportProfileCommand.CanExecute(null));

        settings.ReplaceExistingConfluenceSpaces = true;
        await ExecuteAsync(settings.ImportProfileCommand);

        Assert.AreEqual(1, profileClient.ValidateCount);
        Assert.AreEqual(2, profileClient.ApplyCount);
        Assert.IsTrue(confirmations.Count == 1 && confirmations.LastReplaceSpaces);
        Assert.IsTrue(refreshedConfluence);
        Assert.Contains(UiStrings.SettingsProfilesReindexHint, settings.ProfileStatusText, StringComparison.Ordinal);

        await ExecuteAsync(settings.ExportProfileCommand);
        Assert.AreEqual(1, profileClient.ExportCount);
        Assert.Contains(dialogs.ExportPath!, settings.ProfileStatusText, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task CancelledApplyDoesNotExecuteFinalMutation()
    {
        using TemporaryDirectory temporary = new();
        string cli = temporary.CreateFakeCli();
        string settingsPath = Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json");
        SettingsStore store = new(settingsPath);
        AppSettings appSettings = new(cli);
        await store.SaveAsync(appSettings);

        StubFileDialogs dialogs = new() { ImportPath = Path.Combine(temporary.Path, "team.toml") };
        StubProfileClient profileClient = new();
        StubProfileConfirmations confirmations = new(accept: false);

        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(Path.GetDirectoryName(cli), temporary.Path),
            new StubRuntimeCoordinator(CreateCompatibleRuntime(temporary.Path, cli)),
            new StubConfigClient(temporary.Path),
            new StubSectionRootsClient(),
            dialogs,
            new StubCredentialTargetProvider(),
            new StubCredentialStore(),
            new StubSectionRootConfirmations(),
            serverConfigClient: null,
            daemonControlClient: null,
            serverModeConfirmations: null,
            teamProfileClient: profileClient,
            profileConfirmations: confirmations);
        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));

        await ExecuteAsync(settings.ImportProfileCommand);

        Assert.AreEqual(1, profileClient.ValidateCount);
        Assert.AreEqual(1, profileClient.ApplyCount);
        Assert.AreEqual(UiStrings.SettingsProfilesApplyCancelled, settings.ProfileStatusText);
    }

    private static CompanionRuntime CreateCompatibleRuntime(string root, string cliPath)
    {
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(root),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new StubFileDialogs());
        return factory.CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 8, 8, 0)),
            CliPath = cliPath,
        };
    }

    private static Task ExecuteAsync(ICommand command) => ((AsyncRelayCommand)command).ExecuteAsync(null);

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

    private sealed class StubProfileClient : ITeamProfileClient
    {
        public int ValidateCount { get; private set; }
        public int ApplyCount { get; private set; }
        public int ExportCount { get; private set; }

        public Task<TeamProfileValidationResult> ValidateAsync(
            string cliPath, string profilePath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ValidateCount++;
            return Task.FromResult(new TeamProfileValidationResult(true, profilePath, "Engineering", 2, 1, []));
        }

        public Task<TeamProfileExportResult> ExportAsync(
            string cliPath, string outputPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ExportCount++;
            return Task.FromResult(new TeamProfileExportResult(outputPath, "Engineering", true, []));
        }

        public Task<TeamProfileApplyResult> ApplyAsync(
            string cliPath, string profilePath, bool dryRun, bool replaceSpaces, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ApplyCount++;
            return Task.FromResult(new TeamProfileApplyResult(
                dryRun, profilePath, "Engineering", true, true, 1, 0, 0, false, true, ["Run sync"]));
        }
    }

    private sealed class StubProfileConfirmations(bool accept) : ITeamProfileConfirmationService
    {
        public int Count { get; private set; }
        public bool LastReplaceSpaces { get; private set; }

        public bool ConfirmApply(TeamProfileApplyResult preview, bool replaceExistingSpaces)
        {
            Count++;
            LastReplaceSpaces = replaceExistingSpaces;
            return accept;
        }
    }

    private sealed class StubFileDialogs : IFileDialogService
    {
        public string? ImportPath { get; init; }
        public string? ExportPath { get; init; }
        public string? SelectCliExecutable(string? currentPath) => null;
        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;
        public string? SelectSectionRootDirectory(string section, string? currentPath) => null;
        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;
        public string? SelectProfileToImport() => ImportPath;
        public string? SelectProfileExportPath() => ExportPath;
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
