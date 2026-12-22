using sKTG.Core.Inputs;

namespace sKTG.Core.Storage;

public sealed class AppSettings
{
    public const int CurrentSchemaVersion = 2;
    public static readonly string[] ValidLanguages = { "system", "en", "pl" };

    /// <summary>Win32 MOD_* bits for Alt, Ctrl, Shift and Win.</summary>
    public const int ModifierAlt = 0x0001;
    public const int ModifierControl = 0x0002;
    public const int ModifierShift = 0x0004;
    public const int ModifierWin = 0x0008;
    public const int ModifierMask = ModifierAlt | ModifierControl | ModifierShift | ModifierWin;

    public const int DefaultHotkeyModifiers = ModifierControl | ModifierAlt;
    public const int DefaultHotkeyKey = 0x47; // G

    /// <summary>Default emergency shortcut that exits Input Lock (Ctrl + Alt + Q).</summary>
    public const int DefaultEmergencyModifiers = ModifierControl | ModifierAlt;
    public const int DefaultEmergencyKey = 0x51; // Q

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

    /// <summary>Win32 MOD_* bits of the emergency shortcut that exits Input Lock.</summary>
    public int EmergencyHotkeyModifiers { get; set; } = DefaultEmergencyModifiers;

    /// <summary>Virtual-key code of the emergency shortcut that exits Input Lock.</summary>
    public int EmergencyHotkeyKey { get; set; } = DefaultEmergencyKey;

    /// <summary>
    /// When true, stops Windows from showing the "ms-gamingoverlay" store prompt when the
    /// Guide button is pressed. Only per-user registry values are touched.
    /// </summary>
    public bool SuppressGameBar { get; set; } = true;

    /// <summary>
    /// When true, sKTG also checks GitHub for a newer release periodically in the background.
    /// Startup update notifications are always shown regardless of this option.
    /// </summary>
    public bool AutoUpdateCheck { get; set; }

    /// <summary>
    /// Keys, mouse buttons and wheel directions that keep working normally while Input Lock is
    /// active instead of being captured by the virtual gamepad.
    /// </summary>
    public List<InputId> InputLockExceptions { get; set; } = new();

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;

        var exceptions = new List<InputId>();
        if (InputLockExceptions is not null)
        {
            foreach (var id in InputLockExceptions)
            {
                if (!IsValidInputLockException(id) || exceptions.Contains(id)) continue;
                exceptions.Add(id);
                if (exceptions.Count >= 128) break;
            }
        }
        InputLockExceptions = exceptions;
        if (string.IsNullOrWhiteSpace(Language) || !ValidLanguages.Contains(Language, StringComparer.OrdinalIgnoreCase))
            Language = "system";
        Language = Language.ToLowerInvariant();

        HotkeyModifiers &= ModifierMask;
        if (HotkeyModifiers == 0 || HotkeyKey < 1 || HotkeyKey > 0xFE || IsModifierKey(HotkeyKey))
        {
            HotkeyModifiers = DefaultHotkeyModifiers;
            HotkeyKey = DefaultHotkeyKey;
        }

        EmergencyHotkeyModifiers &= ModifierMask;
        if (EmergencyHotkeyModifiers == 0 || EmergencyHotkeyKey < 1 || EmergencyHotkeyKey > 0xFE ||
            IsModifierKey(EmergencyHotkeyKey))
        {
            EmergencyHotkeyModifiers = DefaultEmergencyModifiers;
            EmergencyHotkeyKey = DefaultEmergencyKey;
        }

        // The emergency shortcut must stay distinct from the regular on/off shortcut.
        if (EmergencyHotkeyModifiers == HotkeyModifiers && EmergencyHotkeyKey == HotkeyKey)
        {
            EmergencyHotkeyModifiers = DefaultEmergencyModifiers;
            EmergencyHotkeyKey = DefaultEmergencyKey;
            if (EmergencyHotkeyModifiers == HotkeyModifiers && EmergencyHotkeyKey == HotkeyKey)
            {
                EmergencyHotkeyModifiers = DefaultHotkeyModifiers;
                EmergencyHotkeyKey = DefaultHotkeyKey;
            }
        }
    }

    private static bool IsValidInputLockException(InputId id)
    {
        if (!id.IsPressable) return false;
        if (id.IsKey) return id.Code is >= 1 and <= 0x2FF;
        if (id.IsMouseButton) return id.Code is >= (int)MouseButton.Left and <= (int)MouseButton.X2;
        if (id.IsWheel) return id.Code is (int)WheelDirection.Down or (int)WheelDirection.Up or
            (int)WheelDirection.Left or (int)WheelDirection.Right;
        return false;
    }

    public static bool IsModifierKey(int virtualKey) => virtualKey is
        0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;
}
