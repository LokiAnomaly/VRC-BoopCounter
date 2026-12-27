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
        var special = config.OverlaySpecial && config.ShowSpecialNumberMessages
            ? ChatboxFormatter.SpecialNote(stats.DailyBoops, config.SpecialNumbers)
              ?? ChatboxFormatter.SpecialNote(stats.LifetimeBoops, config.SpecialNumbers)
            : null;
        if (!(config.OverlayCombo && newLevel) && special == null && !config.OverlayEveryBoop) return null;

        // Laid out like the chatbox: a running combo on top, then the counts, then the special message.
        var combo = config.OverlayCombo && level > 0 ? ChatboxFormatter.ComboLine(comboCount, config.ComboMessages) : null;
        var content = $"Today: {stats.DailyBoops}   Total: {stats.LifetimeBoops}";
        if (special != null) content += "\n" + special;
        return new OverlayNotification(combo ?? "Boop!", content, combo != null || special != null);
    }
}
