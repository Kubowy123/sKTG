using System.Windows.Input;
using sKTG.Core.Storage;

namespace sKTG.Services;

/// <summary>Formats persisted Win32 hotkey data for display in the UI.</summary>
public static class HotkeyFormatter
{
    public static string Format(int modifiers, int virtualKey)
    {
        var parts = new List<string>(5);
        if ((modifiers & AppSettings.ModifierControl) != 0) parts.Add("Ctrl");
        if ((modifiers & AppSettings.ModifierAlt) != 0) parts.Add("Alt");
        if ((modifiers & AppSettings.ModifierShift) != 0) parts.Add("Shift");
        if ((modifiers & AppSettings.ModifierWin) != 0) parts.Add("Win");
        parts.Add(KeyName(virtualKey));
        return string.Join(" + ", parts);
    }

    public static string KeyName(int virtualKey) => virtualKey switch
    {
        >= 0x30 and <= 0x39 => ((char)virtualKey).ToString(),
        >= 0x41 and <= 0x5A => ((char)virtualKey).ToString(),
        >= 0x60 and <= 0x69 => "Num " + (virtualKey - 0x60),
        >= 0x70 and <= 0x87 => "F" + (virtualKey - 0x6F),
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x13 => "Pause",
        0x14 => "Caps Lock",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "Page Up",
        0x22 => "Page Down",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "←",
        0x26 => "↑",
        0x27 => "→",
        0x28 => "↓",
        0x2D => "Insert",
        0x2E => "Delete",
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => FallbackName(virtualKey)
    };

    private static string FallbackName(int virtualKey)
    {
        try
        {
            var key = KeyInterop.KeyFromVirtualKey(virtualKey);
            return key == Key.None ? $"0x{virtualKey:X2}" : key.ToString();
        }
        catch
        {
            return $"0x{virtualKey:X2}";
        }
    }
}
