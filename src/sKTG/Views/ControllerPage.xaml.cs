using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using sKTG.Controls;
using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Localization;

namespace sKTG.Views;

public partial class ControllerPage : UserControl
{
    public event EventHandler<GamepadControl>? ControlSelected;
    public event EventHandler? TurnOnRequested;
    public event EventHandler? InputLockRequested;

    public ControllerView PadView => Pad;

    private GamepadStatus _status = GamepadStatus.Disabled;
    private string? _error;
    private bool _inputLockActive;
    private string _inputLockShortcut = "";

    private static readonly Brush WarningBackground = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xB5, 0x47));
    private static readonly Brush WarningBorder = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xB5, 0x47));
    private static readonly Brush WarningForeground = new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47));
    private static readonly Brush DangerBackground = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0x62, 0x74));
    private static readonly Brush DangerBorder = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0x62, 0x74));
    private static readonly Brush DangerForeground = new SolidColorBrush(Color.FromRgb(0xFF, 0x62, 0x74));
    private static readonly Brush AccentBackground = new SolidColorBrush(Color.FromArgb(0x26, 0x7C, 0x6C, 0xFF));

    public ControllerPage()
    {
        InitializeComponent();
        Pad.ControlSelected += (_, control) => ControlSelected?.Invoke(this, control);
        Loc.Instance.LanguageChanged += RefreshAll;
        Unloaded += (_, _) => Loc.Instance.LanguageChanged -= RefreshAll;
        RefreshInputLock();
    }

    public void SetStatus(GamepadStatus status, string? errorMessage)
    {
        _status = status;
        _error = errorMessage;
        RefreshBanner();
    }

    public void SetInputLockState(bool active, string emergencyShortcut)
    {
        _inputLockActive = active;
        _inputLockShortcut = emergencyShortcut;
        RefreshInputLock();
    }

    private void RefreshAll()
    {
        RefreshBanner();
        RefreshInputLock();
    }

    private void RefreshInputLock()
    {
        if (InputLockBanner is null) return;
        var loc = Loc.Instance;
        InputLockBanner.Visibility = _inputLockActive ? Visibility.Visible : Visibility.Collapsed;
        InputLockBannerTitle.Text = loc.Get("controller.lockActiveTitle");
        InputLockBannerText.Text = loc.Get("controller.lockActiveBody");
        InputLockShortcutText.Text = _inputLockShortcut;

        InputLockButtonText.Text = loc.Get(_inputLockActive ? "controller.inputLockOff" : "controller.inputLock");
        InputLockButtonIcon.Text = _inputLockActive ? "\uE777" : "\uE72E";
        InputLockButton.ToolTip = loc.Get(_inputLockActive ? "controller.inputLockOffTooltip" : "controller.inputLockTooltip");
        InputLockButton.Style = (Style)FindResource(_inputLockActive ? "Btn.Danger" : "Btn.Secondary");
    }

    private void OnInputLockClick(object sender, RoutedEventArgs e) => InputLockRequested?.Invoke(this, EventArgs.Empty);

    private void RefreshBanner()
    {
        var loc = Loc.Instance;
        StatusBanner.Visibility = _status == GamepadStatus.Running ? Visibility.Collapsed : Visibility.Visible;
        if (_status == GamepadStatus.Running) return;

        switch (_status)
        {
            case GamepadStatus.Disabled:
                StatusBanner.Background = AccentBackground;
                StatusBanner.BorderBrush = (Brush)FindResource("Brush.Border");
                BannerIconBg.Background = (Brush)FindResource("Brush.AccentSoft");
                BannerIcon.Foreground = (Brush)FindResource("Brush.AccentHi");
                BannerIcon.Text = "\uE7E8"; // power
                BannerTitle.Text = loc.Get("controller.offTitle");
                BannerText.Text = loc.Get("status.detailDisabled");
                BannerActionButton.Visibility = Visibility.Visible;
                break;

            case GamepadStatus.DriverMissing:
                StatusBanner.Background = DangerBackground;
                StatusBanner.BorderBrush = DangerBorder;
                BannerIconBg.Background = DangerBackground;
                BannerIcon.Foreground = DangerForeground;
                BannerIcon.Text = "\uE7BA";
                BannerTitle.Text = loc.Get("status.driverMissing");
                BannerText.Text = loc.Get("controller.driverMissingText");
                BannerActionButton.Visibility = Visibility.Collapsed;
                break;

            default:
                StatusBanner.Background = WarningBackground;
                StatusBanner.BorderBrush = WarningBorder;
                BannerIconBg.Background = WarningBackground;
                BannerIcon.Foreground = WarningForeground;
                BannerIcon.Text = "\uE7BA";
                BannerTitle.Text = loc.Get("controller.errorTitle");
                BannerText.Text = loc.Format("controller.errorText", _error ?? "?");
                BannerActionButton.Visibility = Visibility.Visible;
                break;
        }
    }

    private void OnBannerActionClick(object sender, RoutedEventArgs e) => TurnOnRequested?.Invoke(this, EventArgs.Empty);
}
