// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Interfaces;

/// <summary>Confirms destructive reset of the local usage metrics file.</summary>
public interface IUsageStatsConfirmationService
{
    /// <summary>Asks the user to confirm deleting local anonymized usage metrics.</summary>
    bool ConfirmReset();
}
