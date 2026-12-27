namespace BoopCounter.Models;

/// <summary>Settings. JSON keys are snake_case and match the existing boop_config.json (version 2).</summary>
public sealed class BoopConfig
{
    public int Version { get; set; } = 2;
    public string ReceiveAddress { get; set; } = "127.0.0.1";
    public int ReceivePort { get; set; } = 9002;
    public string SendAddress { get; set; } = "127.0.0.1";
    public int SendPort { get; set; } = 9000;

    /// <summary>Local hour of day (0-23) at which the daily counter rolls over.</summary>
    public int ResetDailyBoopsAt { get; set; } = 0;
    public bool ShowSpecialNumberMessages { get; set; } = true;
    public int SecondsToHideTheMessageBoxIn { get; set; } = 4;

    public bool MinimizeToTray { get; set; } = true;
    /// <summary>Start in the notification area, without showing the window.</summary>
    public bool StartMinimized { get; set; }

    public const string DefaultChatboxTemplate = "Today: {today}\nTotal Boops: {total}";
    /// <summary>Chatbox text. {today}, {total}, {yesterday} and {best} are replaced by the counts.</summary>
    public string ChatboxTemplate { get; set; } = DefaultChatboxTemplate;

    /// <summary>VRChat's chatbox limit.</summary>
    public const int ChatboxLimit = 144;

    public const int MaxMessageLength = 100;
    /// <summary>The longest matching ending wins. Absent from older files, so the defaults apply.</summary>
    public List<SpecialNumber> SpecialNumbers { get; set; } = SpecialNumber.Defaults();

    /// <summary>Off by default, so that the chatbox only changes when asked for.</summary>
    public bool ShowComboMessages { get; set; }
    /// <summary>The time within which boops count towards a combo.</summary>
    public int ComboSeconds { get; set; } = 10;
    public const int MinComboSeconds = 5, MaxComboSeconds = 120;
    /// <summary>How long an active combo stays alive after the last boop (seconds). 0 or less disables expiration.</summary>
    public int HoldSeconds { get; set; } = 15;
    public const int MinHoldSeconds = 0, MaxHoldSeconds = 600;
    /// <summary>The highest number of boops reached wins.</summary>
    public List<ComboMessage> ComboMessages { get; set; } = ComboMessage.Defaults();

    /// <summary>Pop-ups in the headset through XSOverlay or OVR Toolkit. Only the wearer sees them.</summary>
    public bool XsOverlayEnabled { get; set; }
    public bool XsOverlaySound { get; set; } = true;
    public bool OvrToolkitEnabled { get; set; }
    public bool OvrToolkitWrist { get; set; }
    /// <summary>Which boops get a pop-up, in either program.</summary>
    public bool OverlayEveryBoop { get; set; }
    public bool OverlaySpecial { get; set; } = true;
    public bool OverlayCombo { get; set; } = true;

    // Optional extras (absent from older files; defaults apply).
    /// <summary>Avatar parameter that goes true when the avatar is booped.</summary>
    public string BoopParameter { get; set; } = "OSCBoop";

    /// <summary>Returns human-readable problems; empty means the config is usable.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!System.Net.IPAddress.TryParse(ReceiveAddress, out _)) errors.Add($"'{ReceiveAddress}' is not a valid receive IP address.");
        if (!System.Net.IPAddress.TryParse(SendAddress, out _)) errors.Add($"'{SendAddress}' is not a valid send IP address.");
        if (ReceivePort is < 1 or > 65535) errors.Add("Receive port must be 1-65535.");
        if (SendPort is < 1 or > 65535) errors.Add("Send port must be 1-65535.");
        if (ResetDailyBoopsAt is < 0 or > 23) errors.Add("Daily reset hour must be 0-23.");
        if (SecondsToHideTheMessageBoxIn is < 1 or > 120) errors.Add("Hide-after seconds must be 1-120.");
        if (string.IsNullOrWhiteSpace(BoopParameter) || BoopParameter.Contains('/')) errors.Add("Boop parameter must be a plain parameter name (no slashes).");
        if (string.IsNullOrWhiteSpace(ChatboxTemplate)) errors.Add("The chatbox text cannot be empty.");
        else if (ChatboxTemplate.Length > ChatboxLimit) errors.Add($"The chatbox text is longer than {ChatboxLimit} characters.");
        ValidateSpecialNumbers(errors);
        ValidateCombos(errors);
        return errors;
    }

    private void ValidateSpecialNumbers(List<string> errors)
    {
        if (SpecialNumbers is null || SpecialNumbers.Any(r => r is null)) { errors.Add("The special numbers list is damaged."); return; }
        var seen = new HashSet<string>();
        foreach (var rule in SpecialNumbers)
        {
            var ending = rule.Ending ?? "";
            if (ending.Length is < 1 or > 18 || !ending.All(char.IsAsciiDigit))
                errors.Add($"Special number '{ending}' must be 1 to 18 digits.");
            else if (!seen.Add(ending)) errors.Add($"Special number {ending} is listed twice.");
            if (string.IsNullOrWhiteSpace(rule.Message)) errors.Add($"Special number '{ending}' needs a message.");
            else if (rule.Message.Length > MaxMessageLength) errors.Add($"The message for '{ending}' is longer than {MaxMessageLength} characters.");
        }
    }

    private void ValidateCombos(List<string> errors)
    {
        if (ComboSeconds is < MinComboSeconds or > MaxComboSeconds)
            errors.Add($"Combo time must be {MinComboSeconds}-{MaxComboSeconds} seconds.");
        if (HoldSeconds is < MinHoldSeconds or > MaxHoldSeconds)
            errors.Add($"Combo hold time must be {MinHoldSeconds}-{MaxHoldSeconds} seconds.");
        if (ComboMessages is null || ComboMessages.Any(r => r is null)) { errors.Add("The combo list is damaged."); return; }
        var seen = new HashSet<int>();
        foreach (var rule in ComboMessages)
        {
            if (rule.Boops is < 2 or > 1000) errors.Add("Each combo needs 2 to 1000 boops.");
            else if (!seen.Add(rule.Boops)) errors.Add($"There are two combo messages for {rule.Boops} boops.");
            if (string.IsNullOrWhiteSpace(rule.Message)) errors.Add("Every combo needs a message.");
            else if (rule.Message.Length > MaxMessageLength) errors.Add($"A combo message is longer than {MaxMessageLength} characters.");
        }
    }

    public BoopConfig Clone()
    {
        var copy = new BoopConfig { Version = Version };
        copy.CopyFrom(this);
        return copy;
    }

    /// <summary>True if applying <paramref name="other"/> needs a restart (socket settings changed).</summary>
    public bool NeedsRestartFor(BoopConfig other) =>
        ReceiveAddress != other.ReceiveAddress || ReceivePort != other.ReceivePort ||
        SendAddress != other.SendAddress || SendPort != other.SendPort;

    public void CopyFrom(BoopConfig other)
    {
        ReceiveAddress = other.ReceiveAddress; ReceivePort = other.ReceivePort;
        SendAddress = other.SendAddress; SendPort = other.SendPort;
        ResetDailyBoopsAt = other.ResetDailyBoopsAt;
        ShowSpecialNumberMessages = other.ShowSpecialNumberMessages;
        SecondsToHideTheMessageBoxIn = other.SecondsToHideTheMessageBoxIn;
        BoopParameter = other.BoopParameter;
        MinimizeToTray = other.MinimizeToTray;
        StartMinimized = other.StartMinimized;
        ChatboxTemplate = other.ChatboxTemplate;
        ShowComboMessages = other.ShowComboMessages;
        XsOverlayEnabled = other.XsOverlayEnabled; XsOverlaySound = other.XsOverlaySound;
        OvrToolkitEnabled = other.OvrToolkitEnabled; OvrToolkitWrist = other.OvrToolkitWrist;
        OverlayEveryBoop = other.OverlayEveryBoop; OverlaySpecial = other.OverlaySpecial;
        OverlayCombo = other.OverlayCombo;
        ComboSeconds = other.ComboSeconds;
        HoldSeconds = other.HoldSeconds;
        ComboMessages = other.ComboMessages.Select(r => new ComboMessage { Boops = r.Boops, Message = r.Message }).ToList();
        SpecialNumbers = other.SpecialNumbers.Select(r => new SpecialNumber { Ending = r.Ending, Message = r.Message }).ToList();
    }
}
