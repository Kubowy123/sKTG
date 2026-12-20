using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Core.Models;

namespace sKTG.Controls;

/// <summary>
/// Vector Xbox 360 controller drawing. Every control is a clickable button; active controls light up
/// in response to input. Rendering is strictly on-demand: the per-frame callback is only subscribed
/// while values are actually transitioning, so an idle controller costs no UI CPU.
/// </summary>
public partial class ControllerView : UserControl
{
    public event EventHandler<GamepadControl>? ControlSelected;

    private static readonly GamepadControl[] DigitalControls =
    {
        GamepadControl.A, GamepadControl.B, GamepadControl.X, GamepadControl.Y,
        GamepadControl.LeftBumper, GamepadControl.RightBumper,
        GamepadControl.View, GamepadControl.Menu, GamepadControl.Guide,
        GamepadControl.DpadUp, GamepadControl.DpadDown, GamepadControl.DpadLeft, GamepadControl.DpadRight,
        GamepadControl.LeftStickClick, GamepadControl.RightStickClick
    };

    private const double KnobTravel = 14.0;
    private const double TriggerTravel = 44.0;

    private readonly Dictionary<GamepadControl, UIElement> _hover = new();
    private readonly Dictionary<GamepadControl, UIElement> _active = new();
    private readonly Dictionary<GamepadControl, UIElement> _ring = new();
    private readonly Dictionary<GamepadControl, Ellipse> _dot = new();

    // Animated digital button values (0..1)
    private readonly Dictionary<GamepadControl, double> _digitalCur = new();
    private readonly Dictionary<GamepadControl, double> _digitalTarget = new();

    private double _ltCur, _rtCur, _ltTarget, _rtTarget;
    private double _lsXCur, _lsYCur, _lsXT, _lsYT;
    private double _rsXCur, _rsYCur, _rsXT, _rsYT;

    private bool _rendering;
    private long _lastTick;
    private bool _suspended;
    private bool _hasPending;
    private GamepadState _pending;

    private GamepadControl? _selected;
    private bool _emulationOn = true;
    private Profile? _profile;

    public ControllerView()
    {
        InitializeComponent();

        _hover[GamepadControl.LeftTrigger] = Hover_LeftTrigger;
        _hover[GamepadControl.RightTrigger] = Hover_RightTrigger;
        _hover[GamepadControl.LeftBumper] = Hover_LeftBumper;
        _hover[GamepadControl.RightBumper] = Hover_RightBumper;
        _hover[GamepadControl.Guide] = Hover_Guide;
        _hover[GamepadControl.View] = Hover_View;
        _hover[GamepadControl.Menu] = Hover_Menu;
        _hover[GamepadControl.A] = Hover_A;
        _hover[GamepadControl.B] = Hover_B;
        _hover[GamepadControl.X] = Hover_X;
        _hover[GamepadControl.Y] = Hover_Y;
        _hover[GamepadControl.DpadUp] = Hover_DpadUp;
        _hover[GamepadControl.DpadDown] = Hover_DpadDown;
        _hover[GamepadControl.DpadLeft] = Hover_DpadLeft;
        _hover[GamepadControl.DpadRight] = Hover_DpadRight;
        _hover[GamepadControl.LeftStick] = Hover_LeftStick;
        _hover[GamepadControl.RightStick] = Hover_RightStick;

        _active[GamepadControl.A] = Active_A;
        _active[GamepadControl.B] = Active_B;
        _active[GamepadControl.X] = Active_X;
        _active[GamepadControl.Y] = Active_Y;
        _active[GamepadControl.LeftBumper] = Active_LeftBumper;
        _active[GamepadControl.RightBumper] = Active_RightBumper;
        _active[GamepadControl.View] = Active_View;
        _active[GamepadControl.Menu] = Active_Menu;
        _active[GamepadControl.Guide] = Active_Guide;
        _active[GamepadControl.DpadUp] = Active_DpadUp;
        _active[GamepadControl.DpadDown] = Active_DpadDown;
        _active[GamepadControl.DpadLeft] = Active_DpadLeft;
        _active[GamepadControl.DpadRight] = Active_DpadRight;
        _active[GamepadControl.LeftStickClick] = Active_LeftStickClick;
        _active[GamepadControl.RightStickClick] = Active_RightStickClick;

        foreach (var c in DigitalControls)
        {
            _digitalCur[c] = 0;
            _digitalTarget[c] = 0;
            _active[c].Opacity = 0;
        }

        _ring[GamepadControl.A] = Selected_A;
        _ring[GamepadControl.B] = Selected_B;
        _ring[GamepadControl.X] = Selected_X;
        _ring[GamepadControl.Y] = Selected_Y;
        _ring[GamepadControl.Guide] = Selected_Guide;
        _ring[GamepadControl.View] = Selected_View;
        _ring[GamepadControl.Menu] = Selected_Menu;
        _ring[GamepadControl.LeftBumper] = Selected_LeftBumper;
        _ring[GamepadControl.RightBumper] = Selected_RightBumper;
        _ring[GamepadControl.LeftTrigger] = Selected_LeftTrigger;
        _ring[GamepadControl.RightTrigger] = Selected_RightTrigger;
        _ring[GamepadControl.DpadUp] = Selected_DpadUp;
        _ring[GamepadControl.DpadDown] = Selected_DpadDown;
        _ring[GamepadControl.DpadLeft] = Selected_DpadLeft;
        _ring[GamepadControl.DpadRight] = Selected_DpadRight;
        _ring[GamepadControl.LeftStick] = Ring_LeftStick;
        _ring[GamepadControl.RightStick] = Ring_RightStick;

        _dot[GamepadControl.A] = Dot_A;
        _dot[GamepadControl.B] = Dot_B;
        _dot[GamepadControl.X] = Dot_X;
        _dot[GamepadControl.Y] = Dot_Y;
        _dot[GamepadControl.Guide] = Dot_Guide;
        _dot[GamepadControl.View] = Dot_View;
        _dot[GamepadControl.Menu] = Dot_Menu;
        _dot[GamepadControl.LeftBumper] = Dot_LeftBumper;
        _dot[GamepadControl.RightBumper] = Dot_RightBumper;
        _dot[GamepadControl.LeftTrigger] = Dot_LeftTrigger;
        _dot[GamepadControl.RightTrigger] = Dot_RightTrigger;
        _dot[GamepadControl.DpadUp] = Dot_DpadUp;
        _dot[GamepadControl.DpadDown] = Dot_DpadDown;
        _dot[GamepadControl.DpadLeft] = Dot_DpadLeft;
        _dot[GamepadControl.DpadRight] = Dot_DpadRight;
        _dot[GamepadControl.LeftStick] = Dot_LeftStick;
        _dot[GamepadControl.RightStick] = Dot_RightStick;

        Unloaded += (_, _) => StopRendering();
    }

    // ------------------------------------------------------------------ public API

    public void SetProfile(Profile? profile)
    {
        _profile = profile;
        foreach (var (control, dot) in _dot)
        {
            // Stick clicks live inside the sticks, so the stick's bound dot covers both its
            // directional inputs and its click binding.
            bool bound = profile is not null && (profile.HasAnyBinding(control)
                || (control == GamepadControl.LeftStick && profile.HasAnyBinding(GamepadControl.LeftStickClick))
                || (control == GamepadControl.RightStick && profile.HasAnyBinding(GamepadControl.RightStickClick)));
            dot.Opacity = bound ? 1 : 0;
        }
    }

    public void SetSelected(GamepadControl? control)
    {
        _selected = control;
        // A stick click selection highlights its stick (stick clicks are configured inside the stick panel).
        var ringControl = control switch
        {
            GamepadControl.LeftStickClick => GamepadControl.LeftStick,
            GamepadControl.RightStickClick => GamepadControl.RightStick,
            _ => control
        };
        foreach (var (c, ring) in _ring)
        {
            bool sel = ringControl is not null && c == ringControl.Value;
            ring.Opacity = sel ? 0.95 : 0;
        }

        bool ls = ringControl == GamepadControl.LeftStick;
        bool rs = ringControl == GamepadControl.RightStick;
        KnobRing_LeftStick.Opacity = ls ? 1 : 0;
        KnobRing_RightStick.Opacity = rs ? 1 : 0;
    }

    /// <summary>Dims the controller when the virtual gamepad is turned off.</summary>
    public void SetEmulationOn(bool on)
    {
        if (_emulationOn == on) return;
        _emulationOn = on;
        PadRoot.Opacity = on ? 1.0 : 0.5;
        if (!on) ApplyState(GamepadState.Neutral);
    }

    /// <summary>Stops all visual updates while the window is minimized or hidden.</summary>
    public void SetSuspended(bool suspended)
    {
        if (_suspended == suspended) return;
        _suspended = suspended;
        if (suspended)
        {
            StopRendering();
        }
        else if (_hasPending)
        {
            _hasPending = false;
            ApplyState(_pending);
        }
    }

    public bool IsAnimating => _rendering;

    public void UpdateState(GamepadState state)
    {
        if (_suspended)
        {
            _pending = state;
            _hasPending = true;
            return;
        }
        ApplyState(state);
    }

    /// <summary>Jumps straight to the neutral visual state (used when switching profiles).</summary>
    public void ResetVisualState()
    {
        _pending = GamepadState.Neutral;
        _hasPending = false;
        StopRendering();
        ApplyState(GamepadState.Neutral, force: true);
    }

    // ------------------------------------------------------------------ Input -> targets

    private void ApplyState(GamepadState state, bool force = false)
    {
        bool changed = false;

        foreach (var c in DigitalControls)
        {
            double t = state.IsActive(c) ? 1.0 : 0.0;
            if (Math.Abs(t - _digitalTarget[c]) > 1e-6) { _digitalTarget[c] = t; changed = true; }
        }

        double lt = Math.Clamp(state.LeftTrigger, 0.0, 1.0);
        double rt = Math.Clamp(state.RightTrigger, 0.0, 1.0);
        if (Math.Abs(lt - _ltTarget) > 1e-4) { _ltTarget = lt; changed = true; }
        if (Math.Abs(rt - _rtTarget) > 1e-4) { _rtTarget = rt; changed = true; }

        double lsx = Math.Clamp(state.LeftStickX, -1.0, 1.0) * KnobTravel;
        double lsy = -Math.Clamp(state.LeftStickY, -1.0, 1.0) * KnobTravel;
        double rsx = Math.Clamp(state.RightStickX, -1.0, 1.0) * KnobTravel;
        double rsy = -Math.Clamp(state.RightStickY, -1.0, 1.0) * KnobTravel;
        if (Math.Abs(lsx - _lsXT) > 0.02) { _lsXT = lsx; changed = true; }
        if (Math.Abs(lsy - _lsYT) > 0.02) { _lsYT = lsy; changed = true; }
        if (Math.Abs(rsx - _rsXT) > 0.02) { _rsXT = rsx; changed = true; }
        if (Math.Abs(rsy - _rsYT) > 0.02) { _rsYT = rsy; changed = true; }

        if (force) SnapToTargets();
        else if (changed || NeedsAnimation()) StartRendering();
    }

    private bool NeedsAnimation()
    {
        foreach (var c in DigitalControls)
            if (Math.Abs(_digitalTarget[c] - _digitalCur[c]) > 0.01) return true;
        if (Math.Abs(_ltTarget - _ltCur) > 0.008) return true;
        if (Math.Abs(_rtTarget - _rtCur) > 0.008) return true;
        if (Math.Abs(_lsXT - _lsXCur) > 0.08 || Math.Abs(_lsYT - _lsYCur) > 0.08) return true;
        if (Math.Abs(_rsXT - _rsXCur) > 0.08 || Math.Abs(_rsYT - _rsYCur) > 0.08) return true;
        return false;
    }

    private void SnapToTargets()
    {
        foreach (var c in DigitalControls) _digitalCur[c] = _digitalTarget[c];
        _ltCur = _ltTarget; _rtCur = _rtTarget;
        _lsXCur = _lsXT; _lsYCur = _lsYT; _rsXCur = _rsXT; _rsYCur = _rsYT;
        ApplyVisuals();
    }

    // ------------------------------------------------------------------ Render loop

    private void StartRendering()
    {
        if (_rendering || _suspended) return;
        if (!NeedsAnimation())
        {
            ApplyVisuals();
            return;
        }
        _rendering = true;
        _lastTick = Stopwatch.GetTimestamp();
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        double dt = (now - _lastTick) / (double)Stopwatch.Frequency;
        _lastTick = now;
        if (dt <= 0) return;
        dt = Math.Clamp(dt, 0.004, 0.05);

        // Exponential approach with a ~28 ms time constant: crisp but visibly smooth.
        double alpha = 1.0 - Math.Exp(-dt / 0.028);

        foreach (var c in DigitalControls)
        {
            double cur = _digitalCur[c];
            double t = _digitalTarget[c];
            cur += (t - cur) * alpha;
            if (Math.Abs(t - cur) < 0.01) cur = t;
            _digitalCur[c] = cur;
        }

        _ltCur = Approach(_ltCur, _ltTarget, alpha, 0.006);
        _rtCur = Approach(_rtCur, _rtTarget, alpha, 0.006);
        _lsXCur = Approach(_lsXCur, _lsXT, alpha, 0.06);
        _lsYCur = Approach(_lsYCur, _lsYT, alpha, 0.06);
        _rsXCur = Approach(_rsXCur, _rsXT, alpha, 0.06);
        _rsYCur = Approach(_rsYCur, _rsYT, alpha, 0.06);

        ApplyVisuals();

        if (!NeedsAnimation()) StopRendering();
    }

    private static double Approach(double cur, double target, double alpha, double epsilon)
    {
        cur += (target - cur) * alpha;
        if (Math.Abs(target - cur) < epsilon) cur = target;
        return cur;
    }

    private void ApplyVisuals()
    {
        foreach (var c in DigitalControls)
            _active[c].Opacity = _digitalCur[c];

        Fill_LT.Height = _ltCur * TriggerTravel;
        Fill_RT.Height = _rtCur * TriggerTravel;
        Fill_LT.Opacity = _ltCur > 0.005 ? 1 : 0;
        Fill_RT.Opacity = _rtCur > 0.005 ? 1 : 0;

        KnobT_LeftStick.X = _lsXCur;
        KnobT_LeftStick.Y = _lsYCur;
        KnobT_RightStick.X = _rsXCur;
        KnobT_RightStick.Y = _rsYCur;

        double lm = Math.Min(1.0, Math.Sqrt(_lsXCur * _lsXCur + _lsYCur * _lsYCur) / (KnobTravel * 0.55));
        double rm = Math.Min(1.0, Math.Sqrt(_rsXCur * _rsXCur + _rsYCur * _rsYCur) / (KnobTravel * 0.55));
        Glow_LeftStick.Opacity = lm;
        Glow_RightStick.Opacity = rm;

        bool lActive = lm > 0.05;
        if (lActive != _leftWellActive)
        {
            _leftWellActive = lActive;
            Well_LeftStick.Stroke = lActive ? _wellStrokeGlow : _wellStrokeDim;
        }
        bool rActive = rm > 0.05;
        if (rActive != _rightWellActive)
        {
            _rightWellActive = rActive;
            Well_RightStick.Stroke = rActive ? _wellStrokeGlow : _wellStrokeDim;
        }
    }

    private static readonly Brush _wellStrokeDim = new SolidColorBrush(Color.FromRgb(0x3A, 0x45, 0x60)).GetAsFrozen() as Brush ?? Brushes.Gray;
    private static readonly Brush _wellStrokeGlow = new SolidColorBrush(Color.FromRgb(0x6F, 0x66, 0xD8));
    private bool _leftWellActive;
    private bool _rightWellActive;

    // ------------------------------------------------------------------ UI events

    private void OnControlClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && Enum.TryParse<GamepadControl>(tag, out var control))
            ControlSelected?.Invoke(this, control);
    }

    private void OnControlEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && Enum.TryParse<GamepadControl>(tag, out var control)
            && _hover.TryGetValue(control, out var layer))
        {
            layer.Opacity = 1;
        }
    }

    private void OnControlLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string tag && Enum.TryParse<GamepadControl>(tag, out var control)
            && _hover.TryGetValue(control, out var layer))
        {
            layer.Opacity = 0;
        }
    }
}
