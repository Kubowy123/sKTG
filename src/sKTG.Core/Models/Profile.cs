using sKTG.Core.Inputs;

namespace sKTG.Core.Models;

public enum ButtonMode
{
    Hold,
    Toggle
}

public static class AxisLimits
{
    public const double DeadzoneMaxStick = 0.50;
    public const double DeadzoneMaxTrigger = 0.40;
    public const double OuterDeadzoneMax = 0.50;
    public const double SensitivityMin = 0.10;
    public const double SensitivityMax = 2.00;
    public const double SmoothingMax = 1.00;

    public static double ClampDeadzone(double v, bool trigger) =>
        Math.Clamp(v, 0.0, trigger ? DeadzoneMaxTrigger : DeadzoneMaxStick);

    public static double ClampOuterDeadzone(double v) => Math.Clamp(v, 0.0, OuterDeadzoneMax);

    public static double ClampSensitivity(double v) => Math.Clamp(v, SensitivityMin, SensitivityMax);
    public static double ClampSmoothing(double v) => Math.Clamp(v, 0.0, SmoothingMax);
}

public static class AxisDefaults
{
    public static AxisSettings Stick(double deadzone = 0.10, double sensitivity = 1.0, double smoothing = 0.12) =>
        new() { Deadzone = deadzone, Sensitivity = sensitivity, Smoothing = smoothing };

    public static AxisSettings Trigger(double deadzone = 0.05, double sensitivity = 1.0, double smoothing = 0.0) =>
        new() { Deadzone = deadzone, Sensitivity = sensitivity, Smoothing = smoothing };
}

public sealed class AxisSettings
{
    /// <summary>Dead zone as a fraction of full deflection (0..0.5 for sticks, 0..0.4 for triggers).</summary>
    public double Deadzone { get; set; } = 0.10;

    /// <summary>
    /// End dead zone (0..0.5). The output stops growing at <c>1 - OuterDeadzone</c>, so the very end
    /// of the physical range is ignored. Works for both sticks and triggers.
    /// </summary>
    public double OuterDeadzone { get; set; } = 0.0;

    /// <summary>Sensitivity multiplier (0.1..2.0).</summary>
    public double Sensitivity { get; set; } = 1.0;

    /// <summary>Smoothing / inertia (0..1). 0 = instant response, 1 = slowest response.</summary>
    public double Smoothing { get; set; } = 0.0;

    public AxisSettings Clone() => new()
    {
        Deadzone = Deadzone,
        OuterDeadzone = OuterDeadzone,
        Sensitivity = Sensitivity,
        Smoothing = Smoothing
    };

    public void Normalize(bool trigger)
    {
        if (double.IsNaN(Deadzone)) Deadzone = 0;
        if (double.IsNaN(OuterDeadzone)) OuterDeadzone = 0;
        if (double.IsNaN(Sensitivity)) Sensitivity = 1;
        if (double.IsNaN(Smoothing)) Smoothing = 0;
        Deadzone = AxisLimits.ClampDeadzone(Deadzone, trigger);
        OuterDeadzone = AxisLimits.ClampOuterDeadzone(OuterDeadzone);
        Sensitivity = AxisLimits.ClampSensitivity(Sensitivity);
        Smoothing = AxisLimits.ClampSmoothing(Smoothing);
    }
}

public sealed class ButtonBinding
{
    public List<InputId> Inputs { get; set; } = new();
    public ButtonMode Mode { get; set; } = ButtonMode.Hold;

    public ButtonBinding Clone() => new()
    {
        Inputs = new List<InputId>(Inputs ?? new List<InputId>()),
        Mode = Mode
    };

    public void Normalize()
    {
        Inputs = NormalizeInputs(Inputs);
        if (!Enum.IsDefined(Mode)) Mode = ButtonMode.Hold;
    }

    internal static List<InputId> NormalizeInputs(List<InputId>? source, bool allowMouseDirections = false)
    {
        var result = new List<InputId>();
        if (source is null) return result;
        foreach (var id in source)
        {
            bool valid = id.IsPressable || (allowMouseDirections && id.IsMouseMoveDirection);
            if (!valid) continue;
            if (!result.Contains(id)) result.Add(id);
        }
        return result;
    }
}

public sealed class TriggerBinding
{
    public List<InputId> Inputs { get; set; } = new();
    public AxisSettings Axis { get; set; } = AxisDefaults.Trigger();

    public TriggerBinding Clone() => new()
    {
        Inputs = new List<InputId>(Inputs ?? new List<InputId>()),
        Axis = (Axis ?? AxisDefaults.Trigger()).Clone()
    };

    public void Normalize()
    {
        Inputs = ButtonBinding.NormalizeInputs(Inputs);
        Axis ??= AxisDefaults.Trigger();
        Axis.Normalize(trigger: true);
    }
}

public sealed class StickBinding
{
    public List<InputId> Up { get; set; } = new();
    public List<InputId> Down { get; set; } = new();
    public List<InputId> Left { get; set; } = new();
    public List<InputId> Right { get; set; } = new();
    public bool MouseMove { get; set; }
    public AxisSettings Axis { get; set; } = AxisDefaults.Stick();

    public List<InputId> GetDirection(StickDirection direction) => direction switch
    {
        StickDirection.Up => Up,
        StickDirection.Down => Down,
        StickDirection.Left => Left,
        StickDirection.Right => Right,
        _ => Up
    };

    public IEnumerable<InputId> AllDirectionInputs()
    {
        foreach (var id in Up) yield return id;
        foreach (var id in Down) yield return id;
        foreach (var id in Left) yield return id;
        foreach (var id in Right) yield return id;
    }

    public bool HasAnyBinding => MouseMove || Up.Count > 0 || Down.Count > 0 || Left.Count > 0 || Right.Count > 0;

    public int CountBindings() => Up.Count + Down.Count + Left.Count + Right.Count + (MouseMove ? 1 : 0);

    public StickBinding Clone() => new()
    {
        Up = new List<InputId>(Up ?? new List<InputId>()),
        Down = new List<InputId>(Down ?? new List<InputId>()),
        Left = new List<InputId>(Left ?? new List<InputId>()),
        Right = new List<InputId>(Right ?? new List<InputId>()),
        MouseMove = MouseMove,
        Axis = (Axis ?? AxisDefaults.Stick()).Clone()
    };

    public void Normalize()
    {
        Up = ButtonBinding.NormalizeInputs(Up, allowMouseDirections: true);
        Down = ButtonBinding.NormalizeInputs(Down, allowMouseDirections: true);
        Left = ButtonBinding.NormalizeInputs(Left, allowMouseDirections: true);
        Right = ButtonBinding.NormalizeInputs(Right, allowMouseDirections: true);
        Axis ??= AxisDefaults.Stick();
        Axis.Normalize(trigger: false);
    }
}

public sealed class Profile
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Default";
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public Dictionary<GamepadControl, ButtonBinding> Buttons { get; set; } = new();
    public TriggerBinding LeftTrigger { get; set; } = new();
    public TriggerBinding RightTrigger { get; set; } = new();
    public StickBinding LeftStick { get; set; } = new();
    public StickBinding RightStick { get; set; } = new();

    public ButtonBinding GetButton(GamepadControl control)
    {
        if (!Buttons.TryGetValue(control, out var binding) || binding is null)
        {
            binding = new ButtonBinding();
            Buttons[control] = binding;
        }
        binding.Inputs ??= new List<InputId>();
        return binding;
    }

    public TriggerBinding GetTrigger(GamepadControl control) => control == GamepadControl.RightTrigger ? RightTrigger : LeftTrigger;

    public StickBinding GetStick(GamepadControl control) => control == GamepadControl.RightStick ? RightStick : LeftStick;

    public IEnumerable<InputId> AllDigitalInputs()
    {
        foreach (var control in GamepadControls.DigitalButtons)
            foreach (var id in GetButton(control).Inputs)
                yield return id;
    }

    public bool HasAnyBinding(GamepadControl control)
    {
        if (GamepadControls.IsDigitalButton(control)) return GetButton(control).Inputs.Count > 0;
        if (GamepadControls.IsTrigger(control)) return GetTrigger(control).Inputs.Count > 0;
        if (GamepadControls.IsStick(control)) return GetStick(control).HasAnyBinding;
        return false;
    }

    public int CountBoundControls() => GamepadControls.All.Count(HasAnyBinding);

    public int CountInputs()
    {
        int count = 0;
        foreach (var control in GamepadControls.DigitalButtons) count += GetButton(control).Inputs.Count;
        count += LeftTrigger.Inputs.Count + RightTrigger.Inputs.Count;
        count += LeftStick.CountBindings() + RightStick.CountBindings();
        return count;
    }

    public Profile Clone()
    {
        var copy = new Profile
        {
            SchemaVersion = SchemaVersion,
            Id = Id,
            Name = Name,
            CreatedUtc = CreatedUtc,
            UpdatedUtc = UpdatedUtc,
            Buttons = new Dictionary<GamepadControl, ButtonBinding>(),
            LeftTrigger = LeftTrigger.Clone(),
            RightTrigger = RightTrigger.Clone(),
            LeftStick = LeftStick.Clone(),
            RightStick = RightStick.Clone()
        };
        foreach (var control in GamepadControls.DigitalButtons)
            copy.Buttons[control] = GetButton(control).Clone();
        return copy;
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Id)) Id = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(Name)) Name = "Profile";
        if (CreatedUtc == default) CreatedUtc = DateTime.UtcNow;
        if (UpdatedUtc == default) UpdatedUtc = CreatedUtc;
        SchemaVersion = CurrentSchemaVersion;

        Buttons ??= new Dictionary<GamepadControl, ButtonBinding>();
        foreach (var control in GamepadControls.DigitalButtons)
            GetButton(control).Normalize();

        LeftTrigger ??= new TriggerBinding();
        RightTrigger ??= new TriggerBinding();
        LeftStick ??= new StickBinding();
        RightStick ??= new StickBinding();
        LeftTrigger.Normalize();
        RightTrigger.Normalize();
        LeftStick.Normalize();
        RightStick.Normalize();
    }

    /// <summary>Starter profile: WASD + mouse-look, LMB/RMB on triggers and a few common keys.</summary>
    public static Profile CreateDefault(string name)
    {
        var p = new Profile
        {
            Name = name,
            LeftTrigger = new TriggerBinding { Axis = AxisDefaults.Trigger(0.05, 1.0, 0.0) },
            RightTrigger = new TriggerBinding { Axis = AxisDefaults.Trigger(0.05, 1.0, 0.0) },
            LeftStick = new StickBinding { Axis = AxisDefaults.Stick(0.12, 1.0, 0.10) },
            RightStick = new StickBinding { Axis = AxisDefaults.Stick(0.08, 1.0, 0.16), MouseMove = true }
        };

        p.LeftStick.Up.Add(InputId.FromKey(0x57));    // W
        p.LeftStick.Left.Add(InputId.FromKey(0x41));  // A
        p.LeftStick.Down.Add(InputId.FromKey(0x53));  // S
        p.LeftStick.Right.Add(InputId.FromKey(0x44)); // D

        p.GetButton(GamepadControl.A).Inputs.Add(InputId.FromKey(0x20));         // Space
        p.GetButton(GamepadControl.X).Inputs.Add(InputId.FromKey(0x45));         // E
        p.GetButton(GamepadControl.Y).Inputs.Add(InputId.FromKey(0x51));         // Q
        p.GetButton(GamepadControl.LeftBumper).Inputs.Add(InputId.FromKey(0xA0)); // Left Shift
        p.GetButton(GamepadControl.RightBumper).Inputs.Add(InputId.FromKey(0xA2)); // Left Ctrl
        p.GetButton(GamepadControl.View).Inputs.Add(InputId.FromKey(0x09));      // Tab
        p.GetButton(GamepadControl.Menu).Inputs.Add(InputId.FromKey(0x0D));      // Enter

        p.GetButton(GamepadControl.DpadUp).Inputs.Add(InputId.FromKey(0x26));    // Arrow Up
        p.GetButton(GamepadControl.DpadDown).Inputs.Add(InputId.FromKey(0x28));  // Arrow Down
        p.GetButton(GamepadControl.DpadLeft).Inputs.Add(InputId.FromKey(0x25));  // Arrow Left
        p.GetButton(GamepadControl.DpadRight).Inputs.Add(InputId.FromKey(0x27)); // Arrow Right

        p.LeftTrigger.Inputs.Add(InputId.FromMouseButton(MouseButton.Right));
        p.RightTrigger.Inputs.Add(InputId.FromMouseButton(MouseButton.Left));

        p.Normalize();
        return p;
    }

    /// <summary>Creates a blank profile (no bindings) using the starter tuning values.</summary>
    public static Profile CreateEmpty(string name)
    {
        var p = new Profile
        {
            Name = name,
            LeftTrigger = new TriggerBinding(),
            RightTrigger = new TriggerBinding(),
            LeftStick = new StickBinding(),
            RightStick = new StickBinding()
        };
        p.Normalize();
        return p;
    }
}
