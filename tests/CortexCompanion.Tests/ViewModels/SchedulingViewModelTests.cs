// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Security.Cryptography;
using System.Xml.Linq;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;
using CortexCompanion.ViewModels;

namespace CortexCompanion.Tests.ViewModels;

[TestClass]
public sealed class SchedulingViewModelTests
{
    [TestMethod]
    public async Task RefreshPreservesUnsavedTimeAndPreset()
    {
        using TemporaryDirectory temporary = new();
        SchedulingViewModel viewModel = CreateViewModel(temporary, new StubTaskScheduler(ActiveSnapshot(0)));
        await viewModel.InitializeAsync(false, CancellationToken.None);
        viewModel.StartTimeText = "17:45";
        viewModel.SelectedPreset = viewModel.Presets.Single(option => option.Value == SchedulingPreset.Hourly);
        await ((CortexCompanion.Commands.AsyncRelayCommand)viewModel.RefreshCommand).ExecuteAsync(null);
        Assert.AreEqual("17:45", viewModel.StartTimeText);
        Assert.AreEqual(SchedulingPreset.Hourly, viewModel.SelectedPreset.Value);
        Assert.AreEqual(string.Empty, viewModel.NotConfiguredMessage);
    }

    [TestMethod]
    public async Task ReadOnlyModeKeepsStateVisibleAndOnlyLetsTheTaskBeTurnedOff()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 3));
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);

        await viewModel.InitializeAsync(isReadOnly: true, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingStateActive, viewModel.StateText);
        Assert.AreEqual(UiStrings.SchedulingResultNothingToDo, viewModel.LastResultText);
        Assert.IsFalse(viewModel.CanCreateOrUpdate);
        Assert.IsTrue(viewModel.CanDelete);
        Assert.HasCount(1, scheduler.ReadContracts);
    }

    [TestMethod]
    public async Task MissingConfigurationStillReadsStateAndOnlyLetsTheTaskBeTurnedOff()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 0)) { UseNullContract = true };
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler, contract: null);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingStateActive, viewModel.StateText);
        Assert.IsFalse(viewModel.IsConfigured);
        Assert.AreEqual(UiStrings.SchedulingNotConfigured, viewModel.NotConfiguredMessage);
        Assert.IsFalse(viewModel.CanCreateOrUpdate);
        Assert.IsTrue(viewModel.CanDelete);
        Assert.IsNull(scheduler.ReadContracts[0]);
    }

    [TestMethod]
    public async Task BroadEnvironmentBlockShowsNamesAndRemediationButNeverValues()
    {
        using TemporaryDirectory temporary = new();
        string[] blockedNames = ["CORTEX_CONFLUENCE_SECRET_FUTURE", "CORTEX_INGESTION_DATA_ROOT"];
        StubTaskScheduler scheduler = new(ScheduledTaskSnapshot.Absent);
        SchedulingViewModel viewModel = CreateViewModel(
            temporary,
            scheduler,
            blockedNames: blockedNames);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.IsTrue(viewModel.HasEnvironmentBlock);
        Assert.IsFalse(viewModel.CanCreateOrUpdate);
        Assert.IsFalse(viewModel.CanDelete);
        StringAssert.Contains(viewModel.EnvironmentBlockMessage, blockedNames[0]);
        StringAssert.Contains(viewModel.EnvironmentBlockMessage, blockedNames[1]);
        StringAssert.Contains(viewModel.EnvironmentBlockMessage, "INGESTION.toml");
        Assert.IsFalse(viewModel.EnvironmentBlockMessage.Contains("secret-value", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task EnvironmentBlockStillAllowsDeletionOfAnOwnedTask()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 0));
        SchedulingViewModel viewModel = CreateViewModel(
            temporary,
            scheduler,
            blockedNames: ["CORTEX_INGESTION_DATA_ROOT"]);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.IsFalse(viewModel.CanCreateOrUpdate);
        Assert.IsTrue(viewModel.CanDelete);
    }

    [TestMethod]
    public async Task ForeignCollisionRefusesUpdateAndDeleteWithoutCallingMutationBoundary()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(CollisionSnapshot());
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.CreateOrUpdateCommand.Execute(null);
        viewModel.DeleteCommand.Execute(null);
        await Task.Delay(50);

        Assert.AreEqual(UiStrings.SchedulingStateCollision, viewModel.StateText);
        Assert.IsFalse(viewModel.CreateOrUpdateCommand.CanExecute(null));
        Assert.IsFalse(viewModel.DeleteCommand.CanExecute(null));
        Assert.AreEqual(0, scheduler.CreateOrUpdateCallCount);
        Assert.AreEqual(0, scheduler.DeleteCallCount);
    }

    [TestMethod]
    public async Task OwnedDivergentTaskRemainsReconfigurableAndDeletable()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(
            lastResult: 0,
            displayState: ScheduledTaskDisplayState.NeedsReconfiguration));
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingStateNeedsReconfiguration, viewModel.StateText);
        Assert.IsTrue(viewModel.CanCreateOrUpdate);
        Assert.IsTrue(viewModel.CanDelete);
    }

    [TestMethod]
    public async Task OwnershipLostBetweenDisplayAndMutationFailsClosed()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 0))
        {
            CreateOrUpdateException = new TaskSchedulerCollisionException(),
            DeleteException = new TaskSchedulerCollisionException(),
        };
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.CreateOrUpdateCommand.Execute(null);
        await WaitUntilAsync(() => scheduler.CreateOrUpdateAttemptCount == 1);
        viewModel.DeleteCommand.Execute(null);
        await WaitUntilAsync(() => scheduler.DeleteAttemptCount == 1);

        Assert.AreEqual(0, scheduler.CreateOrUpdateCallCount);
        Assert.AreEqual(0, scheduler.DeleteCallCount);
        Assert.AreEqual(UiStrings.SchedulingStateCollision, viewModel.OperationMessage);
        Assert.IsTrue(viewModel.IsOperationMessageError);
    }

    [TestMethod]
    public async Task CreateUsesOneRegistrationAndNeverWritesEitherToml()
    {
        using TemporaryDirectory temporary = new();
        ScheduledTaskContract contract = CreateContract(temporary);
        File.WriteAllText(contract.IngestionConfigPath, "schema_version = 1");
        File.WriteAllText(contract.ConfluenceConfigPath, "schema_version = 1");
        byte[] ingestionBefore = SHA256.HashData(File.ReadAllBytes(contract.IngestionConfigPath));
        byte[] confluenceBefore = SHA256.HashData(File.ReadAllBytes(contract.ConfluenceConfigPath));
        StubTaskScheduler scheduler = new(ScheduledTaskSnapshot.Absent)
        {
            SnapshotAfterMutation = ActiveSnapshot(lastResult: 0),
        };
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler, contract);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.CreateOrUpdateCommand.Execute(null);
        await WaitUntilAsync(() => scheduler.CreateOrUpdateCallCount == 1 && !viewModel.IsBusy);

        Assert.IsNotNull(scheduler.LastRegistration);
        Assert.AreEqual(contract.IngestionConfigPath, scheduler.LastRegistration.Contract.IngestionConfigPath);
        CollectionAssert.AreEqual(ingestionBefore, SHA256.HashData(File.ReadAllBytes(contract.IngestionConfigPath)));
        CollectionAssert.AreEqual(confluenceBefore, SHA256.HashData(File.ReadAllBytes(contract.ConfluenceConfigPath)));
        Assert.AreEqual(UiStrings.SchedulingSaved, viewModel.OperationMessage);
        Assert.IsFalse(viewModel.IsOperationMessageError);
    }

    [TestMethod]
    public async Task RunningStateUsesWorkerTimestampFallbackAndNeverInventsOne()
    {
        using TemporaryDirectory temporary = new();
        ScheduledRunPersistence persistence = new(Path.Combine(temporary.Path, "scheduled-runs"));
        ScheduledRunHandle run = await persistence.CreateAsync();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 0) with
        {
            IsRunning = true,
            LastRunTime = null,
        });
        SchedulingViewModel withFallback = CreateViewModel(
            temporary,
            scheduler,
            persistence: persistence);

        await withFallback.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingStateActive, withFallback.StateText);
        StringAssert.Contains(withFallback.ExecutionText, "environ");
        StringAssert.Contains(
            withFallback.ExecutionText,
            run.StartedAt.ToLocalTime().Year.ToString(CultureInfo.InvariantCulture));

        using TemporaryDirectory emptyTemporary = new();
        SchedulingViewModel withoutFallback = CreateViewModel(
            emptyTemporary,
            scheduler,
            persistence: new ScheduledRunPersistence(Path.Combine(emptyTemporary.Path, "scheduled-runs")));
        await withoutFallback.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(UiStrings.SchedulingStateActive, withoutFallback.StateText);
        Assert.AreEqual(UiStrings.SchedulingRunning, withoutFallback.ExecutionText);
    }

    [TestMethod]
    public async Task NeverRunSentinelSuppressesTheSentinelDate()
    {
        using TemporaryDirectory temporary = new();
        ScheduledTaskSnapshot neverRun = ActiveSnapshot(lastResult: 0x00041303) with
        {
            LastRunTime = null,
        };
        SchedulingViewModel viewModel = CreateViewModel(temporary, new StubTaskScheduler(neverRun));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingNeverRun, viewModel.LastRunText);
        Assert.AreEqual(UiStrings.SchedulingNeverRun, viewModel.LastResultText);
    }

    [TestMethod]
    public async Task AbsentAndDisabledStatesRemainHonest()
    {
        using TemporaryDirectory absentTemporary = new();
        SchedulingViewModel absent = CreateViewModel(
            absentTemporary,
            new StubTaskScheduler(ScheduledTaskSnapshot.Absent));
        await absent.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(UiStrings.SchedulingStateAbsent, absent.StateText);

        using TemporaryDirectory disabledTemporary = new();
        ScheduledTaskSnapshot disabledSnapshot = ActiveSnapshot(lastResult: 0) with
        {
            DisplayState = ScheduledTaskDisplayState.Disabled,
            IsEnabled = false,
        };
        SchedulingViewModel disabled = CreateViewModel(
            disabledTemporary,
            new StubTaskScheduler(disabledSnapshot));
        await disabled.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(UiStrings.SchedulingStateDisabled, disabled.StateText);
        StringAssert.Contains(disabled.NextRunText, "désactivée");
    }

    [TestMethod]
    public async Task ReadFailureDisablesMutationsAndShowsTheMappedError()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ScheduledTaskSnapshot.Absent)
        {
            ReadException = new TaskSchedulerServiceException(
                "read",
                new TestSchedulerException(unchecked((int)0x80041315))),
        };
        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(UiStrings.SchedulingStateReadError, viewModel.StateText);
        StringAssert.Contains(viewModel.OperationMessage, "arrêté");
        Assert.IsFalse(viewModel.CanCreateOrUpdate);
        Assert.IsFalse(viewModel.CanDelete);
    }

    [TestMethod]
    public async Task ConfirmedDeletionCallsTheExactBoundaryOnceAndRefreshesToAbsent()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ActiveSnapshot(lastResult: 0));
        StubConfirmation confirmation = new() { Result = true };
        SchedulingViewModel viewModel = CreateViewModel(
            temporary,
            scheduler,
            confirmation: confirmation);
        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        viewModel.DeleteCommand.Execute(null);
        await WaitUntilAsync(() => scheduler.DeleteCallCount == 1 && !viewModel.IsBusy);

        Assert.AreEqual(1, confirmation.CallCount);
        Assert.AreEqual(UiStrings.SchedulingStateAbsent, viewModel.StateText);
        Assert.IsFalse(viewModel.CanDelete);
    }

    [TestMethod]
    [DataRow(unchecked((int)0x80070005), "Accès refusé")]
    [DataRow(unchecked((int)0x80070002), "n'existe plus")]
    [DataRow(unchecked((int)0x80041315), "arrêté")]
    [DataRow(unchecked((int)0x80041320), "connecté")]
    [DataRow(unchecked((int)0x80041322), "indisponible")]
    public void HResultMappingProducesActionableFrenchMessages(int hResult, string expectedText)
    {
        TestSchedulerException exception = new(hResult);

        string result = TaskSchedulerErrorFormatter.Format(exception);

        StringAssert.Contains(result, expectedText);
    }

    [TestMethod]
    [DataRow("fr", "absent", StatusSeverity.Info, "La mise à jour automatique est désactivée", "Activer la mise à jour automatique", false)]
    [DataRow("en", "absent", StatusSeverity.Info, "Automatic update is off", "Turn on automatic update", false)]
    [DataRow("fr", "disabled", StatusSeverity.Info, "La mise à jour automatique est désactivée", "Activer la mise à jour automatique", true)]
    [DataRow("en", "disabled", StatusSeverity.Info, "Automatic update is off", "Turn on automatic update", true)]
    [DataRow("fr", "on", StatusSeverity.Success, "La mise à jour automatique est activée", "Enregistrer la planification", true)]
    [DataRow("en", "on", StatusSeverity.Success, "Automatic update is on", "Save the schedule", true)]
    [DataRow("fr", "skipped", StatusSeverity.Success, "La mise à jour automatique est activée", "Enregistrer la planification", true)]
    [DataRow("fr", "failed", StatusSeverity.Warning, "La mise à jour automatique est activée", "Enregistrer la planification", true)]
    [DataRow("en", "failed", StatusSeverity.Warning, "Automatic update is on", "Save the schedule", true)]
    [DataRow("fr", "outdated", StatusSeverity.Warning, "La mise à jour automatique est activée", "Enregistrer la planification", true)]
    [DataRow("en", "outdated", StatusSeverity.Warning, "Automatic update is on", "Save the schedule", true)]
    [DataRow("fr", "foreign", StatusSeverity.Warning, "Collision", "Activer la mise à jour automatique", false)]
    public async Task TheBannerSaysWhetherTheUpdateIsOnAndWorks(
        string language,
        string state,
        StatusSeverity severity,
        string title,
        string primaryAction,
        bool canBeTurnedOff)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        try
        {
            using TemporaryDirectory temporary = new();
            SchedulingViewModel viewModel = CreateViewModel(temporary, new StubTaskScheduler(Snapshot(state)));

            await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

            Assert.AreEqual(severity, viewModel.BannerSeverity);
            StringAssert.StartsWith(viewModel.BannerTitle, title);
            Assert.AreEqual(primaryAction, viewModel.PrimaryActionText);
            Assert.AreEqual(canBeTurnedOff, viewModel.HasOwnedTask);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    [DataRow("fr", "Prochaine mise à jour : ", "Dernière : ", "Documents mis à jour", "Enregistrez à nouveau")]
    [DataRow("en", "Next update: ", "Last one: ", "Documents updated", "Save the schedule again")]
    public async Task TheBannerDetailsTheNextAndTheLastUpdate(
        string language,
        string next,
        string last,
        string result,
        string saveAgain)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        try
        {
            using TemporaryDirectory temporary = new();
            SchedulingViewModel on = CreateViewModel(temporary, new StubTaskScheduler(Snapshot("on")));
            await on.InitializeAsync(isReadOnly: false, CancellationToken.None);
            string[] lines = on.BannerDetail.Split(Environment.NewLine);
            Assert.HasCount(2, lines);
            Assert.AreEqual(next + on.NextRunText, lines[0]);
            Assert.AreEqual($"{last}{on.LastRunText} - {result}", lines[1]);

            SchedulingViewModel outdated = CreateViewModel(temporary, new StubTaskScheduler(Snapshot("outdated")));
            await outdated.InitializeAsync(isReadOnly: false, CancellationToken.None);
            StringAssert.StartsWith(outdated.BannerDetail, saveAgain);

            SchedulingViewModel off = CreateViewModel(temporary, new StubTaskScheduler(ScheduledTaskSnapshot.Absent));
            await off.InitializeAsync(isReadOnly: false, CancellationToken.None);
            Assert.AreEqual(string.Empty, off.BannerDetail);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ARunningTaskIsNeverShownAsFailed(bool reportedRunning)
    {
        using TemporaryDirectory temporary = new();
        SchedulingViewModel viewModel = CreateViewModel(
            temporary,
            new StubTaskScheduler(ActiveSnapshot(lastResult: 0x00041301) with { IsRunning = reportedRunning }));

        await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

        Assert.AreEqual(StatusSeverity.Success, viewModel.BannerSeverity);
        Assert.AreEqual(UiStrings.SchedulingRunning, viewModel.LastResultText);
        if (reportedRunning)
        {
            StringAssert.Contains(viewModel.BannerDetail, viewModel.ExecutionText);
        }
    }

    [TestMethod]
    public async Task ReadOnlyAndMissingCortexKeepTheAnswerVisible()
    {
        using TemporaryDirectory temporary = new();
        SchedulingViewModel readOnly = CreateViewModel(temporary, new StubTaskScheduler(Snapshot("on")));
        await readOnly.InitializeAsync(isReadOnly: true, CancellationToken.None);
        Assert.AreEqual(StatusSeverity.Success, readOnly.BannerSeverity);
        Assert.IsFalse(readOnly.CreateOrUpdateCommand.CanExecute(null));
        Assert.IsTrue(readOnly.DeleteCommand.CanExecute(null));

        SchedulingViewModel noCortex = CreateViewModel(
            temporary,
            new StubTaskScheduler(Snapshot("on")) { UseNullContract = true });
        await noCortex.InitializeAsync(isReadOnly: false, CancellationToken.None);
        Assert.AreEqual(StatusSeverity.Success, noCortex.BannerSeverity);
        Assert.IsFalse(noCortex.CreateOrUpdateCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task TheScheduleCanBeTurnedOffWithoutCortexButNeverForAnotherOwner()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler owned = new(ActiveSnapshot(0)) { UseNullContract = true };
        SchedulingViewModel viewModel = CreateViewModel(temporary, owned);
        await viewModel.InitializeAsync(isReadOnly: true, CancellationToken.None);

        Assert.IsTrue(viewModel.DeleteCommand.CanExecute(null));
        viewModel.DeleteCommand.Execute(null);
        await WaitUntilAsync(() => owned.DeleteCallCount == 1 && !viewModel.IsBusy);

        StubTaskScheduler foreign = new(CollisionSnapshot()) { UseNullContract = true };
        SchedulingViewModel refused = CreateViewModel(temporary, foreign);
        await refused.InitializeAsync(isReadOnly: true, CancellationToken.None);

        Assert.IsFalse(refused.CanDelete);
        Assert.IsFalse(refused.DeleteCommand.CanExecute(null));
    }

    [TestMethod]
    [DataRow("fr", 0, 0, null, null, 0, true, "Dernière exécution le {0}.")]
    [DataRow("en", 0, 3, null, null, 1, true, "Last run on {0}.")]
    [DataRow("fr", 0, 1, null, null, 1, false, null)]
    [DataRow("fr", 0, 0, null, "index-run", 0, false, null)]
    [DataRow("fr", 0, 3, "IndexLocked", null, 3, false, null)]
    [DataRow("fr", -60, 0, null, null, 1, false, null)]
    [DataRow("fr", 0, null, null, null, 1, false, null)]
    public async Task AResultOfThePreviousVersionIsShownAsADateOnly(
        string language,
        int recordOffsetMinutes,
        int? recordExit,
        string? failureKind,
        string? indexRunId,
        int taskResult,
        bool dateOnly,
        string? sentence)
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(language);
        try
        {
            using TemporaryDirectory temporary = new();
            ScheduledRunPersistence persistence = new(Path.Combine(temporary.Path, "scheduled-runs"));
            ScheduledRunHandle run = await persistence.CreateAsync();
            if (indexRunId is not null)
            {
                await persistence.RecordIndexRunAsync(run, indexRunId);
            }

            if (recordExit is int exit)
            {
                await persistence.CompleteAsync(run, new ScheduledWorkerResult(exit, DateTimeOffset.UtcNow, failureKind));
            }

            StubTaskScheduler scheduler = new(ActiveSnapshot(taskResult) with
            {
                LastRunTime = run.StartedAt.AddMinutes(recordOffsetMinutes),
            });
            SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler, persistence: persistence);

            await viewModel.InitializeAsync(isReadOnly: false, CancellationToken.None);

            string last = viewModel.BannerDetail.Split(Environment.NewLine)[^1];
            if (dateOnly)
            {
                Assert.AreEqual(string.Format(CultureInfo.CurrentCulture, sentence!, viewModel.LastRunText), last);
                Assert.AreEqual(StatusSeverity.Info, viewModel.BannerSeverity);
                Assert.AreEqual(UiStrings.ValueUnknown, viewModel.LastResultText);
            }
            else
            {
                Assert.AreEqual(UiStrings.FormatSchedulingLast(viewModel.LastRunText, viewModel.LastResultText), last);
                Assert.AreNotEqual(UiStrings.ValueUnknown, viewModel.LastResultText);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [TestMethod]
    public void TheTurnOffButtonIsNotHiddenWithTheCortexSettings()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "CortexCompanion.sln")))
        {
            root = root.Parent;
        }

        XDocument view = XDocument.Load(Path.Combine(
            root!.FullName, "src", "CortexCompanion", "Views", "SchedulingView.xaml"));
        XElement button = view.Descendants().Single(element =>
            element.Attributes().Any(attribute => attribute.Value == "TurnOffScheduleButton"));

        Assert.IsFalse(button.Ancestors().Any(element =>
            element.Attribute("Visibility")?.Value.Contains("IsConfigured", StringComparison.Ordinal) == true));
    }

    [TestMethod]
    public void TheDefaultStartTimeIsAroundNoon()
    {
        using TemporaryDirectory temporary = new();
        StubTaskScheduler scheduler = new(ScheduledTaskSnapshot.Absent);

        SchedulingViewModel viewModel = CreateViewModel(temporary, scheduler);

        Assert.AreEqual("12:30", viewModel.StartTimeText);
        Assert.AreEqual(0, scheduler.CreateOrUpdateAttemptCount);
    }

    [TestMethod]
    public void TheTaskContractNeedsNoConfluenceFile()
    {
        using TemporaryDirectory temporary = new();
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, AppConstants.MinSupportedCliVersion, string.Empty));
        CompanionRuntimeFactory factory = new(
            new AppPaths(temporary.Path),
            new CliHandshakeService(new CliVersionPolicy(), runner),
            runner,
            new FileDialogService());

        ScheduledTaskContract? contract = factory.BuildScheduledTaskContract(
            CliPathValidator.Validate(temporary.CreateFakeCli()),
            new ConfluenceConfigPathResolution(Path.Combine(temporary.Path, "never-written.toml"), default, "test"),
            IngestionPathResolver.Resolve(null));

        Assert.IsNotNull(contract);
    }

    [TestMethod]
    [DataRow(2, null, false, ScheduledRunFailure.NotStarted)]
    [DataRow(1, null, false, ScheduledRunFailure.DocumentsFailed)]
    [DataRow(2, null, true, ScheduledRunFailure.DocumentsFailed)]
    [DataRow(1, "SyncExit6", true, ScheduledRunFailure.DownloadFailed)]
    [DataRow(1, "Win32Exception", true, ScheduledRunFailure.DownloadFailed)]
    [DataRow(1, "ProcessStartReturnedFalse", true, ScheduledRunFailure.DownloadFailed)]
    [DataRow(1, "OutputPersistenceFailed", true, ScheduledRunFailure.DownloadFailed)]
    [DataRow(1, "IndexExit1", true, ScheduledRunFailure.DocumentsFailed)]
    [DataRow(1, "CliMissing", true, ScheduledRunFailure.DocumentsFailed)]
    [DataRow(1, "IOException", true, ScheduledRunFailure.DocumentsFailed)]
    [DataRow(0, null, false, ScheduledRunFailure.None)]
    public async Task TheFailureOfTheLastRunIsToldFromItsRecord(
        int result, string? kind, bool started, ScheduledRunFailure expected)
    {
        using TemporaryDirectory temporary = new();
        ScheduledRunPersistence persistence = new(Path.Combine(temporary.Path, "scheduled-runs"));
        if (started)
        {
            ScheduledRunHandle handle = await persistence.CreateAsync();
            if (kind is not null)
            {
                await persistence.CompleteAsync(handle, new ScheduledWorkerResult(result, DateTimeOffset.UtcNow, kind));
            }
        }

        SchedulingViewModel viewModel = CreateViewModel(temporary,
            new StubTaskScheduler(ActiveSnapshot(result) with { LastRunTime = DateTimeOffset.UtcNow }),
            persistence: persistence);
        await viewModel.InitializeAsync(false, CancellationToken.None);

        Assert.AreEqual(expected, viewModel.LastRunFailure);
    }

    private static ScheduledTaskSnapshot Snapshot(string state) => state switch
    {
        "absent" => ScheduledTaskSnapshot.Absent,
        "disabled" => ActiveSnapshot(1, ScheduledTaskDisplayState.Disabled) with { IsEnabled = false },
        "failed" => ActiveSnapshot(1),
        "skipped" => ActiveSnapshot(3),
        "outdated" => ActiveSnapshot(0, ScheduledTaskDisplayState.NeedsReconfiguration),
        "foreign" => CollisionSnapshot(),
        _ => ActiveSnapshot(0),
    };

    private static SchedulingViewModel CreateViewModel(
        TemporaryDirectory temporary,
        StubTaskScheduler scheduler,
        ScheduledTaskContract? contract = null,
        IReadOnlyList<string>? blockedNames = null,
        ScheduledRunPersistence? persistence = null,
        StubConfirmation? confirmation = null)
    {
        ScheduledTaskContract effectiveContract = contract ?? CreateContract(temporary);
        return new SchedulingViewModel(
            scheduler,
            confirmation ?? new StubConfirmation(),
            persistence ?? new ScheduledRunPersistence(Path.Combine(temporary.Path, "scheduled-runs")),
            contract is null && scheduler.UseNullContract ? null : effectiveContract,
            blockedNames ?? []);
    }

    private static ScheduledTaskContract CreateContract(TemporaryDirectory temporary)
    {
        string companionPath = Path.Combine(temporary.Path, "CortexCompanion.exe");
        File.WriteAllText(companionPath, "sentinel");
        return new ScheduledTaskContract(
            companionPath,
            temporary.CreateFakeCli(),
            Path.Combine(temporary.Path, "ingestion.toml"),
            Path.Combine(temporary.Path, "confluence.toml"),
            Path.Combine(temporary.Path, "scheduled-runs"),
            AppConstants.IngestionSourceKind,
            @"NYX\User");
    }

    private static ScheduledTaskSnapshot ActiveSnapshot(
        int lastResult,
        ScheduledTaskDisplayState displayState = ScheduledTaskDisplayState.Active) => new(
        displayState,
        true,
        true,
        true,
        false,
        DateTimeOffset.UtcNow.AddHours(1),
        DateTimeOffset.UtcNow.AddHours(-1),
        lastResult,
        SchedulingPreset.Daily,
        new TimeOnly(2, 0));

    private static ScheduledTaskSnapshot CollisionSnapshot() => new(
        ScheduledTaskDisplayState.Collision,
        true,
        false,
        true,
        false,
        null,
        null,
        null,
        null,
        null);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(2);
        while (!condition())
        {
            if (DateTimeOffset.UtcNow >= deadline)
            {
                Assert.Fail("The asynchronous scheduling condition was not reached.");
            }

            await Task.Delay(10);
        }
    }

    private sealed class StubTaskScheduler(ScheduledTaskSnapshot snapshot) : ITaskSchedulerService
    {
        private ScheduledTaskSnapshot _snapshot = snapshot;

        public bool UseNullContract { get; set; }
        public ScheduledTaskSnapshot? SnapshotAfterMutation { get; init; }
        public Exception? ReadException { get; init; }
        public Exception? CreateOrUpdateException { get; init; }
        public Exception? DeleteException { get; init; }
        public List<ScheduledTaskContract?> ReadContracts { get; } = [];
        public int CreateOrUpdateAttemptCount { get; private set; }
        public int DeleteAttemptCount { get; private set; }
        public int CreateOrUpdateCallCount { get; private set; }
        public int DeleteCallCount { get; private set; }
        public ScheduledTaskRegistration? LastRegistration { get; private set; }

        public Task<ScheduledTaskSnapshot> ReadAsync(
            ScheduledTaskContract? expectedContract,
            CancellationToken cancellationToken)
        {
            ReadContracts.Add(expectedContract);
            if (ReadException is not null)
            {
                return Task.FromException<ScheduledTaskSnapshot>(ReadException);
            }

            return Task.FromResult(_snapshot);
        }

        public Task CreateOrUpdateAsync(
            ScheduledTaskRegistration registration,
            CancellationToken cancellationToken)
        {
            CreateOrUpdateAttemptCount++;
            if (CreateOrUpdateException is not null)
            {
                return Task.FromException(CreateOrUpdateException);
            }

            CreateOrUpdateCallCount++;
            LastRegistration = registration;
            _snapshot = SnapshotAfterMutation ?? _snapshot;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(CancellationToken cancellationToken)
        {
            DeleteAttemptCount++;
            if (DeleteException is not null)
            {
                return Task.FromException(DeleteException);
            }

            DeleteCallCount++;
            _snapshot = ScheduledTaskSnapshot.Absent;
            return Task.CompletedTask;
        }
    }

    private sealed class StubConfirmation : ISchedulingConfirmationService
    {
        public bool Result { get; init; } = true;
        public int CallCount { get; private set; }

        public bool ConfirmDelete()
        {
            CallCount++;
            return Result;
        }
    }

    private sealed class TestSchedulerException : Exception
    {
        public TestSchedulerException(int hResult)
            : base("sentinel")
        {
            HResult = hResult;
        }
    }
}
