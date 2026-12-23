// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>A failed update, the reads that follow a change, and what Search keeps apart.</summary>
[TestClass]
public sealed class SourcesFailureStateTests
{
    private static readonly DateTime NewExpiry = new(2091, 5, 1);

    [TestMethod]
    public async Task AFailedUpdateBannerSurvivesWhatHappensOnThePage()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary);
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);

        await SourcesStubs.ExecuteAsync(model.OpenPageCommand, new ConfiguredPageViewModel("NOPE", "1", "Elsewhere", null));
        Assert.AreEqual(UiStrings.SourcesBrowserFailed, model.ShownStateMessage);
        AssertFailedBanner(model);

        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = null;
        await SubmitAsync(model, string.Empty);
        Assert.AreEqual(UiStrings.FlowConnectFirst, model.ShownStateMessage);
        AssertFailedBanner(model);

        await SourcesStubs.ExecuteAsync(model.CloseSourceFormCommand);
        await SourcesStubs.ExecuteAsync(model.ShowAddSourceCommand);
        await SubmitAsync(model, string.Empty);
        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialEmpty, model.ShownStateMessage);
        AssertFailedBanner(model);

        client.Pages = () => Task.FromResult(SourcesStubs.Failure());
        await SourcesStubs.ExecuteAsync(model.RefreshCommand);
        Assert.IsTrue(model.CanOfferRetry);
        AssertFailedBanner(model);
    }

    [TestMethod]
    public async Task ForgettingAFailedUpdateLeavesTheMessageAsItIs()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _) = await ModelAsync(temporary);
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);
        string message = model.StateMessage;

        model.ForgetUpdateFailure();

        Assert.AreEqual(SourceNotice.None, model.Notice, model.NoticeText);
        Assert.AreEqual(message, model.StateMessage);
        Assert.AreEqual(string.Empty, model.ShownStateMessage);
        Assert.IsFalse(model.HasSourceError);
    }

    [TestMethod]
    public async Task AReportedSelectionThatIsCurrentTakesTheSavedChangeBack()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary, Current("g1"));

        await SourcesStubs.ExecuteAsync(model.RemoveCommand, new ConfiguredPageViewModel("DOC", "100", "Run Book", null));
        Assert.AreEqual(UiStrings.PagesMutationCommitted, model.StateMessage);
        client.Status = null;
        await SourcesStubs.ExecuteAsync(model.RefreshCommand);

        Assert.IsFalse(model.HasUncollectedSources);
        Assert.AreEqual(SourceNotice.None, model.Notice, model.NoticeText);
    }

    [TestMethod]
    public async Task ASavedExpiryDateDoesNotSayThatTheSourcesChanged()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _) = await ModelAsync(temporary);

        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = NewExpiry;
        await SubmitAsync(model, string.Empty);

        Assert.IsFalse(model.HasUncollectedSources);
        Assert.AreEqual(SourceNotice.AccessSaved, model.Notice, model.NoticeText);
    }

    [TestMethod]
    public async Task ANewGenerationIsReadOnceAndSilently()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary, Current("g1"));
        client.PageReads = 0;
        client.StatusReads = 0;
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await SourcesStubs.ExecuteAsync(model.ShowAddSourceCommand);
        model.SourceUrl = "typed";
        string message = model.StateMessage;

        model.SetIndexEvidence(Evidence("g1"));
        Assert.AreEqual(0, client.StatusReads, "The report already names this generation.");
        client.Status = Current("g2");
        model.SetIndexEvidence(Evidence("g2"));
        model.SetIndexEvidence(Evidence("g2"));
        await model.SilentRead;

        Assert.AreEqual(1, client.StatusReads);
        Assert.AreEqual(0, client.PageReads);
        CollectionAssert.DoesNotContain(changed, nameof(PagesViewModel.IsLoading));
        Assert.IsTrue(model.ShowAddSource);
        Assert.AreEqual("typed", model.SourceUrl);
        Assert.AreEqual(message, model.StateMessage);
    }

    [TestMethod]
    public async Task ANewGenerationWaitsForTheBusyTimeToEnd()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary, Current("g1"));
        client.StatusReads = 0;
        model.SetRuntimeBusy(true);

        client.Status = Current("g2");
        model.SetIndexEvidence(Evidence("g2"));
        Assert.AreEqual(0, client.StatusReads);
        model.SetRuntimeBusy(false);
        await model.SilentRead;

        Assert.AreEqual(1, client.StatusReads);
    }

    [TestMethod]
    public async Task AFailedSilentReadKeepsTheReportAndIsNotRepeated()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary, Current("g1"));
        client.StatusReads = 0;
        client.Status = null;

        model.SetIndexEvidence(Evidence("g2"));
        await model.SilentRead;
        model.SetIndexEvidence(Evidence("g2"));
        model.SetRuntimeBusy(true);
        model.SetRuntimeBusy(false);
        await model.SilentRead;

        Assert.AreEqual(1, client.StatusReads);
        Assert.IsFalse(model.HasSourceError);
        Assert.AreNotEqual(SourceReadinessState.Unknown, model.ReadinessState);
    }

    [TestMethod]
    public async Task AnUnknownGenerationStartsNoRead()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary, Current("g1"));
        client.StatusReads = 0;

        model.SetIndexEvidence(Evidence(UiStrings.ValueUnknown) with { HasPublishedGeneration = false });

        Assert.AreEqual(0, client.StatusReads);
    }

    [TestMethod]
    public async Task ANormalUpdateReadsTheSourcesOnce()
    {
        using TemporaryDirectory temporary = new();
        string runRoot = Path.Combine(temporary.Path, "runs");
        Directory.CreateDirectory(Path.Combine(temporary.Path, "doc", "generations", "published", "documents"));
        await File.WriteAllTextAsync(Path.Combine(temporary.Path, "doc", "current.json"),
            """{"schema_version":1,"generation_id":"published"}""");
        IngestionPathResolution publication = new("config", IngestionPathOrigin.Default, "default", temporary.Path,
            IngestionPathOrigin.Default, "default", Path.Combine(temporary.Path, "health.json"));
        (PagesViewModel pages, Client client) = await ModelAsync(temporary, Current("before"));
        string cli = temporary.CreateFakeCli();
        SettingsViewModelTests.GuidedRunCoordinator runs = new(runRoot, 0);
        LocalIndexContext context = new(cli, "knowledge", "hash");
        runs.LocalContext = context;
        string config = Path.Combine(temporary.Path, "sync.toml");
        await File.WriteAllTextAsync(config, "schema_version = 1\nauth_expires_at = 2099-01-01T00:00:00Z\n");
        await using SyncViewModel sync = new(runs, cli, config, null, [])
        { FreshnessReader = new IndexFreshnessReader(runRoot, publication) };
        await sync.InitializeAsync(false, CancellationToken.None);
        DocumentsUpdateFlow flow = new(() => sync, () => pages, () => context, () => { });
        client.Status = Current("published");
        client.StatusReads = 0;

        await flow.RunAsync(requireDownload: false);
        await pages.SilentRead;

        Assert.AreEqual(UpdateStage.Done, flow.Stage);
        Assert.AreEqual(1, client.StatusReads);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task TheFirstReadStopsBeingPendingWhateverWayItEnds(bool fails)
    {
        using TemporaryDirectory temporary = new();
        Client client = new();
        if (fails) { client.Pages = () => Task.FromResult(SourcesStubs.Failure()); }
        PagesViewModel model = await UnreadModelAsync(temporary, client);
        List<string?> changed = [];
        model.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.IsTrue(model.IsFirstSourceReadPending);

        await model.InitializeAsync(isReadOnly: false);

        Assert.IsFalse(model.IsFirstSourceReadPending);
        CollectionAssert.Contains(changed, nameof(PagesViewModel.IsFirstSourceReadPending));
    }

    [TestMethod]
    public async Task TheFirstReadThatThrowsStopsBeingPending()
    {
        using TemporaryDirectory temporary = new();
        Client client = new() { Pages = () => throw new InvalidOperationException("broken") };
        PagesViewModel model = await UnreadModelAsync(temporary, client);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => model.InitializeAsync(isReadOnly: false));

        Assert.IsFalse(model.IsFirstSourceReadPending);
    }

    [TestMethod]
    public async Task ARefusedOrMissingCortexIsNotAwaited()
    {
        using TemporaryDirectory temporary = new();
        PagesViewModel refused = await UnreadModelAsync(temporary, new Client());

        await refused.InitializeAsync(isReadOnly: true);

        Assert.IsFalse(refused.IsFirstSourceReadPending);
        Assert.IsFalse(new PagesViewModel(null, null, null, null, null, []).IsFirstSourceReadPending);
        Assert.IsFalse((await UnreadModelAsync(temporary, new Client(), isRefused: true)).IsFirstSourceReadPending);
    }

    [TestMethod]
    public async Task ASavedDateThatCannotBeReadBackSaysBothAndStartsNothing()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary);
        int updates = 0;
        model.ApplySourcesAsync = () => { updates++; return Task.CompletedTask; };
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.DownloadFailed);
        client.Pages = () => Task.FromResult(SourcesStubs.Failure());
        await SourcesStubs.ExecuteAsync(model.RefreshCommand);
        string reason = model.StateMessage;
        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = NewExpiry;

        await SubmitAsync(model, string.Empty);

        Assert.AreEqual($"{UiStrings.PagesMutationCommitted} {reason}", model.StateMessage);
        Assert.IsFalse(model.ShowAddSource);
        Assert.IsTrue(model.CanOfferRetry);
        Assert.AreEqual(0, updates);
        AssertFailedBanner(model);
    }

    [TestMethod]
    public async Task ARemovalThatCannotBeReadBackSaysBoth()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, Client client) = await ModelAsync(temporary);
        client.Pages = () => Task.FromResult(SourcesStubs.Failure());
        await SourcesStubs.ExecuteAsync(model.RefreshCommand);
        string reason = model.StateMessage;

        await SourcesStubs.ExecuteAsync(model.RemoveCommand, new ConfiguredPageViewModel("DOC", "100", "Run Book", null));

        Assert.AreEqual($"{UiStrings.PagesMutationCommitted} {reason}", model.StateMessage);
        Assert.IsTrue(model.HasSourceError);
        Assert.IsTrue(model.CanOfferRetry);
    }

    [TestMethod]
    public async Task ABusySettingsScreenIsNotCalledDisconnected()
    {
        using TemporaryDirectory temporary = new();
        SettingsViewModel settings = (await SourcesStubs.SettingsAsync(temporary.Path)).Settings;
        Assert.AreEqual(UiStrings.PagesConfigInvalid, PagesViewModel.DescribeStoreRefusal(settings));
        settings.KnowledgeBasePath = Directory.CreateDirectory(Path.Combine(temporary.Path, "other")).FullName;
        _ = SourcesStubs.ExecuteAsync(settings.SaveKnowledgeBaseCommand);
        Assert.AreEqual(UiStrings.PagesCortexBusy, PagesViewModel.DescribeStoreRefusal(settings));

        (PagesViewModel model, _) = await ModelAsync(temporary);
        await SourcesStubs.ExecuteAsync(model.ShowAddSourceCommand);
        await model.SubmitSourceCredentialAsync(
            SourcesStubs.Token("secret"), canStore: false, _ => Task.FromResult(true), () => "why not");

        Assert.AreEqual("why not", model.StateMessage);
    }

    [TestMethod]
    [DataRow("notes/a.pdf", "**12** _x_", "**12** _x_")]
    [DataRow("notes/A.MD", "**12** _x_", "12 x")]
    [DataRow("notes/a.md", "+ 12 % of the total", "+ 12 % of the total")]
    [DataRow("notes/a.md", "+ two", "- two")]
    public void OnlyAMarkdownNoteIsCleaned(string path, string excerpt, string expected)
    {
        SearchHit hit = new("id", "Title", excerpt, path, "", "doc", "", null);

        Assert.AreEqual(expected, SearchHitConverter.Format(hit, SearchHitPart.PreviewExcerpt));
        Assert.AreEqual(expected, SearchHitConverter.Format(hit, SearchHitPart.ListExcerpt));
    }

    [TestMethod]
    public async Task ACopyAfterAnEditedQuestionKeepsTheLineAboutTheResults()
    {
        string payload = System.Text.Json.JsonSerializer.Serialize(new SearchResponse(1, "search", "succeeded", "hybrid", false,
            [new SearchHit("id", "Title", "Text", "a.md", "ops", "note", "", null)]));
        SearchViewModel viewModel = new(
            new SearchClient(new StubProcessRunner(ProcessRunResult.Completed(0, payload, string.Empty)), "cortex.exe", TimeSpan.FromSeconds(30)),
            copyText: _ => { })
        { Query = "original" };
        await ((AsyncRelayCommand)viewModel.SearchCommand).ExecuteAsync(null);
        viewModel.Query = "changed";
        string status = viewModel.Status;

        await ((AsyncRelayCommand)viewModel.CopyCommand).ExecuteAsync(null);

        Assert.AreEqual(UiStrings.SearchCopied, viewModel.ActionNotice);
        Assert.AreEqual(status, viewModel.Status);
        Assert.IsTrue(viewModel.IsStale);
        viewModel.Query = "changed again";
        Assert.IsFalse(viewModel.HasActionNotice);
        await ((AsyncRelayCommand)viewModel.CopyCommand).ExecuteAsync(null);
        viewModel.Selected = null;
        Assert.IsFalse(viewModel.HasActionNotice);
    }

    [TestMethod]
    public void BothRefusalsOfTheAutomaticUpdateAreShown()
    {
        using TemporaryDirectory temporary = new();
        SchedulingViewModel Model(string[] blocked, string[] differing) => new(
            new TaskSchedulerComAdapter(),
            new SchedulingConfirmationService(),
            new ScheduledRunPersistence(temporary.Path),
            null,
            blocked,
            differing);

        SchedulingViewModel both = Model(["CORTEX_INGESTION_A"], ["CORTEX_KB_PATH"]);
        SchedulingViewModel differs = Model([], ["CORTEX_KB_PATH"]);

        Assert.AreEqual(
            UiStrings.FormatSchedulingEnvironmentBlocked("CORTEX_INGESTION_A") + Environment.NewLine +
            UiStrings.FormatSchedulingEnvironmentDiffers("CORTEX_KB_PATH"),
            both.EnvironmentBlockMessage);
        Assert.IsTrue(differs.HasEnvironmentBlock);
        Assert.IsFalse(Model([], []).HasEnvironmentBlock);
    }

    private static void AssertFailedBanner(PagesViewModel model)
    {
        Assert.AreEqual(SourceNotice.UpdateFailed, model.Notice);
        Assert.AreEqual(UiStrings.SourcesSyncFailure, model.NoticeText);
    }

    private static Task<bool> SubmitAsync(PagesViewModel model, string token) =>
        model.SubmitSourceCredentialAsync(SourcesStubs.Token(token), canStore: true, _ => Task.FromResult(true));

    private static SourceStatusContract Current(string generation) =>
        new() { ContractVersion = 1, SelectionCurrent = true, GenerationId = generation, Status = "ok" };

    private static IndexFreshness Evidence(string published) =>
        new(published, published, "today", IndexFreshnessState.Current);

    private static async Task<(PagesViewModel Model, Client Client)> ModelAsync(
        TemporaryDirectory temporary, SourceStatusContract? status = null)
    {
        Client client = new() { Status = status };
        PagesViewModel model = await UnreadModelAsync(temporary, client);
        await model.InitializeAsync(isReadOnly: false);
        return (model, client);
    }

    private static async Task<PagesViewModel> UnreadModelAsync(
        TemporaryDirectory temporary, Client client, bool isRefused = false)
    {
        string configPath = Path.Combine(temporary.Path, $"confluence-{Guid.NewGuid():N}.toml");
        ConfluenceConfigStore store = new(configPath);
        await store.WriteAsync(
            new ConfluenceConfiguration(
                2,
                "https://wiki.example.test",
                "cortex/confluence",
                new DateTimeOffset(2090, 1, 1, 0, 0, 0, TimeSpan.Zero),
                null,
                10,
                0.1,
                [new ConfluenceSpaceConfiguration("DOC", "confluence/DOC", "pro-confidentiel", ConfluenceSelection.Pages, ["100", "200"])]),
            null,
            CancellationToken.None);
        return new PagesViewModel(
            client,
            new PagesMutationService(client, store, new Confirmations()),
            null,
            null,
            new ConfluenceConfigPathResolution(configPath, ConfluenceConfigPathOrigin.Default, "APPDATA"),
            [],
            isRefused: isRefused);
    }

    private sealed class Client : IConfluenceCliClient
    {
        public Func<Task<ConfluenceCliResult<PagesContract>>> Pages { get; set; } =
            () => Task.FromResult(SourcesStubs.Read("100", "200"));

        public SourceStatusContract? Status { get; set; }

        public int PageReads { get; set; }

        public int StatusReads { get; set; }

        public Task<ConfluenceCliResult<PagesContract>> GetPagesAsync(CancellationToken cancellationToken)
        {
            PageReads++;
            return Pages();
        }

        public Task<ConfluenceCliResult<SourceStatusContract>> GetSourceStatusAsync(CancellationToken cancellationToken)
        {
            StatusReads++;
            return Task.FromResult(new ConfluenceCliResult<SourceStatusContract>(
                Status is null ? CortexExitCode.Error : CortexExitCode.Ok, Status, string.Empty, false, null));
        }

        public Task<ConfluenceCliResult<ResolvedPageContract>> ResolveAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ConfluenceCliResult<ScopePreviewContract>> PreviewAsync(string reference, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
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
}
