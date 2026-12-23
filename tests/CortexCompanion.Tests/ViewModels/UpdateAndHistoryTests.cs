// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.RegularExpressions;
using System.Xml.Linq;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers what Synchronization and History say of an update.</summary>
[TestClass]
public sealed class UpdateAndHistoryTests
{
    private const SyncRunKind Documents = SyncRunKind.LocalDocuments;
    private const SyncRunKind Confluence = SyncRunKind.Confluence;

    [TestMethod]
    [DataRow(true, UpdateStage.Checking, true, false, null, "Download:Waiting,Index:Waiting")]
    [DataRow(true, UpdateStage.Checking, false, false, null, "Index:Waiting")]
    [DataRow(true, UpdateStage.Downloading, true, false, Confluence, "Download:InProgress,Index:Waiting")]
    [DataRow(true, UpdateStage.Indexing, true, false, Documents, "Download:Done,Index:InProgress")]
    [DataRow(true, UpdateStage.Indexing, true, true, Documents, "Download:Failed,Index:InProgress")]
    [DataRow(true, UpdateStage.Indexing, false, false, Documents, "Index:InProgress")]
    [DataRow(false, UpdateStage.None, false, false, Confluence, "Download:InProgress")]
    [DataRow(false, UpdateStage.None, false, false, Documents, "Index:InProgress")]
    [DataRow(false, UpdateStage.OtherUpdateRunning, true, false, null, "")]
    [DataRow(true, UpdateStage.OtherUpdateRunning, true, false, null, "Download:Waiting,Index:Waiting")]
    [DataRow(false, UpdateStage.None, true, false, null, "")]
    [DataRow(false, UpdateStage.Stopped, true, false, null, "")]
    [DataRow(false, UpdateStage.DownloadFailed, true, true, null, "")]
    [DataRow(false, UpdateStage.DownloadUnavailable, true, true, null, "")]
    [DataRow(false, UpdateStage.IndexFailed, true, false, null, "")]
    [DataRow(false, UpdateStage.Done, true, false, null, "")]
    public void TheStepsFollowTheStage(
        bool flowRunning, UpdateStage stage, bool download, bool downloadFailed, SyncRunKind? running, string expected)
    {
        IReadOnlyList<UpdateStep> steps = UpdateStepRules.Steps(new UpdateFacts(
            flowRunning, stage, download, downloadFailed ? UpdateStage.DownloadFailed : null, running,
            flowRunning || running is not null));

        Assert.AreEqual(expected, string.Join(",", steps.Select(step => $"{step.Kind}:{step.State}")));
        CollectionAssert.AreEqual(
            steps.Count > 1 ? new int?[] { 1, 2 } : steps.Select(_ => (int?)null).ToArray(),
            steps.Select(step => step.Number).ToArray());
    }

    [TestMethod]
    public void EachStateOfAStepHasItsOwnWordAndAStepItsNumber()
    {
        string[] words = [.. Enum.GetValues<UpdateStepState>()
            .Select(state => new UpdateStep(UpdateStepKind.Index, state).StateText)];
        CollectionAssert.AreEqual(
            new[] { UiStrings.SyncStepWaiting, UiStrings.SyncStepInProgress, UiStrings.SyncStepDone, UiStrings.SyncStepFailed,
                UiStrings.SyncStepStopped },
            words);
        Assert.AreEqual(UiStrings.SyncStepDownload, new UpdateStep(UpdateStepKind.Download, UpdateStepState.Waiting).Title);
        Assert.AreEqual(
            UiStrings.FormatSyncStepNumbered(2, UiStrings.SyncStepIndex),
            new UpdateStep(UpdateStepKind.Index, UpdateStepState.Waiting, 2).Title);
    }

    // The line under the step and the question asked on closing come from the same rule.
    [TestMethod]
    [DataRow(true, UpdateStage.Downloading, Confluence, false, true, true, nameof(UiStrings.SyncClosingLosesStep))]
    [DataRow(true, UpdateStage.Indexing, Documents, false, true, false, nameof(UiStrings.SyncContinuesAfterClose))]
    [DataRow(false, UpdateStage.None, Confluence, false, true, false, nameof(UiStrings.SyncContinuesAfterClose))]
    [DataRow(false, UpdateStage.None, Documents, false, true, false, nameof(UiStrings.SyncContinuesAfterClose))]
    [DataRow(true, UpdateStage.Checking, null, false, true, true, "")]
    // Before the documents run, then after the last run.
    [DataRow(true, UpdateStage.Indexing, null, false, true, true, nameof(UiStrings.SyncClosingLosesStep))]
    [DataRow(true, UpdateStage.Indexing, null, true, true, false, "")]
    [DataRow(false, UpdateStage.None, null, false, true, true, "")]
    [DataRow(false, UpdateStage.None, null, false, false, false, "")]
    public void ClosingSaysWhatItCosts(
        bool flowRunning, UpdateStage stage, SyncRunKind? running, bool finishing, bool inProgress, bool loses,
        string line)
    {
        UpdateFacts facts = new(flowRunning, stage, true, null, running, inProgress) { IsFinishing = finishing };

        Assert.AreEqual(loses, UpdateStepRules.ClosingLosesAStep(facts));
        Assert.AreEqual(
            line.Length == 0 ? string.Empty : (string)typeof(UiStrings).GetProperty(line)!.GetValue(null)!,
            UpdateStepRules.ClosingLine(facts));
    }

    [TestMethod]
    [DataRow(Documents)]
    [DataRow(Confluence)]
    public void EachExitCodeHasItsOwnSentence(SyncRunKind kind)
    {
        int[] codes = kind == Documents ? [0, 1, 2, 6, 9] : [0, 1, 2, 3, 4, 5, 6, 7];
        string[] sentences = [.. codes.Select(code => SyncViewModel.FormatExitCode(kind, code, null))];

        CollectionAssert.AllItemsAreUnique(sentences);
        if (kind == Documents)
        {
            CollectionAssert.AreEqual(
                new[]
                {
                    UiStrings.SyncSucceeded, UiStrings.SyncFailed, UiStrings.SyncLocked,
                    UiStrings.LocalSyncConfigurationInvalid, UiStrings.FormatSyncUnexpectedExit(9),
                },
                sentences);
        }
    }

    [TestMethod]
    [DataRow("extraction_failed", nameof(UiStrings.HistoryReasonExtraction))]
    [DataRow("folder_unreadable", nameof(UiStrings.HistoryReasonFolderUnreadable))]
    [DataRow("vault_empty", nameof(UiStrings.HistoryReasonVaultEmpty))]
    [DataRow("vault_unavailable", nameof(UiStrings.HistoryReasonVaultUnavailable))]
    [DataRow("section_unavailable", nameof(UiStrings.HistoryReasonSectionUnavailable))]
    [DataRow("invalid_configuration", nameof(UiStrings.HistoryReasonInvalidSettings))]
    [DataRow("invalid_section", nameof(UiStrings.HistoryReasonInvalidSettings))]
    [DataRow("chroma_publication_failed", nameof(UiStrings.HistoryReasonNotSaved))]
    [DataRow("lexical_publication_failed", nameof(UiStrings.HistoryReasonWordSearch))]
    [DataRow("lexical_preparation_failed", nameof(UiStrings.HistoryReasonWordSearch))]
    [DataRow("incompatible_index", nameof(UiStrings.HistoryReasonIncompatibleIndex))]
    [DataRow("inconsistent_generation", nameof(UiStrings.HistoryReasonInconsistentGeneration))]
    [DataRow("unexpected_error", nameof(UiStrings.HistoryReasonUnexpected))]
    [DataRow("data_migration_required", nameof(UiStrings.HistoryReasonDataMigration))]
    public void EachCodeHasItsSentence(string code, string resource) =>
        Assert.AreEqual((string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!, HistoryText.Reason(code));

    [TestMethod]
    public void AnUnknownCodeIsShown() =>
        Assert.Contains("brand_new_code", HistoryText.Reason("brand_new_code"), StringComparison.Ordinal);

    [TestMethod]
    public void TheCountsNameOnlyWhatHappened()
    {
        Assert.AreEqual(UiStrings.HistoryCountNothing, HistoryText.CountsSentence(new(0, 0, 0, 0, 0), succeeded: true));
        Assert.AreEqual(Sentence(UiStrings.FormatHistoryCountChanged(1)), HistoryText.CountsSentence(new(1, 0, 0, 0, 0), true));
        Assert.AreEqual(
            Sentence(
                UiStrings.FormatHistoryCountChanged(3), UiStrings.FormatHistoryCountRemoved(2),
                UiStrings.FormatHistoryCountLeftOut(2), UiStrings.FormatHistoryCountProblem(4)),
            HistoryText.CountsSentence(new(3, 2, 7, 2, 4), false));
        Assert.AreEqual(
            Sentence(UiStrings.FormatHistoryCountRemoved(2), UiStrings.FormatHistoryCountCurrent(7)),
            HistoryText.CountsSentence(new(0, 2, 7, 0, 0), true));
        Assert.AreEqual(
            Sentence(UiStrings.FormatHistoryCountCurrent(5), UiStrings.FormatHistoryCountLeftOut(2)),
            HistoryText.CountsSentence(new(0, 0, 7, 2, 0), true));
        // A document that became empty is counted as removed, never as up to date.
        Assert.AreEqual(
            Sentence(UiStrings.FormatHistoryCountRemoved(1), UiStrings.FormatHistoryCountLeftOut(1)),
            HistoryText.CountsSentence(new(0, 1, 0, 1, 0), true));
        Assert.AreEqual(string.Empty, HistoryText.CountsSentence(null, false));
        Assert.AreEqual(string.Empty, HistoryText.CountsSentence(new(0, 0, 0, 0, 2), false));

        static string Sentence(params string[] parts) =>
            UiStrings.FormatHistoryCountSentence(string.Join(UiStrings.ListSeparator, parts));
    }

    [TestMethod]
    [DataRow("UiStrings.resx", "{0} removed", "{0} removed", "{0} left out (no text or too large)")]
    [DataRow("UiStrings.fr.resx", "{0} retiré", "{0} retirés", "{0} laissés de côté (sans texte ou trop volumineux)")]
    public void TheCountsAgreeInNumberInEachLanguage(string file, string one, string many, string leftOut)
    {
        Dictionary<string, string> values = Resources(file);

        Assert.AreEqual(one, values["HistoryCountRemovedOne"]);
        Assert.AreEqual(many, values["HistoryCountRemovedMany"]);
        Assert.AreEqual(leftOut, values["HistoryCountLeftOutMany"]);
        Assert.AreNotEqual(values["HistoryMoreOne"], values["HistoryMoreMany"]);
    }

    [TestMethod]
    [DataRow("UiStrings.resx")]
    [DataRow("UiStrings.fr.resx")]
    public void NoTextOfAnUpdateSpeaksLikeTheMachine(string file)
    {
        string[] prefixes =
        [
            "Sync", "LocalSync", "ConfluenceSync", "History", "Progress", "Pat", "Freshness", "Ingestion",
            "CurrentGeneration", "OpenCurrentGeneration",
        ];
        KeyValuePair<string, string>[] texts = [.. Resources(file).Where(pair =>
            prefixes.Any(prefix => pair.Key.StartsWith(prefix, StringComparison.Ordinal)))];
        Assert.IsGreaterThan(100, texts.Length, "The scan no longer reaches the texts.");

        string[] found = [.. texts
            .Where(pair => Regex.IsMatch(pair.Value, "local database|base locale|generation|génération|code [0-9]", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(pair.Value, @"\bPAT\b"))
            .Select(pair => pair.Key)];

        Assert.IsEmpty(found, string.Join(", ", found));
    }

    [TestMethod]
    [DataRow(25, 25, 5)]
    [DataRow(50, 80, 60)]
    public void ALongListShowsTwentyProblemsAndCountsTheOthers(int listed, int total, int hidden)
    {
        HistoryRow row = Row(Entry(HistoryOutcome.Failed, [.. Enumerable.Range(1, listed)
            .Select(index => new HistoryProblem($"notes/{index}.md", "extraction_failed", null))], errors: total));

        Assert.HasCount(20, row.Lines);
        Assert.AreEqual(UiStrings.FormatHistoryMore(hidden), row.MoreText);
    }

    [TestMethod]
    public void AProblemIsNamedByItsFileAndKeepsItsPathAside()
    {
        HistoryRow row = Row(Entry(HistoryOutcome.Partial,
        [
            new("team/notes/plan.docx", "extraction_failed", "extract"),
            new(@"C:\data\confluence\markdown\4242.md", "extraction_failed", "extract"),
            new(@"C:\data\lexical.db", "lexical_publication_failed", "publish"),
            new("team/a.md", "unexpected_error", null),
            new(null, "vault_empty", null),
            new("team/b.md", "lock_unavailable", null),
        ]));

        CollectionAssert.AreEqual(
            new[] { "plan.docx", UiStrings.FormatHistoryConfluencePage("4242"), null, null, null },
            row.Lines.Select(line => line.Name).ToArray());
        CollectionAssert.AreEqual(
            new[] { "team/notes/plan.docx", @"C:\data\confluence\markdown\4242.md", null, null, null },
            row.Lines.Select(line => line.Path).ToArray());
    }

    [TestMethod]
    [DataRow(HistoryOutcome.Succeeded, "", null, false, PageSection.None, false)]
    [DataRow(HistoryOutcome.Partial, "extraction_failed", null, true, PageSection.None, false)]
    [DataRow(HistoryOutcome.Partial, "section_unavailable", null, true, PageSection.Sections, false)]
    [DataRow(HistoryOutcome.Failed, "vault_unavailable", null, true, PageSection.DocumentsFolder, false)]
    [DataRow(HistoryOutcome.Failed, "vault_empty", null, true, PageSection.DocumentsFolder, false)]
    [DataRow(HistoryOutcome.Failed, "invalid_configuration", null, true, PageSection.DocumentsFolder, false)]
    [DataRow(HistoryOutcome.Failed, "invalid_section", null, true, PageSection.DocumentsFolder, false)]
    [DataRow(HistoryOutcome.Failed, "", 4, true, PageSection.ReconnectConfluence, false)]
    [DataRow(HistoryOutcome.Failed, "incompatible_index", null, true, PageSection.None, false)]
    [DataRow(HistoryOutcome.Failed, "chroma_publication_failed", null, true, PageSection.None, true)]
    [DataRow(HistoryOutcome.Failed, "", 5, true, PageSection.None, true)]
    [DataRow(HistoryOutcome.Cancelled, "", null, false, PageSection.None, false)]
    [DataRow(HistoryOutcome.Unconfirmed, "", null, false, PageSection.None, false)]
    [DataRow(HistoryOutcome.Locked, "", null, false, PageSection.None, false)]
    [DataRow(HistoryOutcome.Skipped, "", null, false, PageSection.None, false)]
    [DataRow(HistoryOutcome.Unreadable, "", null, false, PageSection.None, false)]
    public void EachResultOffersWhatCanStillBeDone(
        HistoryOutcome outcome, string code, int? downloadExit, bool details, PageSection section, bool retry)
    {
        OperationHistoryEntry entry = Entry(outcome, code.Length == 0 ? [] : [new("a.md", code, null)]) with
        {
            DownloadExitCode = downloadExit,
        };

        HistoryRow newest = Row(entry);
        Assert.AreEqual(details, newest.HasDetails);
        Assert.AreEqual(section, newest.Section);
        Assert.AreEqual(retry, newest.ShowsRetry);

        HistoryRow older = new(entry, isNewest: false, DateTimeOffset.Now);
        Assert.IsFalse(older.HasSectionAction || older.ShowsRetry, "Only the newest row offers an action.");
        Assert.AreEqual(details, older.HasDetails);
    }

    [TestMethod]
    public void AFailureWithoutAReportSaysWhyFromWhatIsKnown()
    {
        OperationHistoryEntry entry = Entry(HistoryOutcome.Failed, []);

        Assert.AreEqual(UiStrings.HistoryInspect, Line(entry));
        Assert.AreEqual(UiStrings.SyncAuthFailed, Line(entry with { DownloadExitCode = 4 }));
        Assert.AreEqual(UiStrings.LocalSyncConfigurationInvalid, Line(entry with { DocumentsExitCode = 6 }));
        Assert.AreEqual(UiStrings.SyncLaunchFailed, Line(entry with { HasOtherFailure = true }));

        // A failed download followed by updated documents says the download first.
        HistoryRow both = Row(Entry(HistoryOutcome.Partial, [new("a.md", "extraction_failed", null)]) with
        {
            DownloadExitCode = 5,
        });
        Assert.AreEqual(UiStrings.SyncRemoteFailed, both.Lines[0].Text);
        Assert.HasCount(2, both.Lines);

        static string Line(OperationHistoryEntry value) => Row(value).Lines.Single().Text;
    }

    [TestMethod]
    [DataRow("\"published_files\":0,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0", HistoryOutcome.Partial)]
    [DataRow("\"published_files\":1,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0", HistoryOutcome.Partial)]
    [DataRow("\"published_files\":0,\"removed_files\":1,\"skipped_files\":0,\"empty_files\":0", HistoryOutcome.Partial)]
    [DataRow("\"published_files\":0,\"removed_files\":0,\"skipped_files\":1,\"empty_files\":0", HistoryOutcome.Partial)]
    [DataRow("\"published_files\":0,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":1", HistoryOutcome.Partial)]
    public async Task APartialReportOfDamagedFilesIsNotAFailureWhateverItsCounters(string counters, HistoryOutcome expected)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        string directory = Path.Combine(paths.SyncRunsDirectory, "run");
        Directory.CreateDirectory(directory);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "worker.json"),
            new SyncWorkerState { RunId = "run", RunKind = Documents, WorkerProcessId = 1, WorkerStartedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        await File.WriteAllTextAsync(
            Path.Combine(directory, "stdout.log"),
            "{\"contract_version\":1,\"operation\":\"sync\",\"status\":\"partial\",\"counters\":{" + counters +
            ",\"errors\":1},\"errors\":[{\"code\":\"extraction_failed\",\"phase\":\"extract\",\"path\":\"a.pdf\"}]," +
            "\"errors_truncated\":false,\"recommendation\":\"check_sources\"," +
            "\"indexes\":{\"chroma\":\"ok\",\"lexical\":\"ok\"}}");
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "result.json"),
            new SyncWorkerResult { ExitCode = 1, CompletedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);

        OperationHistoryReader reader = new(paths);

        Assert.AreEqual(expected, (await reader.ReadAsync(CancellationToken.None)).Single().Outcome);
        Assert.AreEqual("run", (await reader.ReadNewestDocumentsRunAsync(CancellationToken.None))?.Id);
    }

    [TestMethod]
    public void CopyingGivesTheCodesThatTheRowHides()
    {
        using TemporaryDirectory temporary = new();
        RecordingClipboard clipboard = new();
        HistoryViewModel history = new(new OperationHistoryReader(new AppPaths(temporary.Path)), clipboard: clipboard);
        history.Entries.Add(Entry(HistoryOutcome.Failed, [new("notes/a.md", "chroma_publication_failed", "publish")]));
        HistoryRow row = history.Rows.Single();

        history.CopyCommand.Execute(row);

        Assert.Contains("chroma_publication_failed", clipboard.Text, StringComparison.Ordinal);
        Assert.Contains("notes/a.md", clipboard.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("chroma_publication_failed", row.Lines.Single().Text, StringComparison.Ordinal);
        Assert.EndsWith(row.DateText, row.CopyAccessibleName, StringComparison.Ordinal);
        Assert.Contains(row.KindText, row.DetailsAccessibleName, StringComparison.Ordinal);
    }

    [TestMethod]
    [DataRow(1, "vault_unavailable", nameof(UiStrings.HistoryReasonVaultUnavailable))]
    [DataRow(1, "vault_empty", nameof(UiStrings.HistoryReasonVaultEmpty))]
    [DataRow(1, "extraction_failed", nameof(UiStrings.SyncFailed))]
    [DataRow(6, "incompatible_index", nameof(UiStrings.HistoryReasonIncompatibleIndex))]
    [DataRow(6, "invalid_section", nameof(UiStrings.HistoryReasonInvalidSettings))]
    [DataRow(6, "something_else", nameof(UiStrings.LocalSyncConfigurationInvalid))]
    public async Task ADocumentsRunGivesTheReasonItsReportHolds(int exitCode, string code, string resource)
    {
        using TemporaryDirectory temporary = new();
        string report = "{\"contract_version\":1,\"operation\":\"sync\",\"status\":\"failed\"," +
            "\"counters\":{\"published_files\":0,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0,\"errors\":1}," +
            "\"errors\":[{\"code\":\"" + code + "\",\"phase\":\"validate\",\"path\":null}],\"errors_truncated\":false}";
        SyncRunHandle handle = new("run", temporary.Path, Environment.ProcessId, DateTimeOffset.UtcNow, Documents);
        await using SyncViewModel sync = SyncViewModelTests.CreateForSnapshot(temporary, new SyncRunSnapshot(
            handle, string.Empty, report, false, true, false, exitCode, null));

        await sync.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual((string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!, sync.RunResult);
        Assert.IsTrue(sync.ShowsRunResult);
    }

    private static Dictionary<string, string> Resources(string file)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
        {
            directory = directory.Parent;
        }

        return XDocument.Load(Path.Combine(directory!.FullName, "src", "CortexCompanion", "Localization", file))
            .Root!.Elements("data").ToDictionary(
                element => element.Attribute("name")!.Value,
                element => element.Element("value")!.Value,
                StringComparer.Ordinal);
    }

    private static OperationHistoryEntry Entry(HistoryOutcome outcome, IReadOnlyList<HistoryProblem> problems, int? errors = null) =>
        new("run", DateTimeOffset.Now, HistoryKind.Documents, outcome) { Problems = problems, ErrorCount = errors };

    private static HistoryRow Row(OperationHistoryEntry entry) => new(entry, isNewest: true, DateTimeOffset.Now);

    private sealed class RecordingClipboard : IClipboardService
    {
        public string Text { get; private set; } = string.Empty;

        public void SetText(string text) => Text = text;
    }
}
