using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>Pure counting logic: increments, daily rollover, watermark. No I/O, so it is easy to test.</summary>
public sealed class BoopTracker
{
    private readonly BoopStats _stats;
    private readonly BoopConfig _config;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;

    public BoopTracker(BoopStats stats, BoopConfig config, TimeProvider? time = null, TimeZoneInfo? zone = null)
    {
        _stats = stats;
        _config = config;
        _time = time ?? TimeProvider.System;
        _zone = zone ?? TimeZoneInfo.Local;
        RollOverIfNeeded();
    }

    public BoopStats Stats => _stats;

    /// <summary>Records one boop and returns the updated stats.</summary>
    public BoopStats Register()
    {
        RollOverIfNeeded();
        _stats.LifetimeBoops++;
        _stats.DailyBoops++;
        if (_stats.DailyBoops > _stats.DailyBoopWatermark) _stats.DailyBoopWatermark = _stats.DailyBoops;
        return _stats;
    }

    public bool CanUndoReset => _stats.DailyResetUndo > 0;

    /// <summary>Sets today's count to zero. The total and the best day are not changed.</summary>
    public bool ResetToday()
    {
        RollOverIfNeeded();
        if (_stats.DailyBoops == 0) return false;
        _stats.DailyResetUndo = (_stats.DailyResetUndo ?? 0) + _stats.DailyBoops;
        _stats.DailyBoops = 0;
        return true;
    }

    /// <summary>Gives back what was reset today, on top of any boops counted since.</summary>
    public bool UndoReset()
    {
        RollOverIfNeeded();
        if (!CanUndoReset) return false;
        _stats.DailyBoops += _stats.DailyResetUndo!.Value;
        _stats.DailyBoopWatermark = Math.Max(_stats.DailyBoopWatermark, _stats.DailyBoops);
        _stats.DailyResetUndo = null;
        return true;
    }

    /// <summary>Starts a new day if the latest reset boundary is newer than the last recorded reset.</summary>
    public bool RollOverIfNeeded()
    {
        var boundary = LatestBoundary();
        long boundaryUnix = boundary.ToUnixTimeSeconds();
        if (_stats.LastResetTime >= boundaryUnix) return false;

        // Only a rollover directly after the previous period counts as "yesterday".
        bool consecutive = _stats.LastResetTime >= boundary.AddDays(-1).ToUnixTimeSeconds();
        _stats.YesterdaysDailyBoops = consecutive ? _stats.DailyBoops : 0;
        RecordFinishedDay();
        _stats.DailyBoops = 0;
        _stats.DailyResetUndo = null;
        _stats.LastResetTime = boundaryUnix;
        return true;
    }

    public const int HistoryDaysKept = 400;

    /// <summary>The last <paramref name="count"/> days, oldest first, ending with today. Days without boops are zero.</summary>
    public IReadOnlyList<(DateOnly Date, long Boops)> RecentDays(int count)
    {
        RollOverIfNeeded();
        var today = DateOf(_stats.LastResetTime);
        return Enumerable.Range(0, count)
            .Select(i => today.AddDays(i - count + 1))
            .Select(date => (date, (_stats.History?.GetValueOrDefault(Key(date)) ?? 0) + (date == today ? CurrentDayTotal : 0)))
            .ToList();
    }

    // A manual reset restarts the counter, but those boops still happened that day.
    private long CurrentDayTotal => _stats.DailyBoops + (_stats.DailyResetUndo ?? 0);

    private void RecordFinishedDay()
    {
        if (_stats.LastResetTime <= 0 || CurrentDayTotal <= 0) return;
        var history = _stats.History ??= new();
        var key = Key(DateOf(_stats.LastResetTime));
        history[key] = history.GetValueOrDefault(key) + CurrentDayTotal; // a changed reset hour can end a date twice
        while (history.Count > HistoryDaysKept) history.Remove(history.Keys.First());
    }

    private DateOnly DateOf(long unix) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unix), _zone).DateTime);

    private static string Key(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private DateTimeOffset LatestBoundary()
    {
        int hour = Math.Clamp(_config.ResetDailyBoopsAt, 0, 23);
        var local = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone);
        var candidate = new DateTime(local.Year, local.Month, local.Day, hour, 0, 0, DateTimeKind.Unspecified);
        if (local.DateTime < candidate) candidate = candidate.AddDays(-1);
        return new DateTimeOffset(candidate, _zone.GetUtcOffset(candidate));
    }
}
