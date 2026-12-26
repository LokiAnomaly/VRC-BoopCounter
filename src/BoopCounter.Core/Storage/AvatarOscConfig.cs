using System.Text.Json;

namespace BoopCounter.Storage;

/// <summary>
/// The per-avatar file VRChat writes to OSC\{userId}\Avatars\{avatarId}.json.
/// It holds the avatar's name and the parameters it sends.
/// </summary>
public sealed record AvatarOscConfig(string Name, IReadOnlyList<AvatarParameter> Parameters)
{
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow", "VRChat", "VRChat", "OSC");

    /// <summary>The newest readable file for this avatar, or null.</summary>
    public static AvatarOscConfig? Find(string root, string avatarId)
    {
        // The ID becomes part of a file name, so accept only the characters an ID can have.
        if (avatarId.Length == 0 || !avatarId.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')) return null;
        try
        {
            if (!Directory.Exists(root)) return null;
            var file = Directory.EnumerateDirectories(root)
                .Select(user => new FileInfo(Path.Combine(user, "Avatars", avatarId + ".json")))
                .Where(f => f.Exists)
                .MaxBy(f => f.LastWriteTimeUtc);
            return file is null ? null : Parse(File.ReadAllText(file.FullName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static AvatarOscConfig? Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;

        static string Text(JsonElement e, string key) =>
            e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()! : "";

        var parameters = new List<AvatarParameter>();
        if (root.TryGetProperty("parameters", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("output", out var output))
                    parameters.Add(new(Text(output, "address"), Text(output, "type")));
        return new(Text(root, "name"), parameters);
    }

    private const string Prefix = "/avatar/parameters/";

    public bool Sends(string parameter) =>
        Parameters.Any(p => p.Address == Prefix + parameter && p.Type == "Bool");

    /// <summary>Other on/off parameters with "boop" in the name, as suggestions.</summary>
    public IReadOnlyList<string> BoopLikeParameters() => Parameters
        .Where(p => p.Type == "Bool" && p.Address.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(p => p.Address[Prefix.Length..])
        .Where(n => n.Contains("boop", StringComparison.OrdinalIgnoreCase))
        .ToList();
}

/// <summary>One parameter the avatar sends: its OSC address and type.</summary>
public sealed record AvatarParameter(string Address, string Type);
