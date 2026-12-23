// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Diagnostics;

namespace CortexCompanion.Services;

/// <summary>Prepares what Windows opens for the user: a page, a folder or a document.</summary>
internal static class ShellLauncher
{
    /// <summary>
    /// Builds a shell start whose working directory is the user profile: an opened program would
    /// otherwise keep the folder of Companion in use, which blocks its update or removal.
    /// </summary>
    public static ProcessStartInfo CreateStartInfo(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return new ProcessStartInfo(fileName)
        {
            UseShellExecute = true,
            WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
    }
}
