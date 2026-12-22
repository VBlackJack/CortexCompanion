// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Models;

/// <summary>States how a message shown to the user must be read, independently of its colour.</summary>
public enum StatusSeverity
{
    /// <summary>Neutral information or an operation in progress.</summary>
    Info,

    /// <summary>The requested action is done.</summary>
    Success,

    /// <summary>Done with a reservation, or something remains to be done by the user.</summary>
    Warning,

    /// <summary>The requested action failed.</summary>
    Error,
}
