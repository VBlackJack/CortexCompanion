// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Runtime.InteropServices;
using System.Xml.Linq;
using CortexCompanion.Commands;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

/// <summary>Covers how History reads, explains and keeps its rows.</summary>
[TestClass]
public sealed class HistoryRepairsTests
{
    private const string Healthy = "ok";
    private const string Broken = "failed";
    private const string Nothing = "\"published_files\":0,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0";
    private const string SomeSkipped = "\"published_files\":0,\"removed_files\":0,\"skipped_files\":20,\"empty_files\":0";

    [TestMethod]
    [DataRow("section_unavailable", "fix_configuration", Healthy, Nothing, HistoryOutcome.Partial, PageSection.Sections, false)]
    [DataRow("extraction_failed", "check_sources", Healthy, Nothing, HistoryOutcome.Partial, PageSection.None, false)]
    [DataRow("vault_empty", "fix_configuration", Healthy, SomeSkipped, HistoryOutcome.Failed, PageSection.DocumentsFolder, false)]
    [DataRow("vault_unavailable", "fix_configuration", Healthy, Nothing, HistoryOutcome.Failed, PageSection.DocumentsFolder, false)]
    [DataRow("chroma_publication_failed", "retry_sync", Broken, SomeSkipped, HistoryOutcome.Failed, PageSection.None, true)]
    public async Task OneRuleSaysWhetherTheDocumentsWereUpdated(
        string code, string recommendation, string chroma, string counters,
        HistoryOutcome expected, PageSection section, bool retry)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        string report = Report(code, recommendation, chroma, counters);
        await WriteRunAsync(paths, "run", SyncRunKind.LocalDocuments, 1, report);

        OperationHistoryEntry manual = (await ReadAsync(paths)).Single();
        HistoryRow row = Row(manual);

        Assert.AreEqual(expected, manual.Outcome);
        Assert.AreEqual(section, row.Section);
        Assert.AreEqual(retry, row.ShowsRetry);

        // An older automatic run that has no linked run reads its own report the same way.
        using TemporaryDirectory older = new();
        AppPaths olderPaths = new(older.Path);
        await WriteScheduledAsync(olderPaths, 1, null, null, report);
        Assert.AreEqual(expected, (await ReadAsync(olderPaths)).Single().Outcome);
    }

    [TestMethod]
    [DataRow("SyncExit4", HistoryOutcome.Failed)]
    [DataRow("Win32Exception", HistoryOutcome.Failed)]
    [DataRow("IndexExit2", HistoryOutcome.Locked)]
    public async Task AFailedDownloadIsNotHiddenByARefusedIndexing(string failureKind, HistoryOutcome expected)
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "locked", SyncRunKind.LocalDocuments, 2, string.Empty);
        await WriteScheduledAsync(paths, 1, "locked", failureKind, string.Empty);

        Assert.AreEqual(expected, (await ReadAsync(paths)).Single().Outcome);
    }

    [TestMethod]
    public void ARefusedTokenOffersToReconnectAfterTheDocumentsWereUpdated()
    {
        OperationHistoryEntry entry = Entry(HistoryKind.Automatic, HistoryOutcome.Partial) with { DownloadExitCode = 4 };

        Assert.AreEqual(PageSection.ReconnectConfluence, Row(entry).Section);
        Assert.AreEqual(UiStrings.HomeReconnect, Row(entry).SectionActionLabel);
        Assert.AreEqual(
            PageSection.Sections,
            Row(entry with { Problems = [new(null, "section_unavailable", null)] }).Section,
            "The missing section keeps the one button.");
    }

    [TestMethod]
    [DataRow(HistoryKind.Documents, false, PageSection.ReconnectConfluence)]
    [DataRow(HistoryKind.Automatic, false, PageSection.None)]
    [DataRow(HistoryKind.Documents, true, PageSection.None)]
    public void ARefusedTokenIsAlsoOfferedUnderTheDocumentsOfTheSameUpdate(
        HistoryKind newest, bool another, PageSection expected)
    {
        using TemporaryDirectory temporary = new();
        HistoryViewModel history = History(new AppPaths(temporary.Path));
        history.Entries.Add(Entry(newest, HistoryOutcome.Succeeded));
        if (another) { history.Entries.Add(Entry(HistoryKind.Documents, HistoryOutcome.Succeeded)); }
        history.Entries.Add(Entry(HistoryKind.Confluence, HistoryOutcome.Failed) with { DownloadExitCode = 4 });

        HistoryRow confluence = history.Rows[^1];

        Assert.AreEqual(expected, confluence.Section);
        Assert.IsFalse(confluence.ShowsRetry);
    }

    [TestMethod]
    [DataRow(4, PageSection.ReconnectConfluence, false)]
    [DataRow(6, PageSection.AddConfluencePages, false)]
    [DataRow(5, PageSection.None, true)]
    [DataRow(1, PageSection.None, true)]
    public void AFailedDownloadOffersItsButtonAfterTheDocumentsWereUpdated(int exit, PageSection section, bool retry)
    {
        HistoryRow row = Row(Entry(HistoryKind.Automatic, HistoryOutcome.Partial) with { DownloadExitCode = exit });

        Assert.AreEqual(section, row.Section);
        Assert.AreEqual(retry, row.ShowsRetry);
    }

    [TestMethod]
    public void APartialRunWithOnlyUnreadableDocumentsOffersNothing()
    {
        HistoryRow row = Row(Entry(HistoryKind.Automatic, HistoryOutcome.Partial) with
        {
            Problems = [new("a.pdf", "extraction_failed", null)],
        });
        Assert.IsFalse(row.ShowsRetry || row.HasSectionAction);

        HistoryRow notDone = Row(Entry(HistoryKind.Automatic, HistoryOutcome.Partial) with
        {
            FailureKind = "Win32Exception",
            HasOtherFailure = true,
        });
        Assert.IsTrue(notDone.ShowsRetry, "A download that could not run is tried again.");
    }

    [TestMethod]
    [DataRow(6, PageSection.AddConfluencePages, false)]
    [DataRow(5, PageSection.None, true)]
    public void TheDownloadUnderTheNewestDocumentsOffersTheSameButton(int exit, PageSection section, bool retry)
    {
        using TemporaryDirectory temporary = new();
        HistoryViewModel history = History(new AppPaths(temporary.Path));
        history.Entries.Add(Entry(HistoryKind.Documents, HistoryOutcome.Succeeded));
        history.Entries.Add(Entry(HistoryKind.Confluence, HistoryOutcome.Failed) with { DownloadExitCode = exit });

        HistoryRow confluence = history.Rows[^1];

        Assert.AreEqual(section, confluence.Section);
        Assert.AreEqual(retry, confluence.ShowsRetry);
    }

    [TestMethod]
    [DataRow(null, true)]
    [DataRow("SyncExit5", false)]
    public async Task APartialRunNamesTheUnreadPagesOnlyAfterAGoodDownload(string? failureKind, bool named)
    {
        string output = "{\"health\": {\"error_code\": \"partial_failure\", \"counts\": {\"failed\": 3}}}";
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "documents", SyncRunKind.LocalDocuments, 1,
            Report("extraction_failed", "check_sources", Healthy, SomeSkipped));
        await WriteScheduledAsync(paths, failureKind is null ? 0 : 1, "documents", failureKind, output);

        OperationHistoryEntry entry = (await ReadAsync(paths)).Single();

        Assert.AreEqual(HistoryOutcome.Partial, entry.Outcome);
        Assert.AreEqual(named ? 3 : null, entry.PagesNotRead);
    }

    [TestMethod]
    public void AFailureThatAnotherTryCannotRepairDoesNotOfferOne()
    {
        HistoryRow settings = Row(Entry(HistoryKind.Confluence, HistoryOutcome.Failed) with { DownloadExitCode = 6 });
        Assert.AreEqual(PageSection.AddConfluencePages, settings.Section);
        Assert.AreEqual(UiStrings.HomeOpenSources, settings.SectionActionLabel);
        Assert.IsFalse(settings.ShowsRetry);

        HistoryRow migration = Row(Entry(HistoryKind.Documents, HistoryOutcome.Failed) with
        {
            Problems = [new(null, "data_migration_required", null)],
        });
        Assert.IsFalse(migration.ShowsRetry);
        Assert.IsFalse(migration.HasSectionAction);
    }

    [TestMethod]
    [DataRow("Win32Exception", nameof(UiStrings.SyncDownloadFailed), true)]
    [DataRow("GuardExit5", nameof(UiStrings.SyncDownloadFailed), true)]
    [DataRow("IndexOutputPersistenceFailed", nameof(UiStrings.SyncOutputPersistenceFailed), false)]
    [DataRow("IndexVanished", nameof(UiStrings.HistoryInspect), false)]
    [DataRow("IndexUnreadable", nameof(UiStrings.HistoryInspect), false)]
    [DataRow("IndexLaunch", nameof(UiStrings.SyncLaunchFailed), false)]
    [DataRow("CliMissing", nameof(UiStrings.SyncLaunchFailed), false)]
    [DataRow("HandshakeIncompatible", nameof(UiStrings.SyncLaunchFailed), false)]
    public void EveryOtherFailureSaysWhichStepItWas(string failureKind, string resource, bool saidBeforeTheProblems)
    {
        string sentence = (string)typeof(UiStrings).GetProperty(resource)!.GetValue(null)!;
        OperationHistoryEntry entry = Entry(HistoryKind.Automatic, HistoryOutcome.Partial) with
        {
            FailureKind = failureKind,
            HasOtherFailure = true,
        };

        Assert.AreEqual(sentence, Row(entry).Lines.Single().Text);

        HistoryRow withProblem = Row(entry with { Problems = [new("a.pdf", "extraction_failed", null)] });
        Assert.HasCount(saidBeforeTheProblems ? 2 : 1, withProblem.Lines);
        if (saidBeforeTheProblems) { Assert.AreEqual(sentence, withProblem.Lines[0].Text); }
    }

    [TestMethod]
    public void InvalidSettingsOfTheDownloadedPagesAreNamedAndOfferNoButton()
    {
        OperationHistoryEntry pages = Entry(HistoryKind.Documents, HistoryOutcome.Failed) with
        {
            Counts = new(0, 0, 4, 0, 1),
            Problems = [new(null, "invalid_configuration", null)],
        };

        HistoryRow row = Row(pages);
        Assert.AreEqual(UiStrings.HistoryReasonIngestionSettings, row.Lines.Single().Text);
        Assert.IsFalse(row.HasSectionAction);
        Assert.IsFalse(row.ShowsRetry);

        HistoryRow main = Row(pages with { Counts = new(0, 0, 0, 0, 1) });
        Assert.AreEqual(UiStrings.HistoryReasonInvalidSettings, main.Lines.Single().Text);
        Assert.AreEqual(PageSection.DocumentsFolder, main.Section);
    }

    [TestMethod]
    public async Task AnOlderDownloadWithNothingDueSucceeded()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "run", SyncRunKind.Confluence, 3, "Confluence sync is not due.\n");

        Assert.AreEqual(HistoryOutcome.Succeeded, (await ReadAsync(paths)).Single().Outcome);
    }

    [TestMethod]
    [DataRow("\"partial_failure\"", 12, HistoryOutcome.Partial)]
    [DataRow("null", 0, HistoryOutcome.Succeeded)]
    public async Task ADownloadSaysHowManyPagesItCouldNotRead(string errorCode, int failed, HistoryOutcome expected)
    {
        // The result of one attempt, as `cortex sync-confluence` prints it.
        string output = "{\n  \"published\": true,\n  \"generation_id\": \"g1\",\n  \"health\": {\n" +
            "    \"schema_version\": 1,\n    \"status\": \"degraded\",\n    \"error_code\": " + errorCode + ",\n" +
            "    \"counts\": {\"seen\": 200, \"converted\": 188, \"failed\": " + failed +
            ", \"carry_forward\": 0, \"tombstones\": 0}\n  }\n}\n";
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "download", SyncRunKind.Confluence, 0, output);
        await WriteRunAsync(paths, "documents", SyncRunKind.LocalDocuments, 0, Succeeded);
        await WriteScheduledAsync(paths, 0, "documents", null, output);

        IReadOnlyList<OperationHistoryEntry> entries = await ReadAsync(paths);

        Assert.HasCount(2, entries);
        foreach (OperationHistoryEntry entry in entries)
        {
            Assert.AreEqual(expected, entry.Outcome, entry.Kind.ToString());
            HistoryRow row = Row(entry);
            Assert.IsFalse(row.HasSectionAction || row.ShowsRetry, entry.Kind.ToString());
            if (expected == HistoryOutcome.Partial)
            {
                Assert.AreEqual(
                    UiStrings.FormatLabelledValue(
                        UiStrings.HomePagesNotReadTitle, UiStrings.FormatHomePagesNotReadDetail(failed)),
                    row.Lines.Single().Text);
            }
        }
    }

    [TestMethod]
    public async Task ADownloadOutputThatCannotBeParsedChangesNothing()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "documents", SyncRunKind.LocalDocuments, 0, Succeeded);
        await WriteScheduledAsync(paths, 0, "documents", null, "{\"health\": {\"error_code\": \"partial_fail");

        Assert.AreEqual(HistoryOutcome.Succeeded, (await ReadAsync(paths)).Single().Outcome);
    }

    [TestMethod]
    public void CopyingSaysSoBesideTheRowAndAgainOnASecondCopy()
    {
        using TemporaryDirectory temporary = new();
        Clipboard clipboard = new();
        HistoryViewModel history = History(new AppPaths(temporary.Path), clipboard);
        history.Entries.Add(Entry(HistoryKind.Documents, HistoryOutcome.Failed));
        history.Entries.Add(Entry(HistoryKind.Documents, HistoryOutcome.Failed));
        HistoryRow first = history.Rows[0];
        HistoryRow second = history.Rows[1];
        List<string> announced = [];
        first.PropertyChanged += (_, _) => announced.Add(first.CopyNotice);

        history.CopyCommand.Execute(first);
        history.CopyCommand.Execute(first);

        CollectionAssert.AreEqual(
            new[] { UiStrings.HistoryCopied, string.Empty, UiStrings.HistoryCopied }, announced);

        history.CopyCommand.Execute(second);
        Assert.AreEqual(string.Empty, first.CopyNotice);
        Assert.AreEqual(UiStrings.HistoryCopied, second.CopyNotice);

        clipboard.Refuses = true;
        history.CopyCommand.Execute(second);
        Assert.AreEqual(UiStrings.SearchCopyFailed, second.CopyNotice);
    }

    [TestMethod]
    public async Task ARefreshKeepsTheRowsUntilSomethingChanged()
    {
        using TemporaryDirectory temporary = new();
        AppPaths paths = new(temporary.Path);
        await WriteRunAsync(paths, "1", SyncRunKind.LocalDocuments, 1, string.Empty);
        string running = await WriteRunAsync(paths, "2", SyncRunKind.LocalDocuments, 0, string.Empty);
        string result = Path.Combine(running, "result.json");
        string ended = await File.ReadAllTextAsync(result);
        File.Delete(result);
        DateTimeOffset now = DateTimeOffset.Now;
        HistoryViewModel history = History(paths);
        history.Clock = () => now;
        await RefreshAsync(history);
        HistoryRow[] shown = [.. history.Rows];
        history.CopyCommand.Execute(shown[1]);

        await RefreshAsync(history);

        Assert.AreSame(shown[0], history.Rows[0]);
        Assert.AreSame(shown[1], history.Rows[1]);
        Assert.AreEqual(string.Empty, shown[1].CopyNotice, "The next refresh removes the confirmation.");

        // The run ends: only its row is written again.
        await File.WriteAllTextAsync(result, ended);
        await RefreshAsync(history);
        int changed = history.Rows.ToList().FindIndex(row => row.Entry.Id == "2");
        Assert.AreEqual(HistoryOutcome.Succeeded, history.Rows[changed].Entry.Outcome);
        Assert.AreNotSame(shown[changed], history.Rows[changed]);
        Assert.AreSame(shown[1 - changed], history.Rows[1 - changed]);

        // Another day says the dates in other words.
        shown = [.. history.Rows];
        now = now.AddDays(1);
        await RefreshAsync(history);
        Assert.AreNotSame(shown[0], history.Rows[0]);
        Assert.AreNotSame(shown[1], history.Rows[1]);

        await WriteRunAsync(paths, "3", SyncRunKind.LocalDocuments, 0, string.Empty);
        await RefreshAsync(history);
        Assert.HasCount(3, history.Rows);
    }

    [TestMethod]
    [DataRow("HistoryCountNothing", "No Markdown or PDF document was found.",
        "Aucun document Markdown ou PDF n'a été trouvé.")]
    [DataRow("ExperienceSourcesSkippedOne", "1 document or folder could not be read: see the history.",
        "1 document ou dossier n'a pas pu être lu : voir l'historique.")]
    [DataRow("ExperienceSourcesSkipped", "{0} documents or folders could not be read: see the history.",
        "{0} documents ou dossiers n'ont pas pu être lus : voir l'historique.")]
    [DataRow("HistoryReasonExtraction",
        "Cortex could not read it: in use by another program, access refused, damaged, protected by a password, or a text not saved in UTF-8.",
        "Cortex n'a pas pu le lire : utilisé par un autre programme, accès refusé, abîmé, protégé par un mot de passe, ou texte non enregistré en UTF-8.")]
    [DataRow("HistoryReasonIngestionSettings",
        "The settings of the downloaded Confluence pages (ingestion.toml) are not valid: these pages were not checked.",
        "Les réglages des pages Confluence téléchargées (ingestion.toml) ne sont pas valides : ces pages n'ont pas été vérifiées.")]
    [DataRow("HistoryReasonWordSearch", "The search by words could not be updated. Update your documents again.",
        "La recherche par les mots n'a pas pu être mise à jour. Relancez la mise à jour.")]
    [DataRow("SyncStepStopped", "Stopped", "Arrêté")]
    [DataRow("HistoryReasonDataMigration",
        "The search index is still in its old folder and must be moved first: see the Configuration page of the Cortex documentation.",
        "L'index de recherche est encore dans son ancien dossier et doit d'abord être déplacé : voir la page Configuration de la documentation de Cortex.")]
    public void TheTextsSayWhatTheCodeKnows(string key, string english, string french)
    {
        Assert.AreEqual(english, Resource("UiStrings.resx", key));
        Assert.AreEqual(french, Resource("UiStrings.fr.resx", key));
    }

    private const string Succeeded =
        "{\"contract_version\":1,\"operation\":\"sync\",\"status\":\"succeeded\"," +
        "\"counters\":{\"published_files\":1,\"removed_files\":0,\"skipped_files\":0,\"empty_files\":0,\"errors\":0}," +
        "\"errors\":[]}";

    private static string Report(string code, string recommendation, string chroma, string counters) =>
        "{\"contract_version\":1,\"operation\":\"sync\",\"status\":\"partial\",\"counters\":{" + counters +
        ",\"errors\":1},\"errors\":[{\"code\":\"" + code + "\",\"phase\":\"validate\",\"path\":null}]," +
        "\"errors_truncated\":false,\"recommendation\":\"" + recommendation + "\"," +
        "\"indexes\":{\"chroma\":\"" + chroma + "\",\"lexical\":\"ok\"}}";

    private static string Resource(string file, string key)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
        {
            directory = directory.Parent;
        }

        return XDocument.Load(Path.Combine(directory!.FullName, "src", "CortexCompanion", "Localization", file))
            .Root!.Elements("data").Single(element => element.Attribute("name")!.Value == key)
            .Element("value")!.Value;
    }

    private static OperationHistoryEntry Entry(HistoryKind kind, HistoryOutcome outcome) =>
        new("run", DateTimeOffset.Now, kind, outcome);

    private static HistoryRow Row(OperationHistoryEntry entry) => new(entry, isNewest: true, DateTimeOffset.Now);

    private static HistoryViewModel History(AppPaths paths, Clipboard? clipboard = null) =>
        new(new OperationHistoryReader(paths), clipboard: clipboard ?? new Clipboard());

    private static Task RefreshAsync(HistoryViewModel history) =>
        ((AsyncRelayCommand)history.RefreshCommand).ExecuteAsync(null);

    private static Task<IReadOnlyList<OperationHistoryEntry>> ReadAsync(AppPaths paths) =>
        new OperationHistoryReader(paths).ReadAsync(CancellationToken.None);

    private static async Task<string> WriteRunAsync(
        AppPaths paths, string id, SyncRunKind kind, int exitCode, string output)
    {
        string directory = Path.Combine(paths.SyncRunsDirectory, id);
        Directory.CreateDirectory(directory);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "worker.json"),
            new SyncWorkerState { RunId = id, RunKind = kind, WorkerProcessId = 1, WorkerStartedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        await File.WriteAllTextAsync(Path.Combine(directory, "stdout.log"), output);
        await SyncRunPersistence.WriteJsonAtomicAsync(
            Path.Combine(directory, "result.json"),
            new SyncWorkerResult { ExitCode = exitCode, CompletedAt = DateTimeOffset.UtcNow },
            CancellationToken.None);
        return directory;
    }

    private static async Task WriteScheduledAsync(
        AppPaths paths, int exitCode, string? indexRunId, string? failureKind, string downloadOutput)
    {
        ScheduledRunPersistence persistence = new(paths.ScheduledRunsDirectory);
        ScheduledRunHandle run = await persistence.CreateAsync();
        if (indexRunId is not null)
        {
            await persistence.RecordIndexRunAsync(run, indexRunId);
        }

        await File.WriteAllTextAsync(Path.Combine(run.RunDirectory, "sync.stdout.txt"), downloadOutput);
        await persistence.CompleteAsync(run, new ScheduledWorkerResult(exitCode, DateTimeOffset.UtcNow, failureKind));
    }

    private sealed class Clipboard : IClipboardService
    {
        // What Windows answers while another program holds the clipboard.
        private const int ClipboardCannotOpen = unchecked((int)0x800401D0);

        public bool Refuses { get; set; }

        public void SetText(string text)
        {
            if (Refuses) { Marshal.ThrowExceptionForHR(ClipboardCannotOpen); }
        }
    }
}
