// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Interfaces;

/// <summary>Confirms shared-server mode switches and daemon shutdowns before executing them.</summary>
public interface IServerModeConfirmationService
{
    /// <summary>Asks the user to confirm changing `[server].mode`.</summary>
    bool ConfirmModeChange(string targetModeLabel, bool daemonRunning);

    /// <summary>Asks the user to confirm stopping the running shared daemon.</summary>
    bool ConfirmStopDaemon(int? sessions, int? inFlight, bool? syncRunning);
}
