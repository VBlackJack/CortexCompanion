// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Interfaces;

/// <summary>Copies user-requested text to the system clipboard behind a testable interface.</summary>
public interface IClipboardService
{
    /// <summary>Writes plain text to the clipboard.</summary>
    void SetText(string text);
}
