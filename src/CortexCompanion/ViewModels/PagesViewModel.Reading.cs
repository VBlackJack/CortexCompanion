// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Logging;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

public sealed partial class PagesViewModel
{
    private bool _firstReadEnded;
    private int _fullReads;

    // Grows with every change, update or full read: an older answer of a silent read is then dropped.
    private int _sourceWork;
    private string? _triedGeneration;

    /// <summary>Gets whether the sources of a usable Cortex are still to be read for the first time.</summary>
    public bool IsFirstSourceReadPending =>
        !_firstReadEnded && _cliClient is not null && HasConfluenceConfiguration;

    /// <summary>Gets the latest read started without the user, completed when there was none.</summary>
    internal Task SilentRead { get; private set; } = Task.CompletedTask;

    private void EndFirstRead()
    {
        if (!_firstReadEnded)
        {
            _firstReadEnded = true;
            OnPropertyChanged(nameof(IsFirstSourceReadPending));
        }
    }

    private void TakeSourceStatus(SourceStatusContract? status)
    {
        _sourceStatus = status;
        if (status is { SelectionCurrent: true }) { SourceAdded = false; }
        else if (status is not null) { SourceAdded = true; }
        NotifySourceState();
    }

    // Documents downloaded since the last read make its report old: it is read again, once.
    private void ReadNewGenerationIfNeeded()
    {
        string? published = _indexEvidence is { HasPublishedGeneration: true } evidence ? evidence.Published : null;
        if (!_firstReadEnded || _cliClient is null || IsReadOnly || !HasConfluenceConfiguration ||
            _fullReads > 0 || IsBusy || IsApplyingSources ||
            string.IsNullOrEmpty(published) ||
            published == _sourceStatus?.GenerationId || published == _triedGeneration)
        {
            return;
        }

        _triedGeneration = published;
        SilentRead = ReadStatusSilentlyAsync(_sourceWork);
    }

    // Writes the status alone: no loading line, no message, no change to the list or to a form.
    private async Task ReadStatusSilentlyAsync(int startedAt) => await _reads.RunAsync(async () =>
    {
        try
        {
            if (startedAt != _sourceWork)
            {
                return false;
            }

            ConfluenceCliResult<SourceStatusContract> result =
                await _cliClient!.GetSourceStatusAsync(CancellationToken.None);
            if (startedAt != _sourceWork)
            {
                return false;
            }

            if (!result.IsSuccess || result.Value is null)
            {
                FileLogger.Warn($"The state of the sources could not be read again (exit {result.ExitCode})");
                return false;
            }

            TakeSourceStatus(result.Value);
            return true;
        }
        catch (Exception exception)
        {
            // Nobody asked for this read: whatever stops it is logged and the last report stays.
            FileLogger.Error("The state of the sources could not be read again", exception);
            return false;
        }
    });
}
