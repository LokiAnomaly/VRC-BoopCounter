using System;
using System.Collections.Generic;
using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>
/// Follows combos. One starts when the lowest combo level is reached within the time window.
/// From then on every boop counts, however long the combo gets, until none has come for the
/// hold time. Not saved: a combo does not outlive the program.
/// </summary>
public sealed class ComboTracker
{
    private readonly object _gate = new();
    private readonly Queue<long> _windowTimestamps = new();
    private readonly TimeProvider _time;

    private long _lastBoopTimestamp;
    private int _runningCount;

    public ComboTracker(TimeProvider? time = null) =>
        _time = time ?? TimeProvider.System;

    public readonly record struct ComboState(int Count, TimeSpan? RemainingHold);

    /// <summary>Current boop count in the active combo, or 0 if none is active.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _runningCount;
            }
        }
    }

    /// <summary>Call once for every counted boop.</summary>
    public ComboState? Register(BoopConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_gate)
        {
            long now = _time.GetTimestamp();
            ExpireIfNeededLocked(config, now);

            _lastBoopTimestamp = now;

            if (_runningCount > 0)
            {
                _runningCount++;
                return BuildStateLocked(config, now);
            }

            PruneWindowLocked(config.ComboSeconds, now);
            _windowTimestamps.Enqueue(now);

            int startThreshold = GetStartThreshold(config);
            if (_windowTimestamps.Count >= startThreshold)
            {
                _runningCount = _windowTimestamps.Count;
                _windowTimestamps.Clear();
                return BuildStateLocked(config, now);
            }

            return null;
        }
    }

    /// <summary>Returns the current combo state, expiring it if HoldSeconds has elapsed.</summary>
    public ComboState? GetActiveCombo(BoopConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_gate)
        {
            long now = _time.GetTimestamp();
            ExpireIfNeededLocked(config, now);
            return _runningCount > 0 ? BuildStateLocked(config, now) : null;
        }
    }

    /// <summary>Clears any active combo and recent starter timestamps.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _runningCount = 0;
            _lastBoopTimestamp = 0;
            _windowTimestamps.Clear();
        }
    }

    private void ExpireIfNeededLocked(BoopConfig config, long now)
    {
        if (_runningCount <= 0 || config.HoldSeconds <= 0)
            return;

        TimeSpan elapsed = _time.GetElapsedTime(_lastBoopTimestamp, now);
        if (elapsed >= TimeSpan.FromSeconds(config.HoldSeconds))
        {
            _runningCount = 0;
            _windowTimestamps.Clear();
        }
    }

    private void PruneWindowLocked(int comboSeconds, long now)
    {
        if (comboSeconds <= 0)
        {
            _windowTimestamps.Clear();
            return;
        }

        TimeSpan window = TimeSpan.FromSeconds(comboSeconds);
        while (_windowTimestamps.Count > 0 &&
               _time.GetElapsedTime(_windowTimestamps.Peek(), now) > window)
        {
            _windowTimestamps.Dequeue();
        }
    }

    private ComboState BuildStateLocked(BoopConfig config, long now)
    {
        if (config.HoldSeconds <= 0)
            return new ComboState(_runningCount, null);

        TimeSpan elapsed = _time.GetElapsedTime(_lastBoopTimestamp, now);
        TimeSpan hold = TimeSpan.FromSeconds(config.HoldSeconds);
        TimeSpan remaining = hold - elapsed;
        return new ComboState(_runningCount, remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero);
    }

    private static int GetStartThreshold(BoopConfig config)
    {
        if (config.ComboMessages is null || config.ComboMessages.Count == 0)
            return int.MaxValue;

        int min = int.MaxValue;
        foreach (var rule in config.ComboMessages)
        {
            if (rule is not null && rule.Boops < min)
                min = rule.Boops;
        }

        return min == int.MaxValue ? int.MaxValue : Math.Max(1, min);
    }
}
