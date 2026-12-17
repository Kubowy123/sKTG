using sKTG.Core.Inputs;

namespace sKTG.Core.Engine;

[Flags]
public enum GamepadButtons : ushort
{
    None = 0,
    DpadUp = 0x0001,
    DpadDown = 0x0002,
    DpadLeft = 0x0004,
    DpadRight = 0x0008,
    Menu = 0x0010,
    View = 0x0020,
    LeftStick = 0x0040,
    RightStick = 0x0080,
    LeftBumper = 0x0100,
    RightBumper = 0x0200,
    Guide = 0x0400,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000
}

/// <summary>Normalized snapshot of the virtual controller state (axes in -1..1, triggers in 0..1).</summary>
public readonly record struct GamepadState(
    GamepadButtons Buttons,
    double LeftTrigger,
    double RightTrigger,
    double LeftStickX,
    double LeftStickY,
    double RightStickX,
    double RightStickY)
{
    public static GamepadState Neutral { get; } = new(GamepadButtons.None, 0, 0, 0, 0, 0, 0);

    public byte LeftTriggerByte => ToByte(LeftTrigger);
    public byte RightTriggerByte => ToByte(RightTrigger);

    public short LeftStickXShort => ToShort(LeftStickX);
    public short LeftStickYShort => ToShort(LeftStickY);
    public short RightStickXShort => ToShort(RightStickX);
    public short RightStickYShort => ToShort(RightStickY);

    public static byte ToByte(double value) => (byte)Math.Round(Math.Clamp(value, 0.0, 1.0) * 255.0);
    public static short ToShort(double value) => (short)Math.Round(Math.Clamp(value, -1.0, 1.0) * 32767.0);

    /// <summary>True when the visual/logical state of the given control is active.</summary>
    public bool IsActive(GamepadControl control) => control switch
    {
        GamepadControl.LeftTrigger => LeftTrigger > 0.002,
        GamepadControl.RightTrigger => RightTrigger > 0.002,
        GamepadControl.LeftStick => Math.Abs(LeftStickX) > 0.002 || Math.Abs(LeftStickY) > 0.002,
        GamepadControl.RightStick => Math.Abs(RightStickX) > 0.002 || Math.Abs(RightStickY) > 0.002,
        _ => (Buttons & GamepadControls.ToButtonFlag(control)) != 0
    };

    public bool IsNeutral =>
        Buttons == GamepadButtons.None &&
        LeftTrigger <= 0 && RightTrigger <= 0 &&
        LeftStickX == 0 && LeftStickY == 0 && RightStickX == 0 && RightStickY == 0;
}
