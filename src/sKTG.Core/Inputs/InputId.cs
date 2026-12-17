using System.Text.Json;
using System.Text.Json.Serialization;

namespace sKTG.Core.Inputs;

public enum InputKind
{
    Key,
    MouseButton,
    MouseWheel,
    MouseMove
}

public enum MouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
    X1 = 3,
    X2 = 4
}

public enum WheelDirection
{
    Down = -1,
    Up = 1,
    Left = -2,
    Right = 2
}

/// <summary>
/// Identifies a physical input source: a keyboard key (virtual-key code), a mouse button,
/// a mouse wheel notch or relative mouse movement.
/// </summary>
[JsonConverter(typeof(InputIdJsonConverter))]
public readonly record struct InputId(InputKind Kind, int Code)
{
    /// <summary>Canonical code for the numpad Enter key (kept separate from the main Enter key).</summary>
    public const int NumpadEnterKey = 0x20D;

    public static InputId FromKey(int virtualKey) => new(InputKind.Key, virtualKey);
    public static InputId FromMouseButton(MouseButton button) => new(InputKind.MouseButton, (int)button);
    public static InputId FromWheel(WheelDirection direction) => new(InputKind.MouseWheel, (int)direction);
    public static InputId MouseMove { get; } = new(InputKind.MouseMove, 0);

    /// <summary>Mouse movement in a screen direction (Up means the cursor moves up, i.e. dy &lt; 0).</summary>
    public static InputId FromMouseMoveDirection(StickDirection direction) => new(InputKind.MouseMove, 1 + (int)direction);

    public bool IsKey => Kind == InputKind.Key;
    public bool IsMouseButton => Kind == InputKind.MouseButton;
    public bool IsWheel => Kind == InputKind.MouseWheel;
    public bool IsMouseMove => Kind == InputKind.MouseMove;

    /// <summary>Directional mouse movement (up / down / left / right) that can drive a stick direction.</summary>
    public bool IsMouseMoveDirection => Kind == InputKind.MouseMove && Code is >= 1 and <= 4;

    /// <summary>The screen direction of a directional mouse movement input. Check <see cref="IsMouseMoveDirection"/> first.</summary>
    public StickDirection MouseMoveDirection => (StickDirection)(Code - 1);

    public bool IsPressable => Kind is InputKind.Key or InputKind.MouseButton or InputKind.MouseWheel;

    public string ToToken() => Kind switch
    {
        InputKind.Key => $"key:0x{Code:X2}",
        InputKind.MouseButton => "mouse:" + ((MouseButton)Code switch
        {
            MouseButton.Left => "left",
            MouseButton.Right => "right",
            MouseButton.Middle => "middle",
            MouseButton.X1 => "x1",
            MouseButton.X2 => "x2",
            _ => Code.ToString()
        }),
        InputKind.MouseWheel => "wheel:" + ((WheelDirection)Code switch
        {
            WheelDirection.Up => "up",
            WheelDirection.Down => "down",
            WheelDirection.Left => "left",
            WheelDirection.Right => "right",
            _ => Code.ToString()
        }),
        InputKind.MouseMove => IsMouseMoveDirection
            ? "mousemove:" + MouseMoveDirection.ToString().ToLowerInvariant()
            : "mousemove",
        _ => "unknown"
    };

    public static bool TryParse(string? token, out InputId id)
    {
        id = default;
        if (string.IsNullOrWhiteSpace(token)) return false;
        token = token.Trim();
        if (token.Equals("mousemove", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("mouse:move", StringComparison.OrdinalIgnoreCase))
        {
            id = MouseMove;
            return true;
        }

        int colon = token.IndexOf(':');
        if (colon <= 0) return false;
        string kind = token[..colon].ToLowerInvariant();
        string value = token[(colon + 1)..].Trim().ToLowerInvariant();

        switch (kind)
        {
            case "key":
                int vk;
                bool parsed = value.StartsWith("0x", StringComparison.Ordinal)
                    ? int.TryParse(value[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out vk)
                    : int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out vk);
                if (!parsed || vk < 1 || vk > 0x2FF) return false;
                id = FromKey(vk);
                return true;
            case "mouse":
                MouseButton? mb = value switch
                {
                    "left" or "lmb" or "0" => MouseButton.Left,
                    "right" or "rmb" or "1" => MouseButton.Right,
                    "middle" or "mmb" or "2" => MouseButton.Middle,
                    "x1" or "xbutton1" or "3" or "mouse4" => MouseButton.X1,
                    "x2" or "xbutton2" or "4" or "mouse5" => MouseButton.X2,
                    _ => null
                };
                if (mb is null) return false;
                id = FromMouseButton(mb.Value);
                return true;
            case "wheel":
                WheelDirection? wd = value switch
                {
                    "up" or "1" => WheelDirection.Up,
                    "down" or "-1" => WheelDirection.Down,
                    "right" or "2" => WheelDirection.Right,
                    "left" or "-2" or "leftward" => WheelDirection.Left,
                    _ => null
                };
                if (wd is null) return false;
                id = FromWheel(wd.Value);
                return true;
            case "mousemove":
                StickDirection? md = value switch
                {
                    "up" or "0" => StickDirection.Up,
                    "down" or "1" => StickDirection.Down,
                    "left" or "2" => StickDirection.Left,
                    "right" or "3" => StickDirection.Right,
                    _ => null
                };
                if (md is null) return false;
                id = FromMouseMoveDirection(md.Value);
                return true;
            default:
                return false;
        }
    }

    public override string ToString() => ToToken();
}

public sealed class InputIdJsonConverter : JsonConverter<InputId>
{
    public override InputId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("Expected a string token for InputId.");
        var token = reader.GetString();
        if (!InputId.TryParse(token, out var id))
            throw new JsonException($"Unknown input token '{token}'.");
        return id;
    }

    public override void Write(Utf8JsonWriter writer, InputId value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.ToToken());
}
