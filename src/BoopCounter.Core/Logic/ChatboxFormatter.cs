using System.Globalization;
using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>Builds the text shown in VRChat's chatbox.</summary>
public static class ChatboxFormatter
{
    private static readonly IReadOnlyList<SpecialNumber> DefaultRules = SpecialNumber.Defaults();

    public static string Format(BoopStats stats, bool showSpecial, IReadOnlyList<SpecialNumber>? rules = null,
                                string? template = null, string? topLine = null)
    {
        var text = (template ?? BoopConfig.DefaultChatboxTemplate).Replace("\r\n", "\n")
            .Replace("{today}", stats.DailyBoops.ToString(CultureInfo.InvariantCulture))
            .Replace("{total}", stats.LifetimeBoops.ToString(CultureInfo.InvariantCulture))
            .Replace("{yesterday}", stats.YesterdaysDailyBoops.ToString(CultureInfo.InvariantCulture))
            .Replace("{best}", stats.DailyBoopWatermark.ToString(CultureInfo.InvariantCulture));
        // Today's count takes priority over the total.
        var note = showSpecial ? SpecialNote(stats.DailyBoops, rules) ?? SpecialNote(stats.LifetimeBoops, rules) : null;
        return Arrange(topLine, text, note);
    }

    /// <summary>
    /// Combo on top, the counts, the special message at the bottom. If that is too long for the chatbox,
    /// the counts text is shortened, so that both messages stay.
    /// </summary>
    private static string Arrange(string? top, string counts, string? bottom)
    {
        var above = top == null ? "" : top + "\n";
        var below = bottom == null ? "" : "\n" + bottom;
        var room = BoopConfig.ChatboxLimit - above.Length - below.Length;
        if (counts.Length > room && room > 0) counts = counts[..room].TrimEnd();
        var text = above + counts + below;
        // Only two very long messages together still do not fit.
        return text.Length <= BoopConfig.ChatboxLimit ? text : text[..BoopConfig.ChatboxLimit];
    }

    /// <summary>The message of the highest combo that <paramref name="count"/> boops reach, or null.</summary>
    public static string? ComboLine(int count, IReadOnlyList<ComboMessage> rules) =>
        rules.Where(r => count >= r.Boops).MaxBy(r => r.Boops)?.Message
            .Replace("{combo}", count.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// The message of the longest ending the count has, or null. The longest one, so that for example
    /// 42069 is not taken by 69, whatever the order of the list.
    /// </summary>
    public static string? SpecialNote(long n, IReadOnlyList<SpecialNumber>? rules = null)
    {
        var digits = n.ToString(CultureInfo.InvariantCulture);
        return (rules ?? DefaultRules).Where(r => digits.EndsWith(r.Ending, StringComparison.Ordinal))
            .MaxBy(r => r.Ending.Length)?.Message;
    }
}
