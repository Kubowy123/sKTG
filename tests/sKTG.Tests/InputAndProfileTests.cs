using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Core.Models;
using Xunit;

namespace sKTG.Tests;

public class InputAndProfileTests
{
    [Fact]
    public void MouseMoveDirections_RoundTripTokens()
    {
        foreach (var direction in new[] { StickDirection.Up, StickDirection.Down, StickDirection.Left, StickDirection.Right })
        {
            var id = InputId.FromMouseMoveDirection(direction);
            Assert.True(id.IsMouseMoveDirection);
            Assert.Equal(direction, id.MouseMoveDirection);
            Assert.True(InputId.TryParse(id.ToToken(), out var parsed));
            Assert.Equal(id, parsed);
        }
    }

    [Fact]
    public void MouseMoveDirections_AreRejectedForButtonsButKeptForSticks()
    {
        var up = InputId.FromMouseMoveDirection(StickDirection.Up);

        var button = new ButtonBinding { Inputs = { up, InputId.FromKey(0x41) } };
        button.Normalize();
        Assert.Equal(new[] { InputId.FromKey(0x41) }, button.Inputs);

        var stick = new StickBinding { Up = { up, InputId.FromKey(0x57) } };
        stick.Normalize();
        Assert.Contains(up, stick.Up);
        Assert.Contains(InputId.FromKey(0x57), stick.Up);
    }

    [Fact]
    public void DuplicateInputs_AreDeduplicatedButMayAppearOnManyControls()
    {
        var key = InputId.FromKey(0x4A); // J
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.A).Inputs.Add(key);
        profile.GetButton(GamepadControl.A).Inputs.Add(key);
        profile.GetButton(GamepadControl.LeftStickClick).Inputs.Add(key);
        profile.Normalize();

        Assert.Single(profile.GetButton(GamepadControl.A).Inputs);
        Assert.Contains(key, profile.GetButton(GamepadControl.LeftStickClick).Inputs);
    }

    [Fact]
    public void StickClicks_MapToLeftAndRightStickButtons()
    {
        Assert.Equal(GamepadButtons.LeftStick, GamepadControls.ToButtonFlag(GamepadControl.LeftStickClick));
        Assert.Equal(GamepadButtons.RightStick, GamepadControls.ToButtonFlag(GamepadControl.RightStickClick));
        Assert.True(GamepadControls.IsDigitalButton(GamepadControl.LeftStickClick));
        Assert.True(GamepadControls.IsDigitalButton(GamepadControl.RightStickClick));
    }

    [Fact]
    public void NumpadEnter_IsNotNormalizedAwayOrConfusedWithEnter()
    {
        var profile = Profile.CreateEmpty("test");
        profile.GetButton(GamepadControl.A).Inputs.Add(InputId.FromKey(InputId.NumpadEnterKey));
        profile.Normalize();
        Assert.Contains(InputId.FromKey(InputId.NumpadEnterKey), profile.GetButton(GamepadControl.A).Inputs);
        Assert.Equal("key:0x20D", InputId.FromKey(InputId.NumpadEnterKey).ToToken());
    }
}
