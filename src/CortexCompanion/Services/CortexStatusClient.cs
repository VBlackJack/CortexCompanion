// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.Services;

/// <summary>Invokes `cortex status --json` and reads its report tolerantly.</summary>
public sealed class CortexStatusClient : ICortexStatusClient
{
    private const int SupportedContractVersion = 1;
    private readonly IProcessRunner _processRunner;

    /// <summary>Initializes the client with a bounded process runner.</summary>
    public CortexStatusClient(IProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    /// <inheritdoc />
    public async Task<CortexStatusReading> GetAsync(
        string cliPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        try
        {
            ProcessRunResult result = await _processRunner.RunAsync(
                new ProcessRequest(cliPath, ["status", "--json"], timeout, AppConstants.MaxProcessOutputCharacters),
                cancellationToken);
            return Read(result);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            FileLogger.Error("Cortex status could not be read", exception);
            return Failed();
        }
    }

    private static CortexStatusReading Read(ProcessRunResult result)
    {
        if (result.TimedOut || result.OutcomeUnknown || result.LaunchError is not null || result.ExitCode is null)
        {
            FileLogger.Warn($"Cortex status gave no answer (timed out: {result.TimedOut})");
            return Failed();
        }

        string output = result.StandardOutput.Trim();
        if (!output.StartsWith('{'))
        {
            // An older Cortex refuses the command: no report and a failure exit code.
            FileLogger.Warn($"Cortex status returned no report, exit code {result.ExitCode}");
            return result.ExitCode == AppConstants.CliExitSuccess ? Failed() : Unsupported();
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            JsonElement root = document.RootElement;
            if (Number(root, "contract_version") != SupportedContractVersion)
            {
                return Unsupported();
            }

            if (Text(root, "state") is not string state)
            {
                FileLogger.Warn("Cortex status report has no state");
                return Failed();
            }

            return new(CortexStatusOutcome.Available, Project(root, state));
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            FileLogger.Error("Cortex status report is damaged", exception);
            return Failed();
        }
    }

    private static CortexStatusReading Failed() => new(CortexStatusOutcome.Failed, null);

    private static CortexStatusReading Unsupported() => new(CortexStatusOutcome.Unsupported, null);

    private static CortexStatusSnapshot Project(JsonElement root, string state)
    {
        JsonElement? folder = Child(root, "knowledge_base");
        JsonElement? index = Child(root, "index");
        JsonElement? last = Child(root, "last_update");
        JsonElement? changes = Child(root, "changes");
        JsonElement? unreadable = Child(root, "unreadable");
        JsonElement? rebuild = Child(root, "rebuild");
        JsonElement? confluence = Child(root, "confluence");
        return new CortexStatusSnapshot(ParseState(state))
        {
            CheckedAt = Date(root, "checked_at"),
            CortexVersion = Text(root, "cortex_version"),
            KnowledgeBasePath = folder is { } path ? Text(path, "path") : null,
            KnowledgeBaseExists = folder is { } exists && Flag(exists, "exists"),
            KnowledgeBaseOrigin = folder is { } origin ? Text(origin, "origin") : null,
            KnowledgeBaseMode = folder is { } mode ? Text(mode, "mode") : null,
            Sections = folder is { } sections ? Texts(sections, "sections") : [],
            IndexPresent = index is { } present && Flag(present, "present"),
            Documents = index is { } documents ? Number(documents, "documents") : null,
            Passages = index is { } passages ? Number(passages, "passages") : null,
            LastUpdate = last is { } update
                ? new(Date(update, "started_at"), Date(update, "completed_at"), Text(update, "result"),
                    Text(update, "section"), Text(update, "recommendation"))
                : null,
            LastUsableUpdateAt = Date(root, "last_usable_update_at"),
            UpdateInProgress = Flag(root, "update_in_progress"),
            Changes = changes is { } found
                ? new(Flag(found, "complete"), Number(found, "added") ?? 0, Number(found, "modified") ?? 0,
                    Number(found, "removed") ?? 0, Texts(found, "samples"))
                : null,
            UnreadableCount = unreadable is { } count ? Number(count, "count") ?? 0 : 0,
            UnreadableSamples = unreadable is { } samples ? Texts(samples, "samples") : [],
            MissingSections = Texts(root, "sections_missing"),
            ConfigurationChanged = Flag(root, "configuration_changed"),
            RebuildRequired = rebuild is { } required && Flag(required, "required"),
            RebuildReasons = rebuild is { } reasons ? Texts(reasons, "reasons") : [],
            RebuildDocuments = rebuild is { } total ? Number(total, "documents") ?? 0 : 0,
            Confluence = confluence is { } pages
                ? new(Text(pages, "published"), Text(pages, "indexed"), Flag(pages, "pending"))
                : null,
            ServiceConfiguration = Text(root, "service_configuration"),
            Notices = Notices(root),
        };
    }

    private static CortexIndexState ParseState(string state) => state switch
    {
        "current" => CortexIndexState.Current,
        "outdated" => CortexIndexState.Outdated,
        "never" => CortexIndexState.Never,
        "rebuild_required" => CortexIndexState.RebuildRequired,
        "no_folder" => CortexIndexState.NoFolder,
        "folder_missing" => CortexIndexState.FolderMissing,
        "configuration_invalid" => CortexIndexState.ConfigurationInvalid,
        _ => CortexIndexState.Unknown,
    };

    private static List<CortexStatusNotice> Notices(JsonElement root)
    {
        List<CortexStatusNotice> notices = [];
        if (root.TryGetProperty("notices", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in list.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && Text(item, "code") is string code)
                {
                    notices.Add(new(code, Text(item, "detail")));
                }
            }
        }

        return notices;
    }

    private static JsonElement? Child(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Object ? value : null;

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string[] Texts(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()!)]
            : [];

    private static int? Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out int number) ? number : null;

    private static bool Flag(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static DateTimeOffset? Date(JsonElement parent, string name) =>
        DateTimeOffset.TryParse(Text(parent, name), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset date)
            ? date : null;
}
