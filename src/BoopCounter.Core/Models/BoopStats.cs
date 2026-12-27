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

    /// <summary>Boops removed by a manual reset today, kept so that it can be undone. Null if there is nothing to undo.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? DailyResetUndo { get; set; }

    /// <summary>Boops of finished days, keyed by date (yyyy-MM-dd). Today is not included until it ends.</summary>
    public SortedDictionary<string, long>? History { get; set; }
}
