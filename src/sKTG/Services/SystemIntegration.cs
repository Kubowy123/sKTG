using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace sKTG.Services;

/// <summary>Small registry / native helpers: launch with Windows, ViGEmBus detection, global hotkey.</summary>
public static class SystemIntegration
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "sKTG";
    private const string GameBarKeyPath = @"SOFTWARE\Microsoft\GameBar";
    private const string GameConfigStoreKeyPath = @"System\GameConfigStore";
    private const string GameDvrKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GameOverlayArgument = "--ms-gamingoverlay";

    /// <summary>
    /// Protocol handlers Windows may launch for the Guide button. Without a real handler Windows shows the
    /// “Get an app to open this link” popup, so we register a silent fallback for each of them.
    /// </summary>
    private static readonly string[] GameOverlayProtocols = { "ms-gamingoverlay", "ms-gamebar" };

    public const int HotkeyId = 0x5A17;
    public const int WmHotkey = 0x0312;
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;
    public const uint VkG = 0x47;

    public static string AppVersion
    {
        get
        {
            var asm = Assembly.GetExecutingAssembly();
            var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            if (!string.IsNullOrWhiteSpace(info))
            {
                int plus = info.IndexOf('+');
                return plus > 0 ? info[..plus] : info;
            }
            var v = asm.GetName().Version;
            return v is null ? "26.4.1" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    // ---------------- Launch with Windows ----------------

    public static bool IsStartupEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(RunValueName) is string s && s.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool SetStartup(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null) return false;
            if (enabled)
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return false;
                key.SetValue(RunValueName, $"\"{exe}\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    // ---------------- ViGEmBus detection ----------------

    /// <summary>Returns the installed ViGEmBus version, an empty string when present without a version, or null when missing.</summary>
    public static string? GetViGEmBusVersion()
    {
        string[] subKeys =
        {
            @"SOFTWARE\Nefarius Software Solutions e.U.\ViGEm Bus Driver",
            @"SOFTWARE\WOW6432Node\Nefarius Software Solutions e.U.\ViGEm Bus Driver"
        };
        RegistryView[] views = { RegistryView.Registry64, RegistryView.Registry32 };

        foreach (var view in views)
        {
            foreach (var subKey in subKeys)
            {
                try
                {
                    using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                    using var key = baseKey.OpenSubKey(subKey, writable: false);
                    if (key is null) continue;
                    var version = key.GetValue("Version") as string;
                    return string.IsNullOrWhiteSpace(version) ? "" : version.Trim();
                }
                catch
                {
                    // try the next candidate
                }
            }
        }
        return null;
    }

    // ---------------- Global hotkey ----------------

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ---------------- screenshot overlay detection ----------------

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    /// <summary>
    /// Returns true while the Windows Snipping Tool overlay (Win+Shift+S) is open. Detects the
    /// Windows 11 overlay window directly and falls back to the Windows 10 ScreenClippingHost process.
    /// </summary>
    public static bool IsScreenshotOverlayVisible()
    {
        try
        {
            bool found = false;
            EnumWindows((hWnd, _) =>
            {
                if (!IsWindowVisible(hWnd)) return true;
                var buffer = new StringBuilder(128);
                int length = GetClassNameW(hWnd, buffer, buffer.Capacity);
                if (length <= 0) return true;
                string cls = buffer.ToString();
                if (cls is "SnipOverlayRootWindow" or "SnipOverlayWindow" or "ScreenClippingHost" or "ScreenClippingHostWindow")
                {
                    found = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            if (found) return true;

            IntPtr foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero) return false;
            GetWindowThreadProcessId(foreground, out uint pid);
            if (pid == 0) return false;
            try
            {
                using var process = Process.GetProcessById((int)pid);
                return string.Equals(process.ProcessName, "ScreenClippingHost", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
        catch
        {
            return false;
        }
    }

    // ---------------- Xbox Game Bar / ms-gamingoverlay suppression ----------------

    /// <summary>
    /// Disables the controller Guide button Game Bar launch and, when no real
    /// "ms-gamingoverlay" handler exists, registers a harmless fallback pointing at sKTG itself.
    /// Everything is per-user (HKCU) and reversible. Never throws.
    /// </summary>
    public static void ApplyGameBarSuppression(bool enabled)
    {
        try
        {
            if (enabled)
            {
                SetCurrentUserDword(GameBarKeyPath, "UseNexusForGameBarEnabled", 0);
                SetCurrentUserDword(GameBarKeyPath, "GamepadNexusChordEnabled", 0);
                SetCurrentUserDword(GameConfigStoreKeyPath, "GameDVR_Enabled", 0);
                SetCurrentUserDword(GameDvrKeyPath, "AppCaptureEnabled", 0);
                EnsureGameOverlayFallback();
            }
            else
            {
                RemoveGameOverlayFallback();
            }
        }
        catch
        {
            // registry access must never crash the app
        }
    }

    private static void SetCurrentUserDword(string path, string name, int value)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            key?.SetValue(name, value, RegistryValueKind.DWord);
        }
        catch
        {
            // ignored
        }
    }

    private static void EnsureGameOverlayFallback()
    {
        string? exe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exe)) return;

        foreach (string protocol in GameOverlayProtocols)
        {
            // Respect an existing, working protocol handler (e.g. a properly installed Game Bar).
            try
            {
                using var classes = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Default);
                using var existing = classes.OpenSubKey($@"{protocol}\shell\open\command", writable: false);
                if (existing?.GetValue(null) is string command &&
                    command.Length > 0 &&
                    !command.Contains(GameOverlayArgument, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }
            catch
            {
                // fall through and try to install the fallback
            }

            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(ProtocolCommandPath(protocol), writable: true);
                key?.SetValue(null, $"\"{exe}\" {GameOverlayArgument}", RegistryValueKind.String);
            }
            catch
            {
                // ignored
            }
        }
    }

    private static string ProtocolCommandPath(string protocol) => $@"Software\Classes\{protocol}\shell\open\command";

    private static void RemoveGameOverlayFallback()
    {
        foreach (string protocol in GameOverlayProtocols)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(ProtocolCommandPath(protocol), writable: true);
                if (key?.GetValue(null) is string command &&
                    command.Contains(GameOverlayArgument, StringComparison.OrdinalIgnoreCase))
                {
                    key.DeleteValue(string.Empty, throwOnMissingValue: false);
                }
            }
            catch
            {
                // ignored
            }
        }
    }

    /// <summary>Removes per-user integration points; called by the installer's uninstaller.</summary>
    public static void CleanupUserIntegration()
    {
        RemoveGameOverlayFallback();
        try { SetStartup(false); } catch { /* ignored */ }
    }
}
