namespace BoopCounter.Net;

/// <summary>The program's icon as a 64 pixel PNG, in base64. OVR Toolkit wants one with each notification.</summary>
internal static class OverlayIcon
{
    public const string Png =
        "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";
}
