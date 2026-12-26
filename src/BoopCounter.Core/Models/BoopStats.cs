namespace BoopCounter.Models;

/// <summary>Persistent counters. JSON keys match the existing boops.json (version 2).</summary>
public sealed class BoopStats
{
    public int Version { get; set; } = 2;
    public long LifetimeBoops { get; set; }
    public long DailyBoops { get; set; }
    public long DailyBoopWatermark { get; set; }
    public long YesterdaysDailyBoops { get; set; }
    /// <summary>Unix seconds of the last daily rollover.</summary>
    public long LastResetTime { get; set; }
}
