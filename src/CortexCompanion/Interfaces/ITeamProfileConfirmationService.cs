// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.Interfaces;

/// <summary>Confirms team-profile import based on its validated dry-run preview.</summary>
public interface ITeamProfileConfirmationService
{
    /// <summary>Presents the dry-run change summary and confirms applying the profile.</summary>
    bool ConfirmApply(TeamProfileApplyResult preview, bool replaceExistingSpaces);
}
