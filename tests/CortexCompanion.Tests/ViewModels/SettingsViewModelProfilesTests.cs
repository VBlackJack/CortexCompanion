// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Text;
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
        await File.WriteAllTextAsync(dialogs.ImportPath, ProfileContent);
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

        settings.ProfilePinsDirectory = Path.Combine(temporary.Path, AppConstants.ProfilePinsDirectoryName);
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
        await File.WriteAllTextAsync(dialogs.ImportPath, ProfileContent);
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
        settings.ProfilePinsDirectory = Path.Combine(temporary.Path, AppConstants.ProfilePinsDirectoryName);
        await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));

        await ExecuteAsync(settings.ImportProfileCommand);

        Assert.AreEqual(1, profileClient.ValidateCount);
        Assert.AreEqual(1, profileClient.ApplyCount);
        Assert.AreEqual(UiStrings.SettingsProfilesApplyCancelled, settings.ProfileStatusText);
        AssertNoPinLeft(temporary.Path);
    }

    [TestMethod]
    public async Task InvalidProfileShowsLocalizedSentenceWithoutRawValidatorText()
    {
        const string RawError = "$.spaces[0].key: raw-validator-detail";
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { ValidationErrors = [RawError] },
            accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.AreEqual(UiStrings.SettingsProfilesInvalid, harness.Settings.ProfileStatusText);
        Assert.DoesNotContain(RawError, harness.Settings.ProfileStatusText, StringComparison.Ordinal);
        Assert.AreEqual(0, harness.Client.ApplyCount);
    }

    [TestMethod]
    public async Task ConfirmedConnectionChangeIsAppliedWithConsentOnlyOnTheRealApply()
    {
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { PreviewConnectionChanges = BothChanged },
            accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(2, harness.Client.Calls);
        Assert.IsTrue(harness.Client.Calls[0].DryRun);
        Assert.IsFalse(harness.Client.Calls[0].AllowConnectionChange);
        Assert.IsFalse(harness.Client.Calls[1].DryRun);
        Assert.IsTrue(harness.Client.Calls[1].AllowConnectionChange);
        Assert.AreSame(BothChanged, harness.Confirmations.LastPreview!.ConnectionChanges);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task ProfileWithoutConnectionChangeNeverPassesConsent()
    {
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { PreviewConnectionChanges = new TeamProfileConnectionChanges(null, null) },
            accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(2, harness.Client.Calls);
        Assert.IsFalse(harness.Client.Calls[1].AllowConnectionChange);
    }

    [TestMethod]
    public async Task DeclinedConnectionChangeRunsNoRealApply()
    {
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { PreviewConnectionChanges = BothChanged },
            accept: false);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(1, harness.Client.Calls);
        Assert.IsTrue(harness.Client.Calls[0].DryRun);
        Assert.AreEqual(UiStrings.SettingsProfilesApplyCancelled, harness.Settings.ProfileStatusText);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task PreviewAndApplyReadTheSamePrivateCopyEvenIfTheSourceChanges()
    {
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { PreviewConnectionChanges = BothChanged },
            accept: true);
        harness.Confirmations.OnConfirm = () => File.WriteAllText(harness.ProfilePath, "tampered = true");

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(2, harness.Client.Calls);
        foreach (StubProfileClient.Call call in harness.Client.Calls)
        {
            Assert.AreNotEqual(harness.ProfilePath, call.Path);
            Assert.StartsWith(
                Path.Combine(harness.Root, AppConstants.ProfilePinsDirectoryName),
                call.Path,
                StringComparison.OrdinalIgnoreCase);
            Assert.AreEqual(ProfileContent, call.ContentAtCall);
        }

        Assert.AreEqual(harness.Client.Calls[0].Path, harness.Client.Calls[1].Path);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task PinnedCopyChangedAfterPreviewRefusesAndNeverRunsApply()
    {
        using Harness harness = await Harness.CreateAsync(
            new StubProfileClient { PreviewConnectionChanges = BothChanged },
            accept: true);
        harness.Confirmations.OnConfirm = () =>
            File.WriteAllText(harness.Confirmations.LastPreview!.ProfilePath, "tampered = true");

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(1, harness.Client.Calls);
        Assert.AreEqual(UiStrings.SettingsProfilesPinChanged, harness.Settings.ProfileStatusText);
        Assert.AreEqual(UiStrings.SettingsProfilesPinChanged, harness.Settings.StatusMessage);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task PinnedCopyRemovedAfterPreviewRefusesAndNeverRunsApply()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true);
        harness.Confirmations.OnConfirm = () => File.Delete(harness.Confirmations.LastPreview!.ProfilePath);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.HasCount(1, harness.Client.Calls);
        Assert.AreEqual(UiStrings.SettingsProfilesPinChanged, harness.Settings.ProfileStatusText);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task ConsentServiceIsNeverNullEvenWhenNoneIsInjected()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true, injectConfirmations: false);

        System.Reflection.FieldInfo? field = typeof(SettingsViewModel).GetField(
            "_profileConfirmations",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        Assert.IsNotNull(field);
        Assert.IsInstanceOfType<TeamProfileConfirmationService>(field.GetValue(harness.Settings));
    }

    [TestMethod]
    public async Task StalePinDirectoryIsSweptAndYoungOneIsKept()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true);
        string pins = Path.Combine(harness.Root, AppConstants.ProfilePinsDirectoryName);
        string stale = CreateSiblingPin(pins, TimeSpan.FromMinutes(AppConstants.ProfilePinStaleAgeMinutes + 5));
        string young = CreateSiblingPin(pins, TimeSpan.FromMinutes(1));

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.IsFalse(Directory.Exists(stale), "The stale pin directory was not swept.");
        Assert.IsTrue(Directory.Exists(young), "A young pin directory must not be swept.");
    }

    [TestMethod]
    public async Task StalePinSweepFailureDoesNotBlockTheImport()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true);
        string pins = Path.Combine(harness.Root, AppConstants.ProfilePinsDirectoryName);
        string stale = CreateSiblingPin(pins, TimeSpan.FromMinutes(AppConstants.ProfilePinStaleAgeMinutes + 5));
        using FileStream held = new(
            Path.Combine(stale, "orphan.toml"),
            FileMode.Open,
            FileAccess.Read,
            FileShare.None);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.IsTrue(Directory.Exists(stale), "The undeletable stale directory should remain.");
        Assert.HasCount(2, harness.Client.Calls);
    }

    private static string CreateSiblingPin(string pins, TimeSpan age)
    {
        string directory = Path.Combine(pins, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "orphan.toml"), ProfileContent);
        Directory.SetCreationTimeUtc(directory, DateTime.UtcNow - age);
        return directory;
    }

    [TestMethod]
    public async Task OversizedProfileIsRefusedBeforeAnyCortexCall()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true);
        await File.WriteAllTextAsync(harness.ProfilePath, new string('a', AppConstants.MaxProfileFileBytes + 1));

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.AreEqual(0, harness.Client.ValidateCount);
        Assert.IsEmpty(harness.Client.Calls);
        Assert.AreEqual(UiStrings.SettingsProfilesPinFailed, harness.Settings.ProfileStatusText);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task MissingProfileFileIsRefusedBeforeAnyCortexCall()
    {
        using Harness harness = await Harness.CreateAsync(new StubProfileClient(), accept: true);
        File.Delete(harness.ProfilePath);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.AreEqual(0, harness.Client.ValidateCount);
        Assert.AreEqual(UiStrings.SettingsProfilesPinFailed, harness.Settings.ProfileStatusText);
    }

    [TestMethod]
    public async Task FailedApplyDeletesThePinnedCopyAndShowsAStableLocalizedSentence()
    {
        StubProfileClient client = new()
        {
            ApplyFailure = RefusalFailure("2026-12-05T10:00:00 INFO noisy log record\nCortex profile error: refused it"),
        };
        using Harness harness = await Harness.CreateAsync(client, accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        string expected = UiStrings.FormatSettingsProfilesApplyFailed(
            UiStrings.SettingsProfilesCliInvalidInput + " Cortex profile error: refused it");
        Assert.AreEqual(expected, harness.Settings.ProfileStatusText);
        Assert.DoesNotContain("noisy log record", harness.Settings.ProfileStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("with exit code", harness.Settings.ProfileStatusText, StringComparison.Ordinal);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task FailedPreviewShowsLocalizedSentenceNotTheEnglishExceptionText()
    {
        StubProfileClient client = new() { PreviewFailure = RefusalFailure(string.Empty, exitCode: AppConstants.CliExitLocked) };
        using Harness harness = await Harness.CreateAsync(client, accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.AreEqual(
            UiStrings.FormatSettingsProfilesPreviewFailed(UiStrings.SettingsProfilesCliLocked),
            harness.Settings.ProfileStatusText);
        Assert.HasCount(1, client.Calls);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task TimedOutApplyShowsTheTimeoutSentence()
    {
        StubProfileClient client = new()
        {
            ApplyFailure = new CortexCliContractException("English timeout detail", outcomeUnknown: true, timedOut: true),
        };
        using Harness harness = await Harness.CreateAsync(client, accept: true);

        await ExecuteAsync(harness.Settings.ImportProfileCommand);

        Assert.AreEqual(UiStrings.SettingsConfigTimedOut, harness.Settings.ProfileStatusText);
        AssertNoPinLeft(harness.Root);
    }

    [TestMethod]
    public async Task FailedExportShowsLocalizedSentenceNotRawStandardError()
    {
        StubProfileClient client = new()
        {
            ExportFailure = RefusalFailure("2026-12-05T10:00:00 ERROR debug record in the pipe", exitCode: 1),
        };
        using Harness harness = await Harness.CreateAsync(client, accept: true);

        await ExecuteAsync(harness.Settings.ExportProfileCommand);

        Assert.AreEqual(
            UiStrings.FormatSettingsProfilesExportFailed(UiStrings.SettingsProfilesCliError),
            harness.Settings.ProfileStatusText);
    }

    [TestMethod]
    public void ProfileFailureMappingUsesTheExitCodeAndFallsBackWithoutOne()
    {
        Assert.AreEqual(
            UiStrings.SettingsProfilesCliLocked,
            SettingsViewModel.DescribeProfileFailure(RefusalFailure(string.Empty, AppConstants.CliExitLocked)));
        Assert.AreEqual(
            UiStrings.SettingsProfilesCliConflict,
            SettingsViewModel.DescribeProfileFailure(RefusalFailure(string.Empty, AppConstants.CliExitConflict)));
        Assert.AreEqual(
            UiStrings.SettingsProfilesCliInvalidInput,
            SettingsViewModel.DescribeProfileFailure(RefusalFailure(string.Empty, AppConstants.CliExitInvalidInput)));
        Assert.AreEqual(
            UiStrings.SettingsProfilesCliError,
            SettingsViewModel.DescribeProfileFailure(RefusalFailure(string.Empty, 99)));
        Assert.AreEqual(
            UiStrings.SettingsProfilesCliError,
            SettingsViewModel.DescribeProfileFailure(new CortexCliContractException("could not be started")));
    }

    private const string ProfileContent = "name = \"Engineering\"\n";

    private static readonly TeamProfileConnectionChanges BothChanged = new(
        new TeamProfileConnectionChange("https://wiki-a.example", "https://wiki-b.example"),
        new TeamProfileConnectionChange("personal-pat", "git:https://github.com"));

    private static CortexCliContractException RefusalFailure(
        string standardError,
        int exitCode = AppConstants.CliExitInvalidInput)
    {
        CortexCliContractException exception = new($"Cortex profile apply failed with exit code {exitCode}: {standardError}");
        exception.Data[AppConstants.ProfileFailureExitCodeKey] = exitCode;
        exception.Data[AppConstants.ProfileFailureStandardErrorKey] = standardError;
        return exception;
    }

    private static void AssertNoPinLeft(string root)
    {
        string pins = Path.Combine(root, AppConstants.ProfilePinsDirectoryName);
        Assert.IsFalse(
            Directory.Exists(pins) && Directory.EnumerateFileSystemEntries(pins).Any(),
            "A pinned profile copy was left behind.");
    }

    private sealed class Harness : IDisposable
    {
        private readonly TemporaryDirectory _temporary;

        private Harness(TemporaryDirectory temporary, SettingsViewModel settings, StubProfileClient client, StubProfileConfirmations confirmations, string profilePath)
        {
            _temporary = temporary;
            Settings = settings;
            Client = client;
            Confirmations = confirmations;
            ProfilePath = profilePath;
        }

        public SettingsViewModel Settings { get; }
        public StubProfileClient Client { get; }
        public StubProfileConfirmations Confirmations { get; }
        public string ProfilePath { get; }
        public string Root => _temporary.Path;

        public static async Task<Harness> CreateAsync(StubProfileClient client, bool accept, bool injectConfirmations = true)
        {
            TemporaryDirectory temporary = new();
            string cli = temporary.CreateFakeCli();
            SettingsStore store = new(Path.Combine(temporary.Path, $"settings-{Guid.NewGuid():N}.json"));
            AppSettings appSettings = new(cli);
            await store.SaveAsync(appSettings);
            string profilePath = Path.Combine(temporary.Path, "team.toml");
            await File.WriteAllTextAsync(profilePath, ProfileContent);
            StubFileDialogs dialogs = new()
            {
                ImportPath = profilePath,
                ExportPath = Path.Combine(temporary.Path, "exported.toml"),
            };
            StubProfileConfirmations confirmations = new(accept);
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
                teamProfileClient: client,
                profileConfirmations: injectConfirmations ? confirmations : null);
            settings.ProfilePinsDirectory = Path.Combine(temporary.Path, AppConstants.ProfilePinsDirectoryName);
            await settings.InitializeAsync(new SettingsLoadResult(appSettings, SettingsLoadState.Loaded));
            return new Harness(temporary, settings, client, confirmations, profilePath);
        }

        public void Dispose() => _temporary.Dispose();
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
        public sealed record Call(string Path, bool DryRun, bool AllowConnectionChange, string? ContentAtCall);

        public List<Call> Calls { get; } = [];
        public int ValidateCount { get; private set; }
        public int ApplyCount => Calls.Count;
        public int ExportCount { get; private set; }
        public TeamProfileConnectionChanges? PreviewConnectionChanges { get; init; }
        public Exception? PreviewFailure { get; init; }
        public Exception? ApplyFailure { get; init; }
        public Exception? ExportFailure { get; init; }
        public IReadOnlyList<string>? ValidationErrors { get; init; }

        public Task<TeamProfileValidationResult> ValidateAsync(
            string cliPath, string profilePath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ValidateCount++;
            return Task.FromResult(new TeamProfileValidationResult(
                ValidationErrors is null,
                profilePath,
                "Engineering",
                2,
                1,
                ValidationErrors ?? []));
        }

        public Task<TeamProfileExportResult> ExportAsync(
            string cliPath, string outputPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            ExportCount++;
            if (ExportFailure is not null)
            {
                throw ExportFailure;
            }

            return Task.FromResult(new TeamProfileExportResult(outputPath, "Engineering", true, []));
        }

        public Task<TeamProfileApplyResult> ApplyAsync(
            string cliPath,
            string profilePath,
            bool dryRun,
            bool replaceSpaces,
            bool allowConnectionChange,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            string? content = File.Exists(profilePath) ? File.ReadAllText(profilePath, Encoding.UTF8) : null;
            Calls.Add(new Call(profilePath, dryRun, allowConnectionChange, content));
            Exception? failure = dryRun ? PreviewFailure : ApplyFailure;
            if (failure is not null)
            {
                throw failure;
            }

            return Task.FromResult(new TeamProfileApplyResult(
                dryRun,
                profilePath,
                "Engineering",
                true,
                true,
                1,
                0,
                0,
                false,
                true,
                ["Run sync"],
                dryRun ? PreviewConnectionChanges : null));
        }
    }

    private sealed class StubProfileConfirmations(bool accept) : ITeamProfileConfirmationService
    {
        public int Count { get; private set; }
        public bool LastReplaceSpaces { get; private set; }
        public TeamProfileApplyResult? LastPreview { get; private set; }
        public Action? OnConfirm { get; set; }

        public bool ConfirmApply(TeamProfileApplyResult preview, bool replaceExistingSpaces)
        {
            Count++;
            LastReplaceSpaces = replaceExistingSpaces;
            LastPreview = preview;
            OnConfirm?.Invoke();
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
