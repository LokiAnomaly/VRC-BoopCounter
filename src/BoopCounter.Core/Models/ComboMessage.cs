namespace BoopCounter.Models;

/// <summary>A line put on top of the chatbox while boops arrive quickly.</summary>
public sealed class ComboMessage
{
    /// <summary>How many boops within the time window it takes.</summary>
    public int Boops { get; set; }
    /// <summary>{combo} is replaced by the number of boops in the window.</summary>
    public string Message { get; set; } = "";

    public static List<ComboMessage> Defaults() => new()
    {
        new() { Boops = 5, Message = "Boop combo x{combo}!" },
        new() { Boops = 10, Message = "BOOP OVERLOAD x{combo}!" },
    };
}
