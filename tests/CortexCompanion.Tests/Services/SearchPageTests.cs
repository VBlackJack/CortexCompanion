// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using CortexCompanion.Commands;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Services;

/// <summary>Guards the Search page: results kept while editing, clean text and the shared service.</summary>
[TestClass]
public sealed class SearchPageTests
{
    private const string Configuration = "configuration-fingerprint";

    [TestMethod]
    [DataRow("query")]
    [DataRow("section")]
    [DataRow("source")]
    [DataRow("retrievalMode")]
    public async Task EditingKeepsTheResultsUntilTheNextAnswerAndAFailureClearsThem(string field)
    {
        QueueRunner runner = new(Answer("First"), Answer("Second"), ProcessRunResult.Completed(1, "", "failed"));
        SearchViewModel viewModel = new(Client(runner)) { Query = "original" };
        await SearchAsync(viewModel);

        Edit(viewModel, field);

        Assert.AreEqual("First", viewModel.Results.Single().Title);
        Assert.IsNotNull(viewModel.Selected);
        Assert.IsTrue(viewModel.IsStale);
        Assert.AreEqual(
            $"{UiStrings.FormatSearchStale("original")} {UiStrings.SearchStaleHint}", viewModel.Status);

        await SearchAsync(viewModel);

        Assert.AreEqual("Second", viewModel.Results.Single().Title);
        Assert.IsFalse(viewModel.IsStale);

        await SearchAsync(viewModel);

        Assert.IsEmpty(viewModel.Results);
        Assert.IsNull(viewModel.Selected);
        Assert.AreEqual(UiStrings.SearchFailed, viewModel.Status);
    }

    [TestMethod]
    public async Task AnEmptyQuestionBoxShowsOnlyWhichQuestionTheResultsAnswer()
    {
        SearchViewModel viewModel = new(Client(new QueueRunner(Answer("First")))) { Query = "original" };
        await SearchAsync(viewModel);

        viewModel.Query = string.Empty;

        Assert.AreEqual("Résultats pour \"original\".", viewModel.Status);
    }

    [TestMethod]
    public async Task AnAnswerThatArrivesAfterAnEditIsShownWithTheStaleLine()
    {
        HeldRunner runner = new();
        SearchViewModel viewModel = new(Client(runner)) { Query = "original" };
        Task search = SearchAsync(viewModel);
        viewModel.Query = "changed";

        Assert.AreEqual(UiStrings.SearchRunning, viewModel.Status);
        runner.Completion.SetResult(Answer("First"));
        await search;

        Assert.HasCount(1, viewModel.Results);
        Assert.IsTrue(viewModel.IsStale);
        StringAssert.Contains(viewModel.Status, "original");
    }

    [TestMethod]
    public async Task EditingAfterNothingWasFoundClosesThePanel()
    {
        SearchViewModel viewModel = new(Client(new QueueRunner(Empty()))) { Query = "original" };
        await SearchAsync(viewModel);
        Assert.IsTrue(viewModel.HasNoResults);
        Assert.AreEqual(UiStrings.SearchNoResult, viewModel.Status);

        viewModel.Query = "changed";

        Assert.IsFalse(viewModel.HasNoResults);
        Assert.AreEqual(UiStrings.SearchReady, viewModel.Status);
    }

    [TestMethod]
    public async Task AnswersAreCountedInTheStatusLine()
    {
        SearchViewModel viewModel = new(Client(new QueueRunner(Answer("One")))) { Query = "original" };

        await SearchAsync(viewModel);

        StringAssert.Matches(viewModel.Status, new(@"^1 résultat en \d+,\d s$"));
    }

    [TestMethod]
    [DataRow("en", 0, "No result")]
    [DataRow("en", 1, "1 result in 3.2 s")]
    [DataRow("en", 3, "3 results in 3.2 s")]
    [DataRow("fr", 0, "Aucun résultat")]
    [DataRow("fr", 1, "1 résultat en 3,2 s")]
    [DataRow("fr", 3, "3 résultats en 3,2 s")]
    public void TheStatusLineFollowsTheLanguageAndTheNumberOfResults(string language, int count, string expected)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

            Assert.AreEqual(expected, UiStrings.FormatSearchResults(count, TimeSpan.FromSeconds(3.2)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    [DataRow("vector-only", true, nameof(UiStrings.SearchDegraded))]
    [DataRow("hybrid", true, nameof(UiStrings.SearchDegradedMethod))]
    [DataRow("hybrid", false, "")]
    public async Task ADegradedAnswerSaysWhichWarningApplies(string mode, bool degraded, string key)
    {
        SearchViewModel viewModel = new(Client(new QueueRunner(Answer("One", mode, degraded)))) { Query = "original" };

        await SearchAsync(viewModel);

        string expected = key switch
        {
            nameof(UiStrings.SearchDegraded) => UiStrings.SearchDegraded,
            nameof(UiStrings.SearchDegradedMethod) => UiStrings.SearchDegradedMethod,
            _ => string.Empty,
        };
        Assert.AreEqual(expected, viewModel.DegradedNote);
    }

    [TestMethod]
    public async Task TheSectionFilterExistsOnlyWhenChosenSectionsAreIndexed()
    {
        StubStatusClient client = new();
        CompanionRuntimeStatus status = new(client, "cortex.exe");
        SearchViewModel viewModel = new(null, status: status);
        Assert.IsFalse(viewModel.HasSections, "No reading yet.");

        client.Snapshot = Status() with { KnowledgeBaseMode = "sections", Sections = ["ops", "docs"] };
        await status.ReadAsync();

        Assert.IsTrue(viewModel.HasSections);
        CollectionAssert.AreEqual(
            new[] { string.Empty, "ops", "docs" },
            viewModel.SectionChoices.Select(choice => choice.Value).ToArray());
        Assert.AreEqual(UiStrings.SearchAllSections, viewModel.SectionChoices[0].Label);

        viewModel.Section = "docs";
        viewModel.Source = SearchViewModel.Choices[1];
        viewModel.Section = null!;
        Assert.AreEqual("docs", viewModel.Section);
        Assert.AreEqual(2, viewModel.ActiveFilterCount);
        Assert.AreEqual("Filtres (2)", viewModel.FiltersHeader);

        client.Snapshot = Status() with { KnowledgeBaseMode = "whole_folder", Sections = ["docs"] };
        await status.ReadAsync();

        Assert.IsFalse(viewModel.HasSections, "The whole folder is indexed.");
        Assert.AreEqual(string.Empty, viewModel.Section, "A hidden filter must not narrow the search.");
        viewModel.Source = SearchViewModel.Choices[0];
        Assert.AreEqual("Filtres", viewModel.FiltersHeader);
    }

    [TestMethod]
    [DataRow(true, DocumentsState.Ready, true, false, false)]
    [DataRow(false, DocumentsState.UpdateNeeded, false, true, false)]
    [DataRow(false, DocumentsState.Unconfirmed, false, true, false)]
    [DataRow(false, DocumentsState.Ready, false, false, true)]
    [DataRow(true, DocumentsState.UpdateNeeded, true, true, false)]
    public async Task NothingFoundOffersOnlyWhatCanHelp(
        bool filtered, DocumentsState state, bool clear, bool update, bool otherWords)
    {
        SearchViewModel viewModel = new(Client(new QueueRunner(Empty()))) { Query = "original", DocumentsState = state };
        if (filtered) { viewModel.Source = SearchViewModel.Choices[1]; }

        await SearchAsync(viewModel);

        Assert.IsTrue(viewModel.HasNoResults);
        Assert.AreEqual(clear, viewModel.HasActiveFilters);
        Assert.AreEqual(update, viewModel.OffersUpdate);
        Assert.AreEqual(otherWords, viewModel.SuggestsOtherWords);
    }

    [TestMethod]
    public async Task AnEmptyFolderIsNotAnsweredWithAnUpdate()
    {
        StubStatusClient client = new() { Snapshot = Status() with { Notices = [new("folder_empty", null)] } };
        CompanionRuntimeStatus status = new(client, "cortex.exe");
        await status.ReadAsync();

        SearchViewModel viewModel = new(null, status: status) { DocumentsState = DocumentsState.Unconfirmed };

        Assert.IsFalse(viewModel.OffersUpdate);
    }

    [TestMethod]
    public async Task ClearingTheFiltersFromAnEmptyAnswerAsksAgain()
    {
        QueueRunner runner = new(Empty(), Answer("Found"));
        SearchViewModel viewModel = new(Client(runner)) { Query = "original", Section = "ops" };
        await SearchAsync(viewModel);

        await ((AsyncRelayCommand)viewModel.ClearFiltersAndSearchCommand).ExecuteAsync(null);

        Assert.AreEqual(string.Empty, viewModel.Section);
        Assert.AreEqual("Found", viewModel.Results.Single().Title);
        Assert.AreEqual(2, runner.Calls);
    }

    [TestMethod]
    public void AResultIsNamedByItsTitlePathAndDate()
    {
        SearchHit hit = Hit("Title", "operations/sub/document.md", "# Title\n\nFirst **line**\nsecond line");

        string date = IsoTimestampConverter.Format(hit.UpdatedAt);
        Assert.AreEqual($"Title, operations/sub/document.md, {date}", Part(hit, SearchHitPart.AccessibleName));
        Assert.AreEqual("operations/sub/", Part(hit, SearchHitPart.Folder));
        Assert.AreEqual($"document.md - {date}", Part(hit, SearchHitPart.FileAndDate));
        Assert.AreEqual($"operations/sub/document.md - {date}", Part(hit, SearchHitPart.PathAndDate));
        Assert.AreEqual("First line second line", Part(hit, SearchHitPart.ListExcerpt));
        Assert.AreEqual("Title\n\nFirst line\nsecond line", Part(hit, SearchHitPart.PreviewExcerpt));
        Assert.AreEqual("a.md", Part(hit with { Path = "a.md", UpdatedAt = "" }, SearchHitPart.FileAndDate));
    }

    [TestMethod]
    [DataRow("Text without Markdown, with accents: déjà vu.", "Text without Markdown, with accents: déjà vu.")]
    [DataRow("# Title\n## Before you start ##\nBody", "Title\nBefore you start\nBody")]
    [DataRow("**bold *and italic* inside** ~~gone~~", "bold and italic inside gone")]
    [DataRow("__strong__ and _soft_ words", "strong and soft words")]
    [DataRow("a_b_c and snake_case_name", "a_b_c and snake_case_name")]
    [DataRow("2 * 3 * 4 and 2*3*4", "2 * 3 * 4 and 2*3*4")]
    [DataRow("Run `ls *_old_*` now", "Run ls *_old_* now")]
    [DataRow("```powershell\nGet-Item **\n```\nDone", "Get-Item **\nDone")]
    [DataRow("Before\n```bash\necho # not a heading", "Before\necho # not a heading")]
    [DataRow("See [the guide](https://example.test/a_(b)) and ![a diagram](x.png).", "See the guide and a diagram.")]
    [DataRow("[[Page|the alias]] and [ref][1]\n[1]: https://example.test", "the alias and ref")]
    [DataRow("> quoted\n>> twice", "quoted\ntwice")]
    [DataRow("* one\n+ two\n- three\n1. four", "- one\n- two\n- three\n1. four")]
    [DataRow("| Name | Port |\n|------|:----:|\n| web | 443 |", "Name - Port\nweb - 443")]
    [DataRow("Name | Port\n--- | ---\nweb | 443", "Name - Port\nweb - 443")]
    [DataRow("cat file | grep word", "cat file | grep word")]
    [DataRow("<p>one<br/>two</p> ssh <user>@<host>", " one two  ssh <user>@<host>")]
    [DataRow("one\n\n\n\ntwo\n\n---\n\nthree", "one\n\ntwo\n\nthree")]
    [DataRow("Il a dit \"été\" : l'accès est prêt.", "Il a dit \"été\" : l'accès est prêt.")]
    [DataRow("C:\\_Data\\notes and *.md files, *.txt too", "C:\\_Data\\notes and *.md files, *.txt too")]
    [DataRow("one\r\ntwo", "one\r\ntwo")]
    [DataRow("", "")]
    public void AnExcerptIsShownWithoutMarkdownSigns(string text, string expected) =>
        Assert.AreEqual(expected, ExcerptText.ToPlain(text));

    [TestMethod]
    [DataRow("same", "other", "same", null, true)]
    [DataRow("other", "shared", "same", "shared", true)]
    [DataRow("other", "different", "same", "shared", false)]
    [DataRow("other", null, "same", null, false)]
    [DataRow("other", "", "same", "", false)]
    public void AServiceIsAcceptedForTheSameEnvironmentOrTheSameSettings(
        string environment, string? configuration, string expectedEnvironment, string? expectedConfiguration,
        bool accepted)
    {
        CortexDaemonClient client = new(new CliVersion(2026, 1, 1, 1));
        using JsonDocument reply = JsonDocument.Parse(Reply(environment, configuration, ready: null));

        Assert.AreEqual(accepted, client.TryValidateOpeningReply(
            reply.RootElement, expectedEnvironment, out _, out _, expectedConfiguration));
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(false, false)]
    [DataRow(null, false)]
    public async Task AServiceThatIsNotReadyReceivesNoSearch(bool? ready, bool expectsRequest)
    {
        using TemporaryDirectory temporary = new();
        string suffix = Guid.NewGuid().ToString("N");
        string daemon = Path.Combine(temporary.Path, AppConstants.CortexInstallDirectoryName, AppConstants.DaemonDirectoryName);
        Directory.CreateDirectory(daemon);
        await File.WriteAllTextAsync(Path.Combine(daemon, AppConstants.DaemonTokenFileName), "token");
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(20));
        await using NamedPipeServerStream server = new(
            $"cortex-{WindowsIdentity.GetCurrent().User!.Value}-v{AppConstants.DaemonProtocolVersion}-{suffix}",
            PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task<string?> requested = ServeAsync(server, Reply("another-environment", Configuration, ready), limit.Token);
        CortexDaemonClient client = new(
            new CliVersion(2026, 1, 1, 1),
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["LOCALAPPDATA"] = temporary.Path,
                [AppConstants.DaemonEndpointSuffixEnvironmentVariable] = suffix,
            },
            () => Configuration);

        SearchResponse? response = await client.TrySearchAsync(
            "question", "", "", TimeSpan.FromSeconds(10), limit.Token);

        Assert.IsNull(response);
        Assert.AreEqual(expectsRequest, await requested is not null);
    }

    [TestMethod]
    [DataRow(ServerModeNames.Shared, SearchServiceTrigger.PageShown, 1)]
    [DataRow(ServerModeNames.Shared, SearchServiceTrigger.SearchAnswered, 1)]
    [DataRow("per_client", SearchServiceTrigger.PageShown, 0)]
    [DataRow("per_client", SearchServiceTrigger.SearchAnswered, 1)]
    public async Task TheServiceStartsWhenThePageOpensInSharedModeAndAfterAnAnswerOtherwise(
        string mode, SearchServiceTrigger trigger, int starts)
    {
        Starter starter = new();

        await starter.Target.EnsureStartedAsync(Target(), new(mode, 900), trigger);

        Assert.HasCount(starts, starter.Started);
    }

    [TestMethod]
    public async Task TheServiceIsStartedHiddenFromTheFolderOfCortex()
    {
        Starter starter = new();

        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);

        ProcessStartInfo start = starter.Started.Single();
        Assert.AreEqual(@"C:\Cortex\cortex.exe", start.FileName);
        Assert.AreEqual(@"C:\Cortex", start.WorkingDirectory);
        Assert.AreEqual("daemon run", string.Join(' ', start.ArgumentList));
        Assert.IsTrue(start.CreateNoWindow);
        Assert.IsFalse(start.UseShellExecute);
        Assert.IsFalse(start.RedirectStandardOutput || start.RedirectStandardError || start.RedirectStandardInput);
    }

    [TestMethod]
    [DataRow("readOnly")]
    [DataRow("noConfiguration")]
    [DataRow("neverStops")]
    [DataRow("noStatus")]
    [DataRow("noFingerprint")]
    [DataRow("noIndex")]
    [DataRow("alreadyAnswers")]
    public async Task TheServiceIsNotStartedWhenItWouldBeNoAdvantage(string condition)
    {
        Starter starter = new();
        CortexStatusSnapshot? status = condition switch
        {
            "noStatus" => null,
            "noFingerprint" => Status() with { ServiceConfiguration = null },
            "noIndex" => Status() with { IndexPresent = false },
            _ => Status(),
        };
        SearchServiceTarget target = Target(
            status, condition == "readOnly", condition == "alreadyAnswers");

        await starter.Target.EnsureStartedAsync(
            target,
            condition == "noConfiguration" ? null : Shared with { IdleTimeoutSeconds = condition == "neverStops" ? 0 : 900 },
            SearchServiceTrigger.SearchAnswered);

        Assert.IsEmpty(starter.Started);
    }

    [TestMethod]
    public async Task OneServiceRunsAtATimeAndOneThatStoppedNormallyIsStartedAgain()
    {
        Starter starter = new();
        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);

        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);
        Assert.HasCount(1, starter.Started, "The first program still runs.");

        starter.Ran = AppConstants.DaemonMinimumLifetime;
        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);
        Assert.HasCount(2, starter.Started, "It stopped after its idle time.");
    }

    [TestMethod]
    [DataRow("stopsAtOnce", 1)]
    [DataRow("noProcess", 1)]
    [DataRow("throws", 1)]
    public async Task AStartThatFailedIsTheLastOneOfTheWindow(string failure, int attempts)
    {
        Starter starter = new() { Failure = failure };
        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);
        starter.Ran = TimeSpan.FromSeconds(3);
        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);
        starter.Ran = TimeSpan.FromHours(1);
        starter.Failure = string.Empty;

        await starter.Target.EnsureStartedAsync(Target(), Shared, SearchServiceTrigger.PageShown);

        Assert.HasCount(attempts, starter.Started);
    }

    [TestMethod]
    public async Task OnlyAnAnsweredSearchPreparesTheService()
    {
        Starter starter = new();
        QueueRunner runner = new(ProcessRunResult.Completed(1, "", "failed"), Answer("One"));
        SearchViewModel viewModel = new(Client(runner), starter: starter.Target, service: Target()) { Query = "original" };
        viewModel.UseServerConfig(new("per_client", 900), isPageVisible: true);

        await SearchAsync(viewModel);
        Assert.IsEmpty(starter.Started, "A failed search starts nothing.");

        await SearchAsync(viewModel);
        Assert.HasCount(1, starter.Started);
    }

    [TestMethod]
    public void ThePageOpeningPreparesTheServiceOnlyWhileItIsVisible()
    {
        Starter starter = new();
        SearchViewModel viewModel = new(null, starter: starter.Target, service: Target());

        viewModel.UseServerConfig(Shared, isPageVisible: false);
        Assert.IsEmpty(starter.Started);

        viewModel.UseServerConfig(Shared, isPageVisible: true);
        Assert.HasCount(1, starter.Started);
    }

    [TestMethod]
    [DataRow(true, 1)]
    [DataRow(false, 0)]
    public async Task APageOpenedBeforeTheFirstReportPreparesTheServiceWhenItArrives(bool staysOnThePage, int starts)
    {
        Starter starter = new();
        StubStatusClient client = new();
        CompanionRuntimeStatus status = new(client, "cortex.exe");
        SearchServiceTarget target = new(
            @"C:\Cortex\cortex.exe", new StatusOnlyDaemon(false), () => status.Snapshot, false);
        SearchViewModel viewModel = new(null, status: status, starter: starter.Target, service: target);
        viewModel.UseServerConfig(Shared, isPageVisible: true);
        if (!staysOnThePage) { viewModel.UseServerConfig(Shared, isPageVisible: false); }
        await status.ReadAsync();
        Assert.IsEmpty(starter.Started, "A reading without a report decides nothing.");

        client.Snapshot = Status();
        await status.ReadAsync();

        Assert.HasCount(starts, starter.Started);

        // Only the first report: a later one must not bring back a service that stopped.
        starter.Ran = TimeSpan.FromHours(1);
        await status.ReadAsync();
        Assert.HasCount(starts, starter.Started);
    }

    private static ServerConfigValues Shared => new(ServerModeNames.Shared, 900);

    private static CortexStatusSnapshot Status() =>
        new(CortexIndexState.Current) { IndexPresent = true, ServiceConfiguration = Configuration };

    private static SearchServiceTarget Target() => Target(Status(), isReadOnly: false, answers: false);

    private static SearchServiceTarget Target(CortexStatusSnapshot? status, bool isReadOnly, bool answers) =>
        new(@"C:\Cortex\cortex.exe", new StatusOnlyDaemon(answers), () => status, isReadOnly);

    private static string Part(SearchHit hit, SearchHitPart part) => SearchHitConverter.Format(hit, part);

    private static SearchHit Hit(string title, string path, string excerpt) =>
        new("id", title, excerpt, path, "ops", "note", "2026-09-05T10:00:00Z", null);

    private static SearchClient Client(IProcessRunner runner) => new(runner, "cortex.exe", TimeSpan.FromSeconds(30));

    private static Task SearchAsync(SearchViewModel viewModel) =>
        ((AsyncRelayCommand)viewModel.SearchCommand).ExecuteAsync(null);

    private static void Edit(SearchViewModel viewModel, string field)
    {
        if (field == "query") { viewModel.Query = "changed"; }
        if (field == "section") { viewModel.Section = "changed"; }
        if (field == "source") { viewModel.Source = SearchViewModel.Choices[1]; }
        if (field == "retrievalMode") { viewModel.SelectedRetrievalMode = SearchViewModel.RetrievalModes[2]; }
    }

    private static ProcessRunResult Answer(string title, string mode = "hybrid", bool degraded = false) =>
        Envelope(mode, degraded, [Hit(title, "a.md", "Answer")]);

    private static ProcessRunResult Empty() => Envelope("hybrid", false, []);

    private static ProcessRunResult Envelope(string mode, bool degraded, IReadOnlyList<SearchHit> hits) =>
        ProcessRunResult.Completed(0, JsonSerializer.Serialize(
            new SearchResponse(1, "search", "succeeded", mode, degraded, hits)), string.Empty);

    private static string Reply(string environment, string? configuration, bool? ready)
    {
        Dictionary<string, object?> reply = new(StringComparer.Ordinal)
        {
            ["protocol"] = AppConstants.DaemonProtocolVersion,
            ["status"] = "accepted",
            ["environment"] = environment,
            ["configuration"] = configuration,
            ["product_version"] = "2026.0101.02",
            ["pid"] = Environment.ProcessId,
        };
        if (ready is { } value) { reply["ready"] = value; }
        return JsonSerializer.Serialize(reply);
    }

    // Answers the opening frame, then returns the next line the client sends, or null without one.
    private static async Task<string?> ServeAsync(NamedPipeServerStream server, string reply, CancellationToken token)
    {
        await server.WaitForConnectionAsync(token);
        CortexDaemonClient.BoundedLineReader reader = new(server);
        await reader.ReadLineAsync(AppConstants.DaemonOpeningFrameMaxBytes, token);
        await server.WriteAsync(Encoding.UTF8.GetBytes(reply + "\n"), token);
        try
        {
            string request = await reader.ReadLineAsync(AppConstants.DaemonOpeningFrameMaxBytes, token);
            server.Disconnect();
            return request;
        }
        catch (Exception exception) when (exception is EndOfStreamException or IOException)
        {
            return null;
        }
    }

    private sealed class Starter
    {
        public Starter()
        {
            Target.ProcessStarter = start =>
            {
                Started.Add(start);
                return Failure switch
                {
                    "noProcess" => null,
                    "throws" => throw new System.ComponentModel.Win32Exception("No such program."),
                    _ => new Process(),
                };
            };
            Target.Lifetime = _ => Ran;
            // A program that stops at once here ends with an error code; code 0 allows another start.
            Target.ExitCode = _ => Failure == "stopsAtOnce" ? 1 : 0;
        }

        public SearchServiceStarter Target { get; } = new();

        public List<ProcessStartInfo> Started { get; } = [];

        public TimeSpan? Ran { get; set; }

        public string Failure { get; set; } = string.Empty;
    }

    private sealed class StatusOnlyDaemon(bool answers) : ICortexDaemonClient
    {
        public Task<SearchResponse?> TrySearchAsync(string query, string section, string sourceKind, TimeSpan timeout,
            CancellationToken cancellationToken = default) => Task.FromResult<SearchResponse?>(null);

        public Task<SearchResponse?> TrySearchAsync(string query, string section, string sourceKind, string retrievalMode,
            TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult<SearchResponse?>(null);

        public Task<DaemonStatusSnapshot?> TryGetStatusAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult<DaemonStatusSnapshot?>(answers ? new(1, "2026.0101.02", "environment", 1, 0, false) : null);
    }

    private sealed class StubStatusClient : ICortexStatusClient
    {
        public CortexStatusSnapshot? Snapshot { get; set; }

        public Task<CortexStatusReading> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CortexStatusReading(CortexStatusOutcome.Available, Snapshot));
    }

    private sealed class QueueRunner(params ProcessRunResult[] results) : IProcessRunner
    {
        public int Calls { get; private set; }

        public Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(results[Calls++]);
    }

    private sealed class HeldRunner : IProcessRunner
    {
        public TaskCompletionSource<ProcessRunResult> Completion { get; } = new();

        public Task<ProcessRunResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken) =>
            Completion.Task;
    }
}
