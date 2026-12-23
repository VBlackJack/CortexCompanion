// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Gives Search the typed server settings that Settings has read.</summary>
public sealed partial class SettingsViewModel
{
    /// <summary>Gets the server values of the latest valid reading, otherwise null.</summary>
    /// <remarks>Each reading is notified through <see cref="HomeServerModeText"/>.</remarks>
    public ServerConfigValues? ServerConfig =>
        _serverConfigSnapshot is { IsValid: true } snapshot ? snapshot.Values : null;
}
