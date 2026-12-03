// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using CortexCompanion.Localization;
using CortexCompanion.Services;

namespace CortexCompanion.Models;

/// <summary>Summarizes the detected state of one supported AI client.</summary>
public enum AiClientHealthState
{
    /// <summary>The client is detected and both its entry and paths are valid.</summary>
    Connected,

    /// <summary>The client is installed or broken and needs registration repair.</summary>
    NeedsRepair,

    /// <summary>No supported client footprint was found on this machine.</summary>
    NotInstalled,

    /// <summary>Diagnostic checks were insufficient to classify the client.</summary>
    Unknown,
}

/// <summary>Represents the user-visible health projection for one supported AI client.</summary>
public sealed record AiClientHealthItem(
    string ClientId,
    string DisplayName,
    AiClientHealthState State,
    string StateLabel)
{
    /// <summary>Gets a single formatted line for screen readers and compact lists.</summary>
    public string AccessibleSummary => UiStrings.FormatSettingsHealthClientStatus(DisplayName, StateLabel);
}

/// <summary>Read-only diagnostic report returned by `cortex doctor --json`.</summary>
public sealed class DoctorReport
{
    private const int SupportedSchemaVersion = 1;
    private const string StatusOk = "OK";
    private const string StatusWarn = "WARN";
    private const string StatusFail = "FAIL";
    private const string StatusSkip = "SKIP";

    private static readonly string[] CanonicalClientOrder =
    [
        "claude-desktop",
        "claude-code",
        "vscode",
        "cursor",
        "codex",
        "gemini",
        "antigravity",
        "lmstudio",
        "windsurf",
    ];

    private static readonly string[] ReportStatuses = ["OK", "WARN", "FAIL", "SKIP", "UNKNOWN", "INFO"];

    private static readonly Dictionary<string, string> FriendlyClientNames = new(StringComparer.Ordinal)
    {
        ["claude-desktop"] = "Claude Desktop",
        ["claude-code"] = "Claude Code",
        ["vscode"] = "VS Code",
        ["cursor"] = "Cursor",
        ["codex"] = "Codex",
        ["gemini"] = "Gemini CLI",
        ["antigravity"] = "Antigravity",
        ["lmstudio"] = "LM Studio",
        ["windsurf"] = "Windsurf",
    };

    private static readonly JsonSerializerOptions ContractJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    /// <summary>Initializes a validated diagnostic report.</summary>
    public DoctorReport(
        int schemaVersion,
        string version,
        bool readOnly,
        string generatedAtUtc,
        DoctorSummary summary,
        IReadOnlyList<DoctorSection> sections)
    {
        SchemaVersion = schemaVersion;
        Version = version;
        ReadOnly = readOnly;
        GeneratedAtUtc = generatedAtUtc;
        Summary = summary;
        Sections = sections;
    }

    /// <summary>Gets the doctor JSON contract version.</summary>
    public int SchemaVersion { get; }

    /// <summary>Gets the Cortex CLI version reported by doctor.</summary>
    public string Version { get; }

    /// <summary>Gets whether the report came from strictly read-only inspection.</summary>
    public bool ReadOnly { get; }

    /// <summary>Gets the UTC generation timestamp string.</summary>
    public string GeneratedAtUtc { get; }

    /// <summary>Gets aggregated check counts and exit code.</summary>
    public DoctorSummary Summary { get; }

    /// <summary>Gets ordered diagnostic sections and checks.</summary>
    public IReadOnlyList<DoctorSection> Sections { get; }

    /// <summary>Parses and validates a `cortex doctor --json` document.</summary>
    public static DoctorReport Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new CortexCliContractException("Cortex doctor returned an empty document.");
        }

        DoctorReportContract? contract;
        try
        {
            contract = JsonSerializer.Deserialize<DoctorReportContract>(json, ContractJsonOptions);
        }
        catch (JsonException exception)
        {
            throw new CortexCliContractException("Cortex doctor returned invalid JSON.", exception);
        }

        if (contract is null ||
            contract.SchemaVersion != SupportedSchemaVersion ||
            !string.Equals(contract.Tool, "cortex doctor", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(contract.Version) ||
            contract.Summary is null ||
            contract.Summary.Counts is null ||
            contract.Summary.Failures < 0 ||
            contract.Summary.ExitCode is not (0 or 1) ||
            contract.Sections is null ||
            contract.Sections.Count == 0)
        {
            throw new CortexCliContractException("Cortex doctor returned an incompatible contract.");
        }

        List<DoctorSection> sections = [];
        foreach (DoctorSectionContract section in contract.Sections)
        {
            if (string.IsNullOrWhiteSpace(section.Id) ||
                string.IsNullOrWhiteSpace(section.Title) ||
                section.Checks is null)
            {
                throw new CortexCliContractException("Cortex doctor returned a malformed section.");
            }

            List<DoctorCheck> checks = [];
            foreach (DoctorCheckContract check in section.Checks)
            {
                if (string.IsNullOrWhiteSpace(check.Id) ||
                    string.IsNullOrWhiteSpace(check.Status) ||
                    check.Message is null)
                {
                    throw new CortexCliContractException("Cortex doctor returned a malformed check.");
                }

                checks.Add(new DoctorCheck(check.Id, check.Status, check.Message));
            }

            sections.Add(new DoctorSection(section.Id, section.Title, checks));
        }

        DoctorSummary summary = new(
            new Dictionary<string, int>(contract.Summary.Counts, StringComparer.Ordinal),
            contract.Summary.Failures,
            contract.Summary.ExitCode);
        return new DoctorReport(
            contract.SchemaVersion,
            contract.Version,
            contract.ReadOnly,
            contract.GeneratedAtUtc ?? string.Empty,
            summary,
            sections);
    }

    /// <summary>Gets the count of checks with status WARN.</summary>
    public int WarningCount => Summary.Counts.TryGetValue(StatusWarn, out int value) ? value : 0;

    /// <summary>Returns the aggregated per-client status rows for display in Settings.</summary>
    public IReadOnlyList<AiClientHealthItem> GetAiClients()
    {
        DoctorSection? clientSection = Sections.FirstOrDefault(
            section => string.Equals(section.Id, "clients", StringComparison.Ordinal));
        if (clientSection is null)
        {
            return [];
        }

        Dictionary<string, Dictionary<string, string>> byClient = new(StringComparer.Ordinal);
        List<string> discoveredOrder = [];
        foreach (DoctorCheck check in clientSection.Checks)
        {
            if (!check.Id.StartsWith("client.", StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = check.Id["client.".Length..];
            int dot = remainder.IndexOf('.', StringComparison.Ordinal);
            if (dot <= 0 || dot >= remainder.Length - 1)
            {
                continue;
            }

            string clientId = remainder[..dot];
            string facet = remainder[(dot + 1)..];
            if (!byClient.TryGetValue(clientId, out Dictionary<string, string>? facets))
            {
                facets = new Dictionary<string, string>(StringComparer.Ordinal);
                byClient[clientId] = facets;
                discoveredOrder.Add(clientId);
            }

            facets[facet] = check.Status;
        }

        List<string> orderedIds = [];
        foreach (string known in CanonicalClientOrder)
        {
            if (byClient.ContainsKey(known))
            {
                orderedIds.Add(known);
            }
        }

        foreach (string extra in discoveredOrder)
        {
            if (!orderedIds.Contains(extra, StringComparer.Ordinal))
            {
                orderedIds.Add(extra);
            }
        }

        List<AiClientHealthItem> items = [];
        foreach (string clientId in orderedIds)
        {
            Dictionary<string, string> facets = byClient[clientId];
            AiClientHealthState state = ClassifyClientState(facets);
            string displayName = GetFriendlyClientName(clientId);
            string stateLabel = state switch
            {
                AiClientHealthState.Connected => UiStrings.SettingsHealthClientConnected,
                AiClientHealthState.NeedsRepair => UiStrings.SettingsHealthClientNeedsRepair,
                AiClientHealthState.NotInstalled => UiStrings.SettingsHealthClientNotInstalled,
                _ => UiStrings.SettingsHealthClientUnknown,
            };
            items.Add(new AiClientHealthItem(clientId, displayName, state, stateLabel));
        }

        return items;
    }

    /// <summary>Counts how many AI clients are cleanly connected.</summary>
    public int ConnectedClientCount => GetAiClients().Count(item => item.State == AiClientHealthState.Connected);

    /// <summary>Builds actionable plain-language remediation lines when specific faults are found.</summary>
    public IReadOnlyList<string> GetRemediationTips()
    {
        List<string> tips = [];

        if (GetAiClients().Any(client => client.State == AiClientHealthState.NeedsRepair))
        {
            tips.Add(UiStrings.SettingsHealthFixClients);
        }

        if (HasIssue("operations", "write_lock.state"))
        {
            tips.Add(UiStrings.SettingsHealthFixLock);
        }

        if (HasIssue("index", "index.present") ||
            HasIssue("index", "index.chunks") ||
            HasIssue("index", "index.fingerprint") ||
            HasIssue("index", "lexical.index"))
        {
            tips.Add(UiStrings.SettingsHealthFixIndex);
        }

        if (HasIssue("mcp", "mcp.handshake"))
        {
            tips.Add(UiStrings.SettingsHealthFixMcp);
        }

        return tips;
    }

    /// <summary>Formats every check line in stable diagnostic order for support expanders and clipboard export.</summary>
    public string RenderSupportText()
    {
        StringBuilder builder = new();
        builder.Append(CultureInfo.InvariantCulture, $"Cortex Doctor v{Version} (strictly read-only)");
        builder.AppendLine();
        builder.AppendLine();

        foreach (DoctorSection section in Sections)
        {
            builder.Append(CultureInfo.InvariantCulture, $"## {section.Title}");
            builder.AppendLine();
            foreach (DoctorCheck check in section.Checks)
            {
                builder.Append(CultureInfo.InvariantCulture, $"[{check.Status}] {check.Id}: {check.Message}");
                builder.AppendLine();
            }

            builder.AppendLine();
        }

        List<string> summaryParts = [];
        foreach (string status in ReportStatuses)
        {
            int count = Summary.Counts.TryGetValue(status, out int value) ? value : 0;
            summaryParts.Add(string.Create(CultureInfo.InvariantCulture, $"{status}={count}"));
        }

        builder.Append(CultureInfo.InvariantCulture, $"Summary: {string.Join(" ", summaryParts)}");
        builder.AppendLine();
        builder.Append(CultureInfo.InvariantCulture, $"Exit code: {Summary.ExitCode}");
        return builder.ToString();
    }

    /// <summary>Gets the user-friendly display name for a Cortex AI client identifier.</summary>
    public static string GetFriendlyClientName(string clientId) =>
        FriendlyClientNames.TryGetValue(clientId, out string? name) ? name : clientId;

    private bool HasIssue(string sectionId, string checkId)
    {
        DoctorSection? section = Sections.FirstOrDefault(
            item => string.Equals(item.Id, sectionId, StringComparison.Ordinal));
        if (section is null)
        {
            return false;
        }

        return section.Checks.Any(check =>
            string.Equals(check.Id, checkId, StringComparison.Ordinal) &&
            (string.Equals(check.Status, StatusFail, StringComparison.Ordinal) ||
             string.Equals(check.Status, StatusWarn, StringComparison.Ordinal)));
    }

    private static AiClientHealthState ClassifyClientState(Dictionary<string, string> facets)
    {
        facets.TryGetValue("binary", out string? binary);
        facets.TryGetValue("entry", out string? entry);
        facets.TryGetValue("paths", out string? paths);

        if (string.Equals(entry, StatusOk, StringComparison.Ordinal) &&
            string.Equals(paths, StatusOk, StringComparison.Ordinal))
        {
            return AiClientHealthState.Connected;
        }

        if (string.Equals(entry, StatusFail, StringComparison.Ordinal) ||
            string.Equals(paths, StatusFail, StringComparison.Ordinal))
        {
            return AiClientHealthState.NeedsRepair;
        }

        if (string.Equals(binary, StatusSkip, StringComparison.Ordinal) &&
            string.Equals(entry, StatusSkip, StringComparison.Ordinal))
        {
            return AiClientHealthState.NotInstalled;
        }

        return AiClientHealthState.Unknown;
    }

    private sealed record DoctorReportContract(
        [property: JsonPropertyName("schema_version")] int SchemaVersion,
        [property: JsonPropertyName("tool")] string? Tool,
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("read_only")] bool ReadOnly,
        [property: JsonPropertyName("generated_at_utc")] string? GeneratedAtUtc,
        [property: JsonPropertyName("summary")] DoctorSummaryContract? Summary,
        [property: JsonPropertyName("sections")] IReadOnlyList<DoctorSectionContract>? Sections);

    private sealed record DoctorSummaryContract(
        [property: JsonPropertyName("counts")] Dictionary<string, int>? Counts,
        [property: JsonPropertyName("failures")] int Failures,
        [property: JsonPropertyName("exit_code")] int ExitCode);

    private sealed record DoctorSectionContract(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("checks")] IReadOnlyList<DoctorCheckContract>? Checks);

    private sealed record DoctorCheckContract(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message);
}

/// <summary>Summary status counts and exit code of a doctor report.</summary>
public sealed record DoctorSummary(
    IReadOnlyDictionary<string, int> Counts,
    int Failures,
    int ExitCode);

/// <summary>One named section in a doctor diagnostic report.</summary>
public sealed record DoctorSection(
    string Id,
    string Title,
    IReadOnlyList<DoctorCheck> Checks);

/// <summary>One diagnostic check entry inside a doctor section.</summary>
public sealed record DoctorCheck(
    string Id,
    string Status,
    string Message);

/// <summary>Result of running `cortex register --yes --clients all --json`.</summary>
public sealed class ClientRegistrationReport
{
    private const int SupportedSchemaVersion = 1;
    private const string ExpectedAction = "register";

    private static readonly JsonSerializerOptions ContractJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
    };

    /// <summary>Initializes a validated registration report.</summary>
    public ClientRegistrationReport(
        int schemaVersion,
        bool allSuccessful,
        int registeredCount,
        int failedCount,
        int skippedCount,
        IReadOnlyList<ClientRegistrationItem> clients)
    {
        SchemaVersion = schemaVersion;
        AllSuccessful = allSuccessful;
        RegisteredCount = registeredCount;
        FailedCount = failedCount;
        SkippedCount = skippedCount;
        Clients = clients;
    }

    /// <summary>Gets the contract schema version.</summary>
    public int SchemaVersion { get; }

    /// <summary>Gets whether every selected client succeeded or was absent.</summary>
    public bool AllSuccessful { get; }

    /// <summary>Gets how many clients are registered.</summary>
    public int RegisteredCount { get; }

    /// <summary>Gets how many clients failed registration.</summary>
    public int FailedCount { get; }

    /// <summary>Gets how many clients were skipped because they are not installed.</summary>
    public int SkippedCount { get; }

    /// <summary>Gets per-client outcomes.</summary>
    public IReadOnlyList<ClientRegistrationItem> Clients { get; }

    /// <summary>Parses and validates a `cortex register --yes --clients all --json` document.</summary>
    public static ClientRegistrationReport Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new CortexCliContractException("Cortex register returned an empty document.");
        }

        RegistrationContract? contract;
        try
        {
            contract = JsonSerializer.Deserialize<RegistrationContract>(json, ContractJsonOptions);
        }
        catch (JsonException exception)
        {
            throw new CortexCliContractException("Cortex register returned invalid JSON.", exception);
        }

        if (contract is null ||
            contract.SchemaVersion != SupportedSchemaVersion ||
            !string.Equals(contract.Action, ExpectedAction, StringComparison.Ordinal) ||
            contract.RegisteredCount < 0 ||
            contract.FailedCount < 0 ||
            contract.SkippedCount < 0 ||
            contract.Clients is null)
        {
            throw new CortexCliContractException("Cortex register returned an incompatible contract.");
        }

        List<ClientRegistrationItem> items = [];
        foreach (RegistrationClientContract item in contract.Clients)
        {
            if (string.IsNullOrWhiteSpace(item.Name) ||
                string.IsNullOrWhiteSpace(item.Status) ||
                item.Message is null)
            {
                throw new CortexCliContractException("Cortex register returned a malformed client entry.");
            }

            items.Add(new ClientRegistrationItem(
                item.Name,
                DoctorReport.GetFriendlyClientName(item.Name),
                item.Status,
                item.Message,
                item.Successful));
        }

        return new ClientRegistrationReport(
            contract.SchemaVersion,
            contract.AllSuccessful,
            contract.RegisteredCount,
            contract.FailedCount,
            contract.SkippedCount,
            items);
    }

    private sealed record RegistrationContract(
        [property: JsonPropertyName("schema_version")] int SchemaVersion,
        [property: JsonPropertyName("action")] string? Action,
        [property: JsonPropertyName("all_successful")] bool AllSuccessful,
        [property: JsonPropertyName("registered_count")] int RegisteredCount,
        [property: JsonPropertyName("failed_count")] int FailedCount,
        [property: JsonPropertyName("skipped_count")] int SkippedCount,
        [property: JsonPropertyName("clients")] IReadOnlyList<RegistrationClientContract>? Clients);

    private sealed record RegistrationClientContract(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("successful")] bool Successful);
}

/// <summary>One client entry inside a registration outcome report.</summary>
public sealed record ClientRegistrationItem(
    string ClientId,
    string DisplayName,
    string Status,
    string Message,
    bool Successful);
