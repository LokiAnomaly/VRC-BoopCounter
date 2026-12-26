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

    /// <summary>Starts a new day if the latest reset boundary is newer than the last recorded reset.</summary>
    public bool RollOverIfNeeded()
    {
        var boundary = LatestBoundary();
        long boundaryUnix = boundary.ToUnixTimeSeconds();
        if (_stats.LastResetTime >= boundaryUnix) return false;

        // Only a rollover directly after the previous period counts as "yesterday".
        bool consecutive = _stats.LastResetTime >= boundary.AddDays(-1).ToUnixTimeSeconds();
        _stats.YesterdaysDailyBoops = consecutive ? _stats.DailyBoops : 0;
        _stats.DailyBoops = 0;
        _stats.LastResetTime = boundaryUnix;
        return true;
    }

    private DateTimeOffset LatestBoundary()
    {
        int hour = Math.Clamp(_config.ResetDailyBoopsAt, 0, 23);
        var local = TimeZoneInfo.ConvertTime(_time.GetUtcNow(), _zone);
        var candidate = new DateTime(local.Year, local.Month, local.Day, hour, 0, 0, DateTimeKind.Unspecified);
        if (local.DateTime < candidate) candidate = candidate.AddDays(-1);
        return new DateTimeOffset(candidate, _zone.GetUtcOffset(candidate));
    }
}
