using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using sKTG.Core.Inputs;
using sKTG.Core.Storage;

namespace sKTG.Services;

/// <summary>
/// Global low-level keyboard and mouse hooks (buttons, wheel) plus Raw Input for relative mouse
/// movement. Normally hooks never block or swallow input — every event is passed through to Windows.
/// In Input Lock mode events aimed at other apps are swallowed and routed to the gamepad, while
/// input inside sKTG itself, the emergency shortcut and Alt+Tab stay available.
/// </summary>
public sealed class InputHookService : IDisposable
{
    /// <summary>dwExtraInfo marker for the synthetic Alt+Tab injected by sKTG.</summary>
    private const uint AltTabExtraInfo = 0x534B5447; // "SKTG"

    public event Action<InputId>? InputDown;
    public event Action<InputId>? InputUp;

    /// <summary>
    /// Raised for every non-synthetic key press before Input Lock handling, even while Input Lock
    /// is active or sKTG itself is focused. Used by input capture so it sees the same normalized
    /// key (for example right Alt instead of the fake left Ctrl synthesized by AltGr).
    /// </summary>
    public event Action<InputId>? CaptureKeyDown;
    public event Action<InputId>? Wheel;
    public event Action<int, int>? MouseMoved;
    public event Action? EmergencyHotkeyPressed;
    public event Action<bool>? AltTabRequested;
    public event Action? ScreenshotHotkeyPressed;

    /// <summary>dwExtraInfo marker for synthetic Win+Shift+S injected by sKTG.</summary>
    private const uint ScreenshotExtraInfo = 0x534B5448; // "SKTH"

    /// <summary>Returns true when mouse movement comes from Raw Input, false when it falls back to the hook.</summary>
    public bool RawInputActive { get; private set; }
    public string? ErrorMessage { get; private set; }
    public bool IsInstalled => _kbHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;
    public bool InputLockActive => _lockActive;

    private IntPtr _hwnd;
    private HwndSource? _source;
    private IntPtr _kbHook;
    private IntPtr _mouseHook;
    private HookProc? _kbProc;
    private HookProc? _mouseProc;
    private bool _disposed;
    private POINT _lastMovePoint;
    private bool _hasLastMovePoint;

    // Input Lock state (only touched from hook callbacks / UI thread)
    private bool _lockActive;
    private int _lockEmergencyModifiers;
    private int _lockEmergencyKey;
    private readonly HashSet<int> _lockHeldKeys = new();
    private readonly HashSet<int> _swallowedKeyCodes = new();
    private readonly HashSet<int> _lockFedKeyCodes = new();
    private readonly HashSet<int> _swallowedMouseCodes = new();
    private readonly HashSet<int> _lockFedMouseCodes = new();
    private readonly HashSet<int> _exemptHeldKeyCodes = new();
    private readonly HashSet<int> _exemptHeldMouseCodes = new();
    private HashSet<InputId> _lockExceptions = new();
    private bool _emergencyTriggered;
    private bool _altTabKeyDown;
    private bool _screenshotComboDown;
    private bool _screenshotComboSwallowed;
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public void Install(Window window)
    {
        if (_disposed || IsInstalled) return;
        ErrorMessage = null;
        _hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        IntPtr module = GetModuleHandleW(null);
        _kbProc = KeyboardHookProc;
        _mouseProc = MouseHookProc;
        _kbHook = SetWindowsHookExW(WH_KEYBOARD_LL, _kbProc, module, 0);
        int kbError = _kbHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
        _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, module, 0);
        int mouseError = _mouseHook == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;

        if (_kbHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
        {
            ErrorMessage = new Win32Exception(_kbHook == IntPtr.Zero ? kbError : mouseError).Message;
            Uninstall();
            return;
        }

        RawInputActive = RegisterRawInput();
    }

    public void Uninstall()
    {
        _lockActive = false;
        _lockHeldKeys.Clear();
        _swallowedKeyCodes.Clear();
        _lockFedKeyCodes.Clear();
        _swallowedMouseCodes.Clear();
        _lockFedMouseCodes.Clear();
        _exemptHeldKeyCodes.Clear();
        _exemptHeldMouseCodes.Clear();
        _emergencyTriggered = false;
        _altTabKeyDown = false;
        _screenshotComboDown = false;
        _screenshotComboSwallowed = false;

        if (_kbHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_kbHook);
            _kbHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }
        if (RawInputActive)
        {
            try
            {
                var remove = new RAWINPUTDEVICE[] { new() { usUsagePage = 0x01, usUsage = 0x02, dwFlags = RIDEV_REMOVE, hwndTarget = IntPtr.Zero } };
                RegisterRawInputDevices(remove, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
            catch { /* ignored */ }
            RawInputActive = false;
        }
        _hasLastMovePoint = false;
    }

    /// <summary>
    /// Turns Input Lock on or off. While on, keyboard/mouse events outside the sKTG window are
    /// swallowed (and still raised through the normal events so they can drive the gamepad).
    /// Returns false when the hooks are not installed.
    /// </summary>
    public bool SetInputLock(bool active, int emergencyModifiers, int emergencyKey)
    {
        if (_disposed) return !active;
        if (active)
        {
            if (!IsInstalled) return false;
            _lockEmergencyModifiers = emergencyModifiers & AppSettings.ModifierMask;
            _lockEmergencyKey = emergencyKey;
            _lockHeldKeys.Clear();
            SeedHeldModifiers();
            _lockFedKeyCodes.Clear();
            _lockFedMouseCodes.Clear();
            _exemptHeldKeyCodes.Clear();
            _exemptHeldMouseCodes.Clear();
            _emergencyTriggered = false;
            _altTabKeyDown = false;
            _hasLastMovePoint = false;
            _lockActive = true;
        }
        else
        {
            _lockActive = false;
            _lockHeldKeys.Clear();
            _lockFedKeyCodes.Clear();
            _lockFedMouseCodes.Clear();
            _exemptHeldKeyCodes.Clear();
            _exemptHeldMouseCodes.Clear();
            _emergencyTriggered = false;
            _altTabKeyDown = false;
            _hasLastMovePoint = false;
            // _swallowedKeyCodes / _swallowedMouseCodes are intentionally kept so releases and
            // auto-repeats of inputs captured during the lock are swallowed until they come up.
        }
        return true;
    }

    /// <summary>
    /// Replaces the set of inputs that pass through normally (and never reach the gamepad) while
    /// Input Lock is active. Takes effect immediately, even if the lock is already on.
    /// </summary>
    public void SetInputLockExceptions(IEnumerable<InputId>? inputs)
    {
        var set = new HashSet<InputId>();
        if (inputs is not null)
        {
            foreach (var id in inputs)
                if (id.IsPressable) set.Add(id);
        }
        _lockExceptions = set;
    }

    /// <summary>Sends a synthetic Alt+Tab (or Alt+Shift+Tab) that bypasses Input Lock.</summary>
    public static void InjectAltTab(bool reverse)
    {
        try
        {
            var extra = (UIntPtr)AltTabExtraInfo;
            keybd_event(VK_MENU, 0, 0, extra);
            if (reverse) keybd_event(VK_SHIFT, 0, 0, extra);
            keybd_event(VK_TAB, 0, 0, extra);
            keybd_event(VK_TAB, 0, KEYEVENTF_KEYUP, extra);
            if (reverse) keybd_event(VK_SHIFT, 0, KEYEVENTF_KEYUP, extra);
            keybd_event(VK_MENU, 0, KEYEVENTF_KEYUP, extra);
        }
        catch
        {
            // switching windows must never break the hook
        }
    }

    /// <summary>Sends a synthetic Win+Shift+S that opens the Windows screenshot overlay.</summary>
    public static void InjectScreenshotHotkey()
    {
        try
        {
            var extra = (UIntPtr)ScreenshotExtraInfo;
            keybd_event(VK_LWIN, 0, 0, extra);
            keybd_event(VK_SHIFT, 0, 0, extra);
            keybd_event(VK_S, 0, 0, extra);
            keybd_event(VK_S, 0, KEYEVENTF_KEYUP, extra);
            keybd_event(VK_SHIFT, 0, KEYEVENTF_KEYUP, extra);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, extra);
        }
        catch
        {
            // opening the screenshot overlay must never break the hook
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
        InputDown = null;
        InputUp = null;
        CaptureKeyDown = null;
        Wheel = null;
        MouseMoved = null;
        EmergencyHotkeyPressed = null;
        AltTabRequested = null;
        ScreenshotHotkeyPressed = null;
    }

    private bool RegisterRawInput()
    {
        try
        {
            var devices = new RAWINPUTDEVICE[]
            {
                new() { usUsagePage = 0x01, usUsage = 0x02, dwFlags = RIDEV_INPUTSINK, hwndTarget = _hwnd }
            };
            return RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        }
        catch
        {
            return false;
        }
    }

    private IntPtr KeyboardHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            bool down = msg is WM_KEYDOWN or WM_SYSKEYDOWN;
            bool up = msg is WM_KEYUP or WM_SYSKEYUP;
            if (down || up)
            {
                try
                {
                    var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    int rawVk = (int)info.vkCode;

                    // Synthetic Alt+Tab and screenshot shortcuts injected by sKTG pass straight to Windows.
                    if ((info.flags & LLKHF_INJECTED) != 0 &&
                        (info.dwExtraInfo == (UIntPtr)AltTabExtraInfo || info.dwExtraInfo == (UIntPtr)ScreenshotExtraInfo))
                        return CallNextHookEx(_kbHook, nCode, wParam, lParam);

                    // AltGr (right Alt on many layouts) makes Windows synthesize a "fake" left Ctrl
                    // press/release. It is reported as an extended-scan VK_LCONTROL, so ignore it:
                    // the real right-Alt event follows immediately and must stay bindable.
                    if ((rawVk == 0x11 || rawVk == 0xA2) &&
                        ((info.scanCode & 0x200) != 0 || (info.flags & 0x01) != 0))
                    {
                        if (_lockActive) return (IntPtr)1;
                        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
                    }

                    var id = NormalizeKey(info);

                    if (down)
                    {
                        try { CaptureKeyDown?.Invoke(id); } catch { /* ignored */ }
                    }

                    // Win+Shift+S opens the Windows screenshot overlay. It is never sent to the
                    // gamepad; while Input Lock is active the keys are swallowed and sKTG injects the
                    // shortcut after temporarily releasing the lock.
                    if (rawVk == VK_S)
                    {
                        if (down && IsScreenshotShortcutHeld())
                        {
                            if (!_screenshotComboDown)
                            {
                                _screenshotComboDown = true;
                                _screenshotComboSwallowed = _lockActive;
                                if (_lockActive)
                                {
                                    _lockHeldKeys.Add(id.Code);
                                    _swallowedKeyCodes.Add(id.Code);
                                    _lockFedKeyCodes.Remove(id.Code);
                                }
                                try { ScreenshotHotkeyPressed?.Invoke(); } catch { /* ignored */ }
                            }
                            if (_lockActive) return (IntPtr)1;
                            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
                        }
                        if (!down && _screenshotComboDown)
                        {
                            _screenshotComboDown = false;
                            bool swallowed = _screenshotComboSwallowed;
                            _screenshotComboSwallowed = false;
                            if (!_lockActive)
                            {
                                _swallowedKeyCodes.Remove(id.Code);
                                _lockFedKeyCodes.Remove(id.Code);
                                return swallowed ? (IntPtr)1 : CallNextHookEx(_kbHook, nCode, wParam, lParam);
                            }
                        }
                    }

                    if (_lockActive)
                    {
                        IntPtr result;
                        if (down) HandleLockedKeyDown(rawVk, id, nCode, wParam, lParam, out result);
                        else HandleLockedKeyUp(rawVk, id, nCode, wParam, lParam, out result);
                        return result;
                    }

                    // After Input Lock ends, swallow auto-repeats and releases of keys whose
                    // presses were captured during the lock.
                    if (!down && _swallowedKeyCodes.Remove(id.Code))
                    {
                        if (id.Code == VK_TAB) _altTabKeyDown = false;
                        return (IntPtr)1;
                    }
                    if (down && _swallowedKeyCodes.Contains(id.Code))
                    {
                        if (id.Code == VK_TAB) _altTabKeyDown = false;
                        return (IntPtr)1;
                    }

                    if (down) InputDown?.Invoke(id);
                    else InputUp?.Invoke(id);
                }
                catch { /* never let a subscriber break the hook chain */ }
            }
        }
        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private void HandleLockedKeyDown(int rawVk, InputId id, int nCode, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        _lockHeldKeys.Add(id.Code);

        // The emergency shortcut always wins, even while the sKTG window is focused.
        if (rawVk == _lockEmergencyKey &&
            (HeldModifiers() & _lockEmergencyModifiers) == _lockEmergencyModifiers)
        {
            _swallowedKeyCodes.Add(id.Code);
            if (_lockFedKeyCodes.Remove(id.Code))
            {
                try { InputUp?.Invoke(id); } catch { /* ignored */ }
            }
            if (!_emergencyTriggered)
            {
                _emergencyTriggered = true;
                try { EmergencyHotkeyPressed?.Invoke(); } catch { /* ignored */ }
            }
            result = (IntPtr)1;
            return;
        }

        bool ownWindow = IsOwnWindowForeground();

        // Configured exceptions pass straight through to Windows and never reach the gamepad.
        if (_lockExceptions.Contains(id))
        {
            _exemptHeldKeyCodes.Add(id.Code);
            _swallowedKeyCodes.Remove(id.Code);
            if (_lockFedKeyCodes.Remove(id.Code))
            {
                try { InputUp?.Invoke(id); } catch { /* ignored */ }
            }
            result = CallNextHookEx(_kbHook, nCode, wParam, lParam);
            return;
        }

        // Auto-repeat of a key whose press was already swallowed stays hidden.
        if (!ownWindow && _swallowedKeyCodes.Contains(id.Code))
        {
            result = (IntPtr)1;
            return;
        }

        // Keep Alt+Tab (and Alt+Shift+Tab) working from other apps without leaking keys to them.
        if (!ownWindow && id.Code == VK_TAB && (HeldModifiers() & AppSettings.ModifierAlt) != 0)
        {
            _swallowedKeyCodes.Add(id.Code);
            _lockFedKeyCodes.Remove(id.Code);
            if (!_altTabKeyDown)
            {
                _altTabKeyDown = true;
                bool reverse = (HeldModifiers() & AppSettings.ModifierShift) != 0;
                try { AltTabRequested?.Invoke(reverse); } catch { /* ignored */ }
            }
            result = (IntPtr)1;
            return;
        }

        if (ownWindow)
        {
            // The user is using sKTG itself: leave input untouched and don't feed the gamepad.
            result = CallNextHookEx(_kbHook, nCode, wParam, lParam);
            return;
        }

        _swallowedKeyCodes.Add(id.Code);
        _lockFedKeyCodes.Add(id.Code);
        try { InputDown?.Invoke(id); } catch { /* ignored */ }
        result = (IntPtr)1;
    }

    private void HandleLockedKeyUp(int rawVk, InputId id, int nCode, IntPtr wParam, IntPtr lParam, out IntPtr result)
    {
        _lockHeldKeys.Remove(id.Code);
        bool wasExempt = _exemptHeldKeyCodes.Remove(id.Code);
        bool wasSwallowed = _swallowedKeyCodes.Remove(id.Code);
        bool wasFed = _lockFedKeyCodes.Remove(id.Code);

        if (wasFed)
        {
            try { InputUp?.Invoke(id); } catch { /* ignored */ }
            if (id.Code == VK_TAB) _altTabKeyDown = false;
            result = (IntPtr)1;
            return;
        }

        if (wasSwallowed)
        {
            if (id.Code == VK_TAB) _altTabKeyDown = false;
            result = (IntPtr)1;
            return;
        }
        if (id.Code == VK_TAB) _altTabKeyDown = false;

        // Releases of configured exceptions always reach Windows (even if the exception was
        // removed while the input was held).
        if (wasExempt || _lockExceptions.Contains(id))
        {
            result = CallNextHookEx(_kbHook, nCode, wParam, lParam);
            return;
        }

        // A key pressed inside sKTG and released after focus left it is swallowed so the other
        // app never sees an unmatched key-up. Keys pressed inside sKTG keep their key-up.
        if (IsOwnWindowForeground())
            result = CallNextHookEx(_kbHook, nCode, wParam, lParam);
        else
            result = (IntPtr)1;
    }

    private static bool IsScreenshotShortcutHeld()
    {
        bool win = (GetAsyncKeyState(VK_LWIN) & 0x8000) != 0 || (GetAsyncKeyState(VK_RWIN) & 0x8000) != 0;
        bool shift = (GetAsyncKeyState(VK_SHIFT) & 0x8000) != 0;
        return win && shift;
    }

    private void SeedHeldModifiers()
    {
        // Modifiers may already be held (and therefore not seen by the lock) when it turns on.
        int[] modifierKeys = { 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C };
        foreach (int key in modifierKeys)
        {
            if ((GetAsyncKeyState(key) & 0x8000) != 0)
                _lockHeldKeys.Add(key);
        }
    }

    private int HeldModifiers()
    {
        int mods = 0;
        foreach (int key in _lockHeldKeys)
        {
            if (key is 0xA0 or 0xA1) mods |= AppSettings.ModifierShift;
            else if (key is 0xA2 or 0xA3) mods |= AppSettings.ModifierControl;
            else if (key is 0xA4 or 0xA5) mods |= AppSettings.ModifierAlt;
            else if (key is 0x5B or 0x5C) mods |= AppSettings.ModifierWin;
        }
        return mods;
    }

    private bool IsOwnWindowForeground()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        GetWindowThreadProcessId(fg, out uint pid);
        return pid == _ownPid;
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            try
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                bool ownWindow = IsOwnWindowForeground();
                bool isButton = TryGetMouseButtonEvent(msg, info.mouseData, out var buttonId, out bool isDown);

                if (!_lockActive)
                {
                    // Swallow releases of buttons whose presses were captured during the lock.
                    if (isButton && !isDown && _swallowedMouseCodes.Remove(buttonId.Code))
                        return (IntPtr)1;

                    DispatchMouseEvent(msg, info);
                    return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                }

                if (isButton)
                {
                    if (isDown)
                    {
                        // Inside sKTG the mouse works normally and never drives the gamepad.
                        if (ownWindow) return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                        // Configured exceptions pass straight through to Windows and are not fed to the pad.
                        if (_lockExceptions.Contains(buttonId))
                        {
                            _exemptHeldMouseCodes.Add(buttonId.Code);
                            _swallowedMouseCodes.Remove(buttonId.Code);
                            if (_lockFedMouseCodes.Remove(buttonId.Code))
                            {
                                try { InputUp?.Invoke(buttonId); } catch { /* ignored */ }
                            }
                            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                        }
                        _swallowedMouseCodes.Add(buttonId.Code);
                        _lockFedMouseCodes.Add(buttonId.Code);
                        try { InputDown?.Invoke(buttonId); } catch { /* ignored */ }
                        return (IntPtr)1;
                    }

                    bool wasFed = _lockFedMouseCodes.Remove(buttonId.Code);
                    bool wasSwallowed = _swallowedMouseCodes.Remove(buttonId.Code);
                    bool wasExempt = _exemptHeldMouseCodes.Remove(buttonId.Code);
                    if (wasFed)
                    {
                        try { InputUp?.Invoke(buttonId); } catch { /* ignored */ }
                        return (IntPtr)1;
                    }
                    if (wasSwallowed) return (IntPtr)1;
                    if (wasExempt || _lockExceptions.Contains(buttonId))
                        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                    return ownWindow ? CallNextHookEx(_mouseHook, nCode, wParam, lParam) : (IntPtr)1;
                }

                // Inside sKTG the mouse works normally: pass moves, wheels and clicks through.
                if (ownWindow) return CallNextHookEx(_mouseHook, nCode, wParam, lParam);

                switch (msg)
                {
                    case WM_MOUSEWHEEL:
                    {
                        short delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                        if (delta != 0)
                        {
                            var wheelId = InputId.FromWheel(delta > 0 ? WheelDirection.Up : WheelDirection.Down);
                            if (_lockExceptions.Contains(wheelId))
                                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                            Wheel?.Invoke(wheelId);
                        }
                        break;
                    }
                    case WM_MOUSEHWHEEL:
                    {
                        short delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                        if (delta != 0)
                        {
                            var wheelId = InputId.FromWheel(delta > 0 ? WheelDirection.Right : WheelDirection.Left);
                            if (_lockExceptions.Contains(wheelId))
                                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                            Wheel?.Invoke(wheelId);
                        }
                        break;
                    }
                    // WM_MOUSEMOVE is swallowed; Raw Input tracks movement for the gamepad.
                }
                return (IntPtr)1;
            }
            catch
            {
                if (_lockActive) return (IntPtr)1;
                /* never let a subscriber break the hook chain */
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void DispatchMouseEvent(int msg, MSLLHOOKSTRUCT info)
    {
        switch (msg)
        {
            case WM_LBUTTONDOWN: InputDown?.Invoke(InputId.FromMouseButton(MouseButton.Left)); break;
            case WM_LBUTTONUP: InputUp?.Invoke(InputId.FromMouseButton(MouseButton.Left)); break;
            case WM_RBUTTONDOWN: InputDown?.Invoke(InputId.FromMouseButton(MouseButton.Right)); break;
            case WM_RBUTTONUP: InputUp?.Invoke(InputId.FromMouseButton(MouseButton.Right)); break;
            case WM_MBUTTONDOWN: InputDown?.Invoke(InputId.FromMouseButton(MouseButton.Middle)); break;
            case WM_MBUTTONUP: InputUp?.Invoke(InputId.FromMouseButton(MouseButton.Middle)); break;
            case WM_XBUTTONDOWN:
                InputDown?.Invoke(InputId.FromMouseButton(XButton(info.mouseData)));
                break;
            case WM_XBUTTONUP:
                InputUp?.Invoke(InputId.FromMouseButton(XButton(info.mouseData)));
                break;
            case WM_MOUSEWHEEL:
            {
                short delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                if (delta > 0) Wheel?.Invoke(InputId.FromWheel(WheelDirection.Up));
                else if (delta < 0) Wheel?.Invoke(InputId.FromWheel(WheelDirection.Down));
                break;
            }
            case WM_MOUSEHWHEEL:
            {
                short delta = unchecked((short)((info.mouseData >> 16) & 0xFFFF));
                if (delta > 0) Wheel?.Invoke(InputId.FromWheel(WheelDirection.Right));
                else if (delta < 0) Wheel?.Invoke(InputId.FromWheel(WheelDirection.Left));
                break;
            }
            case WM_MOUSEMOVE:
                // Fallback only: Raw Input is the primary source of relative movement.
                if (!RawInputActive)
                {
                    if (_hasLastMovePoint)
                    {
                        int dx = info.pt.x - _lastMovePoint.x;
                        int dy = info.pt.y - _lastMovePoint.y;
                        if (dx != 0 || dy != 0)
                        {
                            _lastMovePoint = info.pt;
                            MouseMoved?.Invoke(dx, dy);
                        }
                    }
                    else
                    {
                        _lastMovePoint = info.pt;
                        _hasLastMovePoint = true;
                    }
                }
                break;
        }
    }

    private static bool TryGetMouseButtonEvent(int msg, uint mouseData, out InputId id, out bool isDown)
    {
        switch (msg)
        {
            case WM_LBUTTONDOWN: id = InputId.FromMouseButton(MouseButton.Left); isDown = true; return true;
            case WM_LBUTTONUP: id = InputId.FromMouseButton(MouseButton.Left); isDown = false; return true;
            case WM_RBUTTONDOWN: id = InputId.FromMouseButton(MouseButton.Right); isDown = true; return true;
            case WM_RBUTTONUP: id = InputId.FromMouseButton(MouseButton.Right); isDown = false; return true;
            case WM_MBUTTONDOWN: id = InputId.FromMouseButton(MouseButton.Middle); isDown = true; return true;
            case WM_MBUTTONUP: id = InputId.FromMouseButton(MouseButton.Middle); isDown = false; return true;
            case WM_XBUTTONDOWN: id = InputId.FromMouseButton(XButton(mouseData)); isDown = true; return true;
            case WM_XBUTTONUP: id = InputId.FromMouseButton(XButton(mouseData)); isDown = false; return true;
            default: id = default; isDown = false; return false;
        }
    }

    private static MouseButton XButton(uint mouseData) =>
        ((mouseData >> 16) & 0xFFFF) == 1 ? MouseButton.X1 : MouseButton.X2;

    private static InputId NormalizeKey(KBDLLHOOKSTRUCT info)
    {
        int vk = (int)info.vkCode;
        uint scan = info.scanCode & 0xFF;
        bool extended = (info.flags & 0x01) != 0;

        if (vk == 0x10) vk = scan == 0x36 ? 0xA1 : 0xA0;       // Shift -> left / right
        else if (vk == 0x11) vk = extended ? 0xA3 : 0xA2;      // Ctrl  -> left / right
        else if (vk == 0x12) vk = extended ? 0xA5 : 0xA4;      // Alt   -> left / right
        else if (vk == 0x0D && extended) vk = InputId.NumpadEnterKey; // numpad Enter

        return InputId.FromKey(vk);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT && RawInputActive)
        {
            try { HandleRawInput(lParam); } catch { /* ignored */ }
        }
        return IntPtr.Zero;
    }

    private void HandleRawInput(IntPtr lParam)
    {
        int headerSize = Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(lParam, RID_INPUT, IntPtr.Zero, ref size, (uint)headerSize);
        if (size == 0 || size > 128) return;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(lParam, RID_INPUT, buffer, ref size, (uint)headerSize) != size) return;
            var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
            if (header.type != RIM_TYPEMOUSE) return;
            // In Input Lock the mouse inside sKTG works normally and must not tilt the sticks.
            if (_lockActive && IsOwnWindowForeground()) return;
            var mouse = Marshal.PtrToStructure<RAWMOUSE>(IntPtr.Add(buffer, headerSize));
            if ((mouse.usFlags & MOUSE_MOVE_ABSOLUTE) != 0) return; // tablets / remote desktop absolute devices
            if (mouse.lLastX != 0 || mouse.lLastY != 0)
                MouseMoved?.Invoke(mouse.lLastX, mouse.lLastY);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    // ---------------- Native interop ----------------

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;
    private const int WM_MOUSEHWHEEL = 0x020E;
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIM_TYPEMOUSE = 0;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const uint RIDEV_INPUTSINK = 0x00000100;
    private const ushort MOUSE_MOVE_ABSOLUTE = 0x01;
    private const uint LLKHF_INJECTED = 0x10;
    private const byte VK_TAB = 0x09;
    private const byte VK_SHIFT = 0x10;
    private const byte VK_MENU = 0x12;
    private const byte VK_S = 0x53;
    private const byte VK_LWIN = 0x5B;
    private const byte VK_RWIN = 0x5C;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint type;
        public uint size;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWMOUSE
    {
        public ushort usFlags;
        public ushort usButtonFlags;
        public ushort usButtonData;
        public uint ulRawButtons;
        public int lLastX;
        public int lLastY;
        public uint ulExtraInformation;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookExW(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices, uint uiNumDevices, uint cbSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand, IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
}
