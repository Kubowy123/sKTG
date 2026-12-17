using System.Diagnostics;
using System.Runtime.InteropServices;
using Nefarius.ViGEm.Client.Exceptions;
using sKTG.Core.Inputs;

namespace sKTG.Core.Engine;

public enum GamepadStatus
{
    Disabled,
    Running,
    DriverMissing,
    Error
}

/// <summary>
/// Owns the emulation loop (250 Hz), the virtual gamepad backend and the on/off state.
/// Turning the gamepad off disconnects the virtual controller without closing the application.
/// </summary>
public sealed class GamepadService : IDisposable
{
    private readonly EmulationEngine _engine = new();
    private readonly IGamepadSink _sink;
    private readonly object _sinkGate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly AutoResetEvent _wake = new(false);

    private Thread? _thread;
    private CancellationTokenSource? _cts;
    private GamepadStatus _status = GamepadStatus.Disabled;
    private string? _errorMessage;
    private int _disposed;

    public EmulationEngine Engine => _engine;

    public GamepadStatus Status
    {
        get { lock (_sinkGate) return _status; }
    }

    public string? ErrorMessage
    {
        get { lock (_sinkGate) return _errorMessage; }
    }

    public bool IsRunning => Status == GamepadStatus.Running;

    public event Action? StatusChanged;

    public GamepadService(IGamepadSink sink)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    public void Start()
    {
        if (_thread is not null || _disposed != 0) return;
        _cts = new CancellationTokenSource();
        _thread = new Thread(() => WorkerLoop(_cts.Token))
        {
            IsBackground = true,
            Name = "sKTG Emulation Loop",
            Priority = ThreadPriority.AboveNormal
        };
        _thread.Start();
    }

    /// <summary>Tries to turn the emulation on or off. Returns true when the request succeeded.</summary>
    public bool SetEnabled(bool enable)
    {
        bool changed = false;
        bool success;

        lock (_sinkGate)
        {
            if (enable)
            {
                if (_status == GamepadStatus.Running && _engine.Enabled) return true;
                try
                {
                    _sink.Connect();
                    _engine.Enabled = true;
                    _status = GamepadStatus.Running;
                    _errorMessage = null;
                    success = true;
                    changed = true;
                }
                catch (VigemBusNotFoundException ex)
                {
                    _engine.Enabled = false;
                    _status = GamepadStatus.DriverMissing;
                    _errorMessage = ex.Message;
                    success = false;
                    changed = true;
                }
                catch (Exception ex) when (IsDriverMissing(ex))
                {
                    _engine.Enabled = false;
                    _status = GamepadStatus.DriverMissing;
                    _errorMessage = ex.Message;
                    success = false;
                    changed = true;
                }
                catch (Exception ex)
                {
                    _engine.Enabled = false;
                    _status = GamepadStatus.Error;
                    _errorMessage = ex.Message;
                    success = false;
                    changed = true;
                }
            }
            else
            {
                _engine.Enabled = false;
                try { _sink.Disconnect(); } catch { /* ignored */ }
                _status = GamepadStatus.Disabled;
                _errorMessage = null;
                success = true;
                changed = true;
            }
        }

        if (changed)
        {
            _wake.Set();
            StatusChanged?.Invoke();
        }
        return success;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { _cts?.Cancel(); } catch { /* ignored */ }
        try { _wake.Set(); } catch { /* ignored */ }
        try { _thread?.Join(1000); } catch { /* ignored */ }
        lock (_sinkGate)
        {
            _engine.Enabled = false;
            try { _sink.Dispose(); } catch { /* ignored */ }
            _status = GamepadStatus.Disabled;
        }
        if (_thread is null || !_thread.IsAlive)
        {
            try { _wake.Dispose(); } catch { /* ignored */ }
        }
    }

    private static bool IsDriverMissing(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is VigemBusNotFoundException or VigemBusAccessFailedException or VigemBusInvalidHandleException)
                return true;
        }
        return false;
    }

    private void WorkerLoop(CancellationToken token)
    {
        // The 1 ms system timer resolution is only requested while the gamepad is actually running;
        // when it is off the loop sleeps and the system timer is released, which saves battery.
        bool raisedTimerResolution = false;
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(4));
            double last = _clock.Elapsed.TotalSeconds;

            while (!token.IsCancellationRequested)
            {
                // While the gamepad is off the loop sleeps, so an idle (disabled) app uses no CPU.
                bool running;
                lock (_sinkGate) running = _status == GamepadStatus.Running && _engine.Enabled;
                if (!running)
                {
                    if (raisedTimerResolution)
                    {
                        try { timeEndPeriod(1); } catch { /* ignored */ }
                        raisedTimerResolution = false;
                    }
                    _wake.WaitOne(500);
                    last = _clock.Elapsed.TotalSeconds;
                    continue;
                }

                if (!raisedTimerResolution && OperatingSystem.IsWindows())
                {
                    try { raisedTimerResolution = timeBeginPeriod(1) == 0; } catch { raisedTimerResolution = false; }
                }

                if (!timer.WaitForNextTickAsync(token).AsTask().GetAwaiter().GetResult()) break;

                double now = _clock.Elapsed.TotalSeconds;
                double dt = now - last;
                last = now;

                var state = _engine.ComputeTick(dt);

                bool shouldSubmit;
                lock (_sinkGate) shouldSubmit = _status == GamepadStatus.Running && _engine.Enabled;

                if (!shouldSubmit) continue;
                try
                {
                    lock (_sinkGate)
                    {
                        if (_status == GamepadStatus.Running) _sink.Submit(state);
                    }
                }
                catch (Exception ex)
                {
                    HandleWorkerFailure(ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // normal shutdown
        }
        catch (ObjectDisposedException)
        {
            // normal shutdown
        }
        finally
        {
            if (raisedTimerResolution)
            {
                try { timeEndPeriod(1); } catch { /* ignored */ }
            }
        }
    }

    private void HandleWorkerFailure(Exception ex)
    {
        lock (_sinkGate)
        {
            if (_status != GamepadStatus.Running) return;
            _engine.Enabled = false;
            _status = GamepadStatus.Error;
            _errorMessage = ex.Message;
            try { _sink.Disconnect(); } catch { /* ignored */ }
        }
        StatusChanged?.Invoke();
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint timeBeginPeriod(uint uPeriod);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint timeEndPeriod(uint uPeriod);
}
