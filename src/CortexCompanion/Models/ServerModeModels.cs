// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace CortexCompanion.Models;

/// <summary>Represents the `[server]` settings values inside the `config server` and `config set-server-mode` contracts.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ServerConfigValuesContract
{
    /// <summary>Gets the configured server mode (`per-client` or `shared`).</summary>
    [JsonPropertyName("mode")]
    public required string Mode { get; init; }

    /// <summary>Gets the shared daemon idle timeout in seconds.</summary>
    [JsonPropertyName("idle_timeout_seconds")]
    public required int IdleTimeoutSeconds { get; init; }
}

/// <summary>Represents the strict `config server --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ServerConfigContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the terminal status.</summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>Gets whether the configuration file exists.</summary>
    [JsonPropertyName("present")]
    public required bool Present { get; init; }

    /// <summary>Gets the compare-and-swap hash of the configuration file.</summary>
    [JsonPropertyName("content_hash")]
    public required string? ContentHash { get; init; }

    /// <summary>Gets whether the configuration file is valid.</summary>
    [JsonPropertyName("valid")]
    public required bool IsValid { get; init; }

    /// <summary>Gets the structured error of an invalid configuration.</summary>
    [JsonPropertyName("error")]
    public required SectionRootErrorContract? Error { get; init; }

    /// <summary>Gets the resolved `[server]` settings when valid.</summary>
    [JsonPropertyName("values")]
    public required ServerConfigValuesContract? Values { get; init; }
}

/// <summary>Represents the strict `config set-server-mode` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ServerModeMutationContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the terminal status (`succeeded`, `unchanged`, `conflict`, `locked`, or `failed`).</summary>
    [JsonPropertyName("status")]
    public required string Status { get; init; }

    /// <summary>Gets whether the file changed on disk.</summary>
    [JsonPropertyName("changed")]
    public required bool Changed { get; init; }

    /// <summary>Gets the configuration hash read before the write.</summary>
    [JsonPropertyName("previous_content_hash")]
    public required string? PreviousContentHash { get; init; }

    /// <summary>Gets the configuration hash read after the write attempt.</summary>
    [JsonPropertyName("content_hash")]
    public required string? ContentHash { get; init; }

    /// <summary>Gets whether a `.bak` backup was written.</summary>
    [JsonPropertyName("backup_written")]
    public required bool BackupWritten { get; init; }

    /// <summary>Gets whether running clients should restart to pick up the new mode.</summary>
    [JsonPropertyName("restart_required")]
    public required bool RestartRequired { get; init; }

    /// <summary>Gets the structured error on failure.</summary>
    [JsonPropertyName("error")]
    public required SectionRootErrorContract? Error { get; init; }

    /// <summary>Gets the resolved `[server]` settings.</summary>
    [JsonPropertyName("values")]
    public required ServerConfigValuesContract? Values { get; init; }
}

/// <summary>Represents the strict `daemon status --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DaemonStatusContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the observed daemon state (`running`, `stopped`, or `unavailable`).</summary>
    [JsonPropertyName("state")]
    public required string State { get; init; }

    /// <summary>Gets the short diagnostic reason when unavailable, or null otherwise.</summary>
    [JsonPropertyName("reason")]
    public required string? Reason { get; init; }

    /// <summary>Gets the daemon pipe or socket endpoint.</summary>
    [JsonPropertyName("endpoint")]
    public required string Endpoint { get; init; }

    /// <summary>Gets the configured `[server].mode`, or null when unreadable.</summary>
    [JsonPropertyName("configured_mode")]
    public required string? ConfiguredMode { get; init; }

    /// <summary>Gets the daemon wire protocol version.</summary>
    [JsonPropertyName("protocol_version")]
    public required int ProtocolVersion { get; init; }

    /// <summary>Gets the daemon process identifier when running.</summary>
    [JsonPropertyName("pid")]
    public required int? Pid { get; init; }

    /// <summary>Gets the running daemon product version.</summary>
    [JsonPropertyName("product_version")]
    public required string? ProductVersion { get; init; }

    /// <summary>Gets the UTC start timestamp of the running daemon.</summary>
    [JsonPropertyName("started_at")]
    public required string? StartedAt { get; init; }

    /// <summary>Gets the daemon uptime in seconds when running.</summary>
    [JsonPropertyName("uptime_seconds")]
    public required double? UptimeSeconds { get; init; }

    /// <summary>Gets the count of open sessions when running.</summary>
    [JsonPropertyName("sessions")]
    public required int? Sessions { get; init; }

    /// <summary>Gets the count of active in-flight calls when running.</summary>
    [JsonPropertyName("in_flight")]
    public required int? InFlight { get; init; }

    /// <summary>Gets whether indexing sync is currently active inside the daemon.</summary>
    [JsonPropertyName("sync_running")]
    public required bool? SyncRunning { get; init; }

    /// <summary>Gets whether the daemon is draining before exit.</summary>
    [JsonPropertyName("draining")]
    public required bool? Draining { get; init; }

    /// <summary>Gets the idle exit delay in seconds reported by the daemon.</summary>
    [JsonPropertyName("idle_timeout_seconds")]
    public required int? IdleTimeoutSeconds { get; init; }
}

/// <summary>Represents the strict `daemon stop --json` contract.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DaemonStopContract
{
    /// <summary>Gets the versioned machine contract.</summary>
    [JsonPropertyName("contract_version")]
    public required int ContractVersion { get; init; }

    /// <summary>Gets the operation name.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    /// <summary>Gets the stop outcome (`stopped`, `stopping`, `not_running`, `timeout`, or `unavailable`).</summary>
    [JsonPropertyName("outcome")]
    public required string Outcome { get; init; }

    /// <summary>Gets the diagnostic reason on `timeout` or `unavailable`, or null otherwise.</summary>
    [JsonPropertyName("reason")]
    public required string? Reason { get; init; }

    /// <summary>Gets whether the command waited for exit.</summary>
    [JsonPropertyName("waited")]
    public required bool Waited { get; init; }

    /// <summary>Gets the daemon endpoint targeted by the stop request.</summary>
    [JsonPropertyName("endpoint")]
    public required string Endpoint { get; init; }
}

/// <summary>Defines the supported server serving modes exposed by Cortex.</summary>
public static class ServerModeNames
{
    /// <summary>Each client spawns its own Cortex server process.</summary>
    public const string PerClient = "per-client";

    /// <summary>Clients share one local daemon over the authenticated named pipe.</summary>
    public const string Shared = "shared";

    /// <summary>Returns whether <paramref name="value"/> matches one of the supported wire mode names.</summary>
    public static bool IsValid(string? value) => value is PerClient or Shared;
}

/// <summary>Represents the resolved `[server]` configuration settings.</summary>
public sealed record ServerConfigValues(string Mode, int IdleTimeoutSeconds);

/// <summary>Represents a validated snapshot of `cortex config server --json`.</summary>
public sealed record ServerConfigSnapshot(
    bool Present,
    string? ContentHash,
    bool IsValid,
    ServerConfigValues? Values,
    CortexCliError? Error);

/// <summary>Represents the outcome of `cortex config set-server-mode`.</summary>
public sealed record ServerModeMutationResult(
    CortexConfigMutationStatus Status,
    bool Changed,
    string? ContentHash,
    bool RestartRequired,
    ServerConfigValues? Values,
    CortexCliError? Error);

/// <summary>Categorizes the observed shared daemon runtime state.</summary>
public enum DaemonStateKind
{
    /// <summary>The daemon answered cleanly on the local endpoint.</summary>
    Running,

    /// <summary>No daemon is currently running on the local endpoint.</summary>
    Stopped,

    /// <summary>An endpoint exists or errored without answering the Cortex daemon handshake.</summary>
    Unavailable,
}

/// <summary>Represents one validated snapshot of `cortex daemon status --json`.</summary>
public sealed record DaemonStatusReport(
    DaemonStateKind State,
    string RawState,
    string? Reason,
    string Endpoint,
    string? ConfiguredMode,
    int ProtocolVersion,
    int? Pid,
    string? ProductVersion,
    string? StartedAt,
    double? UptimeSeconds,
    int? Sessions,
    int? InFlight,
    bool? SyncRunning,
    bool? Draining,
    int? IdleTimeoutSeconds);

/// <summary>Categorizes the outcome of `cortex daemon stop`.</summary>
public enum DaemonStopOutcomeKind
{
    /// <summary>The daemon acknowledged the stop request and exited within the wait window.</summary>
    Stopped,

    /// <summary>The daemon acknowledged the stop request without waiting for exit.</summary>
    Stopping,

    /// <summary>No daemon was running when stop was requested.</summary>
    NotRunning,

    /// <summary>The daemon stayed alive beyond the wait window while draining.</summary>
    Timeout,

    /// <summary>The endpoint could not accept the stop request.</summary>
    Unavailable,
}

/// <summary>Represents the validated outcome of `cortex daemon stop --json`.</summary>
public sealed record DaemonStopResult(
    DaemonStopOutcomeKind Outcome,
    string RawOutcome,
    string? Reason,
    bool Waited,
    string Endpoint);

/// <summary>Represents one selectable server mode option in Settings.</summary>
public sealed record ServerModeOption(string WireValue, string DisplayName, string Description)
{
    /// <inheritdoc />
    public override string ToString() => DisplayName;
}
