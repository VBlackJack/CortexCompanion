// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Holds the section a page is asked to show until its view takes it.</summary>
public sealed class SectionRequest
{
    private PageSection _pending;

    /// <summary>Raised when a section is asked for.</summary>
    public event EventHandler? Requested;

    /// <summary>Asks the page to show a section.</summary>
    public void Request(PageSection section)
    {
        _pending = section;
        Requested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Returns the section asked for and forgets it, so that a view loaded after the request still
    /// finds it, once.
    /// </summary>
    public PageSection Take()
    {
        PageSection pending = _pending;
        _pending = PageSection.None;
        return pending;
    }
}
