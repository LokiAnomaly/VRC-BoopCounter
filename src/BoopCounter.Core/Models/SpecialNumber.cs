namespace BoopCounter.Models;

/// <summary>A message that is added to the chatbox when a count ends with the given digits.</summary>
public sealed class SpecialNumber
{
    public string Ending { get; set; } = "";
    public string Message { get; set; } = "";

    public static List<SpecialNumber> Defaults() => new()
    {
        new() { Ending = "420", Message = "Blaze it!" },
        new() { Ending = "69", Message = "Nice." },
        new() { Ending = "621", Message = "Boop!" },
    };
}
