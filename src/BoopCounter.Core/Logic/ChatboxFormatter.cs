using System.Globalization;
using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>Builds the text shown in VRChat's chatbox.</summary>
public static class ChatboxFormatter
{
    private static readonly IReadOnlyList<SpecialNumber> DefaultRules = SpecialNumber.Defaults();

    public static string Format(BoopStats stats, bool showSpecial, IReadOnlyList<SpecialNumber>? rules = null)
    {
        var text = $"Today: {stats.DailyBoops}\nTotal Boops: {stats.LifetimeBoops}";
        // Today's count takes priority over the total.
        if (showSpecial && (SpecialNote(stats.DailyBoops, rules) ?? SpecialNote(stats.LifetimeBoops, rules)) is { } note)
            text += "\n" + note;
        return text;
    }

    /// <summary>The message of the first rule whose digits the count ends with, or null.</summary>
    public static string? SpecialNote(long n, IReadOnlyList<SpecialNumber>? rules = null)
    {
        var digits = n.ToString(CultureInfo.InvariantCulture);
        return (rules ?? DefaultRules).FirstOrDefault(r => digits.EndsWith(r.Ending, StringComparison.Ordinal))?.Message;
    }
}
