// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Localization;
using CortexCompanion.Models;

namespace CortexCompanion.ViewModels;

/// <summary>Gives each change one owner of the busy flag and keeps the banner true when it is abandoned.</summary>
public sealed partial class SettingsViewModel
{
    // Every status written has a number: the latest one of a change in progress is remembered.
    private int _statusNumber;
    private int _shortStatusNumber;

    // The flag and the short text are set before the first wait. The flag is released once, before
    // any read that follows the change: during that read another change may own it.
    private async Task<T> RunChangeAsync<T>(string shortText, Func<StatusView, Task<T>> change)
    {
        StatusView previous = CaptureStatus();
        IsBusy = true;
        try
        {
            SetShortStatus(shortText);
            return await change(previous);
        }
        catch
        {
            RestoreStatus(previous);
            throw;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private StatusView CaptureStatus() => new(StatusMessage, StatusSeverity, _isStatusQuiet, _isStatusDismissed);

    // A text that only says what the change is doing: it goes away if the change is abandoned.
    private void SetShortStatus(string shortText)
    {
        SetStatus(shortText, StatusSeverity.Info);
        _shortStatusNumber = _statusNumber;
    }

    // Puts back what was there before an abandoned change, unless something else was said since.
    private void RestoreStatus(StatusView previous)
    {
        if (_statusNumber == _shortStatusNumber)
        {
            SetStatus(previous.Message, previous.Severity, previous.IsQuiet, previous.IsDismissed);
        }
    }

    private sealed record StatusView(string Message, StatusSeverity Severity, bool IsQuiet, bool IsDismissed);
}
