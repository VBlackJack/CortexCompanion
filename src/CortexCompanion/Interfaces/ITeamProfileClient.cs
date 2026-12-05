// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Validates, exports, and applies non-secret Cortex team profiles through the JSON CLI contract.</summary>
public interface ITeamProfileClient
{
    /// <summary>Validates a profile TOML file without modifying local configuration.</summary>
    Task<TeamProfileValidationResult> ValidateAsync(
        string cliPath,
        string profilePath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Exports non-secret local settings into a target profile TOML file.</summary>
    Task<TeamProfileExportResult> ExportAsync(
        string cliPath,
        string outputPath,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);

    /// <summary>Previews or applies a validated team profile with optional Confluence space replacement.</summary>
    /// <remarks>
    /// A dry run always reports the Confluence connection fields the profile would change and is
    /// never refused for changing them. A real apply is refused for such a change unless
    /// <paramref name="allowConnectionChange"/> is true, which callers set only after the user
    /// confirmed the previewed change; it is ignored for a dry run.
    /// </remarks>
    Task<TeamProfileApplyResult> ApplyAsync(
        string cliPath,
        string profilePath,
        bool dryRun,
        bool replaceSpaces,
        bool allowConnectionChange,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}
