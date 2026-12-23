// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.RegularExpressions;
using System.Xml.Linq;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed partial class SourcesAndSettingsStateTests
{
    private const string Link = "https://wiki.example.test/spaces/DOC/overview";

    private static readonly DateTime NewExpiry = new(2095, 6, 30);

    [TestMethod]
    public async Task TheFormStaysClosedWithoutAConfigurationFile()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, configured: false);

        Assert.IsFalse(model.ShowAddSource, "Nothing configured: the form waits for its button.");
    }

    [TestMethod]
    public async Task TheFormStaysClosedWhenTheReadFindsNoSource()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);

        Assert.IsFalse(model.ShowAddSource, "No source read: the form waits for its button.");
    }

    [TestMethod]
    public async Task TheButtonAndTheReconnectLinkOpenTheFormAndClosingKeepsTheLink()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);
        Assert.IsFalse(model.ShowAddSource);

        await SourcesStubs.ExecuteAsync(model.ShowAddSourceCommand);
        Assert.IsTrue(model.ShowAddSource);
        model.SourceUrl = Link;
        await SourcesStubs.ExecuteAsync(model.CloseSourceFormCommand);
        Assert.IsFalse(model.ShowAddSource);
        Assert.AreEqual(Link, model.SourceUrl, "Closing keeps the pasted link.");

        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        Assert.IsTrue(model.ShowAddSource);
    }

    [TestMethod]
    public async Task AFirstReadWithoutSourceSaysSoAndPutsAddingForward()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);

        Assert.IsTrue(model.HasNoSources);
        Assert.AreEqual(SourcesMainAction.AddPages, model.MainAction);
        Assert.AreEqual(UiStrings.SourcesAddFirst, model.AddButtonText);
    }

    [TestMethod]
    public async Task AFailingReadKeepsTheListAndShowsWhy()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new() { Pages = () => Task.FromResult(SourcesStubs.Read("100")) };
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client);
        client.Pages = () => Task.FromResult(SourcesStubs.Failure());

        await SourcesStubs.ExecuteAsync(model.RefreshCommand);

        Assert.HasCount(1, model.Spaces, "The list read before stays.");
        Assert.IsFalse(model.HasNoSources);
        Assert.IsTrue(model.HasSourceError);
        Assert.IsTrue(model.HasShownStateMessage);
    }

    [TestMethod]
    public async Task AFailedOrRunningFirstReadNeverSaysThereIsNoSource()
    {
        using TemporaryDirectory temporary = new();
        TaskCompletionSource<ConfluenceCliResult<PagesContract>> pending = new();
        SourcesStubs.PagesClient client = new() { Pages = () => pending.Task };
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client, initialize: false);

        Task reading = model.InitializeAsync(isReadOnly: false);
        Assert.IsFalse(model.HasNoSources, "The read is still running.");
        pending.SetResult(SourcesStubs.Failure());
        await reading;

        Assert.IsFalse(model.HasNoSources, "The read failed.");
        Assert.IsTrue(model.HasShownStateMessage);
    }

    [TestMethod]
    public async Task ARefusedStorageShowsItsReasonOnMySources()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);
        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = NewExpiry;

        bool saved = await model.SubmitSourceCredentialAsync(
            SourcesStubs.Token("fixture"), canStore: true, _ => Task.FromResult(false));

        Assert.IsFalse(saved);
        Assert.IsTrue(model.ShowAddSource, "The form stays for another try.");
        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialSaveFailed, model.ShownStateMessage);
    }

    [TestMethod]
    public async Task ReconnectingWithAnEmptyTokenSavesTheDateAndRestartsWhatFailed()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new()
        {
            Pages = () => Task.FromResult(SourcesStubs.Failure(CortexExitCode.Auth)),
        };
        (PagesViewModel model, _, string configPath) = await SourcesStubs.PagesAsync(temporary.Path, client);
        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = NewExpiry;
        client.Pages = () => Task.FromResult(SourcesStubs.Read("100"));
        int stored = 0;

        bool saved = await model.SubmitSourceCredentialAsync(
            SourcesStubs.Token(string.Empty),
            canStore: true,
            _ => { stored++; return Task.FromResult(true); });

        Assert.IsTrue(saved);
        Assert.AreEqual(0, stored, "An empty box writes no token.");
        ConfluenceConfigSnapshot snapshot = await new ConfluenceConfigStore(configPath).ReadAsync(CancellationToken.None);
        Assert.AreEqual(2095, snapshot.Configuration.AuthExpiresAt?.ToLocalTime().Year);
        Assert.HasCount(1, model.Spaces, "The failed read ran again.");
        Assert.IsFalse(model.HasSourceError);
    }

    [TestMethod]
    public async Task ReconnectingAfterAPageFailedToOpenDoesNotOpenItAgain()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new()
        {
            Status = new SourceStatusContract { ContractVersion = 1, SelectionCurrent = true, Status = "ok" },
        };
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client);
        ConfiguredPageViewModel unknown = new("NOPE", "1", "Elsewhere", null);
        await SourcesStubs.ExecuteAsync(model.OpenPageCommand, unknown);
        Assert.AreEqual(UiStrings.SourcesBrowserFailed, model.StateMessage);
        await SourcesStubs.ExecuteAsync(model.ReconnectSourceCommand);
        model.SetupExpiryDate = NewExpiry;

        await model.SubmitSourceCredentialAsync(
            SourcesStubs.Token(string.Empty), canStore: true, _ => Task.FromResult(true));

        Assert.AreNotEqual(UiStrings.SourcesBrowserFailed, model.StateMessage);
        Assert.AreEqual(SourceNotice.AccessSaved, model.Notice);
    }

    [TestMethod]
    public async Task AFailedUpdateAfterOpeningAPageShowsNoContextLine()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);
        await SourcesStubs.ExecuteAsync(model.OpenPageCommand, new ConfiguredPageViewModel("NOPE", "1", "Elsewhere", null));
        Assert.AreEqual(string.Empty, model.ErrorContext);

        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);

        Assert.IsTrue(model.HasSourceError);
        Assert.IsFalse(model.ShowErrorContext, $"Context left over: {model.ErrorContext}");
    }

    [TestMethod]
    public async Task ARefusedRemovalNamesItsPage()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path);

        await SourcesStubs.ExecuteAsync(model.RemoveCommand, new ConfiguredPageViewModel("DOC", "999", "Gone page", null));

        Assert.IsTrue(model.HasSourceError, model.StateMessage);
        Assert.IsTrue(model.ShowErrorContext);
        Assert.AreEqual("Gone page", model.ErrorContext);
    }

    [TestMethod]
    public async Task AFailedUpdateWithoutConfigurationStaysAfterARefresh()
    {
        using TemporaryDirectory temporary = new();
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, configured: false);
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);

        await SourcesStubs.ExecuteAsync(model.RefreshCommand);

        Assert.IsTrue(model.HasSourceError);
        Assert.AreEqual(SourceNotice.UpdateFailed, model.Notice);
    }

    [TestMethod]
    [DataRow(UpdateStage.OtherUpdateRunning)]
    [DataRow(UpdateStage.IndexFailed)]
    public async Task AnUpdateThatIsOverLeavesNoFailedBannerAndNoLine(UpdateStage outcome)
    {
        using TemporaryDirectory temporary = new();
        PagesViewModel model = await AfterAnUpdateAsync(temporary, outcome, selectionCurrent: true);

        model.ForgetUpdateFailure();

        Assert.AreEqual(SourceNotice.None, model.Notice, model.NoticeText);
        Assert.IsFalse(model.CanOfferRetry);
        Assert.IsFalse(model.CanOfferReconnect);
        Assert.IsFalse(model.RetrySourceCommand.CanExecute(null));
        Assert.AreEqual(string.Empty, model.ShownStateMessage, "The message that was quiet is quiet again.");
    }

    [TestMethod]
    public async Task ForgettingAnUpdateKeepsTheBannerOfChangedSources()
    {
        using TemporaryDirectory temporary = new();
        PagesViewModel model = await AfterAnUpdateAsync(temporary, UpdateStage.OtherUpdateRunning, selectionCurrent: false);

        model.ForgetUpdateFailure();

        Assert.AreEqual(SourceNotice.SourcesChanged, model.Notice);
    }

    [TestMethod]
    public async Task AStoppedUpdateKeepsItsBanner()
    {
        using TemporaryDirectory temporary = new();
        PagesViewModel model = await AfterAnUpdateAsync(temporary, UpdateStage.Stopped, selectionCurrent: true);

        model.ForgetUpdateFailure();

        Assert.AreEqual(SourceNotice.UpdateFailed, model.Notice);
        Assert.IsTrue(model.IsUpdateMain);
    }

    [TestMethod]
    public async Task ForgettingAnUpdateKeepsAFailedReadAndItsRetry()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.PagesClient client = new() { Pages = () => Task.FromResult(SourcesStubs.Read("100")) };
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client);
        model.ApplySourcesAsync = () => Task.CompletedTask;
        client.Pages = () => Task.FromResult(SourcesStubs.Failure());
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(UpdateStage.IndexFailed);

        model.ForgetUpdateFailure();

        Assert.IsTrue(model.HasSourceError);
        Assert.IsTrue(model.CanOfferRetry);
        Assert.AreNotEqual(UiStrings.SourcesSyncFailure, model.ShownStateMessage);
        Assert.AreEqual(SourceNotice.None, model.Notice);
    }

    // The latest local run on record did not succeed: the state that keeps a failed banner up.
    private static async Task<PagesViewModel> AfterAnUpdateAsync(
        TemporaryDirectory temporary, UpdateStage outcome, bool selectionCurrent)
    {
        SourcesStubs.PagesClient client = new()
        {
            Pages = () => Task.FromResult(SourcesStubs.Read("100")),
            Status = new SourceStatusContract
            {
                ContractVersion = 1,
                SelectionCurrent = selectionCurrent,
                GenerationId = "new",
                Status = "ok",
            },
        };
        (PagesViewModel model, _, _) = await SourcesStubs.PagesAsync(temporary.Path, client);
        model.ApplySourcesAsync = () => Task.CompletedTask;
        model.SetIndexEvidence(new IndexFreshness("new", "new", "today", IndexFreshnessState.Current));
        model.BeginSourceUpdate();
        await model.EndSourceUpdateAsync(outcome);
        return model;
    }

    [TestMethod]
    public async Task SettingsShowsNoBannerWhenAllIsWell()
    {
        using TemporaryDirectory temporary = new();
        SettingsViewModel settings = (await SourcesStubs.SettingsAsync(temporary.Path)).Settings;

        Assert.IsFalse(settings.HasBanner, settings.BannerText);
    }

    [TestMethod]
    public async Task SettingsShowsABannerWhenTheCortexSettingsAreDamaged()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.ConfigClient config = new(temporary.Path) { Invalid = true };
        SettingsViewModel settings = (await SourcesStubs.SettingsAsync(temporary.Path, config)).Settings;

        Assert.IsTrue(settings.HasBanner);
    }

    [TestMethod]
    public async Task SettingsShowsABannerWhenTheReadFails()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.ConfigClient config = new(temporary.Path) { Fails = true };
        SettingsViewModel settings = (await SourcesStubs.SettingsAsync(temporary.Path, config)).Settings;

        Assert.IsTrue(settings.HasBanner);
    }

    [TestMethod]
    public async Task SettingsShowsABannerWhileTheFolderIsSaved()
    {
        using TemporaryDirectory temporary = new();
        SourcesStubs.SettingsHarness harness = await SourcesStubs.SettingsAsync(temporary.Path);
        SettingsViewModel settings = harness.Settings;
        settings.KnowledgeBasePath = Directory.CreateDirectory(Path.Combine(temporary.Path, "other")).FullName;

        Task saving = SourcesStubs.ExecuteAsync(settings.SaveKnowledgeBaseCommand);

        Assert.IsFalse(saving.IsCompleted);
        Assert.IsTrue(settings.HasBanner);
        Assert.AreEqual(UiStrings.SettingsSavingKnowledgeBase, settings.BannerText);
        harness.Config.Save.SetException(new CortexCliContractException("Cortex config could not be written."));
        await saving;
    }

    [TestMethod]
    public async Task AToolThatDidNotAnswerIsNotOneToConnect()
    {
        using TemporaryDirectory temporary = new();
        SettingsViewModel settings = (await SourcesStubs.SettingsAsync(temporary.Path, secondEntry: "WARN")).Settings;

        await SourcesStubs.ExecuteAsync(settings.CheckHealthCommand);

        Assert.AreEqual(AiToolsState.Unconfirmed, settings.AiToolsState);
        Assert.IsFalse(settings.ShowsConnectAiTools);
        Assert.IsTrue(settings.ShowsAiToolsCheck);
        Assert.AreEqual(UiStrings.SettingsHealthCheckNow, settings.AiToolsCheckText);
        Assert.AreEqual(SettingsMainAction.None, settings.MainAction);
        Assert.AreEqual(UiStrings.SettingsHealthUnconfirmed, settings.HealthStatusText);
    }

    [TestMethod]
    public async Task AFailureKeepsItsSentenceWhenAToolDidNotAnswer()
    {
        using TemporaryDirectory temporary = new();
        SettingsViewModel settings =
            (await SourcesStubs.SettingsAsync(temporary.Path, secondEntry: "WARN", failures: 1)).Settings;

        await SourcesStubs.ExecuteAsync(settings.CheckHealthCommand);

        Assert.AreEqual(UiStrings.FormatSettingsHealthAttentionNeeded(1), settings.HealthStatusText);
    }

    [TestMethod]
    public async Task ABrokenToolIsOneToConnect()
    {
        using TemporaryDirectory temporary = new();
        SettingsViewModel settings =
            (await SourcesStubs.SettingsAsync(temporary.Path, secondEntry: "FAIL", failures: 1)).Settings;

        await SourcesStubs.ExecuteAsync(settings.CheckHealthCommand);

        Assert.AreEqual(AiToolsState.NeedsConnection, settings.AiToolsState);
        Assert.IsTrue(settings.ShowsConnectAiTools);
    }

    [TestMethod]
    public void EveryHandshakeStatusKeepsItsOwnSentence()
    {
        string[] sentences = [.. Enum.GetValues<CliHandshakeStatus>().Select(status =>
            CliHandshakePresenter.Format(new CliHandshakeResult(status, new CliVersion(2026, 8, 8, 0))))];

        CollectionAssert.AllItemsAreUnique(sentences, string.Join(" | ", sentences));
    }

    [TestMethod]
    public void MySourcesAndSettingsUseNoTechnicalWords()
    {
        string[] prefixes =
        [
            "Pages", "Page", "Sources", "Settings", "Manage", "Handshake", "Flow", "Space", "Scope", "Confirm",
            "Config", "ConfluenceSetup", "ConfluenceConverter", "WholeSpace", "Subtree", "Cli", "Profile",
        ];
        HashSet<string> allowed = new(StringComparer.Ordinal)
        {
            "ConfigPathLabel", "SettingsCliPathLabel", "SettingsBrowseCliAccessibleName", "CliFileDialogTitle",
            "CliFileDialogFilter", "ConfluenceConverterFileDialogFilter", "ProfileFileDialogFilter",
            "ProfileDefaultExportFileName",
        };
        int read = 0;
        List<string> offenders = [];
        foreach (string file in new[] { "UiStrings.resx", "UiStrings.fr.resx" })
        {
            foreach (XElement data in XDocument.Load(ResourcePath(file)).Descendants("data"))
            {
                string key = data.Attribute("name")!.Value;
                if (allowed.Contains(key) || !prefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
                {
                    continue;
                }

                read++;
                string value = data.Element("value")!.Value;
                Match match = AcronymPattern().Match(value);
                if (!match.Success)
                {
                    match = TechnicalWordPattern().Match(value);
                }

                if (match.Success)
                {
                    offenders.Add($"{file} {key}: {match.Value}");
                }
            }
        }

        Assert.IsGreaterThan(200, read);
        Assert.IsEmpty(offenders, string.Join(Environment.NewLine, offenders));
    }

    private static string ResourcePath(string file)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
        {
            root = root.Parent;
        }

        Assert.IsNotNull(root);
        return Path.Combine(root.FullName, "src", "CortexCompanion", "Localization", file);
    }

    [GeneratedRegex(@"\b(PAT|DPAPI|CLI|TOML|JSON)\b", RegexOptions.CultureInvariant)]
    private static partial Regex AcronymPattern();

    [GeneratedRegex(
        @"(?<!\w)(daemon|server mode|generation|allowlist|descendants?|root|exit code|démon|mode du serveur|génération|racine|descendante?s?|liste d'autorisation|liste autorisée|code de sortie)(?!\w)|\w+\.(toml|json|exe|yaml|log)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TechnicalWordPattern();
}
