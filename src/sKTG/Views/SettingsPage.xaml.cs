using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using sKTG.Core.Storage;
using sKTG.Localization;
using sKTG.Services;

namespace sKTG.Views;

public enum UpdateUiStatus
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Installing,
    CheckFailed,
    InstallFailed
}

public partial class SettingsPage : UserControl
{
    public const string GitHubUrl = "https://github.com/Kubowy123/sKTG";
    public const string DriverUrl = "https://github.com/nefarius/ViGEmBus/releases";

    public event Action<string>? LanguageChanged;
    public event Action<bool>? StartupChanged;
    public event Action<bool>? GameBarSuppressionChanged;
    public event Action<int, int>? HotkeyChanged;
    public event Action<int, int>? EmergencyHotkeyChanged;
    public event Action? HotkeyCaptureStarted;
    public event Action? HotkeyCaptureEnded;
    public event Action<bool>? AutoUpdateCheckChanged;
    public event Action? UpdateCheckRequested;
    public event Action? UpdateInstallRequested;

    private enum ShortcutCaptureKind { None, Toggle, Emergency }

    private bool _loading = true;
    private string _version = "";
    private string _dataDir = "";
    private bool _driverInstalled;
    private string? _driverVersion;
    private bool _shortcutAvailable = true;
    private bool _corruptSkipped;
    private int _hotkeyModifiers = AppSettings.DefaultHotkeyModifiers;
    private int _hotkeyKey = AppSettings.DefaultHotkeyKey;
    private int _emergencyHotkeyModifiers = AppSettings.DefaultEmergencyModifiers;
    private int _emergencyHotkeyKey = AppSettings.DefaultEmergencyKey;
    private ShortcutCaptureKind _captureKind = ShortcutCaptureKind.None;
    private string? _captureHintKey;
    private UpdateUiStatus _updateStatus = UpdateUiStatus.Idle;
    private string? _updateRemoteVersion;
    private int _updateProgress = -1;
    private bool _autoUpdateCheck = true;

    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0xD5, 0x98));
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47));
    private static readonly Brush DimBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0x76, 0x8D));

    public SettingsPage()
    {
        InitializeComponent();
        Loc.Instance.LanguageChanged += RefreshTexts;
        Unloaded += (_, _) =>
        {
            Loc.Instance.LanguageChanged -= RefreshTexts;
            CancelCapture();
        };
    }

    public void SetState(string language, bool startup, bool shortcutAvailable, bool suppressGameBar,
        int hotkeyModifiers, int hotkeyKey, int emergencyHotkeyModifiers, int emergencyHotkeyKey,
        bool driverInstalled, string? driverVersion, string dataDir,
        bool corruptSkipped, string version, bool autoUpdateCheck = true)
    {
        _loading = true;
        _shortcutAvailable = shortcutAvailable;
        _hotkeyModifiers = hotkeyModifiers;
        _hotkeyKey = hotkeyKey;
        _emergencyHotkeyModifiers = emergencyHotkeyModifiers;
        _emergencyHotkeyKey = emergencyHotkeyKey;
        _driverInstalled = driverInstalled;
        _driverVersion = driverVersion;
        _dataDir = dataDir;
        _corruptSkipped = corruptSkipped;
        _version = version;
        _autoUpdateCheck = autoUpdateCheck;

        LangEn.IsChecked = language == "en";
        LangPl.IsChecked = language == "pl";
        LangSystem.IsChecked = language is not ("en" or "pl");
        StartupToggle.IsChecked = startup;
        GameBarToggle.IsChecked = suppressGameBar;
        AutoUpdateToggle.IsChecked = autoUpdateCheck;
        _loading = false;

        RefreshTexts();
    }

    public void SetAutoUpdateCheck(bool enabled)
    {
        _autoUpdateCheck = enabled;
        _loading = true;
        AutoUpdateToggle.IsChecked = enabled;
        _loading = false;
        RefreshUpdateTexts();
    }

    public void SetUpdateState(UpdateUiStatus status, string? remoteVersion, int progressPercent)
    {
        _updateStatus = status;
        _updateRemoteVersion = remoteVersion;
        _updateProgress = progressPercent;
        RefreshUpdateTexts();
    }

    public void RefreshTexts()
    {
        var loc = Loc.Instance;
        LangSystemHint.Text = loc.Format("settings.langSystemHint", Loc.ResolveSystemLanguageName());

        ShortcutText.Text = HotkeyFormatter.Format(_hotkeyModifiers, _hotkeyKey);
        EmergencyShortcutText.Text = HotkeyFormatter.Format(_emergencyHotkeyModifiers, _emergencyHotkeyKey);
        bool capturingToggle = _captureKind == ShortcutCaptureKind.Toggle;
        bool capturingEmergency = _captureKind == ShortcutCaptureKind.Emergency;
        bool capturing = capturingToggle || capturingEmergency;
        ShortcutChangeText.Text = loc.Get(capturingToggle ? "settings.shortcutCancel" : "settings.shortcutChange");
        EmergencyShortcutChangeText.Text = loc.Get(capturingEmergency ? "settings.shortcutCancel" : "settings.shortcutChange");
        string hint = loc.Get(_captureHintKey ?? "settings.shortcutCaptureHint");
        bool hasError = _captureHintKey is not null;
        ShortcutCaptureHint.Text = hint;
        ShortcutCaptureHint.Visibility = capturingToggle ? Visibility.Visible : Visibility.Collapsed;
        ShortcutCaptureHint.Foreground = (Brush)FindResource(hasError ? "Brush.Warning" : "Brush.AccentHi");
        EmergencyShortcutCaptureHint.Text = hint;
        EmergencyShortcutCaptureHint.Visibility = capturingEmergency ? Visibility.Visible : Visibility.Collapsed;
        EmergencyShortcutCaptureHint.Foreground = (Brush)FindResource(hasError ? "Brush.Warning" : "Brush.AccentHi");
        ShortcutUnavailableText.Visibility = !_shortcutAvailable && !capturing ? Visibility.Visible : Visibility.Collapsed;

        DriverDot.Fill = _driverInstalled ? SuccessBrush : WarningBrush;
        DriverText.Text = _driverInstalled
            ? (_driverVersion is not null ? loc.Format("settings.driverOk", _driverVersion) : loc.Get("settings.driverOkUnknown"))
            : loc.Get("settings.driverMissing");
        DriverText.Foreground = (Brush)FindResource(_driverInstalled ? "Brush.Text" : "Brush.Warning");

        DataLocationText.Text = loc.Format("settings.dataLocation", _dataDir);
        CorruptWarningText.Visibility = _corruptSkipped ? Visibility.Visible : Visibility.Collapsed;
        AboutText.Text = loc.Format("settings.aboutText", _version);
        RefreshUpdateTexts();
    }

    private void RefreshUpdateTexts()
    {
        if (UpdateStatusText is null) return;
        var loc = Loc.Instance;
        var accentHi = (Brush)FindResource("Brush.AccentHi");
        var textBrush = (Brush)FindResource("Brush.Text");
        var warning = WarningBrush;

        string statusText;
        Brush dot;
        bool checkEnabled = true;
        string checkText = loc.Get("settings.checkForUpdates");
        bool showInstall = false;
        bool installEnabled = true;
        string installText = loc.Get("settings.installUpdate");

        switch (_updateStatus)
        {
            case UpdateUiStatus.Checking:
                dot = accentHi;
                statusText = loc.Get("settings.updateChecking");
                checkEnabled = false;
                checkText = loc.Get("settings.checkingUpdates");
                break;

            case UpdateUiStatus.UpToDate:
                dot = SuccessBrush;
                statusText = loc.Format("settings.updateUpToDate", _version);
                checkText = loc.Get("settings.recheckUpdates");
                break;

            case UpdateUiStatus.Available:
                dot = accentHi;
                statusText = loc.Format("settings.updateAvailable", _updateRemoteVersion ?? "", _version);
                checkText = loc.Get("settings.recheckUpdates");
                showInstall = true;
                break;

            case UpdateUiStatus.Downloading:
                dot = accentHi;
                statusText = loc.Format("settings.updateDownloading", _updateRemoteVersion ?? "",
                    Math.Max(0, _updateProgress));
                checkEnabled = false;
                checkText = loc.Get("settings.checkingUpdates");
                showInstall = true;
                installEnabled = false;
                installText = loc.Get("settings.downloadingUpdate");
                break;

            case UpdateUiStatus.Installing:
                dot = accentHi;
                statusText = loc.Get("settings.updateInstalling");
                checkEnabled = false;
                checkText = loc.Get("settings.checkingUpdates");
                showInstall = true;
                installEnabled = false;
                installText = loc.Get("settings.installUpdate");
                break;

            case UpdateUiStatus.CheckFailed:
                dot = warning;
                statusText = loc.Get("settings.updateCheckFailed");
                checkText = loc.Get("settings.checkForUpdates");
                break;

            case UpdateUiStatus.InstallFailed:
                dot = warning;
                statusText = loc.Get("settings.updateInstallFailed");
                checkText = loc.Get("settings.recheckUpdates");
                showInstall = true;
                break;

            default:
                dot = DimBrush;
                statusText = loc.Get(_autoUpdateCheck ? "settings.updateIdleOn" : "settings.updateIdleOff");
                break;
        }

        UpdateDot.Fill = dot;
        UpdateStatusText.Text = statusText;
        UpdateStatusText.Foreground = dot == warning ? warning : textBrush;
        UpdateCheckButton.IsEnabled = checkEnabled;
        UpdateCheckButtonText.Text = checkText;
        UpdateInstallButton.Visibility = showInstall ? Visibility.Visible : Visibility.Collapsed;
        UpdateInstallButton.IsEnabled = installEnabled;
        UpdateInstallButtonText.Text = installText;
    }

    private void OnAutoUpdateChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _autoUpdateCheck = true;
        RefreshUpdateTexts();
        AutoUpdateCheckChanged?.Invoke(true);
    }

    private void OnAutoUpdateUnchecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _autoUpdateCheck = false;
        RefreshUpdateTexts();
        AutoUpdateCheckChanged?.Invoke(false);
    }

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e) => UpdateCheckRequested?.Invoke();
    private void OnInstallUpdateClick(object sender, RoutedEventArgs e) => UpdateInstallRequested?.Invoke();

    private void OnLanguageChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is FrameworkElement fe && fe.Tag is string lang)
            LanguageChanged?.Invoke(lang);
    }

    private void OnStartupChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        StartupChanged?.Invoke(true);
    }

    private void OnStartupUnchecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        StartupChanged?.Invoke(false);
    }

    private void OnGameBarChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        GameBarSuppressionChanged?.Invoke(true);
    }

    private void OnGameBarUnchecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        GameBarSuppressionChanged?.Invoke(false);
    }

    // ---------------- shortcut capture ----------------

    private void OnShortcutChangeClick(object sender, RoutedEventArgs e)
    {
        if (_captureKind == ShortcutCaptureKind.Toggle) CancelCapture();
        else StartCapture(ShortcutCaptureKind.Toggle);
    }

    private void OnEmergencyShortcutChangeClick(object sender, RoutedEventArgs e)
    {
        if (_captureKind == ShortcutCaptureKind.Emergency) CancelCapture();
        else StartCapture(ShortcutCaptureKind.Emergency);
    }

    private void StartCapture(ShortcutCaptureKind kind)
    {
        if (_captureKind != ShortcutCaptureKind.None) CancelCapture();
        _captureKind = kind;
        _captureHintKey = null;
        Focus();
        Keyboard.Focus(this);
        RefreshTexts();
        HotkeyCaptureStarted?.Invoke();
    }

    /// <summary>Stops an in-progress capture. Safe to call at any time.</summary>
    public void CancelCapture()
    {
        if (_captureKind == ShortcutCaptureKind.None) return;
        _captureKind = ShortcutCaptureKind.None;
        _captureHintKey = null;
        RefreshTexts();
        HotkeyCaptureEnded?.Invoke();
    }

    private void OnShortcutPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_captureKind == ShortcutCaptureKind.None) return;
        e.Handled = true;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape)
        {
            CancelCapture();
            return;
        }
        if (IsModifierKey(key)) return;

        int virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey <= 0) return;

        int modifiers = 0;
        var active = Keyboard.Modifiers;
        if ((active & ModifierKeys.Control) != 0) modifiers |= AppSettings.ModifierControl;
        if ((active & ModifierKeys.Alt) != 0) modifiers |= AppSettings.ModifierAlt;
        if ((active & ModifierKeys.Shift) != 0) modifiers |= AppSettings.ModifierShift;
        if ((active & ModifierKeys.Windows) != 0) modifiers |= AppSettings.ModifierWin;

        if (modifiers == 0)
        {
            _captureHintKey = "settings.shortcutNeedModifier";
            RefreshTexts();
            return;
        }

        var target = _captureKind;
        if (target == ShortcutCaptureKind.Toggle &&
            modifiers == _emergencyHotkeyModifiers && virtualKey == _emergencyHotkeyKey)
        {
            _captureHintKey = "settings.shortcutInUse";
            RefreshTexts();
            return;
        }
        if (target == ShortcutCaptureKind.Emergency &&
            modifiers == _hotkeyModifiers && virtualKey == _hotkeyKey)
        {
            _captureHintKey = "settings.emergencyInUse";
            RefreshTexts();
            return;
        }

        if (target == ShortcutCaptureKind.Toggle)
        {
            _hotkeyModifiers = modifiers;
            _hotkeyKey = virtualKey;
        }
        else
        {
            _emergencyHotkeyModifiers = modifiers;
            _emergencyHotkeyKey = virtualKey;
        }

        _captureKind = ShortcutCaptureKind.None;
        _captureHintKey = null;
        RefreshTexts();
        HotkeyCaptureEnded?.Invoke();
        if (target == ShortcutCaptureKind.Toggle)
            HotkeyChanged?.Invoke(modifiers, virtualKey);
        else
            EmergencyHotkeyChanged?.Invoke(modifiers, virtualKey);
    }

    private static bool IsModifierKey(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    private void OnOpenDataClick(object sender, RoutedEventArgs e) => OpenExternal("explorer.exe", $"\"{_dataDir}\"");
    private void OnOpenDriverClick(object sender, RoutedEventArgs e) => OpenExternal(DriverUrl);
    private void OnOpenGitHubClick(object sender, RoutedEventArgs e) => OpenExternal(GitHubUrl);

    private static void OpenExternal(string target, string? args = null)
    {
        try
        {
            var psi = new ProcessStartInfo(target) { UseShellExecute = true };
            if (args is not null) psi.Arguments = args;
            Process.Start(psi);
        }
        catch
        {
            // opening a link or folder must never crash the app
        }
    }
}
