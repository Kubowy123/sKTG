namespace sKTG.Core.Storage;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 1;
    public static readonly string[] ValidLanguages = { "system", "en", "pl" };

    /// <summary>Win32 MOD_* bits for Alt, Ctrl, Shift and Win.</summary>
    public const int ModifierAlt = 0x0001;
    public const int ModifierControl = 0x0002;
    public const int ModifierShift = 0x0004;
    public const int ModifierWin = 0x0008;
    public const int ModifierMask = ModifierAlt | ModifierControl | ModifierShift | ModifierWin;

    public const int DefaultHotkeyModifiers = ModifierControl | ModifierAlt;
    public const int DefaultHotkeyKey = 0x47; // G

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>"system", "en" or "pl".</summary>
    public string Language { get; set; } = "system";

    public string? ActiveProfileId { get; set; }

    /// <summary>Last on/off state of the virtual gamepad.</summary>
    public bool EmulationEnabled { get; set; } = true;

    /// <summary>Win32 MOD_* bits of the global on/off shortcut.</summary>
    public int HotkeyModifiers { get; set; } = DefaultHotkeyModifiers;

    /// <summary>Virtual-key code of the global on/off shortcut.</summary>
    public int HotkeyKey { get; set; } = DefaultHotkeyKey;

    /// <summary>
    /// When true, stops Windows from showing the "ms-gamingoverlay" store prompt when the
    /// Guide button is pressed. Only per-user registry values are touched.
    /// </summary>
    public bool SuppressGameBar { get; set; } = true;

    /// <summary>When true, sKTG quietly checks GitHub for a newer release on startup and periodically.</summary>
    public bool AutoUpdateCheck { get; set; } = true;

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;
        if (string.IsNullOrWhiteSpace(Language) || !ValidLanguages.Contains(Language, StringComparer.OrdinalIgnoreCase))
            Language = "system";
        Language = Language.ToLowerInvariant();

        HotkeyModifiers &= ModifierMask;
        if (HotkeyModifiers == 0 || HotkeyKey < 1 || HotkeyKey > 0xFE || IsModifierKey(HotkeyKey))
        {
            HotkeyModifiers = DefaultHotkeyModifiers;
            HotkeyKey = DefaultHotkeyKey;
        }
    }

    public static bool IsModifierKey(int virtualKey) => virtualKey is
        0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
}
