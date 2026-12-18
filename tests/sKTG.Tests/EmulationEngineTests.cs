using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Core.Models;
using Xunit;

namespace sKTG.Tests;

public class EmulationEngineTests
{
    private static EmulationEngine CreateEngine(Profile profile)
    {
        var engine = new EmulationEngine();
        engine.SetProfile(profile);
        engine.Enabled = true;
        return engine;
    }

    [Fact]
    public void MouseDirection_PulsesStickThenReturnsToCenter()
    {
        var profile = Profile.CreateEmpty("test");
        profile.LeftStick.Up.Add(InputId.FromMouseMoveDirection(StickDirection.Up));
        profile.LeftStick.Axis = AxisDefaults.Stick(0, 1, 0);
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.AddMouseDelta(0, -12); // cursor moves up -> stick up
        var pushed = engine.ComputeTick(0.02);
        Assert.True(pushed.LeftStickY > 0.4);
        Assert.Equal(0, pushed.LeftStickX, 3);

        // Pulse is 0.12 s; after that the direction must release even with no further mouse events.
        for (int i = 0; i < 8; i++) engine.ComputeTick(0.02);
        var released = engine.ComputeTick(0.02);
        Assert.Equal(0, released.LeftStickY, 3);
        Assert.True(released.IsNeutral);
    }

    [Fact]
    public void KeyAndMouseDirection_CombineOnTheSameStick()
    {
        var profile = Profile.CreateEmpty("test");
        profile.LeftStick.Up.Add(InputId.FromKey(0x57)); // W
        profile.LeftStick.Right.Add(InputId.FromMouseMoveDirection(StickDirection.Right));
        profile.LeftStick.Axis = AxisDefaults.Stick(0, 1, 0);
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.InputDown(InputId.FromKey(0x57));
        engine.AddMouseDelta(15, 0);
        var state = engine.ComputeTick(0.02);

        Assert.True(state.LeftStickY > 0.4);
        Assert.True(state.LeftStickX > 0.4);
    }

    [Fact]
    public void StickClick_EmitsLeftAndRightStickButtons()
    {
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.LeftStickClick).Inputs.Add(InputId.FromKey(0x4A)); // J
        profile.GetButton(GamepadControl.RightStickClick).Inputs.Add(InputId.FromKey(0x4B)); // K
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.InputDown(InputId.FromKey(0x4A));
        engine.InputDown(InputId.FromKey(0x4B));
        var state = engine.ComputeTick(0.02);
        Assert.True(state.Buttons.HasFlag(GamepadButtons.LeftStick));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.RightStick));

        engine.InputUp(InputId.FromKey(0x4A));
        state = engine.ComputeTick(0.02);
        Assert.False(state.Buttons.HasFlag(GamepadButtons.LeftStick));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.RightStick));
    }

    [Fact]
    public void SameInput_CanDriveMultipleControls()
    {
        var profile = Profile.CreateEmpty("test");
        var key = InputId.FromKey(0x4A);
        profile.GetButton(GamepadControl.A).Inputs.Add(key);
        profile.GetButton(GamepadControl.B).Inputs.Add(key);
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.InputDown(key);
        var state = engine.ComputeTick(0.02);
        Assert.True(state.Buttons.HasFlag(GamepadButtons.A));
        Assert.True(state.Buttons.HasFlag(GamepadButtons.B));
    }

    [Fact]
    public void CaptureActive_ForcesNeutralAndReleasesPulses()
    {
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.A).Inputs.Add(InputId.FromKey(0x20));
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.InputDown(InputId.FromKey(0x20));
        Assert.True(engine.ComputeTick(0.02).Buttons.HasFlag(GamepadButtons.A));

        engine.CaptureActive = true;
        Assert.True(engine.ComputeTick(0.02).IsNeutral);

        engine.CaptureActive = false;
        engine.ResetTransient();
        Assert.True(engine.ComputeTick(0.02).IsNeutral);
    }

    [Fact]
    public void ResetTransient_RaisesNeutralState()
    {
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.A).Inputs.Add(InputId.FromKey(0x20));
        profile.Normalize();

        var engine = CreateEngine(profile);
        engine.InputDown(InputId.FromKey(0x20));
        Assert.True(engine.ComputeTick(0.02).Buttons.HasFlag(GamepadButtons.A));

        GamepadState? notified = null;
        engine.StateChanged += state => notified = state;
        engine.ResetTransient();

        Assert.True(notified.HasValue);
        Assert.True(notified.Value.IsNeutral);
        Assert.True(engine.Latest.IsNeutral);
    }

    [Fact]
    public void WheelBinding_IsAPulse()
    {
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.A).Inputs.Add(InputId.FromWheel(WheelDirection.Up));
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.Wheel(InputId.FromWheel(WheelDirection.Up));
        Assert.True(engine.ComputeTick(0.02).Buttons.HasFlag(GamepadButtons.A));

        for (int i = 0; i < 10; i++) engine.ComputeTick(0.02);
        Assert.False(engine.ComputeTick(0.02).Buttons.HasFlag(GamepadButtons.A));
    }

    [Fact]
    public void ShapeStickVector_AppliesDeadzoneSensitivityAndUnitCircle()
    {
        var axis = new AxisSettings { Deadzone = 0.2, Sensitivity = 1.5, Smoothing = 0 };
        var (x, y) = EmulationEngine.ShapeStickVector(2, 0, axis);
        Assert.Equal(1.0, x, 6);
        Assert.Equal(0.0, y, 6);

        var (dx, dy) = EmulationEngine.ShapeStickVector(0.1, 0, axis);
        Assert.Equal(0.0, dx, 6);
        Assert.Equal(0.0, dy, 6);
    }

    [Fact]
    public void OuterDeadzone_CapsStickAndTriggerOutput()
    {
        var profile = Profile.CreateEmpty("test");
        profile.LeftStick.Right.Add(InputId.FromKey(0x44)); // D
        profile.LeftStick.Axis = new AxisSettings { Deadzone = 0, OuterDeadzone = 0.25, Sensitivity = 1, Smoothing = 0 };
        profile.RightTrigger.Inputs.Add(InputId.FromKey(0x20)); // Space
        profile.RightTrigger.Axis = new AxisSettings { Deadzone = 0, OuterDeadzone = 0.40, Sensitivity = 1, Smoothing = 0 };
        profile.Normalize();
        var engine = CreateEngine(profile);

        engine.InputDown(InputId.FromKey(0x44));
        engine.InputDown(InputId.FromKey(0x20));
        var state = engine.ComputeTick(0.02);

        Assert.Equal(0.75, state.LeftStickX, 6);
        Assert.Equal(0.60, state.RightTrigger, 6);
        Assert.Equal(0.0, state.LeftStickY, 6);
    }

    [Fact]
    public void OuterDeadzone_IsNormalizedAndCloned()
    {
        var axis = new AxisSettings { OuterDeadzone = 0.9 };
        axis.Normalize(trigger: false);
        Assert.Equal(AxisLimits.OuterDeadzoneMax, axis.OuterDeadzone);
        Assert.Equal(axis.OuterDeadzone, axis.Clone().OuterDeadzone, 6);

        axis.OuterDeadzone = double.NaN;
        axis.Normalize(trigger: true);
        Assert.Equal(0, axis.OuterDeadzone, 6);
    }
}
