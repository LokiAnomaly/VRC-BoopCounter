using BoopCounter.Models;
using BoopCounter.Net;

namespace BoopCounter.Logic;

/// <summary>Decides which boops are worth a pop-up in the headset, and what it says.</summary>
public sealed class OverlayAlerts
{
    private int _announced; // the highest combo already shown in the current run

    /// <summary>Call once for every counted boop. Null if there is nothing to show.</summary>
    public OverlayNotification? ForBoop(BoopConfig config, BoopStats stats, int comboCount)
    {
        // A combo is shown when a new level is reached, not again for every boop that stays on it.
        var level = config.ShowComboMessages
            ? config.ComboMessages.Where(r => comboCount >= r.Boops).Select(r => r.Boops).DefaultIfEmpty(0).Max()
            : 0;
        var newLevel = level > _announced;
        _announced = level == 0 ? 0 : Math.Max(level, _announced);

        if (!config.XsOverlayEnabled && !config.OvrToolkitEnabled) return null;
        var combo = config.OverlayCombo && newLevel ? ChatboxFormatter.ComboLine(comboCount, config.ComboMessages) : null;
        var special = config.OverlaySpecial && config.ShowSpecialNumberMessages
            ? ChatboxFormatter.SpecialNote(stats.DailyBoops, config.SpecialNumbers)
              ?? ChatboxFormatter.SpecialNote(stats.LifetimeBoops, config.SpecialNumbers)
            : null;
        if (combo == null && special == null && !config.OverlayEveryBoop) return null;

        var counts = $"Today: {stats.DailyBoops}   Total: {stats.LifetimeBoops}";
        var content = combo != null && special != null ? special + "\n" + counts : counts;
        return new OverlayNotification(combo ?? special ?? "Boop!", content, combo != null || special != null);
    }
}
