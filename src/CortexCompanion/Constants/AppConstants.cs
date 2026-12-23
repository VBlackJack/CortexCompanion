// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Linq;

namespace CortexCompanion.Constants;

/// <summary>
/// Defines immutable application and protocol constants shared by the scaffold.
/// </summary>
public static class AppConstants
{
    /// <summary>Gets the product name used for local storage and logs.</summary>
    public const string AppName = "CortexCompanion";

    /// <summary>Gets the settings file name.</summary>
    public const string SettingsFileName = "settings.json";

    /// <summary>Gets the local log directory name.</summary>
    public const string LogsDirectoryName = "logs";

    /// <summary>Gets the required CLI executable file name.</summary>
    public const string CliExecutableName = "cortex.exe";

    /// <summary>
    /// Gets the oldest Cortex CLI this build accepts, which is the CLI it ships with.
    /// </summary>
    /// <remarks>
    /// This has to move with every change to a contract Companion consumes. Left at
    /// 2026.0808.00 while the product reached 2026.0907.01, it accepted a CLI that no
    /// longer answers the way this build expects, and the mismatch surfaced as an
    /// unexplained parse failure rather than as the version refusal it is.
    /// </remarks>
    public const string MinSupportedCliVersion = "2026.1223.00";

    /// <summary>Gets the only argument used by the startup handshake.</summary>
    public const string CliVersionArgument = "--version";

    /// <summary>Gets the public version argument accepted by Cortex Companion itself.</summary>
    public const string CompanionVersionArgument = "--version";

    /// <summary>Gets the directory name used by the per-user Cortex installer.</summary>
    public const string CortexInstallDirectoryName = "Cortex";

    /// <summary>Gets the conventional per-user application directory.</summary>
    public const string ProgramsDirectoryName = "Programs";

    /// <summary>Gets the supported Cortex configuration JSON contract version.</summary>
    public const int ConfigContractVersion = 1;

    /// <summary>Gets the shared successful Cortex process exit code.</summary>
    public const int CliExitSuccess = 0;

    /// <summary>Gets the shared generic Cortex failure exit code.</summary>
    public const int CliExitError = 1;

    /// <summary>Gets the shared Cortex lock-contention exit code.</summary>
    public const int CliExitLocked = 2;

    /// <summary>Gets the shared Cortex invalid-input exit code.</summary>
    public const int CliExitInvalidInput = 6;

    /// <summary>Gets the shared Cortex compare-and-swap conflict exit code.</summary>
    public const int CliExitConflict = 9;

    /// <summary>Gets the default timeout shared by bounded Cortex CLI operations.</summary>
    public const int DefaultCliTimeoutSeconds = 30;

    /// <summary>Gets the bounded Cortex CLI timeout choices exposed by Companion.</summary>
    public static IReadOnlyList<int> CliTimeoutOptions { get; } =
        new ReadOnlyCollection<int>([15, DefaultCliTimeoutSeconds, 60, 120]);

    /// <summary>Gets the highest timeout a user can select.</summary>
    /// <remarks>
    /// <see cref="NormalizeCliTimeoutSeconds"/> reverts any other value to the default,
    /// so a hand-edited settings file cannot buy more time than this. Any message that
    /// advises raising the timeout has to say where that advice stops.
    /// </remarks>
    public static int MaximumCliTimeoutSeconds { get; } = CliTimeoutOptions.Max();

    /// <summary>Gets the interface languages Companion ships.</summary>
    /// <remarks>
    /// English is the neutral resource and French is a satellite, so an unlisted
    /// Windows language reads English rather than failing to resolve a string.
    /// </remarks>
    public static IReadOnlyList<string> SupportedUiLanguages { get; } =
        new ReadOnlyCollection<string>(["en", "fr"]);

    /// <summary>Returns a supported language name, or null to follow Windows.</summary>
    public static string? NormalizeUiLanguage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return SupportedUiLanguages.FirstOrDefault(
            supported => string.Equals(supported, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Gets the interface themes Companion ships.</summary>
    public const string ThemeDark = "dark";

    /// <summary>Gets the light interface theme token.</summary>
    public const string ThemeLight = "light";

    /// <summary>Gets the supported persisted theme tokens.</summary>
    public static IReadOnlyList<string> SupportedUiThemes { get; } =
        new ReadOnlyCollection<string>([ThemeDark, ThemeLight]);

    /// <summary>Returns a supported theme token, or null to follow Windows.</summary>
    public static string? NormalizeUiTheme(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string trimmed = value.Trim();
        return SupportedUiThemes.FirstOrDefault(
            supported => string.Equals(supported, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Gets the floor under the timeout for reading a whole space page tree.</summary>
    /// <remarks>
    /// Measured against a 5918 page space, the catalogue read takes 112 seconds over thirty
    /// requests: past the default of thirty seconds, and inside the highest offered value by
    /// eight. No caller should have to spend its whole budget on one read and hope. The floor
    /// keeps the read bounded while letting it finish; the user asked for this tree by name.
    /// </remarks>
    public static readonly TimeSpan MinimumCatalogTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Gets the maximum retained characters of standard output for ordinary commands.</summary>
    public const int MaxProcessOutputCharacters = 16_384;

    /// <summary>Gets the maximum retained tail of diagnostic standard error for every command.</summary>
    public const int MaxStandardErrorCharacters = 16_384;

    /// <summary>
    /// Gets the maximum standard output of a doctor run. Measured at 16,621 characters on the
    /// reference machine, past the ordinary cap, and it grows with every detected AI client.
    /// </summary>
    public const int MaxDoctorOutputCharacters = 262_144;

    /// <summary>Bounds a single streamed stderr progress line so an unterminated stream stays bounded.</summary>
    public const int MaxProgressLineCharacters = 4_096;

    /// <summary>Bounds complete source JSON, including 10,000 titles and ancestor chains.</summary>
    public const int MaxSourceOutputCharacters = 32 * 1024 * 1024;

    /// <summary>Gets the maximum diagnostic exception text retained in a log entry.</summary>
    public const int MaxExceptionDiagnosticCharacters = 8_192;

    /// <summary>Gets the maximum wait for a requested child-process termination.</summary>
    public static readonly TimeSpan ProcessTerminationGracePeriod = TimeSpan.FromSeconds(2);

    /// <summary>Gets the maximum wait used to drain redirected output after termination.</summary>
    public static readonly TimeSpan ProcessOutputDrainGracePeriod = TimeSpan.FromSeconds(1);

    /// <summary>Gets the design-v1 PAT warning boundary.</summary>
    public const int PatExpiryWarningDays = 30;

    /// <summary>Gets the longest personal access token either PAT field accepts.</summary>
    public const int MaximumPatLength = 1280;

    /// <summary>Gets the Windows credential target used by Cortex when Confluence TOML is absent.</summary>
    public const string DefaultConfluenceCredentialTarget = "cortex-spike";

    /// <summary>Gets the conventional external Confluence converter executable name.</summary>
    public const string ConfluenceConverterExecutableName = "ConfluenceRAGBuilder.Console.exe";

    /// <summary>Gets the known windowed executable that can never satisfy the console contract.</summary>
    public const string ConfluenceWindowedExecutableName = "ConfluenceRAGBuilder.exe";

    /// <summary>Gets the source kind owned by the current Companion release.</summary>
    public const string IngestionSourceKind = "doc";
    /// <summary>Matches the Cortex bounded generation-retention default.</summary>
    public const int DefaultIngestionRetentionGenerations = 2;

    /// <summary>Gets the dedicated process-mode argument for detached sync workers.</summary>
    public const string SyncWorkerArgument = "--sync-worker";

    /// <summary>Gets the dedicated process-mode argument for scheduled ingestion workers.</summary>
    public const string ScheduledWorkerArgument = "--scheduled-worker";

    /// <summary>Gets the application-owned sync-runs directory name.</summary>
    public const string SyncRunsDirectoryName = "sync-runs";

    /// <summary>Gets the isolated application-owned scheduled-run directory name.</summary>
    public const string ScheduledRunsDirectoryName = "scheduled-runs";

    /// <summary>Gets the application-owned directory name holding pinned copies of previewed team profiles.</summary>
    public const string ProfilePinsDirectoryName = "profile-pins";

    /// <summary>Gets the age in minutes after which an orphaned profile pin directory is swept.</summary>
    public const int ProfilePinStaleAgeMinutes = 60;

    /// <summary>Gets the largest team profile the pin accepts, mirroring the Cortex profile size cap.</summary>
    public const int MaxProfileFileBytes = 1_048_576;

    /// <summary>Gets the exception data key carrying the Cortex process exit code of a failed profile command.</summary>
    public const string ProfileFailureExitCodeKey = "cortex.profile.exit_code";

    /// <summary>Gets the exception data key carrying the standard error text of a failed profile command.</summary>
    public const string ProfileFailureStandardErrorKey = "cortex.profile.stderr";

    /// <summary>Gets the number of completed sync runs retained locally.</summary>
    public const int SyncRunRetentionCount = 30;

    /// <summary>Gets the independently bounded number of completed scheduled runs retained locally.</summary>
    public const int ScheduledRunRetentionCount = 30;

    /// <summary>Gets the age after which a scheduled run without a result is taken as abandoned.</summary>
    public static readonly TimeSpan ScheduledRunAbandonedAge = TimeSpan.FromDays(7);

    /// <summary>Gets how far a scheduled run record may start from the last run Windows reports.</summary>
    public static readonly TimeSpan ScheduledRunMatchWindow = TimeSpan.FromMinutes(5);

    /// <summary>Gets the application-owned Task Scheduler folder name.</summary>
    public const string ScheduledTaskFolderName = "CortexCompanion";

    /// <summary>Gets the exact application-owned Task Scheduler folder path.</summary>
    public const string ScheduledTaskFolderPath = "\\CortexCompanion";

    /// <summary>Gets the stable task-name prefix used for one task per source kind.</summary>
    public const string ScheduledTaskNamePrefix = "Ingestion-";

    /// <summary>Gets the immutable ownership token persisted in RegistrationInfo.Source.</summary>
    public const string ScheduledTaskOwnershipToken =
        "cdcf4053-94d6-4a54-8b79-c5b744472971"; // gitleaks:allow - public ownership marker.

    /// <summary>Gets the invariant RegistrationInfo.Description written on every registration.</summary>
    /// <remarks>
    /// Invariant on purpose: the task outlives the interface language, so a localized value
    /// would differ between registrations made before and after a language switch.
    /// </remarks>
    public const string ScheduledTaskDescription = "Cortex Companion - ingestion scheduling - contract 1";

    /// <summary>Gets the process-only uninstall cleanup argument.</summary>
    public const string CompanionUninstallCleanupArgument = "--uninstall-cleanup";

    /// <summary>Gets the shared daemon wire protocol version.</summary>
    public const int DaemonProtocolVersion = 1;

    /// <summary>Gets the opening-frame byte limit shared with the Python daemon.</summary>
    public const int DaemonOpeningFrameMaxBytes = 4_096;

    /// <summary>Gets the maximum line-delimited JSON-RPC frame size accepted from the daemon.</summary>
    public const int DaemonMessageMaxBytes = 8 * 1024 * 1024;

    /// <summary>Gets the daemon state directory inside the Cortex local data home.</summary>
    public const string DaemonDirectoryName = "daemon";

    /// <summary>Gets the daemon per-session token file name.</summary>
    public const string DaemonTokenFileName = "token";

    /// <summary>Gets the test-only daemon endpoint suffix environment variable.</summary>
    public const string DaemonEndpointSuffixEnvironmentVariable = "CORTEX_DAEMON_ENDPOINT_SUFFIX";

    /// <summary>Gets the bounded connect timeout when probing the local daemon pipe.</summary>
    public static readonly TimeSpan DaemonConnectTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets the bounded opening-handshake timeout on the daemon pipe.</summary>
    public static readonly TimeSpan DaemonHandshakeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>Gets the best-effort write timeout when sending JSON-RPC cancellation notices.</summary>
    public static readonly TimeSpan DaemonCancelGraceTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets the arguments that start the shared service in the foreground of its own process.</summary>
    public static IReadOnlyList<string> DaemonRunArguments { get; } =
        new ReadOnlyCollection<string>(["daemon", "run"]);

    /// <summary>Gets how long the shared service must have run for its start to count as successful.</summary>
    public static readonly TimeSpan DaemonMinimumLifetime = TimeSpan.FromMinutes(1);

    /// <summary>Gets how many service runs shorter than the minimum end the starts of one window.</summary>
    public const int DaemonMaximumShortRuns = 3;

    /// <summary>Gets the indexing mode of `cortex status` in which only chosen sections are indexed.</summary>
    public const string SectionsIndexingMode = "sections";

    /// <summary>Gets the unlimited Task Scheduler execution-time contract.</summary>
    public const string ScheduledTaskExecutionTimeLimit = "PT0S";

    /// <summary>Gets the hourly repetition interval.</summary>
    public const string ScheduledTaskHourlyInterval = "PT1H";

    /// <summary>Gets the inclusive hourly repetition duration that produces 24 occurrences.</summary>
    public const string ScheduledTaskHourlyDuration = "PT23H";

    /// <summary>Gets the default local start-time text displayed by the scheduling screen.</summary>
    public const string ScheduledTaskDefaultStartTime = "12:30";

    /// <summary>Gets the Task Scheduler executable-action type.</summary>
    public const int ScheduledTaskActionExec = 0;

    /// <summary>Gets the Task Scheduler daily-trigger type.</summary>
    public const int ScheduledTaskTriggerDaily = 2;

    /// <summary>Gets the interactive-token logon type.</summary>
    public const int ScheduledTaskLogonInteractiveToken = 3;

    /// <summary>Gets the least-privilege LUA run level.</summary>
    public const int ScheduledTaskRunLevelLua = 0;

    /// <summary>Gets the ignore-new multiple-instance policy.</summary>
    public const int ScheduledTaskInstancesIgnoreNew = 2;

    /// <summary>Gets the official latest-release API endpoint.</summary>
    public const string ReleaseLatestApiUrl = "https://api.github.com/repos/VBlackJack/Cortex/releases/latest";

    /// <summary>Gets the official common installer entry point.</summary>
    public const string ReleasesPageUrl = "https://github.com/VBlackJack/Cortex/releases/latest";

    /// <summary>Gets the bounded network wait of the release check.</summary>
    public static readonly TimeSpan ReleaseCheckTimeout = TimeSpan.FromSeconds(15);

    /// <summary>Gets the byte-lock acquisition budget of the Confluence configuration store.</summary>
    public static readonly TimeSpan ConfluenceConfigLockTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Gets the retry delay between byte-lock acquisition attempts.</summary>
    public static readonly TimeSpan ConfluenceConfigLockRetryDelay = TimeSpan.FromMilliseconds(50);

    /// <summary>Gets the floor under the timeout of a doctor run.</summary>
    /// <remarks>
    /// Doctor runs read-only MCP handshake warmup and client probes: about 22 s on a busy computer,
    /// plus the start of Cortex, plus up to 10 s when the shared service stays silent.
    /// </remarks>
    public static readonly TimeSpan MinimumDoctorTimeout = TimeSpan.FromSeconds(45);

    /// <summary>Gets the floor under the timeout of a client registration.</summary>
    /// <remarks>Cortex can wait twice 30 seconds on one client, after it has written the others.</remarks>
    public static readonly TimeSpan MinimumRegistrationTimeout = TimeSpan.FromSeconds(90);

    /// <summary>Gets the bounded wait of the Confluence converter capability probe.</summary>
    public static readonly TimeSpan ConfluenceConverterProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Gets the longest drain wait of a Cortex <c>daemon stop --wait</c> (STOP_WAIT_TIMEOUT_SECONDS).</summary>
    public const int DaemonStopWaitSeconds = 60;

    /// <summary>Gets the margin added on top of the Cortex stop wait before Companion gives up.</summary>
    public const int DaemonStopWaitMarginSeconds = 15;

    /// <summary>Gets the floor under the timeout of <c>daemon stop --wait</c>.</summary>
    /// <remarks>
    /// Cortex waits up to <see cref="DaemonStopWaitSeconds"/> seconds for the drain. A shorter
    /// client timeout would kill the CLI and report an unknown outcome while the stop succeeds.
    /// </remarks>
    public static readonly TimeSpan MinimumDaemonStopTimeout =
        TimeSpan.FromSeconds(DaemonStopWaitSeconds + DaemonStopWaitMarginSeconds);

    /// <summary>Gets the daemon reason token reported when the endpoint belongs to another process.</summary>
    public const string DaemonReasonEndpointForeign = "endpoint_foreign";

    /// <summary>Gets the daemon reason token reported when the endpoint answered with malformed data.</summary>
    public const string DaemonReasonMalformedReply = "malformed_reply";

    /// <summary>Gets the daemon reason token reported when the endpoint could not be reached.</summary>
    public const string DaemonReasonConnectionError = "connection_error";

    /// <summary>Gets the progress step in percent between two throttled screen-reader announcements.</summary>
    public const int ProgressAnnouncementStepPercent = 10;

    /// <summary>Gets the UI polling interval for detached run files.</summary>
    public static readonly TimeSpan SyncRunPollingInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>Number of failed run reads in a row after which observation gives up.</summary>
    public const int SyncRunMaximumConsecutiveReadFailures = 20;

    /// <summary>Gets how much of the diagnostics of a live run is read at each observation.</summary>
    public const int SyncRunLiveTailBytes = 64 * 1024;

    /// <summary>Gets how often the scheduled worker looks at the document indexing it started.</summary>
    public static readonly TimeSpan ScheduledIndexPollingInterval = TimeSpan.FromSeconds(2);

    /// <summary>Gets how old the latest status or settings read may be before a page visit reads again.</summary>
    public static readonly TimeSpan ReadMaximumAge = TimeSpan.FromSeconds(30);

    /// <summary>Gets the bounded wait of `cortex status`; Cortex limits its own folder walk to 10 s.</summary>
    public static readonly TimeSpan CortexStatusTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Gets the background log flush period.</summary>
    public static readonly TimeSpan LogFlushInterval = TimeSpan.FromSeconds(2);

    /// <summary>Returns a supported Cortex CLI timeout or the safe default.</summary>
    public static int NormalizeCliTimeoutSeconds(int? value) =>
        value is int seconds && CliTimeoutOptions.Contains(seconds)
            ? seconds
            : DefaultCliTimeoutSeconds;
}

