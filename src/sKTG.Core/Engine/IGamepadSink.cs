namespace sKTG.Core.Engine;

/// <summary>Abstraction over the virtual gamepad backend (ViGEm in the app, a fake in tests).</summary>
public interface IGamepadSink : IDisposable
{
    bool IsConnected { get; }
    void Connect();
    void Disconnect();
    void Submit(GamepadState state);
}
