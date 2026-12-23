// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Models;

/// <summary>Names a place inside a page that a link can lead to.</summary>
public enum PageSection
{
    /// <summary>The top of the page.</summary>
    None,

    /// <summary>The documents folder.</summary>
    DocumentsFolder,

    /// <summary>The AI tools connected to Cortex.</summary>
    AiTools,

    /// <summary>The Confluence access token.</summary>
    ConfluenceToken,

    /// <summary>The folders of the sections.</summary>
    Sections,

    /// <summary>The shared service.</summary>
    SharedService,

    /// <summary>The connection to Cortex.</summary>
    CortexConnection,

    /// <summary>Adding Confluence pages.</summary>
    AddConfluencePages,

    /// <summary>Connecting to Confluence again.</summary>
    ReconnectConfluence,
}
