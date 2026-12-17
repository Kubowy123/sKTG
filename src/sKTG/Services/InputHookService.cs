using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using sKTG.Core.Inputs;

namespace sKTG.Services;

/// <summary>
/// Global low-level keyboard and mouse hooks (buttons, wheel) plus Raw Input for relative mouse
/// movement. Hooks never block or swallow input — every event is passed through to Windows.
/// </summary>
public sealed class InputHookService : IDisposable
{
    public event Action<InputId>? InputDown;
    public event Action<InputId>? InputUp;
    public event Action<InputId>? Wheel;
    public event Action<int, int>? MouseMoved;

    /// <summary>Returns true when mouse movement comes from Raw Input, false when it falls back to the hook.</summary>
    public bool RawInputActive { get; private set; }
    public string? ErrorMessage { get; private set; }
    public bool IsInstalled => _kbHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;

    private IntPtr _hwnd;
    private HwndSource? _source;
    private IntPtr _kbHook;
    private IntPtr _mouseHook;
    private HookProc? _kbProc;
    private HookProc? _mouseProc;
    private bool _disposed;
    private POINT _lastMovePoint;
    private bool _hasLastMovePoint;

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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
        InputDown = null;
        InputUp = null;
        Wheel = null;
        MouseMoved = null;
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

                    // AltGr (right Alt on many layouts) makes Windows synthesize a "fake" left Ctrl
                    // press/release. It is reported as an extended-scan VK_LCONTROL, so ignore it:
                    // the real right-Alt event follows immediately and must stay bindable.
                    if ((info.vkCode == 0x11 || info.vkCode == 0xA2) &&
                        ((info.scanCode & 0x200) != 0 || (info.flags & 0x01) != 0))
                    {
                        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
                    }

                    var id = NormalizeKey(info);
                    if (down) InputDown?.Invoke(id);
                    else InputUp?.Invoke(id);
                }
                catch { /* never let a subscriber break the hook chain */ }
            }
        }
        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                int msg = wParam.ToInt32();
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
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
            catch { /* never let a subscriber break the hook chain */ }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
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
}
