// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows;
using System.Windows.Threading;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Localization;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.ViewModels;

namespace CortexCompanion;

/// <summary>Composes the dependency-free application shell and bounded worker modes.</summary>
public partial class App : Application, IDisposable
{
    private readonly CancellationTokenSource _applicationCancellation = new();
    private readonly WorkerModeExit _workerExit = new();
    private UnhandledExceptionReporter? _exceptionReporter;
    private bool _isWindowMode;
    private bool _isEnding;

    /// <inheritdoc />
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths paths = new();
        FileLogger.Initialize(paths.LogsDirectory);
        FileLogger.Info("Cortex Companion starting");
        RegisterExceptionHandlers(paths);

        try
        {
            if (await TryRunWorkerModeAsync(e.Args, paths))
            {
                return;
            }
        }
        catch (Exception exception)
        {
            // This method is async void: an escaping exception would crash the process unrecorded.
            FileLogger.Error("Worker mode failed before it could report", exception);
            FileLogger.Flush();
            Shutdown(AppConstants.CliExitError);
            return;
        }

        _isWindowMode = true;
        try
        {
            SettingsStore settingsStore = new(paths.SettingsPath);
            IProcessRunner processRunner = new ProcessRunner();
            IFileDialogService fileDialogs = new FileDialogService();
            ICliHandshakeService handshakeService = new CliHandshakeService(
                new CliVersionPolicy(),
                processRunner);
            ICompanionRuntimeFactory runtimeFactory = new CompanionRuntimeFactory(
                paths,
                handshakeService,
                processRunner,
                fileDialogs);
            ICompanionRuntimeCoordinator runtimeCoordinator = new CompanionRuntimeCoordinator(runtimeFactory);
            CortexConfigClient configClient = new(processRunner);
            SettingsViewModel settings = new(
                settingsStore,
                new CliPathDiscovery(),
                runtimeCoordinator,
                configClient,
                configClient,
                fileDialogs,
                new ConfluenceCredentialTargetProvider(),
                new WindowsCredentialManagerStore(),
                new SectionRootConfirmationService(),
                configClient,
                new CortexDaemonControlClient(processRunner),
                new ServerModeConfirmationService(),
                new TeamProfileClient(processRunner),
                new TeamProfileConfirmationService(),
                new CortexDoctorClient(processRunner),
                new WpfClipboardService());
            MainViewModel viewModel = new(
                runtimeCoordinator,
                settings,
                new HistoryViewModel(
                    new OperationHistoryReader(paths),
                    new UsageStatsClient(processRunner),
                    new UsageStatsConfirmationService()));
            MainWindow window = new(viewModel, new RunInterruptionConfirmationService(), () => _isEnding);
            MainWindow = window;
            window.Show();
            FileLogger.Info("Cortex Companion shell displayed");

            try
            {
                SettingsLoadResult settingsResult = await settingsStore.LoadAsync(
                    _applicationCancellation.Token);
                ThemeService.ApplyTheme(this, settingsResult.Settings.EffectiveUiTheme);
                await viewModel.InitializeAsync(settingsResult, _applicationCancellation.Token);
                FileLogger.Info("Cortex Companion startup complete");
            }
            catch (OperationCanceledException) when (_applicationCancellation.IsCancellationRequested)
            {
                Shutdown();
            }
            catch (Exception exception)
            {
                FileLogger.Error("Cortex Companion initialization failed", exception);
                viewModel.ReportInitializationFailure();
            }
        }
        catch (Exception exception)
        {
            FileLogger.Error("Cortex Companion shell composition failed", exception);
            FileLogger.Flush();
            ShowFatalMessage(UiStrings.AppTitle, UiStrings.FormatFatalStartupError(paths.LogsDirectory, exception));
            Shutdown();
        }
    }

    /// <inheritdoc />
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        if (!e.Cancel)
        {
            _isEnding = true;
        }
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        e.ApplicationExitCode = _workerExit.Resolve(e.ApplicationExitCode);
        ThemeService.StopFollowingWindowsTheme();
        _applicationCancellation.Cancel();
        FileLogger.Info("Cortex Companion shutdown");
        FileLogger.Flush();
        Dispose();
        base.OnExit(e);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _applicationCancellation.Dispose();
        GC.SuppressFinalize(this);
    }

    private static void ShowFatalMessage(string title, string message) =>
        MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>Reports a crash: from here on the window closes without asking anything.</summary>
    private void ShowCrashMessage(string title, string message)
    {
        _isEnding = true;
        ShowFatalMessage(title, message);
    }

    private void EndAfterCrash(int exitCode)
    {
        _isEnding = true;
        Shutdown(exitCode);
    }

    private async Task<bool> TryRunWorkerModeAsync(string[] arguments, AppPaths paths)
    {
        if (arguments.Length > 0 &&
            string.Equals(arguments[0], AppConstants.SyncWorkerArgument, StringComparison.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!SyncWorkerArguments.TryParse(arguments, out SyncWorkerArguments? workerArguments) ||
                workerArguments is null ||
                !SyncWorkerArguments.IsDirectChildOfRunsRoot(
                    workerArguments.RunDirectory,
                    paths.SyncRunsDirectory))
            {
                FileLogger.Warn("Detached sync worker arguments were invalid");
                Shutdown(1);
                return true;
            }

            int exitCode;
            _workerExit.Begin(workerArguments.RunDirectory);
            try
            {
                SettingsLoadResult workerSettings = await new SettingsStore(paths.SettingsPath).LoadAsync();
                exitCode = await SyncWorker.ExecuteAsync(workerArguments, workerSettings.Settings.EffectiveCliTimeout);
            }
            catch (Exception exception)
            {
                // The run directory is the only channel back to the window: leave a failed result there.
                FileLogger.Error("Detached sync worker failed unexpectedly", exception);
                await SyncWorker.TryRecordFailureAsync(workerArguments.RunDirectory, exception);
                exitCode = AppConstants.CliExitError;
            }

            _workerExit.Complete();
            Shutdown(exitCode);
            return true;
        }

        if (arguments.Length > 0 &&
            string.Equals(arguments[0], AppConstants.ScheduledWorkerArgument, StringComparison.Ordinal))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!ScheduledWorkerArguments.TryParse(arguments, out ScheduledWorkerArguments? workerArguments) ||
                workerArguments is null ||
                !ScheduledWorkerArguments.IsExpectedRunsRoot(
                    workerArguments.RunsRoot,
                    paths.ScheduledRunsDirectory))
            {
                FileLogger.Warn("Scheduled worker arguments were invalid");
                await ScheduledWorker.TryRecordMissingCliAsync(arguments, paths.ScheduledRunsDirectory);
                Shutdown(1);
                return true;
            }

            int exitCode;
            _workerExit.Begin();
            try
            {
                IProcessRunner processRunner = new ProcessRunner();
                ICliHandshakeService handshake = new CliHandshakeService(
                    new CliVersionPolicy(),
                    processRunner);
                SettingsLoadResult workerSettings = await new SettingsStore(paths.SettingsPath).LoadAsync();
                ScheduledWorker worker = new(
                    handshake,
                    new ScheduledProcessRunner(),
                    new SyncRunCoordinator(
                        paths.SyncRunsDirectory,
                        Environment.ProcessPath
                            ?? throw new InvalidOperationException("The application executable path is unknown.")),
                    new ScheduledRunPersistence(paths.ScheduledRunsDirectory),
                    workerSettings.Settings.CliHandshakeTimeoutSeconds);
                exitCode = await worker.ExecuteAsync(workerArguments);
            }
            catch (Exception exception)
            {
                FileLogger.Error("Scheduled worker failed unexpectedly", exception);
                exitCode = AppConstants.CliExitError;
            }

            _workerExit.Complete();
            Shutdown(exitCode);
            return true;
        }

        return false;
    }

    private void RegisterExceptionHandlers(AppPaths paths)
    {
        _exceptionReporter = new UnhandledExceptionReporter(
            FileLogger.Error,
            FileLogger.Flush,
            ShowCrashMessage,
            EndAfterCrash,
            () => _isWindowMode,
            paths.LogsDirectory);
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(
        object sender,
        DispatcherUnhandledExceptionEventArgs eventArgs)
    {
        // Handled: the reporter decides when the process ends, after the log is on disk.
        eventArgs.Handled = true;
        _exceptionReporter!.ReportUiException(eventArgs.Exception);
    }

    private void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs eventArgs) =>
        _exceptionReporter!.ReportDomainException(eventArgs.ExceptionObject);

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
    {
        FileLogger.Error("Unobserved task exception", eventArgs.Exception);
    }
}
