using sKTG.Core.Inputs;
using sKTG.Core.Models;

namespace sKTG.Core.Engine;

/// <summary>
/// Converts physical input state (keys, mouse buttons, wheel, raw mouse movement) into a normalized
/// virtual Xbox 360 controller state according to the active profile. Thread-safe: inputs may be fed
/// from the UI thread while <see cref="ComputeTick"/> runs on the emulation thread.
/// </summary>
public sealed class EmulationEngine
{
    /// <summary>Mouse speed (px/s) that gives full stick deflection at 100% sensitivity.</summary>
    public const double MouseFullDeflectionSpeed = 1000.0;

    /// <summary>How long a mouse wheel notch stays "pressed" (seconds).</summary>
    public const double WheelPulseSeconds = 0.16;

    /// <summary>How long directional mouse movement keeps a stick direction active after the last motion event.</summary>
    public const double MouseDirectionPulseSeconds = 0.12;

    /// <summary>Time constant at smoothing = 100% (seconds).</summary>
    public const double MaxSmoothingTauSeconds = 0.30;

    private readonly object _gate = new();
    private readonly HashSet<InputId> _pressed = new();
    private readonly Dictionary<InputId, double> _pulseRemaining = new();
    private readonly double[] _mouseDirRemaining = new double[4];
    private readonly bool[] _toggles = new bool[32];

    private Profile _profile = Profile.CreateEmpty("Default");
    private bool _enabled;
    private bool _captureActive;
    private double _mouseDx;
    private double _mouseDy;
    private double _leftStickX, _leftStickY, _rightStickX, _rightStickY;
    private double _leftTriggerValue, _rightTriggerValue;
    private GamepadState _latest = GamepadState.Neutral;

    public GamepadState Latest { get { lock (_gate) return _latest; } }

    /// <summary>Raised whenever the computed controller state changes. May fire from the emulation thread.</summary>
    public event Action<GamepadState>? StateChanged;

    public Profile Profile
    {
        get { lock (_gate) return _profile; }
    }

    public bool Enabled
    {
        get { lock (_gate) return _enabled; }
        set
        {
            lock (_gate)
            {
                if (_enabled == value) return;
                _enabled = value;
                ResetTransientLocked();
            }
            StateChanged?.Invoke(GamepadState.Neutral);
        }
    }

    /// <summary>
    /// While true all emulated output is forced to neutral and edge-triggered state is reset.
    /// Used when the UI is capturing an input so configuration key presses never reach the game.
    /// </summary>
    public bool CaptureActive
    {
        get { lock (_gate) return _captureActive; }
        set
        {
            lock (_gate)
            {
                if (_captureActive == value) return;
                _captureActive = value;
                ResetTransientLocked();
            }
            StateChanged?.Invoke(GamepadState.Neutral);
        }
    }

    public void SetProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var clone = profile.Clone();
        clone.Normalize();
        lock (_gate)
        {
            _profile = clone;
            ResetTransientLocked();
        }
        StateChanged?.Invoke(GamepadState.Neutral);
    }

    public void InputDown(InputId id)
    {
        if (!id.IsPressable) return;
        lock (_gate)
        {
            if (_pressed.Contains(id)) return; // ignore keyboard auto-repeat
            _pressed.Add(id);
            if (_enabled && !_captureActive) FlipTogglesLocked(id);
        }
    }

    public void InputUp(InputId id)
    {
        if (!id.IsPressable) return;
        lock (_gate)
        {
            _pressed.Remove(id);
            _pulseRemaining.Remove(id);
        }
    }

    /// <summary>A mouse wheel notch acts as a short press.</summary>
    public void Wheel(InputId id)
    {
        if (!id.IsWheel) return;
        lock (_gate)
        {
            _pressed.Add(id);
            _pulseRemaining[id] = WheelPulseSeconds;
            // Every wheel notch is a distinct edge (needed for toggle mode).
            if (_enabled && !_captureActive) FlipTogglesLocked(id);
        }
    }

    public void AddMouseDelta(double dx, double dy)
    {
        if (dx == 0 && dy == 0) return;
        lock (_gate)
        {
            _mouseDx += dx;
            _mouseDy += dy;

            // Remember which screen directions the mouse is currently moving in. Raw input reports
            // relative motion where +X is right and +Y is down, matching StickDirection.Left/Right/Up/Down.
            if (dx > 0) _mouseDirRemaining[(int)StickDirection.Right] = MouseDirectionPulseSeconds;
            else if (dx < 0) _mouseDirRemaining[(int)StickDirection.Left] = MouseDirectionPulseSeconds;
            if (dy > 0) _mouseDirRemaining[(int)StickDirection.Down] = MouseDirectionPulseSeconds;
            else if (dy < 0) _mouseDirRemaining[(int)StickDirection.Up] = MouseDirectionPulseSeconds;
        }
    }

    /// <summary>Forgets all transient state (pressed inputs, pulses, toggles, smoothing, mouse deltas).</summary>
    public void ResetTransient()
    {
        bool changed;
        lock (_gate)
        {
            changed = !_latest.Equals(GamepadState.Neutral);
            ResetTransientLocked();
        }
        if (changed) StateChanged?.Invoke(GamepadState.Neutral);
    }

    /// <summary>
    /// Advances the mapping by <paramref name="dtSeconds"/> and returns the resulting controller state.
    /// Called by the emulation loop, or directly from tests.
    /// </summary>
    public GamepadState ComputeTick(double dtSeconds)
    {
        GamepadState state;
        bool changed;
        lock (_gate)
        {
            if (double.IsNaN(dtSeconds) || double.IsInfinity(dtSeconds)) dtSeconds = 0.004;
            double dt = Math.Clamp(dtSeconds, 0.001, 0.10);
            PumpPulsesLocked(dt);

            if (!_enabled || _captureActive)
            {
                ResetAxisStateLocked();
                ClearMouseStateLocked();
                state = GamepadState.Neutral;
            }
            else
            {
                state = EvaluateLocked(dt);
            }

            changed = !state.Equals(_latest);
            _latest = state;
        }
        if (changed) StateChanged?.Invoke(state);
        return state;
    }

    public static double SmoothingAlpha(double smoothing, double dt)
    {
        double tau = AxisLimits.ClampSmoothing(smoothing) * MaxSmoothingTauSeconds;
        if (tau <= 1e-4) return 1.0;
        return 1.0 - Math.Exp(-dt / tau);
    }

    /// <summary>Applies dead zone and sensitivity, then clamps the vector to the unit circle.</summary>
    public static (double X, double Y) ShapeStickVector(double rawX, double rawY, AxisSettings axis)
    {
        double mag = Math.Sqrt(rawX * rawX + rawY * rawY);
        if (mag < 1e-9) return (0, 0);
        double ux = rawX / mag;
        double uy = rawY / mag;
        double dz = AxisLimits.ClampDeadzone(axis.Deadzone, trigger: false);
        if (mag <= dz) return (0, 0);
        double m = Math.Min(mag, 1.0);
        double shaped = (m - dz) / (1.0 - dz) * AxisLimits.ClampSensitivity(axis.Sensitivity);
        // End dead zone: the last part of the range is ignored, output never exceeds 1 - outer.
        shaped = Math.Min(shaped, 1.0 - AxisLimits.ClampOuterDeadzone(axis.OuterDeadzone));
        shaped = Math.Clamp(shaped, 0.0, 1.0);
        return (ux * shaped, uy * shaped);
    }

    private void ResetTransientLocked()
    {
        _pressed.Clear();
        _pulseRemaining.Clear();
        ClearMouseStateLocked();
        Array.Clear(_toggles, 0, _toggles.Length);
        ResetAxisStateLocked();
        _latest = GamepadState.Neutral;
    }

    private void ClearMouseStateLocked()
    {
        _mouseDx = 0;
        _mouseDy = 0;
        Array.Clear(_mouseDirRemaining, 0, _mouseDirRemaining.Length);
    }

    private void ResetAxisStateLocked()
    {
        _leftStickX = _leftStickY = _rightStickX = _rightStickY = 0;
        _leftTriggerValue = _rightTriggerValue = 0;
    }

    private void PumpPulsesLocked(double dt)
    {
        for (int i = 0; i < _mouseDirRemaining.Length; i++)
        {
            if (_mouseDirRemaining[i] > 0)
                _mouseDirRemaining[i] = Math.Max(0.0, _mouseDirRemaining[i] - dt);
        }

        if (_pulseRemaining.Count == 0) return;
        List<InputId>? expired = null;
        foreach (var id in _pulseRemaining.Keys.ToArray())
        {
            double remaining = _pulseRemaining[id] - dt;
            if (remaining <= 0)
            {
                (expired ??= new List<InputId>()).Add(id);
            }
            else
            {
                _pulseRemaining[id] = remaining;
            }
        }
        if (expired is null) return;
        foreach (var id in expired)
        {
            _pulseRemaining.Remove(id);
            _pressed.Remove(id);
        }
    }

    private void FlipTogglesLocked(InputId id)
    {
        var buttons = _profile.Buttons;
        foreach (var control in GamepadControls.DigitalButtons)
        {
            if (!buttons.TryGetValue(control, out var binding) || binding.Mode != ButtonMode.Toggle) continue;
            if (binding.Inputs.Contains(id)) _toggles[(int)control] = !_toggles[(int)control];
        }
    }

    private bool AnyPressedLocked(List<InputId> inputs)
    {
        for (int i = 0; i < inputs.Count; i++)
            if (_pressed.Contains(inputs[i])) return true;
        return false;
    }

    /// <summary>A stick direction is active when a bound key/button is held or bound directional mouse movement is happening.</summary>
    private bool AnyDirectionActiveLocked(List<InputId> inputs)
    {
        for (int i = 0; i < inputs.Count; i++)
        {
            var id = inputs[i];
            if (id.IsMouseMoveDirection)
            {
                if (_mouseDirRemaining[(int)id.MouseMoveDirection] > 0) return true;
            }
            else if (_pressed.Contains(id))
            {
                return true;
            }
        }
        return false;
    }

    private GamepadState EvaluateLocked(double dt)
    {
        var profile = _profile;

        GamepadButtons buttons = GamepadButtons.None;
        foreach (var control in GamepadControls.DigitalButtons)
        {
            var binding = profile.GetButton(control);
            bool active = binding.Mode == ButtonMode.Toggle
                ? _toggles[(int)control]
                : AnyPressedLocked(binding.Inputs);
            if (active) buttons |= GamepadControls.ToButtonFlag(control);
        }

        double leftTrigger = EvaluateTriggerLocked(profile.LeftTrigger, ref _leftTriggerValue, dt);
        double rightTrigger = EvaluateTriggerLocked(profile.RightTrigger, ref _rightTriggerValue, dt);

        EvaluateStickLocked(profile.LeftStick, ref _leftStickX, ref _leftStickY, dt);
        EvaluateStickLocked(profile.RightStick, ref _rightStickX, ref _rightStickY, dt);

        _mouseDx = 0;
        _mouseDy = 0;

        return new GamepadState(buttons, leftTrigger, rightTrigger, _leftStickX, _leftStickY, _rightStickX, _rightStickY);
    }

    private double EvaluateTriggerLocked(TriggerBinding binding, ref double current, double dt)
    {
        double raw = AnyPressedLocked(binding.Inputs) ? 1.0 : 0.0;
        var axis = binding.Axis;
        double dz = AxisLimits.ClampDeadzone(axis.Deadzone, trigger: true);
        double target = 0.0;
        if (raw > dz)
        {
            target = Math.Clamp((raw - dz) / (1.0 - dz) * AxisLimits.ClampSensitivity(axis.Sensitivity), 0.0, 1.0);
            target = Math.Min(target, 1.0 - AxisLimits.ClampOuterDeadzone(axis.OuterDeadzone));
        }

        double alpha = SmoothingAlpha(axis.Smoothing, dt);
        current += (target - current) * alpha;
        if (current < 0.0005) current = 0.0;
        else if (current > 0.9995) current = 1.0;
        return current;
    }

    private void EvaluateStickLocked(StickBinding binding, ref double sx, ref double sy, double dt)
    {
        double targetX = 0.0, targetY = 0.0;

        double dx = (AnyDirectionActiveLocked(binding.Right) ? 1.0 : 0.0) - (AnyDirectionActiveLocked(binding.Left) ? 1.0 : 0.0);
        double dy = (AnyDirectionActiveLocked(binding.Up) ? 1.0 : 0.0) - (AnyDirectionActiveLocked(binding.Down) ? 1.0 : 0.0);

        if (dx != 0.0 || dy != 0.0)
        {
            if (dx != 0.0 && dy != 0.0)
            {
                dx *= 0.70710678118654752;
                dy *= 0.70710678118654752;
            }
            (targetX, targetY) = ShapeStickVector(dx, dy, binding.Axis);
        }
        else if (binding.MouseMove && (_mouseDx != 0.0 || _mouseDy != 0.0))
        {
            double vx = _mouseDx / dt / MouseFullDeflectionSpeed;
            double vy = -_mouseDy / dt / MouseFullDeflectionSpeed; // screen Y grows down, stick Y grows up
            (targetX, targetY) = ShapeStickVector(vx, vy, binding.Axis);
        }

        double alpha = SmoothingAlpha(binding.Axis.Smoothing, dt);
        sx += (targetX - sx) * alpha;
        sy += (targetY - sy) * alpha;
        if (Math.Abs(sx) < 0.0004) sx = 0.0;
        if (Math.Abs(sy) < 0.0004) sy = 0.0;
    }
}
