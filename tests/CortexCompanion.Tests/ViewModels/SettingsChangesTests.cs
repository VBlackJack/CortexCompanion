// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;
using System.Security;
using System.Windows.Input;
using System.Xml.Linq;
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
public sealed class SettingsChangesTests
{
    private const string Hash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string RefusalMessage = "a different user-scope entry was left unchanged";

    private static readonly bool[] BusyTwice = [true, true];

    private static readonly string[] ModeDescriptions =
    [
        "{x:Static localization:UiStrings.SettingsServerModeSharedDescription}",
        "{x:Static localization:UiStrings.SettingsServerModePerClientDescription}",
    ];

    [TestMethod]
    public async Task TheModeChosenAtTheClickIsTheOneNamedAndSaved()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        Choose(settings, ServerModeNames.Shared);
        TaskCompletionSource read = fakes.HoldReads();
        Task refreshing = Run(settings.RefreshCommand);

        Task applying = Run(settings.ApplyServerModeCommand);
        Assert.IsTrue(settings.IsBusy, "The choice is taken and the page is busy while it waits.");
        Choose(settings, ServerModeNames.PerClient);
        read.SetResult();
        await Task.WhenAll(refreshing, applying);

        Assert.AreEqual(UiStrings.SettingsServerModeShared, fakes.NamedMode);
        Assert.AreEqual(ServerModeNames.Shared, fakes.RequestedMode);
        Assert.IsTrue(fakes.BusyInQuestion);
    }

    [TestMethod]
    public async Task TheFolderChosenAtTheClickIsTheOneSaved()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        string chosen = Directory.CreateDirectory(Path.Combine(temporary.Path, "chosen")).FullName;
        settings.KnowledgeBasePath = chosen;
        TaskCompletionSource read = fakes.HoldReads();
        Task refreshing = Run(settings.RefreshCommand);

        Task saving = Run(settings.SaveKnowledgeBaseCommand);
        Assert.IsTrue(settings.IsBusy);
        Assert.IsFalse(settings.CancelFolderCommand.CanExecute(null), "A folder being saved cannot be cancelled.");
        settings.KnowledgeBasePath = temporary.Path;
        read.SetResult();
        await Task.WhenAll(refreshing, saving);

        Assert.AreEqual(chosen, fakes.SavedFolder);
        Assert.IsTrue(settings.CancelFolderCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task AnUnexpectedFailureWhileSavingTheFolderLeavesNoSavingText()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        fakes.OnWrite = () => throw new InvalidOperationException("Unexpected.");

        await Change(settings, temporary, "folder");

        Assert.AreEqual(1, fakes.Writes, "The failure is the one of the write.");
        Assert.AreNotEqual(UiStrings.SettingsSavingKnowledgeBase, settings.StatusMessage);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public async Task TheCancelButtonOfTheFolderHearsThatAChangeRuns()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        int raised = 0;
        settings.CancelFolderCommand.CanExecuteChanged += (_, _) => raised++;

        await Run(settings.ApplyServerModeCommand);

        Assert.IsGreaterThan(0, raised);
    }

    [TestMethod]
    public async Task AReadKeepsAChoiceThatWasNotAppliedAndFollowsOneThatWas()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        Choose(settings, ServerModeNames.Shared);

        await Run(settings.RefreshCommand);
        Assert.IsTrue(settings.IsSharedModeSelected, "A read never replaces a choice that was not applied.");

        fakes.Mode = ServerModeNames.Shared;
        await Run(settings.RefreshCommand);
        fakes.Mode = ServerModeNames.PerClient;
        await Run(settings.RefreshCommand);

        Assert.IsTrue(settings.IsPerClientModeSelected, "An unchanged choice follows the saved settings.");
    }

    [TestMethod]
    public async Task AfterASuccessTheChoiceFollowsTheSavedSettingsAgain()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        Choose(settings, ServerModeNames.Shared);
        // The read that follows the change cannot read the mode: only the answer of the change tells it.
        fakes.OnSetMode = () => fakes.ServerReadFails = true;
        await Run(settings.ApplyServerModeCommand);

        fakes.ServerReadFails = false;
        fakes.Mode = ServerModeNames.PerClient;
        await Run(settings.RefreshCommand);

        Assert.IsTrue(settings.IsPerClientModeSelected);
    }

    [TestMethod]
    public async Task AChoiceMadeWhileSavingStaysOnScreen()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        Choose(settings, ServerModeNames.Shared);
        TaskCompletionSource write = new();
        fakes.ModeWrite = write;

        Task applying = Run(settings.ApplyServerModeCommand);
        Choose(settings, ServerModeNames.PerClient);
        write.SetResult();
        await applying;

        Assert.IsTrue(settings.IsPerClientModeSelected);
    }

    [TestMethod]
    public async Task ARefusedSaveKeepsTheChoiceOnScreen()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { ModeStatus = CortexConfigMutationStatus.Conflict };
        SettingsViewModel settings = await fakes.CreateAsync();
        Choose(settings, ServerModeNames.Shared);

        await Run(settings.ApplyServerModeCommand);

        Assert.IsTrue(settings.IsSharedModeSelected);
        Assert.AreEqual(UiStrings.SettingsServerModeConflict, settings.StatusMessage);
    }

    [TestMethod]
    [DataRow("folder")]
    [DataRow("mode")]
    [DataRow("mount")]
    [DataRow("default")]
    public async Task TheReadThatFollowsAChangeIsNotBusyAndKeepsTheOutcome(string change)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        TaskCompletionSource read = new();
        fakes.OnWrite = () =>
        {
            fakes.ReadGate = read;
            fakes.ConfigReadFails = true;
        };

        Task changing = Change(settings, temporary, change);

        Assert.IsFalse(changing.IsCompleted, "The read that follows is held.");
        Assert.IsFalse(settings.IsBusy);
        string outcome = settings.StatusMessage;
        Assert.AreNotEqual(UiStrings.StatusChecking, outcome);
        read.SetResult();
        await changing;
        Assert.AreEqual(outcome, settings.StatusMessage, "A failed read does not replace what the change said.");
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public async Task ASecondChangeKeepsTheFlagWhenTheReadOfTheFirstOneEnds()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        TaskCompletionSource read = new();
        fakes.OnWrite = () => fakes.ReadGate = read;
        Task first = Change(settings, temporary, "folder");
        fakes.OnWrite = null;
        TaskCompletionSource write = new();
        fakes.ModeWrite = write;
        Choose(settings, ServerModeNames.Shared);

        Task second = Run(settings.ApplyServerModeCommand);
        read.SetResult();
        await first;

        Assert.IsTrue(settings.IsBusy, "The second change still runs.");
        write.SetResult();
        await second;
        Assert.IsTrue(fakes.BusyInQuestion);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    [DataRow("modeRefused", "mode")]
    [DataRow("sectionRefused", "mount")]
    [DataRow("noFolderWindow", "mount")]
    [DataRow("defaultRefused", "default")]
    [DataRow("noSnapshot", "folder")]
    public async Task EveryAbandonedChangeReleasesTheFlag(string exit, string change)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary)
        {
            Accepts = exit is not ("modeRefused" or "sectionRefused" or "defaultRefused"),
            PicksFolder = exit != "noFolderWindow",
            ConfigReadFails = exit == "noSnapshot",
        };
        SettingsViewModel settings = await fakes.CreateAsync();

        await Change(settings, temporary, change);

        Assert.IsFalse(settings.IsBusy);
        Assert.AreEqual(0, fakes.Writes);
    }

    [TestMethod]
    [DataRow("cancelled")]
    [DataRow("throws")]
    public async Task AnAbandonedFolderWindowPutsBackWhatWasSaid(string exit)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { PicksFolder = false };
        SettingsViewModel settings = await fakes.CreateAsync();
        await Run(settings.RefreshCommand);
        (string message, StatusSeverity severity, bool banner) =
            (settings.StatusMessage, settings.StatusSeverity, settings.HasBanner);
        if (exit == "throws")
        {
            fakes.OnFolderWindow = () => throw new InvalidOperationException("No window.");
        }

        await Change(settings, temporary, "mount");

        Assert.AreEqual(message, settings.StatusMessage);
        Assert.AreEqual(severity, settings.StatusSeverity);
        Assert.AreEqual(banner, settings.HasBanner);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public async Task ACancelledFolderWindowKeepsWhatWasSaidMeanwhile()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { PicksFolder = false };
        SettingsViewModel settings = await fakes.CreateAsync();
        fakes.OnFolderWindow = () =>
        {
            using SecureString empty = new();
            _ = settings.StoreConfluenceCredentialAsync(empty);
        };

        await Change(settings, temporary, "mount");

        Assert.AreEqual(UiStrings.SettingsConfluenceCredentialEmpty, settings.StatusMessage);
    }

    [TestMethod]
    public async Task AnImportedProfileIsSaidBeforeTheReadThatFollows()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        TaskCompletionSource read = new();
        fakes.OnWrite = () => fakes.ReadGate = read;

        Task importing = Run(settings.ImportProfileCommand);
        await Task.WhenAny(importing, fakes.ReadHeld.Task);

        Assert.IsFalse(settings.IsBusy);
        Assert.AreEqual(settings.ProfileStatusText, settings.StatusMessage);
        Assert.AreNotEqual(UiStrings.SettingsProfilesApplying, settings.StatusMessage);
        Assert.AreEqual(0, fakes.ProfileApplied);
        read.SetResult();
        await importing;
        Assert.AreEqual(1, fakes.ProfileApplied);
    }

    [TestMethod]
    public async Task AReadOfAReplacedCortexSaysNothing()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        string before = settings.StatusMessage;
        TaskCompletionSource read = fakes.HoldReads();
        Task refreshing = Run(settings.RefreshCommand);

        await fakes.Coordinator.ApplyAsync(new AppSettings(fakes.Cli));
        read.SetResult();
        await refreshing;

        Assert.AreEqual(before, settings.StatusMessage);
        Assert.IsFalse(settings.HasBanner);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ACortexThatCannotBeKeptLeavesNoCardChecking(bool previousIsReady)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        string previous = fakes.Cli;
        fakes.IsRefused = path => !previousIsReady && path == previous;
        SettingsViewModel settings = await fakes.CreateAsync();
        string other = Path.Combine(Directory.CreateDirectory(Path.Combine(temporary.Path, "new")).FullName, "cortex.exe");
        File.WriteAllText(other, "test sentinel");
        settings.CliPath = other;
        // A directory where the file belongs makes the save fail.
        File.Delete(fakes.SettingsPath);
        Directory.CreateDirectory(fakes.SettingsPath);
        List<bool> busyWhileApplying = [];
        fakes.OnApply = () => busyWhileApplying.Add(settings.IsBusy);

        await Run(settings.SaveCliCommand);

        Assert.AreEqual(UiStrings.SettingsSaveFailed, settings.StatusMessage);
        Assert.AreEqual(previousIsReady, settings.IsCliReady);
        CollectionAssert.AreEqual(BusyTwice, busyWhileApplying);
        Assert.IsFalse(settings.IsBusy);
        string[] cards =
        [
            settings.ConfigStateText, settings.ConfluenceCredentialStateText, settings.SectionRootsStateText,
            settings.ServerConfigStateText, settings.DaemonStateText,
        ];
        CollectionAssert.DoesNotContain(cards, UiStrings.StatusChecking);
    }

    [TestMethod]
    public async Task ASkippedToolStillToRepairIsNamedExplainedAndCopied()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Registration = Registration(Skipped("claude-code", "Claude Code")) };
        fakes.Broken.Add("claude-code");
        SettingsViewModel settings = await fakes.CreateAsync();

        await Run(settings.ConnectAiToolsCommand);

        Assert.AreEqual(
            $"{UiStrings.FormatSettingsHealthRestart("Claude Desktop")} " +
            UiStrings.FormatSettingsHealthNotConnected("Claude Code"),
            settings.HealthStatusText);
        Assert.AreEqual(StatusSeverity.Warning, settings.StatusSeverity);
        Assert.Contains(RefusalMessage, settings.HealthDetailsText, StringComparison.Ordinal);
        Assert.IsFalse(settings.HasHealthRemediation, settings.HealthRemediationText);
        await Run(settings.CopySupportReportCommand);
        Assert.AreEqual(settings.HealthDetailsText, fakes.Copied);
    }

    [TestMethod]
    public async Task ASkippedToolThatIsAbsentIsNotNamed()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Registration = Registration(Skipped("cursor", "Cursor")) };
        SettingsViewModel settings = await fakes.CreateAsync();

        await Run(settings.ConnectAiToolsCommand);

        Assert.DoesNotContain("Cursor", settings.HealthStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain(RefusalMessage, settings.HealthDetailsText, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task WithoutTheFollowUpCheckASkippedToolIsNotNamed()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary)
        {
            Registration = Registration(Skipped("claude-code", "Claude Code"), Failed("codex", "Codex")),
            DoctorFails = true,
        };
        SettingsViewModel settings = await fakes.CreateAsync();

        await Run(settings.ConnectAiToolsCommand);

        Assert.Contains("Codex", settings.HealthStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("Claude Code", settings.HealthStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("Claude Code", settings.HealthDetailsText, StringComparison.Ordinal);
        Assert.IsTrue(settings.CopySupportReportCommand.CanExecute(null), "Diagnostic shows the refusal.");
        await Run(settings.CopySupportReportCommand);
        Assert.AreEqual(settings.HealthDetailsText, fakes.Copied);
    }

    [TestMethod]
    public async Task TheTipStaysWhileAnotherToolCanStillBeConnected()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Registration = Registration(Skipped("claude-code", "Claude Code")) };
        fakes.Broken.Add("claude-code");
        fakes.Broken.Add("vscode");
        SettingsViewModel settings = await fakes.CreateAsync();

        await Run(settings.ConnectAiToolsCommand);

        Assert.Contains(UiStrings.SettingsHealthFixClients, settings.HealthRemediationText, StringComparison.Ordinal);
    }

    [TestMethod]
    public async Task ARefusalIsKeptByACheckAndForgottenByTheNextConnection()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Registration = Registration(Skipped("claude-code", "Claude Code")) };
        fakes.Broken.Add("claude-code");
        SettingsViewModel settings = await fakes.CreateAsync();
        await Run(settings.ConnectAiToolsCommand);

        await Run(settings.CheckHealthCommand);

        Assert.AreEqual(UiStrings.FormatSettingsHealthNotConnected("Claude Code"), settings.HealthStatusText);
        Assert.Contains(RefusalMessage, settings.HealthDetailsText, StringComparison.Ordinal);
        Assert.IsFalse(settings.HasHealthRemediation, settings.HealthRemediationText);

        fakes.Registration = null;
        await Run(settings.ConnectAiToolsCommand);
        Assert.DoesNotContain(RefusalMessage, settings.HealthDetailsText, StringComparison.Ordinal);
        await Run(settings.CheckHealthCommand);

        Assert.DoesNotContain("Claude Code", settings.HealthStatusText, StringComparison.Ordinal);
        Assert.DoesNotContain(RefusalMessage, settings.HealthDetailsText, StringComparison.Ordinal);
        Assert.IsTrue(settings.HasHealthRemediation);
    }

    [TestMethod]
    public async Task AFailedConnectionKeepsBothButtonsAndNoOldAnswer()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        SettingsViewModel settings = await fakes.CreateAsync();
        await Run(settings.CheckHealthCommand);
        Assert.IsTrue(settings.IsHealthAllGood);
        List<bool> announced = [];
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.IsHealthAllGood))
            {
                announced.Add(settings.IsHealthAllGood);
            }
        };
        fakes.Registration = null;

        await Run(settings.ConnectAiToolsCommand);

        Assert.AreEqual(AiToolsState.ConnectFailed, settings.AiToolsState);
        Assert.IsTrue(settings.ShowsConnectAiTools);
        Assert.IsTrue(settings.ShowsAiToolsCheck);
        Assert.IsTrue(settings.IsConnectAiToolsMain);
        Assert.IsFalse(settings.IsHealthAllGood);
        CollectionAssert.Contains(announced, false);
    }

    [TestMethod]
    public async Task ACheckThatCannotFinishDropsTheOldTip()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary);
        fakes.Broken.Add("claude-code");
        SettingsViewModel settings = await fakes.CreateAsync();
        await Run(settings.CheckHealthCommand);
        Assert.IsTrue(settings.HasHealthRemediation);
        fakes.DoctorFails = true;

        await Run(settings.CheckHealthCommand);

        Assert.AreEqual(AiToolsState.CheckFailed, settings.AiToolsState);
        Assert.IsFalse(settings.HasHealthRemediation);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AConnectionWithoutAnswerSaysWhatTheCheckShows(bool checkFails)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { ConnectionRunsOut = true, DoctorFails = checkFails };
        SettingsViewModel settings = await fakes.CreateAsync();

        await Run(settings.ConnectAiToolsCommand);

        Assert.AreEqual(1, fakes.Checks);
        Assert.AreEqual(
            checkFails ? UiStrings.SettingsHealthCheckFailed : UiStrings.FormatSettingsHealthAllGood(1),
            settings.HealthStatusText);
        Assert.AreEqual(checkFails ? AiToolsState.ConnectFailed : AiToolsState.AllConnected, settings.AiToolsState);
    }

    [TestMethod]
    [DataRow(15, 90)]
    [DataRow(120, 120)]
    public async Task ConnectingHasItsOwnMinimumTimeLimit(int chosen, int expected)
    {
        StubProcessRunner runner = new(new ProcessRunResult(1, string.Empty, string.Empty, false, false, "no program"));
        CortexDoctorClient client = new(runner);

        await Assert.ThrowsExactlyAsync<CortexCliContractException>(() =>
            client.RegisterAllClientsAsync(@"C:\Cortex\cortex.exe", TimeSpan.FromSeconds(chosen)));

        Assert.AreEqual(TimeSpan.FromSeconds(expected), runner.LastRequest!.Timeout);
    }

    [TestMethod]
    [DataRow("connected", 1)]
    [DataRow("failedRead", null)]
    [DataRow("unavailable", null)]
    public async Task TheStopQuestionUsesTheStateOfNow(string now, int? sessions)
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Daemon = DaemonStateKind.Running };
        SettingsViewModel settings = await fakes.CreateAsync();
        fakes.Sessions = 1;
        fakes.DaemonReadFails = now == "failedRead";
        fakes.Daemon = now == "unavailable" ? DaemonStateKind.Unavailable : DaemonStateKind.Running;

        await Run(settings.StopDaemonCommand);

        Assert.AreEqual(1, fakes.StopQuestions);
        Assert.AreEqual(sessions, fakes.AskedSessions);
        Assert.IsTrue(fakes.BusyInQuestion);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public async Task AServiceStoppedMeanwhileAsksNothing()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { Daemon = DaemonStateKind.Running };
        SettingsViewModel settings = await fakes.CreateAsync();
        fakes.Daemon = DaemonStateKind.Stopped;

        await Run(settings.StopDaemonCommand);

        Assert.AreEqual(0, fakes.StopQuestions);
        Assert.AreEqual(UiStrings.SettingsDaemonStopped, settings.StatusMessage);
        Assert.IsFalse(settings.IsBusy);
    }

    [TestMethod]
    public void AnUnknownStateIsNeverCalledIdle()
    {
        Assert.AreEqual(
            UiStrings.SettingsDaemonStopConfirmUnknown,
            ServerModeConfirmationService.DescribeStop(null, null, null));
        Assert.AreEqual(
            UiStrings.SettingsDaemonStopConfirmIdle,
            ServerModeConfirmationService.DescribeStop(0, 0, false));
    }

    [TestMethod]
    [DataRow(0, 3)]
    [DataRow(1, 1)]
    public async Task ShortRunsAllowThreeStartsOnlyWhenTheyEndWithSuccess(int exitCode, int starts)
    {
        ShortLivedService service = new(TimeSpan.FromSeconds(3), exitCode);

        for (int attempt = 0; attempt < 5; attempt++)
        {
            await service.EnsureAsync();
        }

        Assert.AreEqual(starts, service.Starts);
    }

    [TestMethod]
    public async Task LongRunsNeverCountAgainstTheStarts()
    {
        ShortLivedService service = new(AppConstants.DaemonMinimumLifetime, 0);

        for (int attempt = 0; attempt < 6; attempt++)
        {
            await service.EnsureAsync();
        }

        Assert.AreEqual(6, service.Starts);
    }

    [TestMethod]
    public async Task DamagedSettingsPutChoosingTheFolderForward()
    {
        using TemporaryDirectory temporary = new();
        Fakes fakes = new(temporary) { ConfigInvalid = true };

        SettingsViewModel settings = await fakes.CreateAsync();

        Assert.AreEqual(SettingsMainAction.ChooseFolder, settings.MainAction);
        Assert.IsFalse(settings.HasNoSavedFolder);
    }

    [TestMethod]
    public void EachModeOfTheSharedServiceTellsItsDescription()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
        {
            root = root.Parent;
        }

        Assert.IsNotNull(root);
        XDocument view = XDocument.Load(
            Path.Combine(root.FullName, "src", "CortexCompanion", "Views", "SettingsView.xaml"));

        string?[] help = [.. view.Descendants()
            .Where(element => element.Name.LocalName == "RadioButton")
            .Select(element => element.Attribute("AutomationProperties.HelpText")?.Value)];

        CollectionAssert.AreEqual(ModeDescriptions, help);
    }

    private static Task Run(ICommand command) => ((AsyncRelayCommand)command).ExecuteAsync(null);

    private static void Choose(SettingsViewModel settings, string mode) =>
        settings.SelectedServerMode = settings.ServerModeOptions.First(option => option.WireValue == mode);

    private static Task Change(SettingsViewModel settings, TemporaryDirectory temporary, string change)
    {
        switch (change)
        {
            case "folder":
                settings.KnowledgeBasePath =
                    Directory.CreateDirectory(Path.Combine(temporary.Path, "other")).FullName;
                return Run(settings.SaveKnowledgeBaseCommand);
            case "mode":
                Choose(settings, ServerModeNames.Shared);
                return Run(settings.ApplyServerModeCommand);
            case "mount":
                return ((AsyncRelayCommand<SectionRootItem>)settings.MountSectionElsewhereCommand)
                    .ExecuteAsync(settings.SectionRoots[0]);
            default:
                return ((AsyncRelayCommand<SectionRootItem>)settings.UseDefaultSectionLocationCommand)
                    .ExecuteAsync(settings.SectionRoots[0]);
        }
    }

    private static ClientRegistrationReport Registration(params ClientRegistrationItem[] others)
    {
        ClientRegistrationItem[] clients =
            [new("claude-desktop", "Claude Desktop", "OK", "updated", true), .. others];
        return new ClientRegistrationReport(
            1,
            clients.All(client => client.Successful),
            clients.Count(client => client.Status == "OK"),
            clients.Count(client => !client.Successful),
            clients.Count(client => client.Status == "SKIP"),
            clients);
    }

    private static ClientRegistrationItem Skipped(string id, string name) =>
        new(id, name, "SKIP", RefusalMessage, true);

    private static ClientRegistrationItem Failed(string id, string name) =>
        new(id, name, "FAIL", "the program refused", false);

    private sealed class ShortLivedService
    {
        private readonly SearchServiceStarter _starter = new();
        private readonly SearchServiceTarget _target = new(
            @"C:\Cortex\cortex.exe",
            new AbsentDaemon(),
            () => new CortexStatusSnapshot(CortexIndexState.Current)
            {
                IndexPresent = true,
                ServiceConfiguration = "fixture",
            },
            false);

        public ShortLivedService(TimeSpan lifetime, int exitCode)
        {
            _starter.ProcessStarter = _ =>
            {
                Starts++;
                return new Process();
            };
            _starter.Lifetime = _ => lifetime;
            _starter.ExitCode = _ => exitCode;
        }

        public int Starts { get; private set; }

        public Task EnsureAsync() => _starter.EnsureStartedAsync(
            _target,
            new ServerConfigValues(ServerModeNames.Shared, 900),
            SearchServiceTrigger.PageShown);
    }

    private sealed class AbsentDaemon : ICortexDaemonClient
    {
        public Task<SearchResponse?> TrySearchAsync(string query, string section, string sourceKind, TimeSpan timeout,
            CancellationToken cancellationToken = default) => Task.FromResult<SearchResponse?>(null);

        public Task<SearchResponse?> TrySearchAsync(string query, string section, string sourceKind, string retrievalMode,
            TimeSpan timeout, CancellationToken cancellationToken = default) => Task.FromResult<SearchResponse?>(null);

        public Task<DaemonStatusSnapshot?> TryGetStatusAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult<DaemonStatusSnapshot?>(null);
    }

    /// <summary>Every dependency of Settings, on fakes that start no process.</summary>
    private sealed class Fakes(TemporaryDirectory temporary) :
        ICortexConfigClient,
        ISectionRootsClient,
        IServerConfigClient,
        ICortexDaemonControlClient,
        ICortexDoctorClient,
        ITeamProfileClient,
        IFileDialogService,
        IServerModeConfirmationService,
        ISectionRootConfirmationService,
        ITeamProfileConfirmationService,
        IClipboardService,
        IConfluenceCredentialTargetProvider,
        IConfluenceCredentialStore
    {
        private SettingsViewModel? _settings;

        public string Cli { get; } = temporary.CreateFakeCli();

        public string SettingsPath { get; } = Path.Combine(temporary.Path, "settings.json");

        public RuntimeFake Coordinator { get; private set; } = null!;

        public Func<string?, bool> IsRefused { get; set; } = _ => false;

        public Action? OnApply { get; set; }

        public TaskCompletionSource? ReadGate { get; set; }

        public TaskCompletionSource ReadHeld { get; } = new();

        public bool ConfigReadFails { get; set; }

        public bool ConfigInvalid { get; init; }

        public bool ServerReadFails { get; set; }

        public string Mode { get; set; } = ServerModeNames.PerClient;

        public CortexConfigMutationStatus ModeStatus { get; init; } = CortexConfigMutationStatus.Succeeded;

        public TaskCompletionSource? ModeWrite { get; set; }

        public Action? OnSetMode { get; set; }

        public Action? OnWrite { get; set; }

        public int Writes { get; private set; }

        public string? SavedFolder { get; private set; }

        public string? RequestedMode { get; private set; }

        public string? NamedMode { get; private set; }

        public bool Accepts { get; init; } = true;

        public bool PicksFolder { get; init; } = true;

        public Action? OnFolderWindow { get; set; }

        public bool BusyInQuestion { get; private set; }

        public DaemonStateKind Daemon { get; set; } = DaemonStateKind.Stopped;

        public bool DaemonReadFails { get; set; }

        public int Sessions { get; set; }

        public int StopQuestions { get; private set; }

        public int? AskedSessions { get; private set; }

        public ClientRegistrationReport? Registration { get; set; } = SettingsChangesTests.Registration();

        public bool ConnectionRunsOut { get; init; }

        public bool DoctorFails { get; set; }

        public int Checks { get; private set; }

        public HashSet<string> Broken { get; } = [];

        public string? Copied { get; private set; }

        public int ProfileApplied { get; private set; }

        public async Task<SettingsViewModel> CreateAsync()
        {
            SettingsStore store = new(SettingsPath);
            AppSettings saved = new(Cli);
            await store.SaveAsync(saved);
            StubProcessRunner runner = new(ProcessRunResult.Completed(0, "2026.0808.00", string.Empty));
            CompanionRuntime pending = new CompanionRuntimeFactory(
                new AppPaths(temporary.Path),
                new CliHandshakeService(new CliVersionPolicy(), runner),
                runner,
                this).CreatePending();
            Coordinator = new RuntimeFake(pending, this);
            SettingsViewModel settings = new(
                store,
                new CliPathDiscovery(temporary.Path, temporary.Path),
                Coordinator,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this,
                this);
            settings.ProfilePinsDirectory = Path.Combine(temporary.Path, "pins");
            settings.TeamProfileAppliedAsync += _ =>
            {
                ProfileApplied++;
                return Task.CompletedTask;
            };
            _settings = settings;
            await settings.InitializeAsync(new SettingsLoadResult(saved, SettingsLoadState.Loaded));
            return settings;
        }

        public TaskCompletionSource HoldReads() => ReadGate = new TaskCompletionSource();

        public async Task<CortexConfigSnapshot> GetAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (ReadGate is { Task.IsCompleted: false } gate)
            {
                ReadHeld.TrySetResult();
                await gate.Task;
            }

            if (ConfigReadFails)
            {
                throw new CortexCliContractException("Cortex config could not be read.");
            }

            return ConfigInvalid
                ? new CortexConfigSnapshot(true, Hash, false, null, null)
                : new CortexConfigSnapshot(true, Hash, true, temporary.Path, null);
        }

        public Task<CortexConfigMutationResult> SetKnowledgeBasePathAsync(
            string cliPath, string knowledgeBasePath, string? expectedContentHash, bool expectAbsent, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Written();
            SavedFolder = knowledgeBasePath;
            return Task.FromResult(new CortexConfigMutationResult(
                CortexConfigMutationStatus.Succeeded, true, Hash, true, false, null));
        }

        public Task<SectionRootsSnapshot> GetSectionRootsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SectionRootsSnapshot(
                true, Hash, true, temporary.Path, false, [new SectionRoot("operations", temporary.Path, true, true)], null));

        public Task<SectionRootMutationResult> SetSectionRootAsync(
            string cliPath, string section, string root, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            SectionWritten(root);

        public Task<SectionRootMutationResult> ClearSectionRootAsync(
            string cliPath, string section, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            SectionWritten(null);

        public Task<ServerConfigSnapshot> GetServerConfigAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            ServerReadFails
                ? Task.FromException<ServerConfigSnapshot>(new CortexCliContractException("Unreadable."))
                : Task.FromResult(new ServerConfigSnapshot(true, Hash, true, new ServerConfigValues(Mode, 300), null));

        public async Task<ServerModeMutationResult> SetServerModeAsync(
            string cliPath, string mode, string expectedContentHash, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Written();
            RequestedMode = mode;
            if (ModeWrite is not null)
            {
                await ModeWrite.Task;
            }

            OnSetMode?.Invoke();
            if (ModeStatus == CortexConfigMutationStatus.Succeeded)
            {
                Mode = mode;
            }

            return new ServerModeMutationResult(
                ModeStatus, true, Hash, false, new ServerConfigValues(Mode, 300), null);
        }

        public Task<DaemonStatusReport> GetDaemonStatusAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            DaemonReadFails
                ? Task.FromException<DaemonStatusReport>(new CortexCliContractException("Unreadable."))
                : Task.FromResult(new DaemonStatusReport(
                    Daemon, "fixture", null, "pipe", ServerModeNames.Shared, 1, null, null, null, null,
                    Daemon == DaemonStateKind.Running ? Sessions : null, 0, false, false, 300));

        public Task<DaemonStopResult> StopDaemonAsync(string cliPath, bool wait, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DaemonStopResult(DaemonStopOutcomeKind.Stopped, "stopped", null, wait, "pipe"));

        public Task<DoctorReport> RunDoctorAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Checks++;
            if (DoctorFails)
            {
                throw new CortexCliContractException("Cortex doctor exceeded the configured timeout.", true, true);
            }

            List<DoctorCheck> checks = [];
            foreach (string id in new[] { "claude-desktop", "claude-code", "vscode", "codex" })
            {
                bool broken = Broken.Contains(id);
                if (!broken && id != "claude-desktop")
                {
                    continue;
                }

                checks.Add(new DoctorCheck($"client.{id}.binary", "OK", "present"));
                checks.Add(new DoctorCheck($"client.{id}.entry", broken ? "FAIL" : "OK", "fixture"));
                checks.Add(new DoctorCheck($"client.{id}.paths", broken ? "SKIP" : "OK", "fixture"));
            }

            Dictionary<string, int> counts = new(StringComparer.Ordinal) { ["OK"] = 3, ["WARN"] = 0 };
            return Task.FromResult(new DoctorReport(
                1,
                "2026.1202.1",
                true,
                "2026-12-03T12:00:00+00:00",
                new DoctorSummary(counts, Broken.Count, Broken.Count == 0 ? 0 : 1),
                [new DoctorSection("clients", "Client layers", checks)]));
        }

        public Task<ClientRegistrationReport> RegisterAllClientsAsync(string cliPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            ConnectionRunsOut
                ? throw new CortexCliContractException("Cortex register exceeded the configured timeout.", true, true)
                : Registration is null
                    ? throw new CortexCliContractException("Cortex register could not be started.")
                    : Task.FromResult(Registration);

        public Task<TeamProfileValidationResult> ValidateAsync(
            string cliPath, string profilePath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            Task.FromResult(new TeamProfileValidationResult(true, profilePath, "team", 0, 0, []));

        public Task<TeamProfileExportResult> ExportAsync(
            string cliPath, string outputPath, TimeSpan timeout, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TeamProfileApplyResult> ApplyAsync(
            string cliPath, string profilePath, bool dryRun, bool replaceSpaces, bool allowConnectionChange, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            if (!dryRun)
            {
                Written();
            }

            return Task.FromResult(Applied(dryRun, profilePath));
        }

        public string? SelectCliExecutable(string? currentPath) => null;

        public string? SelectKnowledgeBaseDirectory(string? currentPath) => null;

        public string? SelectSectionRootDirectory(string section, string? currentPath)
        {
            OnFolderWindow?.Invoke();
            return PicksFolder ? temporary.Path : null;
        }

        public string? SelectConfluenceConverterExecutable(string? currentPath) => null;

        public string? SelectProfileToImport()
        {
            string profile = Path.Combine(temporary.Path, "team.toml");
            File.WriteAllText(profile, "fixture");
            return profile;
        }

        public string? SelectProfileExportPath() => null;

        public bool ConfirmModeChange(string targetModeLabel, bool daemonRunning)
        {
            NamedMode = targetModeLabel;
            BusyInQuestion = _settings!.IsBusy;
            return Accepts;
        }

        public bool ConfirmStopDaemon(int? sessions, int? inFlight, bool? syncRunning)
        {
            StopQuestions++;
            AskedSessions = sessions;
            BusyInQuestion = _settings!.IsBusy;
            return Accepts;
        }

        public bool ConfirmMount(string section, string root) => Accepts;

        public bool ConfirmUseDefault(string section, string defaultRoot) => Accepts;

        public bool ConfirmApply(TeamProfileApplyResult preview, bool replaceExistingSpaces) => Accepts;

        public void SetText(string text) => Copied = text;

        public Task<string?> GetTargetAsync(string cliPath, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task StoreAsync(string targetName, SecureString personalAccessToken, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        private static TeamProfileApplyResult Applied(bool dryRun, string profilePath) =>
            new(dryRun, profilePath, "team", true, true, 1, 0, 0, false, true, []);

        private void Written()
        {
            Writes++;
            OnWrite?.Invoke();
        }

        private Task<SectionRootMutationResult> SectionWritten(string? root)
        {
            Written();
            return Task.FromResult(new SectionRootMutationResult(
                CortexConfigMutationStatus.Succeeded, true, root, Hash, false, null));
        }
    }

    private sealed class RuntimeFake(CompanionRuntime pending, Fakes fakes) : ICompanionRuntimeCoordinator
    {
        public event EventHandler<CompanionRuntimeChangedEventArgs>? RuntimeChanged;

        private readonly CompanionRuntime _pending = pending;

        public CompanionRuntime Current { get; private set; } = pending;

        public Task<CompanionRuntime> ApplyAsync(AppSettings settings, CancellationToken cancellationToken = default)
        {
            fakes.OnApply?.Invoke();
            Current = fakes.IsRefused(settings.CliPath)
                ? _pending
                : _pending with
                {
                    Handshake = new CliHandshakeResult(CliHandshakeStatus.Compatible, new CliVersion(2026, 8, 8, 0)),
                    CliPath = settings.CliPath,
                };
            RuntimeChanged?.Invoke(this, new CompanionRuntimeChangedEventArgs(Current));
            return Task.FromResult(Current);
        }
    }
}
