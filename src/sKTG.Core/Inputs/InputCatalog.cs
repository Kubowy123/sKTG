namespace sKTG.Core.Inputs;

/// <summary>
/// Human readable names for inputs. <see cref="GetLocKey"/> returns a localization key for
/// names that should be translated; when it returns null the English name is language neutral.
/// </summary>
public static class InputCatalog
{
    public static string GetName(InputId id) => id.Kind switch
    {
        InputKind.Key => GetKeyName(id.Code),
        InputKind.MouseButton => (MouseButton)id.Code switch
        {
            MouseButton.Left => "LMB",
            MouseButton.Right => "RMB",
            MouseButton.Middle => "MMB",
            MouseButton.X1 => "Mouse 4",
            MouseButton.X2 => "Mouse 5",
            _ => $"Mouse {id.Code + 1}"
        },
        InputKind.MouseWheel => (WheelDirection)id.Code switch
        {
            WheelDirection.Up => "Wheel ↑",
            WheelDirection.Down => "Wheel ↓",
            WheelDirection.Left => "Wheel ←",
            WheelDirection.Right => "Wheel →",
            _ => "Wheel"
        },
        InputKind.MouseMove => id.IsMouseMoveDirection
            ? id.MouseMoveDirection switch
            {
                StickDirection.Up => "Mouse move ↑",
                StickDirection.Down => "Mouse move ↓",
                StickDirection.Left => "Mouse move ←",
                StickDirection.Right => "Mouse move →",
                _ => "Mouse move"
            }
            : "Mouse movement",
        _ => "?"
    };

    public static string? GetLocKey(InputId id) => id.Kind switch
    {
        InputKind.Key => KeyLocKeys.GetValueOrDefault(id.Code),
        InputKind.MouseButton => (MouseButton)id.Code switch
        {
            MouseButton.Left => "mouse.left",
            MouseButton.Right => "mouse.right",
            MouseButton.Middle => "mouse.middle",
            MouseButton.X1 => "mouse.x1",
            MouseButton.X2 => "mouse.x2",
            _ => null
        },
        InputKind.MouseWheel => (WheelDirection)id.Code switch
        {
            WheelDirection.Up => "wheel.up",
            WheelDirection.Down => "wheel.down",
            WheelDirection.Left => "wheel.left",
            WheelDirection.Right => "wheel.right",
            _ => null
        },
        InputKind.MouseMove => id.IsMouseMoveDirection
            ? "mousemove." + id.MouseMoveDirection.ToString().ToLowerInvariant()
            : "input.mousemove",
        _ => null
    };

    private static string GetKeyName(int vk)
    {
        if (vk is >= 0x41 and <= 0x5A) return ((char)vk).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)vk).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x6F);
        if (vk is >= 0x60 and <= 0x69) return "Num " + (vk - 0x60);
        return KeyNames.GetValueOrDefault(vk, $"Key 0x{vk:X2}");
    }

    private static readonly Dictionary<int, string> KeyLocKeys = new()
    {
        [0x08] = "key.backspace",
        [0x09] = "key.tab",
        [0x0D] = "key.enter",
        [InputId.NumpadEnterKey] = "key.numpadenter",
        [0x13] = "key.pause",
        [0x14] = "key.capslock",
        [0x1B] = "key.esc",
        [0x20] = "key.space",
        [0x21] = "key.pageup",
        [0x22] = "key.pagedown",
        [0x23] = "key.end",
        [0x24] = "key.home",
        [0x25] = "key.left",
        [0x26] = "key.up",
        [0x27] = "key.right",
        [0x28] = "key.down",
        [0x2C] = "key.printscreen",
        [0x2D] = "key.insert",
        [0x2E] = "key.delete",
        [0x5B] = "key.lwin",
        [0x5C] = "key.rwin",
        [0x6A] = "key.nummultiply",
        [0x6B] = "key.numadd",
        [0x6D] = "key.numsubtract",
        [0x6E] = "key.numdecimal",
        [0x6F] = "key.numdivide",
        [0x90] = "key.numlock",
        [0x91] = "key.scrolllock",
        [0xA0] = "key.lshift",
        [0xA1] = "key.rshift",
        [0xA2] = "key.lctrl",
        [0xA3] = "key.rctrl",
        [0xA4] = "key.lalt",
        [0xA5] = "key.ralt",
        [0xAD] = "key.volumemute",
        [0xAE] = "key.volumedown",
        [0xAF] = "key.volumeup",
        [0xB0] = "key.medianext",
        [0xB1] = "key.mediaprev",
        [0xB2] = "key.mediastop",
        [0xB3] = "key.mediaplaypause",
    };

    private static readonly Dictionary<int, string> KeyNames = new()
    {
        [0x08] = "Backspace",
        [0x09] = "Tab",
        [0x0D] = "Enter",
        [InputId.NumpadEnterKey] = "Numpad Enter",
        [0x13] = "Pause",
        [0x14] = "Caps Lock",
        [0x1B] = "Esc",
        [0x20] = "Space",
        [0x21] = "Page Up",
        [0x22] = "Page Down",
        [0x23] = "End",
        [0x24] = "Home",
        [0x25] = "←",
        [0x26] = "↑",
        [0x27] = "→",
        [0x28] = "↓",
        [0x2C] = "Print Screen",
        [0x2D] = "Insert",
        [0x2E] = "Delete",
        [0x5B] = "Left Windows",
        [0x5C] = "Right Windows",
        [0x6A] = "Num *",
        [0x6B] = "Num +",
        [0x6D] = "Num -",
        [0x6E] = "Num .",
        [0x6F] = "Num /",
        [0x90] = "Num Lock",
        [0x91] = "Scroll Lock",
        [0xA0] = "Left Shift",
        [0xA1] = "Right Shift",
        [0xA2] = "Left Ctrl",
        [0xA3] = "Right Ctrl",
        [0xA4] = "Left Alt",
        [0xA5] = "Right Alt",
        [0xAD] = "Volume Mute",
        [0xAE] = "Volume Down",
        [0xAF] = "Volume Up",
        [0xB0] = "Media Next",
        [0xB1] = "Media Previous",
        [0xB2] = "Media Stop",
        [0xB3] = "Media Play/Pause",
        [0xBA] = ";",
        [0xBB] = "=",
        [0xBC] = ",",
        [0xBD] = "-",
        [0xBE] = ".",
        [0xBF] = "/",
        [0xC0] = "`",
        [0xDB] = "[",
        [0xDC] = "\\",
        [0xDD] = "]",
        [0xDE] = "'",
    };
}
