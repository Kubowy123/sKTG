using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace sKTG.Core.Engine;

/// <summary>Emits a virtual Xbox 360 controller through the ViGEmBus driver.</summary>
public sealed class ViGEmSink : IGamepadSink
{
    private readonly object _gate = new();
    private ViGEmClient? _client;
    private IXbox360Controller? _pad;
    private GamepadState? _lastSubmitted;
    private long _settleUntilTick;
    private bool _connected;

    /// <summary>How long the freshly connected pad keeps receiving the same report (driver start-up).</summary>
    private const int ConnectSettleMilliseconds = 1500;

    /// <summary>Smallest trigger step; used to force a state change on a freshly created device.</summary>
    private const double TriggerNudge = 1.0 / 255.0;

    public bool IsConnected
    {
        get { lock (_gate) return _connected; }
    }

    public void Connect()
    {
        lock (_gate)
        {
            if (_connected) return;
            try
            {
                _client ??= new ViGEmClient();
                var pad = _client.CreateXbox360Controller();
                pad.AutoSubmitReport = false;
                pad.Connect();
                _pad = pad;
                _lastSubmitted = null;
                SendReport(pad, GamepadState.Neutral);
                // The bus needs a moment before it accepts reports; anything sent earlier is dropped and
                // XInput keeps showing the device's placeholder values. Keep pushing the state for a short
                // while so the pad always starts neutral instead of waiting for the first key press.
                _settleUntilTick = Environment.TickCount64 + ConnectSettleMilliseconds;
                _connected = true;
            }
            catch
            {
                _connected = false;
                try { _pad?.Disconnect(); } catch { /* ignored */ }
                _pad = null;
                throw;
            }
        }
    }

    public void Disconnect()
    {
        IXbox360Controller? pad;
        lock (_gate)
        {
            _connected = false;
            pad = _pad;
            _pad = null;
            _lastSubmitted = null;
            _settleUntilTick = 0;
        }
        if (pad is not null)
        {
            try { pad.Disconnect(); } catch { /* ignored */ }
        }
    }

    public void Submit(GamepadState state)
    {
        lock (_gate)
        {
            if (!_connected || _pad is null) return;
            bool force = Environment.TickCount64 < _settleUntilTick;
            if (!force && _lastSubmitted.HasValue && _lastSubmitted.Value.Equals(state)) return;
            if (force)
            {
                // A brand-new device can keep the placeholder state XInput reports until it receives a
                // report that actually differs, so alternate with a one-step trigger change for a moment.
                SendReport(_pad, state with { RightTrigger = Math.Min(1.0, state.RightTrigger + TriggerNudge) });
            }
            SendReport(_pad, state);
            _lastSubmitted = state;
        }
    }

    public void Dispose()
    {
        Disconnect();
        lock (_gate)
        {
            try { _client?.Dispose(); } catch { /* ignored */ }
            _client = null;
        }
    }

    private static void SendReport(IXbox360Controller pad, GamepadState s)
    {
        var b = s.Buttons;
        pad.SetButtonState(Xbox360Button.A, b.HasFlag(GamepadButtons.A));
        pad.SetButtonState(Xbox360Button.B, b.HasFlag(GamepadButtons.B));
        pad.SetButtonState(Xbox360Button.X, b.HasFlag(GamepadButtons.X));
        pad.SetButtonState(Xbox360Button.Y, b.HasFlag(GamepadButtons.Y));
        pad.SetButtonState(Xbox360Button.LeftShoulder, b.HasFlag(GamepadButtons.LeftBumper));
        pad.SetButtonState(Xbox360Button.RightShoulder, b.HasFlag(GamepadButtons.RightBumper));
        pad.SetButtonState(Xbox360Button.Back, b.HasFlag(GamepadButtons.View));
        pad.SetButtonState(Xbox360Button.Start, b.HasFlag(GamepadButtons.Menu));
        pad.SetButtonState(Xbox360Button.Guide, b.HasFlag(GamepadButtons.Guide));
        pad.SetButtonState(Xbox360Button.Up, b.HasFlag(GamepadButtons.DpadUp));
        pad.SetButtonState(Xbox360Button.Down, b.HasFlag(GamepadButtons.DpadDown));
        pad.SetButtonState(Xbox360Button.Left, b.HasFlag(GamepadButtons.DpadLeft));
        pad.SetButtonState(Xbox360Button.Right, b.HasFlag(GamepadButtons.DpadRight));
        pad.SetButtonState(Xbox360Button.LeftThumb, b.HasFlag(GamepadButtons.LeftStick));
        pad.SetButtonState(Xbox360Button.RightThumb, b.HasFlag(GamepadButtons.RightStick));

        pad.SetAxisValue(Xbox360Axis.LeftThumbX, s.LeftStickXShort);
        pad.SetAxisValue(Xbox360Axis.LeftThumbY, s.LeftStickYShort);
        pad.SetAxisValue(Xbox360Axis.RightThumbX, s.RightStickXShort);
        pad.SetAxisValue(Xbox360Axis.RightThumbY, s.RightStickYShort);
        pad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LeftTriggerByte);
        pad.SetSliderValue(Xbox360Slider.RightTrigger, s.RightTriggerByte);

        pad.SubmitReport();
    }
}
