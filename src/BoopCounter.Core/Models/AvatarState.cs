namespace BoopCounter.Models;

/// <summary>What OSC has told us about the avatar in use.</summary>
public sealed class AvatarState
{
    /// <summary>ID from /avatar/change, or null if VRChat has not reported one yet.</summary>
    public string? Id { get; set; }

    /// <summary>Name of the boop parameter last received from this avatar, or null.</summary>
    public string? ReceivedParameter { get; set; }
}
