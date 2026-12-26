using BoopCounter.Models;

namespace BoopCounter.Logic;

/// <summary>Builds the text shown in VRChat's chatbox.</summary>
public static class ChatboxFormatter
{
    public static string Format(BoopStats stats, bool showSpecial)
    {
        var text = $"Today: {stats.DailyBoops}\nTotal Boops: {stats.LifetimeBoops}";
        if (showSpecial && SpecialNote(stats.DailyBoops) is { } note) text += "\n" + note;
        else if (showSpecial && SpecialNote(stats.LifetimeBoops) is { } note2) text += "\n" + note2;
        return text;
    }

    public static string? SpecialNote(long n) => (n % 1000 == 420, n % 100 == 69, n % 1000 == 621) switch
    {
        (true, _, _) => "Blaze it!",
        (_, true, _) => "Nice.",
        (_, _, true) => "Boop!",
        _ => null,
    };
}
