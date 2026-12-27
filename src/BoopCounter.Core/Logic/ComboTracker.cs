using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>Remembers when the recent boops happened. Not saved: a combo does not outlive the program.</summary>
public sealed class ComboTracker
{
    private readonly Queue<long> _times = new();
    private readonly TimeProvider _time;

    public ComboTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    public void Register()
    {
        Prune();
        _times.Enqueue(_time.GetTimestamp());
    }

    /// <summary>Boops in the last <paramref name="seconds"/> seconds.</summary>
    public int Count(int seconds)
    {
        Prune();
        return _times.Count(t => _time.GetElapsedTime(t) < TimeSpan.FromSeconds(seconds));
    }

    private void Prune()
    {
        while (_times.TryPeek(out var oldest) && _time.GetElapsedTime(oldest) >= TimeSpan.FromSeconds(BoopConfig.MaxComboSeconds))
            _times.Dequeue();
    }
}
