// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace CortexCompanion.Controls;

/// <summary>
/// A text that screen readers still find when it is drawn by a control template, where an
/// ordinary <see cref="TextBlock"/> is left out of the UI Automation control view.
/// </summary>
public sealed class ReadableTextBlock : TextBlock
{
    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new ReadableTextBlockAutomationPeer(this);

    private sealed class ReadableTextBlockAutomationPeer(TextBlock owner) : TextBlockAutomationPeer(owner)
    {
        protected override bool IsControlElementCore() => true;
    }
}
