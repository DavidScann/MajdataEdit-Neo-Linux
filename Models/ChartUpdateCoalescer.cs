using System;

namespace MajdataEdit_Neo.Models;

/// <summary>
/// Coalesces chart Update pushes while the user types: at most one push per
/// <see cref="MinInterval"/>, plus a trailing push for the final state.
/// Time is supplied by the caller so the policy stays unit-testable.
/// </summary>
public sealed class ChartUpdateCoalescer
{
    private readonly TimeSpan _minInterval;
    private string? _lastPushed;
    private TimeSpan _lastPushedAt;
    private bool _hasPushed;
    private string? _pending;
    private TimeSpan _pendingAt;

    public ChartUpdateCoalescer(TimeSpan minInterval)
    {
        if (minInterval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(minInterval), minInterval, "Interval must be positive.");
        _minInterval = minInterval;
    }

    public TimeSpan MinInterval => _minInterval;

    /// <summary>
    /// A change with this payload signature is ready. Returns true when it must
    /// be pushed immediately; otherwise it is held as the pending trailing push.
    /// </summary>
    public bool Request(string payload, TimeSpan now)
    {
        if (_hasPushed && payload == _lastPushed)
        {
            _pending = null;
            return false;
        }

        if (!_hasPushed || now - _lastPushedAt >= _minInterval)
        {
            _pending = null;
            MarkPushed(payload, now);
            return true;
        }

        _pending = payload;
        _pendingAt = now;
        return false;
    }

    /// <summary>Delay until the pending payload may be pushed; null when none is pending.</summary>
    public TimeSpan? PendingDelay(TimeSpan now)
    {
        if (_pending is null)
            return null;

        var remaining = _minInterval - (now - _lastPushedAt);
        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    /// <summary>
    /// Returns the pending payload when it is due and marks it pushed; null
    /// when nothing is due (yet).
    /// </summary>
    public string? TakeDue(TimeSpan now)
    {
        if (_pending is null || now - _lastPushedAt < _minInterval)
            return null;

        var payload = _pending;
        MarkPushed(payload, now);
        return payload;
    }

    /// <summary>
    /// Records a push that bypassed <see cref="Request"/> (e.g. a forced send).
    /// <paramref name="sentAt"/> is the time the send started: a payload that
    /// was requested while the send was in flight is newer and stays pending.
    /// </summary>
    public void MarkPushed(string payload, TimeSpan sentAt)
    {
        _lastPushed = payload;
        _lastPushedAt = sentAt;
        _hasPushed = true;
        if (_pending is not null && _pendingAt <= sentAt)
            _pending = null;
    }
}
