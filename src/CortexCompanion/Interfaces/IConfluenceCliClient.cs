// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.Interfaces;

/// <summary>Abstracts the frozen Cortex Pages and Resolve CLI surface.</summary>
public interface IConfluenceCliClient
{
    /// <summary>Reads a complete allowlisted remote tree when supported by the paired CLI.</summary>
    Task<ConfluenceCliResult<SourceCatalogContract>> GetCatalogAsync(string spaceKey, CancellationToken cancellationToken) =>
        Task.FromResult(new ConfluenceCliResult<SourceCatalogContract>(CortexExitCode.Error, null, string.Empty, false, null));

    /// <summary>Reads a complete allowlisted remote tree while streaming validated progress records.</summary>
    Task<ConfluenceCliResult<SourceCatalogContract>> GetCatalogAsync(
        string spaceKey,
        Action<SyncProgressRecord>? onProgress,
        CancellationToken cancellationToken) =>
        GetCatalogAsync(spaceKey, cancellationToken);

    /// <summary>Reads local publication evidence without remote access.</summary>
    Task<ConfluenceCliResult<SourceStatusContract>> GetSourceStatusAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ConfluenceCliResult<SourceStatusContract>(CortexExitCode.Error, null, string.Empty, false, null));

    /// <summary>Reads the local Pages contract without credential or network access.</summary>
    Task<ConfluenceCliResult<PagesContract>> GetPagesAsync(CancellationToken cancellationToken);

    /// <summary>Resolves one user-provided page reference through the Cortex CLI.</summary>
    Task<ConfluenceCliResult<ResolvedPageContract>> ResolveAsync(
        string reference,
        CancellationToken cancellationToken);

    /// <summary>Measures all collection scopes for one page before any selection write.</summary>
    Task<ConfluenceCliResult<ScopePreviewContract>> PreviewAsync(
        string reference,
        CancellationToken cancellationToken);
}
