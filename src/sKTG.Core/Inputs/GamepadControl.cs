using sKTG.Core.Engine;

namespace sKTG.Core.Inputs;

/// <summary>Every configurable element of the virtual Xbox 360 controller.</summary>
public enum GamepadControl
{
    A,
    B,
    X,
    Y,
    LeftBumper,
    RightBumper,
    LeftTrigger,
    RightTrigger,
    View,
    Menu,
    Guide,
    DpadUp,
    DpadDown,
    DpadLeft,
    DpadRight,
    LeftStick,
    RightStick,
    LeftStickClick,
    RightStickClick
}

public enum StickDirection
{
    Up,
    Down,
    Left,
    Right
}

public static class GamepadControls
{
    /// <summary>Controls whose behaviour is a simple on/off state (hold or toggle).</summary>
    public static readonly GamepadControl[] DigitalButtons =
    {
        GamepadControl.A, GamepadControl.B, GamepadControl.X, GamepadControl.Y,
        GamepadControl.LeftBumper, GamepadControl.RightBumper,
        GamepadControl.View, GamepadControl.Menu, GamepadControl.Guide,
        GamepadControl.DpadUp, GamepadControl.DpadDown, GamepadControl.DpadLeft, GamepadControl.DpadRight,
        GamepadControl.LeftStickClick, GamepadControl.RightStickClick
    };

    public static readonly GamepadControl[] All =
    {
        GamepadControl.A, GamepadControl.B, GamepadControl.X, GamepadControl.Y,
        GamepadControl.LeftBumper, GamepadControl.RightBumper,
        GamepadControl.LeftTrigger, GamepadControl.RightTrigger,
        GamepadControl.View, GamepadControl.Menu, GamepadControl.Guide,
        GamepadControl.DpadUp, GamepadControl.DpadDown, GamepadControl.DpadLeft, GamepadControl.DpadRight,
        GamepadControl.LeftStick, GamepadControl.RightStick,
        GamepadControl.LeftStickClick, GamepadControl.RightStickClick
    };

    public static readonly StickDirection[] Directions =
    {
        StickDirection.Up, StickDirection.Down, StickDirection.Left, StickDirection.Right
    };

    public static bool IsDigitalButton(GamepadControl c) => Array.IndexOf(DigitalButtons, c) >= 0;
    public static bool IsTrigger(GamepadControl c) => c is GamepadControl.LeftTrigger or GamepadControl.RightTrigger;
    public static bool IsStick(GamepadControl c) => c is GamepadControl.LeftStick or GamepadControl.RightStick;
    public static bool IsStickClick(GamepadControl c) => c is GamepadControl.LeftStickClick or GamepadControl.RightStickClick;

    public static string LocKey(GamepadControl c) => "control." + c;
    public static string KindLocKey(GamepadControl c) =>
        IsStick(c) ? "controlKind.stick" :
        IsTrigger(c) ? "controlKind.trigger" :
        IsStickClick(c) ? "controlKind.stickClick" :
        c is GamepadControl.DpadUp or GamepadControl.DpadDown or GamepadControl.DpadLeft or GamepadControl.DpadRight ? "controlKind.dpad" :
        "controlKind.button";

    public static string DirectionLocKey(StickDirection d) => "direction." + d;

    public static GamepadButtons ToButtonFlag(GamepadControl c) => c switch
    {
        GamepadControl.A => GamepadButtons.A,
        GamepadControl.B => GamepadButtons.B,
        GamepadControl.X => GamepadButtons.X,
        GamepadControl.Y => GamepadButtons.Y,
        GamepadControl.LeftBumper => GamepadButtons.LeftBumper,
        GamepadControl.RightBumper => GamepadButtons.RightBumper,
        GamepadControl.View => GamepadButtons.View,
        GamepadControl.Menu => GamepadButtons.Menu,
        GamepadControl.Guide => GamepadButtons.Guide,
        GamepadControl.DpadUp => GamepadButtons.DpadUp,
        GamepadControl.DpadDown => GamepadButtons.DpadDown,
        GamepadControl.DpadLeft => GamepadButtons.DpadLeft,
        GamepadControl.DpadRight => GamepadButtons.DpadRight,
        GamepadControl.LeftStickClick => GamepadButtons.LeftStick,
        GamepadControl.RightStickClick => GamepadButtons.RightStick,
        _ => GamepadButtons.None
    };
}
