// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security;
using System.Windows.Input;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.TestSupport;

/// <summary>Builds the My sources and Settings view models on fakes that start no process.</summary>
internal static class SourcesStubs
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    public const string PageTitle = "Run Book";

    /// <summary>A pages view model whose configuration file exists only when asked to.</summary>
    public static async Task<(PagesViewModel Model, PagesClient Client, string ConfigPath)> PagesAsync(
        string root,
        PagesClient? client = null,
        bool configured = true,
        bool initialize = true)
    {
        client ??= new PagesClient();
        string configPath = Path.Combine(root, $"confluence-{Guid.NewGuid():N}.toml");
        ConfluenceConfigStore store = new(configPath);
        if (configured)
        {
            await store.WriteAsync(
                new ConfluenceConfiguration(
                    2,
                    "https://wiki.example.test",
                    "cortex/confluence",
                    new DateTimeOffset(2090, 1, 1, 0, 0, 0, TimeSpan.Zero),
                    null,
                    10,
                    0.1,
                    [new ConfluenceSpaceConfiguration("DOC", "confluence/DOC", "pro-confidentiel", ConfluenceSelection.Pages, ["100"])]),
                null,
                CancellationToken.None);
        }

        PagesViewModel model = new(
            client,
            new PagesMutationService(client, store, new Confirmations()),
            null,
            null,
            new ConfluenceConfigPathResolution(configPath, ConfluenceConfigPathOrigin.Default, "APPDATA"),
            []);
        if (initialize)
        {
            await model.InitializeAsync(isReadOnly: false);
        }

        return (model, client, configPath);
    }

    public static PagesContract Contract(params string[] pageIds) => new()
    {
        ContractVersion = 2,
        Spaces = pageIds.Length == 0 ? [] :
        [
            new ConfiguredSpaceContract
            {
                SpaceKey = "DOC",
                Selection = "pages",
                Target = "confluence/DOC",
                Classification = "pro-confidentiel",
                Pages = [.. pageIds.Select(id => new ConfiguredPageContract { PageId = id, Title = PageTitle })],
            },
        ],
        LastSync = new LastSyncContract(),
    };

    public static ConfluenceCliResult<PagesContract> Read(params string[] pageIds) =>
        new(CortexExitCode.Ok, Contract(pageIds), string.Empty, false, null);

    public static ConfluenceCliResult<PagesContract> Failure(CortexExitCode code = CortexExitCode.Error) =>
        new(code, null, "Cortex Confluence error: unreadable.", false, null);

    public static SecureString Token(string value)
    {
        SecureString token = new();
        foreach (char character in value)
        {
            token.AppendChar(character);
        }

        token.MakeReadOnly();
        return token;
    }

    public static Task ExecuteAsync(ICommand command, object? parameter = null) =>
        command is AsyncRelayCommand plain
            ? plain.ExecuteAsync(parameter)
            : ((AsyncRelayCommand<ConfiguredPageViewModel>)command).ExecuteAsync((ConfiguredPageViewModel)parameter!);

    /// <summary>A settings view model on a compatible Cortex, initialized from saved settings.</summary>
    public static async Task<SettingsHarness> SettingsAsync(
        string root,
        ConfigClient? config = null,
        bool wholeFolder = true,
        string secondEntry = "OK",
        int failures = 0)
    {
        string cli = Path.Combine(root, "cortex.exe");
        await File.WriteAllBytesAsync(cli, [0x4d, 0x5a]);
        SettingsStore store = new(Path.Combine(root, $"settings-{Guid.NewGuid():N}.json"));
        AppSettings saved = new(cli);
        await store.SaveAsync(saved);
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
        CompanionRuntime runtime = new CompanionRuntimeFactory(
            new AppPaths(root),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new FileDialogs()).CreatePending() with
        {
            Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 8, 8, 0)),
            CliPath = cli,
        };
        config ??= new ConfigClient(root);
        SettingsViewModel settings = new(
            store,
            new CliPathDiscovery(root, root),
            new Coordinator(runtime),
            config,
            new SectionRoots(wholeFolder),
            new FileDialogs(),
            new CredentialTargets(),
            new CredentialStore(),
            new RootConfirmations(),
            doctorClient: new Doctor(secondEntry, failures),
            clipboardService: new Clipboard());
        await settings.InitializeAsync(new SettingsLoadResult(saved, SettingsLoadState.Loaded));
        return new SettingsHarness(settings, config);
    }

    internal sealed record SettingsHarness(SettingsViewModel Settings, ConfigClient Config);

    internal sealed class PagesClient : IConfluenceCliClient
    {
        public Func<Task<ConfluenceCliResult<PagesContract>>> Pages { get; set; } =
            () => Task.FromResult(Read());

        public SourceStatusContract? Status { get; set; }

        public int Reads { get; private set; }

        public Task<ConfluenceCliResult<PagesContract>> GetPagesAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Pages();
        }

        public Task<ConfluenceCliResult<SourceStatusContract>> GetSourceStatusAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new ConfluenceCliResult<SourceStatusContract>(
                Status is null ? CortexExitCode.Error : CortexExitCode.Ok, Status, string.Empty, false, null));

        public Task<ConfluenceCliResult<ResolvedPageContract>> ResolveAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ConfluenceCliResult<ScopePreviewContract>> PreviewAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    internal sealed class ConfigClient(string? folder) : ICortexConfigClient
    {
        public bool Invalid { get; set; }

        public bool Fails { get; set; }

        public TaskCompletionSource<CortexConfigMutationResult> Save { get; } = new();

        public Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Fails
                ? Task.FromException<CortexConfigSnapshot>(new CortexCliContractException("Cortex config could not be read."))
                : Task.FromResult(Invalid
                    ? new CortexConfigSnapshot(true, Hash, false, null, null)
                    : new CortexConfigSnapshot(true, Hash, true, folder, null));

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath, string knowledgeBasePath, string? expectedContentHash, bool expectAbsent, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Save.Task;
    }

    private sealed class Confirmations : IPageMutationConfirmationService
    {
        public bool ConfirmAdd(ResolvedPageContract page) => true;
        public bool ConfirmAddSpace(string spaceKey, string classification) => true;
        public bool ConfirmDiscardEmptySpace(string spaceKey) => false;
        public ConfluenceSelection? ChooseScope(ScopePreviewContract preview) => null;
        public bool ConfirmRemove(string spaceKey, string pageId, string? title) => true;
        public string? ConfirmModeChange(string spaceKey, ConfluenceSelection targetSelection, IReadOnlyList<string> targetPageIds) => null;
    }

    private sealed class SectionRoots(bool wholeFolder) : ISectionRootsClient
    {
        public Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SectionRootsSnapshot(
                true, Hash, true, null, wholeFolder, [new SectionRoot("operations", null, false, true)], null));

        public Task<SectionRootMutationResult> SetSectionRootAsync(
            string cliPath, string section, string root, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SectionRootMutationResult> ClearSectionRootAsync(
            string cliPath, string section, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Doctor(string secondEntry, int failures) : ICortexDoctorClient
    {
        public Task<DoctorReport> RunDoctorAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Dictionary<string, int> counts = new(StringComparer.Ordinal)
            {
                ["OK"] = 3,
                ["WARN"] = 0,
                ["FAIL"] = failures,
                ["SKIP"] = 0,
                ["UNKNOWN"] = 0,
                ["INFO"] = 0,
            };
            DoctorSection clients = new("clients", "Client layers",
            [
                new DoctorCheck("client.claude-desktop.binary", "OK", "present"),
                new DoctorCheck("client.claude-desktop.entry", "OK", "present"),
                new DoctorCheck("client.claude-desktop.paths", "OK", "valid"),
                new DoctorCheck("client.claude-code.entry", secondEntry, "fixture"),
                new DoctorCheck("client.claude-code.paths", secondEntry == "OK" ? "OK" : "SKIP", "fixture"),
            ]);
            return Task.FromResult(new DoctorReport(
                1, "2026.1202.1", true, "2026-12-03T12:00:00+00:00", new DoctorSummary(counts, failures, 0), [clients]));
        }

        public Task<ClientRegistrationReport> RegisterAllClientsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class Clipboard : IClipboardService
    {
        public void SetText(string text)
        {
        }
    }

    private sealed class Coordinator(CompanionRuntime current) : ICompanionRuntimeCoordinator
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

    private sealed class FileDialogs : IFileDialogService
    {
        public string? SelectCliExecutable(string? currentPath) => null;
        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;
        public string? SelectSectionRootDirectory(string section, string? currentPath) => null;
        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;
        public string? SelectProfileToImport() => null;
        public string? SelectProfileExportPath() => null;
    }

    private sealed class CredentialTargets : IConfluenceCredentialTargetProvider
    {
        public Task<string?> GetTargetAsync(string cliPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }

    private sealed class CredentialStore : IConfluenceCredentialStore
    {
        public Task StoreAsync(string targetName, SecureString personalAccessToken, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RootConfirmations : ISectionRootConfirmationService
    {
        public bool ConfirmMount(string section, string root) => true;
        public bool ConfirmUseDefault(string section, string defaultRoot) => true;
    }
}
