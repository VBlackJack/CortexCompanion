// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using CortexCompanion.Constants;

namespace CortexCompanion.Accessibility;

/// <summary>
/// Decides when a polled progress value deserves a screen-reader announcement.
/// </summary>
/// <remarks>
/// Progress text changes on every poll. Announcing each change floods a screen reader, so a
/// value is announced only on a phase change, when it crosses a percentage step, and once on
/// completion.
/// </remarks>
public sealed class ProgressAnnouncementThrottle
{
    private const int PercentScale = 100;
    private const int NoBucket = -1;
    private string? _phase;
    private int _bucket = NoBucket;
    private bool _completed;
    private bool _hasAnnounced;

    /// <summary>Forgets the last announcement so the next run announces from its start.</summary>
    public void Reset()
    {
        _phase = null;
        _bucket = NoBucket;
        _completed = false;
        _hasAnnounced = false;
    }

    /// <summary>Returns whether this observation should be announced, and remembers it when so.</summary>
    public bool ShouldAnnounce(string phase, int current, int total, bool completed)
    {
        ArgumentNullException.ThrowIfNull(phase);
        int bucket = total <= 0
            ? NoBucket
            : Math.Clamp(current, 0, total) * PercentScale / total / AppConstants.ProgressAnnouncementStepPercent;
        bool changed = !_hasAnnounced ||
            !string.Equals(phase, _phase, StringComparison.Ordinal) ||
            bucket > _bucket ||
            (completed && !_completed);
        if (!changed)
        {
            return false;
        }

        _hasAnnounced = true;
        _phase = phase;
        _bucket = bucket;
        _completed = completed;
        return true;
    }
}
