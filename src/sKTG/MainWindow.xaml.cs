using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Core.Models;
using sKTG.Core.Storage;
using sKTG.Localization;
using sKTG.Services;
using sKTG.Views;

namespace sKTG;

public partial class MainWindow : Window
{
    public sealed class ProfileItem : INotifyPropertyChanged
    {
        public Profile Profile { get; set; }
        public string Name => Profile.Name;
        public event PropertyChangedEventHandler? PropertyChanged;
        public ProfileItem(Profile profile) => Profile = profile;
        public void NotifyNameChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
        public override string ToString() => Name;
    }

    private enum Page { Controller, Profiles, Settings }

    private enum UpdateBannerMode { Hidden, Available, Downloading, Installing, Error }

    // core
    private ProfileStore _store = null!;
    private AppSettings _settings = null!;
    private GamepadService _service = null!;
    private InputHookService _hooks = null!;
    private UpdateService? _updates;
    private EmulationEngine Engine => _service.Engine;

    // profiles
    private readonly List<Profile> _profiles = new();
    private readonly ObservableCollection<ProfileItem> _items = new();
    private ProfileItem _activeItem = null!;
    private Profile? _detailProfile;
    private GamepadControl? _selectedControl;

    // debounced profile saving
    private readonly DispatcherTimer _saveTimer;
    private bool _savePending;

    // UI state
    private bool _syncingSelector;
    private bool _updatingToggle;
    private bool _langSyncing;
    private bool _navSyncing;
    private bool _closing;
    private Page _currentPage = Page.Controller;

    // worker -> UI state handoff
    private readonly object _stateGate = new();
    private GamepadState _latestUiState;
    private bool _uiStateScheduled;
    private volatile bool _minimized;

    // dialog
    private TaskCompletionSource<bool>? _dialogTcs;

    // input lock
    private DispatcherTimer? _lockCountdownTimer;
    private readonly Stopwatch _lockCountdownClock = new();
    private const int InputLockCountdownSeconds = 3;
    private bool _inputLocked;

    // screenshot mode (Win+Shift+S)
    private DispatcherTimer? _screenshotTimer;
    private readonly Stopwatch _screenshotClock = new();
    private bool _screenshotActive;
    private bool _screenshotPausedEmulation;
    private bool _screenshotRestoreInputLock;
    private bool _screenshotOverlaySeen;
    private const double ScreenshotOverlayWaitSeconds = 4.0;
    private const double ScreenshotMaxSeconds = 180.0;

    // updates
    private readonly CancellationTokenSource _lifetimeCts = new();
    private readonly SemaphoreSlim _updateCheckLock = new(1, 1);
    private CancellationTokenSource? _downloadCts;
    private CancellationTokenSource? _autoUpdateRetryCts;
    private DispatcherTimer? _updateStartupTimer;
    private DispatcherTimer? _updatePeriodicTimer;
    private static readonly TimeSpan[] AutoUpdateRetryDelays =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(5)
    };
    private UpdateInfo? _availableUpdate;
    private string? _dismissedUpdateVersion;
    private string? _verifiedInstallerPath;
    private string? _verifiedInstallerVersion;
    private bool _updateDownloading;
    private bool _updateInstalling;
    private UpdateBannerMode _updateBannerMode = UpdateBannerMode.Hidden;
    private string? _updateBannerErrorKey;
    private UpdateUiStatus _updateSettingsStatus = UpdateUiStatus.Idle;
    private int _updateProgressPercent = -1;

    // native
    private IntPtr _hwnd;
    private HwndSource? _hwndSource;
    private bool _hotkeyRegistered;
    private bool _suspendInput;

    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0xD5, 0x98));
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47));
    private static readonly Brush WarningSoftBrush = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xB5, 0x47));
    private static readonly Brush DangerBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x62, 0x74));
    private static readonly Brush DimBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0x76, 0x8D));

    public MainWindow()
    {
        InitializeComponent();

        var wa = SystemParameters.WorkArea;
        Width = Math.Min(1340, Math.Max(960, wa.Width * 0.96));
        Height = Math.Min(860, Math.Max(640, wa.Height * 0.94));
        MinWidth = Math.Min(1180, Width);
        MinHeight = Math.Min(760, Height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = wa.Left + Math.Max(0, (wa.Width - Width) / 2);
        Top = wa.Top + Math.Max(0, (wa.Height - Height) / 2);

        _saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(380) };
        _saveTimer.Tick += OnSaveTimerTick;

        _updateStartupTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2.5) };
        _updateStartupTimer.Tick += OnUpdateStartupTimerTick;
        _updatePeriodicTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromHours(6) };
        _updatePeriodicTimer.Tick += OnUpdatePeriodicTimerTick;
        _lockCountdownTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _lockCountdownTimer.Tick += OnLockCountdownTick;
        _screenshotTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _screenshotTimer.Tick += OnScreenshotTimerTick;

        InitializeCore();
        WireUi();

        SourceInitialized += OnSourceInitialized;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        UpdateHeaderLanguagePills();
        ShowPage(Page.Controller);
    }

    // ================================================================== startup

    private void InitializeCore()
    {
        _store = new ProfileStore();
        _settings = _store.LoadSettings();
        Loc.Instance.SetLanguage(_settings.Language, raiseEvents: true);
        SystemIntegration.ApplyGameBarSuppression(_settings.SuppressGameBar);

        var loaded = _store.LoadProfiles(() => Profile.CreateDefault(Loc.Instance.Get("profiles.starterName")));
        foreach (var p in loaded)
        {
            _profiles.Add(p);
            _items.Add(new ProfileItem(p));
        }

        _activeItem = _items.FirstOrDefault(i => i.Profile.Id == _settings.ActiveProfileId) ?? _items[0];
        _detailProfile = _activeItem.Profile;
        if (_settings.ActiveProfileId != _activeItem.Profile.Id)
        {
            _settings.ActiveProfileId = _activeItem.Profile.Id;
            SaveSettingsSafe();
        }

        _syncingSelector = true;
        ProfileSelector.ItemsSource = _items;
        ProfileSelector.SelectedItem = _activeItem;
        _syncingSelector = false;

        _service = new GamepadService(new ViGEmSink());
        Engine.StateChanged += OnEngineStateChanged;
        _service.StatusChanged += OnServiceStatusChanged;
        Engine.SetProfile(_activeItem.Profile);
        _service.Start();

        _hooks = new InputHookService();
        _hooks.InputDown += OnHookInputDown;
        _hooks.InputUp += OnHookInputUp;
        _hooks.CaptureKeyDown += OnHookCaptureKeyDown;
        _hooks.Wheel += OnHookWheel;
        _hooks.MouseMoved += OnHookMouseMoved;
        _hooks.EmergencyHotkeyPressed += OnEmergencyHotkeyPressed;
        _hooks.AltTabRequested += OnAltTabRequested;
        _hooks.ScreenshotHotkeyPressed += OnScreenshotHotkeyPressed;
        _hooks.SetInputLockExceptions(_settings.InputLockExceptions);

        VersionText.Text = Loc.Instance.Format("sidebar.version", SystemIntegration.AppVersion);
        UpdateHotkeyHint();

        _updates = new UpdateService(SystemIntegration.AppVersion);
    }

    private void WireUi()
    {
        var pad = ControllerPageView.PadView;
        pad.SetSelected(null);
        pad.SetProfile(_activeItem.Profile);

        var panel = ControllerPageView.Panel;
        panel.Engine = Engine;
        panel.ProfileChanged += OnBindingProfileChanged;
        panel.CloseRequested += (_, _) => ClearSelection();
        panel.ShowControl(_activeItem.Profile, null);

        ControllerPageView.ControlSelected += OnPadControlSelected;
        ControllerPageView.TurnOnRequested += (_, _) => SetGamepadEnabled(true);
        ControllerPageView.InputLockRequested += (_, _) => OnInputLockRequested();

        ProfilesPageView.NewRequested += CreateNewProfile;
        ProfilesPageView.ProfileSelectedForDetails += p =>
        {
            _detailProfile = p;
            RefreshProfilesPage();
        };
        ProfilesPageView.UseRequested += p => SwitchActiveProfile(p);
        ProfilesPageView.DuplicateRequested += DuplicateProfile;
        ProfilesPageView.ResetRequested += OnResetProfileRequested;
        ProfilesPageView.DeleteRequested += OnDeleteProfileRequested;
        ProfilesPageView.RenameRequested += OnRenameRequested;

        SettingsPageView.LanguageChanged += OnLanguageSettingChanged;
        SettingsPageView.StartupChanged += OnStartupSettingChanged;
        SettingsPageView.GameBarSuppressionChanged += OnGameBarSettingChanged;
        SettingsPageView.HotkeyChanged += OnHotkeySettingChanged;
        SettingsPageView.EmergencyHotkeyChanged += OnEmergencyHotkeySettingChanged;
        SettingsPageView.HotkeyCaptureStarted += OnHotkeyCaptureStarted;
        SettingsPageView.HotkeyCaptureEnded += OnHotkeyCaptureEnded;
        SettingsPageView.AutoUpdateCheckChanged += OnAutoUpdateSettingChanged;
        SettingsPageView.UpdateCheckRequested += OnManualUpdateCheckRequested;
        SettingsPageView.UpdateInstallRequested += () => _ = StartUpdateInstallAsync();
        SettingsPageView.InputLockExceptionAdded += OnInputLockExceptionAdded;
        SettingsPageView.InputLockExceptionRemoved += OnInputLockExceptionRemoved;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        try
        {
            int dark = 1;
            DwmSetWindowAttribute(_hwnd, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            DwmSetWindowAttribute(_hwnd, 19, ref dark, sizeof(int)); // older builds
            int corners = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(_hwnd, 33, ref corners, sizeof(int));
        }
        catch { /* purely cosmetic */ }

        try
        {
            _hotkeyRegistered = SystemIntegration.RegisterHotKey(
                _hwnd, SystemIntegration.HotkeyId,
                (uint)(_settings.HotkeyModifiers) | SystemIntegration.ModNoRepeat,
                (uint)(_settings.HotkeyKey));
        }
        catch
        {
            _hotkeyRegistered = false;
        }
        UpdateSettingsPage();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _hooks.Install(this);
        UpdateInputLockUi();

        if (_settings.EmulationEnabled) SetGamepadEnabled(true);
        else UpdateStatusUi();

        UpdateSettingsPage();
        Activate();

        // Always check at startup so an available update is always announced.
        _updateStartupTimer?.Start();
        if (_settings.AutoUpdateCheck)
            _updatePeriodicTimer?.Start();
    }

    // ================================================================== hooks / engine plumbing

    private void OnHookInputDown(InputId id)
    {
        if (_screenshotActive) return;
        if (_suspendInput && !_inputLocked) return;
        Engine.InputDown(id);
        if (!_inputLocked && !_suspendInput) ControllerPageView.Panel.HandleInputDown(id);
    }

    private void OnHookCaptureKeyDown(InputId id)
    {
        if (_screenshotActive) return;
        SettingsPageView.HandleCapturedKey(id);
    }

    private void OnHookInputUp(InputId id)
    {
        if (_screenshotActive) return;
        if (_suspendInput && !_inputLocked) return;
        Engine.InputUp(id);
    }

    private void OnHookWheel(InputId id)
    {
        if (_screenshotActive) return;
        if (_suspendInput && !_inputLocked) return;
        Engine.Wheel(id);
        if (!_inputLocked && !_suspendInput) ControllerPageView.Panel.HandleInputDown(id);
    }

    private void OnHookMouseMoved(int dx, int dy)
    {
        if (_screenshotActive) return;
        if (_suspendInput && !_inputLocked) return;
        Engine.AddMouseDelta(dx, dy);
        if (!_inputLocked && !_suspendInput) ControllerPageView.Panel.HandleMouseMoved(dx, dy);
    }

    private void OnEngineStateChanged(GamepadState state)
    {
        bool schedule = false;
        lock (_stateGate)
        {
            _latestUiState = state;
            if (_minimized) return;
            if (!_uiStateScheduled)
            {
                _uiStateScheduled = true;
                schedule = true;
            }
        }
        if (schedule)
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(ApplyPendingState));
    }

    private void ApplyPendingState()
    {
        GamepadState state;
        lock (_stateGate)
        {
            _uiStateScheduled = false;
            state = _latestUiState;
        }
        if (_closing) return;
        ControllerPageView.PadView.UpdateState(state);
    }

    private void OnServiceStatusChanged()
    {
        if (_closing) return;
        if (Dispatcher.CheckAccess()) UpdateStatusUi();
        else Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(UpdateStatusUi));
    }

    // ================================================================== gamepad on / off

    private void OnGamepadToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_updatingToggle || _service is null) return;
        if (_screenshotActive) { UpdateStatusUi(); return; }
        SetGamepadEnabled(GamepadToggle.IsChecked == true);
    }

    private void SetGamepadEnabled(bool enable)
    {
        if (_service is null) return;
        if (_screenshotActive)
        {
            UpdateStatusUi();
            return;
        }
        bool ok = _service.SetEnabled(enable);
        bool desired = enable && ok;
        if (_settings.EmulationEnabled != desired)
        {
            _settings.EmulationEnabled = desired;
            SaveSettingsSafe();
        }
        UpdateStatusUi();
    }

    private void ToggleGamepad()
    {
        if (_service is null || _screenshotActive || DialogOverlay.Visibility == Visibility.Visible) return;
        SetGamepadEnabled(_service.Status != GamepadStatus.Running);
    }

    private void UpdateStatusUi()
    {
        if (_service is null) return;
        var status = _service.Status;
        var loc = Loc.Instance;

        // Safety: if the virtual gamepad stops while Input Lock is active, release input immediately.
        if (_inputLocked && status != GamepadStatus.Running) ReleaseInputLock();

        _updatingToggle = true;
        GamepadToggle.IsChecked = status == GamepadStatus.Running;
        _updatingToggle = false;

        string key, detailKey;
        Brush dot;
        switch (status)
        {
            case GamepadStatus.Running:
                key = "status.active"; detailKey = "status.detailActive"; dot = SuccessBrush;
                break;
            case GamepadStatus.DriverMissing:
                key = "status.driverMissing"; detailKey = "status.detailDriverMissing"; dot = DangerBrush;
                break;
            case GamepadStatus.Error:
                key = "status.error"; detailKey = "status.detailError"; dot = WarningBrush;
                break;
            default:
                key = "status.disabled"; detailKey = "status.detailDisabled"; dot = DimBrush;
                break;
        }

        StatusText.Text = loc.Get(key);
        StatusDot.Fill = dot;
        StatusChip.ToolTip = loc.Get(detailKey);
        StatusChip.Background = (Brush)FindResource(status == GamepadStatus.Running ? "Brush.AccentSoft" : "Brush.CardHi");
        StatusChip.BorderBrush = (Brush)FindResource(status == GamepadStatus.Running ? "Brush.Accent" : "Brush.Border");

        ControllerPageView.SetStatus(status, _service.ErrorMessage);
        ControllerPageView.PadView.SetEmulationOn(status == GamepadStatus.Running);

        if ((status is GamepadStatus.DriverMissing or GamepadStatus.Error) && _settings.EmulationEnabled)
        {
            _settings.EmulationEnabled = false;
            SaveSettingsSafe();
        }
        if (_currentPage == Page.Settings) UpdateSettingsPage();
    }

    // ================================================================== binding panel / pad selection

    private void OnPadControlSelected(object? sender, GamepadControl control)
    {
        _selectedControl = control;
        ControllerPageView.PadView.SetSelected(control);
        ControllerPageView.Panel.ShowControl(_activeItem.Profile, control);
    }

    private void ClearSelection()
    {
        _selectedControl = null;
        ControllerPageView.PadView.SetSelected(null);
        ControllerPageView.Panel.ShowControl(_activeItem.Profile, null);
    }

    private void OnBindingProfileChanged(object? sender, EventArgs e)
    {
        var profile = _activeItem.Profile;
        Engine.SetProfile(profile);
        ControllerPageView.PadView.SetProfile(profile);
        ScheduleProfileSave();
    }

    // ================================================================== profile persistence

    private void ScheduleProfileSave()
    {
        _savePending = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void OnSaveTimerTick(object? sender, EventArgs e) => FlushProfileSave();

    private void FlushProfileSave()
    {
        _saveTimer.Stop();
        if (!_savePending) return;
        _savePending = false;
        try { _store.SaveProfile(_activeItem.Profile); } catch { /* disk errors must not crash the app */ }
        if (_currentPage == Page.Profiles) RefreshProfilesPage();
    }

    private void SaveSettingsSafe()
    {
        try { _store.SaveSettings(_settings); } catch { /* ignored */ }
    }

    // ================================================================== profile operations

    private void OnProfileSelectorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelector || _activeItem is null) return;
        if (ProfileSelector.SelectedItem is ProfileItem item && !ReferenceEquals(item, _activeItem))
            SwitchActiveProfile(item.Profile);
    }

    private void SwitchActiveProfile(Profile profile)
    {
        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Profile, profile));
        if (item is null) return;
        if (ReferenceEquals(item, _activeItem) && ReferenceEquals(_detailProfile, profile))
        {
            RefreshProfilesPage();
            return;
        }

        FlushProfileSave();

        _activeItem = item;
        _detailProfile = profile;
        _syncingSelector = true;
        ProfileSelector.SelectedItem = item;
        _syncingSelector = false;

        if (_settings.ActiveProfileId != profile.Id)
        {
            _settings.ActiveProfileId = profile.Id;
            SaveSettingsSafe();
        }

        ControllerPageView.Panel.CancelCapture();
        Engine.SetProfile(profile);
        ControllerPageView.PadView.SetProfile(profile);
        ControllerPageView.Panel.ShowControl(profile, _selectedControl);
        RefreshProfilesPage();
    }

    private void RefreshProfilesPage(string? nameStatusKey = null, bool nameStatusSuccess = false)
    {
        ProfilesPageView.SetData(_profiles, _activeItem?.Profile, _detailProfile, nameStatusKey, nameStatusSuccess);
    }

    private static string MakeUniqueName(IEnumerable<Profile> profiles, string baseName)
    {
        baseName = baseName.Trim();
        if (baseName.Length == 0) baseName = "Profile";
        if (baseName.Length > 40) baseName = baseName[..40].TrimEnd();

        var existing = new HashSet<string>(profiles.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
        if (!existing.Contains(baseName)) return baseName;

        for (int n = 2; n < 10000; n++)
        {
            string suffix = " " + n;
            int maxBase = Math.Max(1, 40 - suffix.Length);
            string candidate = (baseName.Length > maxBase ? baseName[..maxBase].TrimEnd() : baseName) + suffix;
            if (!existing.Contains(candidate)) return candidate;
        }
        return baseName;
    }

    private void CreateNewProfile()
    {
        string name = MakeUniqueName(_profiles, Loc.Instance.Get("profiles.newName"));
        var profile = Profile.CreateDefault(name);
        _profiles.Add(profile);
        var item = new ProfileItem(profile);
        _items.Add(item);
        _detailProfile = profile;
        try { _store.SaveProfile(profile); } catch { /* ignored */ }
        SwitchActiveProfile(profile);
        RefreshProfilesPage();
    }

    private void DuplicateProfile(Profile source)
    {
        string name = MakeUniqueName(_profiles, Loc.Instance.Format("profiles.copyName", source.Name));
        var copy = source.Clone();
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = name;
        copy.CreatedUtc = DateTime.UtcNow;
        copy.UpdatedUtc = copy.CreatedUtc;
        copy.Normalize();

        _profiles.Add(copy);
        _items.Add(new ProfileItem(copy));
        _detailProfile = copy;
        try { _store.SaveProfile(copy); } catch { /* ignored */ }
        SwitchActiveProfile(copy);
        RefreshProfilesPage();
    }

    private void OnRenameRequested(Profile profile, string newName)
    {
        if (string.Equals(profile.Name, newName, StringComparison.Ordinal)) return;
        profile.Name = newName;
        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Profile, profile));
        item?.NotifyNameChanged();
        try { _store.SaveProfile(profile); } catch { /* ignored */ }
        _detailProfile = profile;
        RefreshProfilesPage("profiles.nameSaved", true);
    }

    private async void OnResetProfileRequested(Profile profile)
    {
        bool ok = await ShowConfirmAsync(
            Loc.Instance.Get("dialog.confirmResetTitle"),
            Loc.Instance.Format("dialog.confirmResetBody", profile.Name),
            Loc.Instance.Get("dialog.reset"));
        if (!ok || _closing || !_profiles.Contains(profile)) return;
        ResetProfile(profile);
    }

    private void ResetProfile(Profile profile)
    {
        int index = _profiles.IndexOf(profile);
        if (index < 0) return;

        var fresh = Profile.CreateDefault(profile.Name);
        fresh.Id = profile.Id;
        fresh.CreatedUtc = profile.CreatedUtc;
        fresh.UpdatedUtc = DateTime.UtcNow;
        fresh.Normalize();

        _profiles[index] = fresh;
        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Profile, profile));
        if (item is not null)
        {
            item.Profile = fresh;
            item.NotifyNameChanged();
        }
        if (ReferenceEquals(_detailProfile, profile)) _detailProfile = fresh;

        try { _store.SaveProfile(fresh); } catch { /* ignored */ }

        if (item is not null && ReferenceEquals(_activeItem, item))
        {
            // The active item's profile object was replaced above; point the engine and UI at the fresh copy.
            Engine.SetProfile(fresh);
            ControllerPageView.PadView.SetProfile(fresh);
            ControllerPageView.Panel.ShowControl(fresh, _selectedControl);
        }
        RefreshProfilesPage();
    }

    private async void OnDeleteProfileRequested(Profile profile)
    {
        if (_profiles.Count <= 1) return;
        bool ok = await ShowConfirmAsync(
            Loc.Instance.Get("dialog.confirmDeleteTitle"),
            Loc.Instance.Format("dialog.confirmDeleteBody", profile.Name),
            Loc.Instance.Get("dialog.delete"));
        if (!ok || _closing || !_profiles.Contains(profile) || _profiles.Count <= 1) return;
        DeleteProfile(profile);
    }

    private void DeleteProfile(Profile profile)
    {
        int index = _profiles.IndexOf(profile);
        if (index < 0 || _profiles.Count <= 1) return;

        bool wasActive = ReferenceEquals(_activeItem.Profile, profile);
        _profiles.RemoveAt(index);
        var item = _items.FirstOrDefault(i => ReferenceEquals(i.Profile, profile));
        if (item is not null) _items.Remove(item);
        try { _store.DeleteProfile(profile.Id); } catch { /* ignored */ }

        if (wasActive)
        {
            var replacement = _profiles[Math.Min(index, _profiles.Count - 1)];
            _detailProfile = replacement;
            SwitchActiveProfile(replacement);
        }
        else
        {
            if (ReferenceEquals(_detailProfile, profile)) _detailProfile = _activeItem.Profile;
        }
        RefreshProfilesPage();
    }

    // ================================================================== confirm dialog

    private Task<bool> ShowConfirmAsync(string title, string body, string confirmText)
    {
        _dialogTcs?.TrySetResult(false);
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _dialogTcs = tcs;
        DialogTitle.Text = title;
        DialogBody.Text = body;
        DialogConfirmButton.Content = confirmText;
        DialogOverlay.Visibility = Visibility.Visible;
        return tcs.Task;
    }

    private void CloseDialog(bool result)
    {
        DialogOverlay.Visibility = Visibility.Collapsed;
        var tcs = _dialogTcs;
        _dialogTcs = null;
        tcs?.TrySetResult(result);
    }

    private void OnDialogConfirmClick(object sender, RoutedEventArgs e) => CloseDialog(true);
    private void OnDialogCancelClick(object sender, RoutedEventArgs e) => CloseDialog(false);

    // ================================================================== settings

    private void OnLanguageSettingChanged(string language) => ApplyLanguage(language);

    /// <summary>Applies a language mode ("en", "pl" or "system") from the header pills or the Settings page.</summary>
    private void ApplyLanguage(string language)
    {
        if (!AppSettings.ValidLanguages.Contains(language)) language = "system";
        if (_settings.Language == language)
        {
            UpdateHeaderLanguagePills();
            UpdateSettingsPage();
            return;
        }
        _settings.Language = language;
        SaveSettingsSafe();
        Loc.Instance.SetLanguage(language);
    }

    private void OnHeaderLanguageChecked(object sender, RoutedEventArgs e)
    {
        if (_langSyncing || _settings is null) return;
        if (sender is FrameworkElement fe && fe.Tag is string lang)
            ApplyLanguage(lang);
    }

    private void UpdateHeaderLanguagePills()
    {
        if (LangSystemPill is null) return;
        _langSyncing = true;
        string setting = Loc.Instance.Setting;
        LangSystemPill.IsChecked = setting is not ("en" or "pl");
        LangEnPill.IsChecked = setting == "en";
        LangPlPill.IsChecked = setting == "pl";
        _langSyncing = false;
    }

    private void OnStartupSettingChanged(bool enabled)
    {
        if (!SystemIntegration.SetStartup(enabled)) UpdateSettingsPage();
    }

    private void OnGameBarSettingChanged(bool enabled)
    {
        if (_settings.SuppressGameBar != enabled)
        {
            _settings.SuppressGameBar = enabled;
            SaveSettingsSafe();
        }
        SystemIntegration.ApplyGameBarSuppression(enabled);
    }

    private void OnHotkeySettingChanged(int modifiers, int key)
    {
        if (_settings.HotkeyModifiers == modifiers && _settings.HotkeyKey == key)
        {
            UpdateSettingsPage();
            return;
        }
        if (_settings.EmergencyHotkeyModifiers == modifiers && _settings.EmergencyHotkeyKey == key)
        {
            UpdateSettingsPage();
            return;
        }

        int oldModifiers = _settings.HotkeyModifiers;
        int oldKey = _settings.HotkeyKey;

        if (TryRegisterHotkey(modifiers, key))
        {
            _settings.HotkeyModifiers = modifiers;
            _settings.HotkeyKey = key;
            SaveSettingsSafe();
        }
        else
        {
            // Keep the previous, working shortcut.
            TryRegisterHotkey(oldModifiers, oldKey);
        }

        UpdateHotkeyHint();
        UpdateSettingsPage();
    }

    private void OnEmergencyHotkeySettingChanged(int modifiers, int key)
    {
        if (_settings.EmergencyHotkeyModifiers == modifiers && _settings.EmergencyHotkeyKey == key)
        {
            UpdateSettingsPage();
            return;
        }
        if (_settings.HotkeyModifiers == modifiers && _settings.HotkeyKey == key)
        {
            UpdateSettingsPage();
            return;
        }

        _settings.EmergencyHotkeyModifiers = modifiers;
        _settings.EmergencyHotkeyKey = key;
        SaveSettingsSafe();

        if (_inputLocked) _hooks.SetInputLock(true, modifiers, key);
        UpdateInputLockUi();
        UpdateSettingsPage();
    }

    private void OnInputLockExceptionAdded(InputId id)
    {
        if (!id.IsPressable)
        {
            UpdateSettingsPage();
            return;
        }
        if (!_settings.InputLockExceptions.Contains(id))
        {
            _settings.InputLockExceptions.Add(id);
            SaveSettingsSafe();
            _hooks?.SetInputLockExceptions(_settings.InputLockExceptions);
        }
        UpdateSettingsPage();
    }

    private void OnInputLockExceptionRemoved(InputId id)
    {
        if (_settings.InputLockExceptions.Remove(id))
        {
            SaveSettingsSafe();
            _hooks?.SetInputLockExceptions(_settings.InputLockExceptions);
        }
        UpdateSettingsPage();
    }

    private void OnHotkeyCaptureStarted()
    {
        _suspendInput = true;
        // Temporarily release the registered shortcut so pressing it while capturing reaches
        // sKTG and can be validated (for example against the Input Lock emergency shortcut).
        if (_hotkeyRegistered && _hwnd != IntPtr.Zero)
        {
            try { SystemIntegration.UnregisterHotKey(_hwnd, SystemIntegration.HotkeyId); } catch { /* ignored */ }
            _hotkeyRegistered = false;
        }
    }

    private void OnHotkeyCaptureEnded()
    {
        _suspendInput = false;
        if (_closing || _hwnd == IntPtr.Zero) return;
        if (!_hotkeyRegistered)
            TryRegisterHotkey(_settings.HotkeyModifiers, _settings.HotkeyKey);
    }

    private bool TryRegisterHotkey(int modifiers, int key)
    {
        if (_hwnd == IntPtr.Zero) return false;

        if (_hotkeyRegistered)
        {
            try { SystemIntegration.UnregisterHotKey(_hwnd, SystemIntegration.HotkeyId); } catch { /* ignored */ }
            _hotkeyRegistered = false;
        }

        try
        {
            _hotkeyRegistered = SystemIntegration.RegisterHotKey(
                _hwnd, SystemIntegration.HotkeyId,
                (uint)modifiers | SystemIntegration.ModNoRepeat,
                (uint)key);
        }
        catch
        {
            _hotkeyRegistered = false;
        }
        return _hotkeyRegistered;
    }

    private void UpdateHotkeyHint()
    {
        if (HotkeyHintText is null) return;
        HotkeyHintText.Text = Loc.Instance.Format(
            "sidebar.hotkeyHint",
            HotkeyFormatter.Format(_settings.HotkeyModifiers, _settings.HotkeyKey));
    }

    private void UpdateSettingsPage()
    {
        if (SettingsPageView is null || _store is null) return;
        string? driverVersion = SystemIntegration.GetViGEmBusVersion();
        SettingsPageView.SetState(
            language: _settings.Language,
            startup: SystemIntegration.IsStartupEnabled(),
            shortcutAvailable: _hotkeyRegistered,
            suppressGameBar: _settings.SuppressGameBar,
            hotkeyModifiers: _settings.HotkeyModifiers,
            hotkeyKey: _settings.HotkeyKey,
            emergencyHotkeyModifiers: _settings.EmergencyHotkeyModifiers,
            emergencyHotkeyKey: _settings.EmergencyHotkeyKey,
            driverInstalled: driverVersion is not null,
            driverVersion: string.IsNullOrEmpty(driverVersion) ? null : driverVersion,
            dataDir: _store.DataDirectory,
            corruptSkipped: _store.LastSkippedProfileCount > 0,
            version: SystemIntegration.AppVersion,
            autoUpdateCheck: _settings.AutoUpdateCheck,
            inputLockExceptions: _settings.InputLockExceptions);
        SettingsPageView.SetUpdateState(
            _updateSettingsStatus,
            _availableUpdate?.Version,
            Math.Max(0, _updateProgressPercent));
    }

    private void OnLanguageChanged()
    {
        VersionText.Text = Loc.Instance.Format("sidebar.version", SystemIntegration.AppVersion);
        UpdateHotkeyHint();
        UpdateInputLockUi();
        UpdateHeaderLanguagePills();
        _updatingToggle = true;
        UpdateStatusUi();
        _updatingToggle = false;
        UpdateSettingsPage();
        RefreshUpdateBanner();
        if (LockDialogOverlay.Visibility == Visibility.Visible) RefreshLockDialogTexts();
    }

    // ================================================================== input lock

    private void OnInputLockRequested()
    {
        if (_closing || _service is null || _hooks is null) return;
        if (_inputLocked)
        {
            ExitInputLock();
            return;
        }
        if (DialogOverlay.Visibility == Visibility.Visible || LockDialogOverlay.Visibility == Visibility.Visible) return;

        SettingsPageView.CancelCapture();
        ControllerPageView.Panel.CancelCapture();
        _suspendInput = false;

        ShowLockDialog();
    }

    private void ShowLockDialog()
    {
        LockDialogError.Visibility = Visibility.Collapsed;
        LockConfirmButton.IsEnabled = false;
        LockCountdownProgress.Value = 0;
        LockDialogOverlay.Visibility = Visibility.Visible;
        RefreshLockDialogTexts();
        UpdateLockCountdown(0);
        _lockCountdownClock.Restart();
        _lockCountdownTimer?.Start();
    }

    private void RefreshLockDialogTexts()
    {
        var loc = Loc.Instance;
        LockDialogTitle.Text = loc.Get("lock.dialogTitle");
        LockDialogBody.Text = loc.Get("lock.dialogBody");
        LockDialogWarningTitle.Text = loc.Get("lock.dialogWarningTitle");
        LockDialogWarningBody.Text = loc.Get("lock.dialogWarningBody");
        LockDialogNote.Text = loc.Get("lock.dialogNote");
        LockWarningShortcutText.Text = HotkeyFormatter.Format(
            _settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey);
        LockCancelButtonText.Text = loc.Get("dialog.cancel");
        LockDialogError.Text = loc.Get("lock.dialogErrorHooks");
        if (LockConfirmButton.IsEnabled)
        {
            LockConfirmButtonText.Text = loc.Get("lock.dialogConfirm");
            LockCountdownText.Text = loc.Get("lock.countdownReady");
        }
    }

    private void OnLockCountdownTick(object? sender, EventArgs e)
    {
        if (LockDialogOverlay.Visibility != Visibility.Visible)
        {
            _lockCountdownTimer?.Stop();
            return;
        }
        UpdateLockCountdown(_lockCountdownClock.Elapsed.TotalSeconds);
    }

    private void UpdateLockCountdown(double elapsedSeconds)
    {
        var loc = Loc.Instance;
        double elapsed = Math.Clamp(elapsedSeconds, 0, InputLockCountdownSeconds);
        LockCountdownProgress.Value = elapsed / InputLockCountdownSeconds * 100.0;

        if (elapsed >= InputLockCountdownSeconds)
        {
            _lockCountdownTimer?.Stop();
            LockConfirmButton.IsEnabled = true;
            LockConfirmButtonText.Text = loc.Get("lock.dialogConfirm");
            LockCountdownText.Text = loc.Get("lock.countdownReady");
            return;
        }

        int remaining = Math.Max(1, (int)Math.Ceiling(InputLockCountdownSeconds - elapsed));
        LockCountdownProgress.Value = elapsed / InputLockCountdownSeconds * 100.0;
        LockConfirmButton.IsEnabled = false;
        LockConfirmButtonText.Text = loc.Format("lock.dialogConfirmCountdown", remaining);
        LockCountdownText.Text = loc.Format("lock.countdownText", remaining);
    }

    private void CloseLockDialog()
    {
        _lockCountdownTimer?.Stop();
        _lockCountdownClock.Reset();
        LockDialogOverlay.Visibility = Visibility.Collapsed;
        LockConfirmButton.IsEnabled = false;
        LockDialogError.Visibility = Visibility.Collapsed;
    }

    private void OnLockCancelClick(object sender, RoutedEventArgs e) => CloseLockDialog();

    private void OnLockConfirmClick(object sender, RoutedEventArgs e)
    {
        if (LockDialogOverlay.Visibility != Visibility.Visible || !LockConfirmButton.IsEnabled) return;
        TryActivateInputLock();
    }

    private void TryActivateInputLock()
    {
        if (_closing || _inputLocked || _service is null || _hooks is null) return;
        if (!_hooks.IsInstalled)
        {
            LockDialogError.Text = Loc.Instance.Get("lock.dialogErrorHooks");
            LockDialogError.Visibility = Visibility.Visible;
            return;
        }
        if (_service.Status != GamepadStatus.Running)
        {
            SetGamepadEnabled(true);
            if (_service.Status != GamepadStatus.Running)
            {
                CloseLockDialog();
                UpdateStatusUi();
                return;
            }
        }
        if (!_hooks.SetInputLock(true, _settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey))
        {
            LockDialogError.Text = Loc.Instance.Get("lock.dialogErrorHooks");
            LockDialogError.Visibility = Visibility.Visible;
            return;
        }

        _inputLocked = true;
        Engine.ResetTransient();
        CloseLockDialog();
        UpdateInputLockUi();
    }

    private void OnEmergencyHotkeyPressed()
    {
        if (!_inputLocked) return;
        try
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(ExitInputLock));
        }
        catch
        {
            // dispatcher is shutting down
        }
    }

    private void OnAltTabRequested(bool reverse)
    {
        try
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(() =>
            {
                if (!_closing) InputHookService.InjectAltTab(reverse);
            }));
        }
        catch
        {
            // dispatcher is shutting down
        }
    }

    private void ExitInputLock() => ReleaseInputLock();

    private void ReleaseInputLock()
    {
        if (!_inputLocked) return;
        _inputLocked = false;
        try { _hooks?.SetInputLock(false, _settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey); } catch { /* ignored */ }
        Engine.ResetTransient();
        UpdateInputLockUi();
    }

    private void UpdateInputLockUi()
    {
        if (ControllerPageView is null || _settings is null) return;
        string shortcut = HotkeyFormatter.Format(_settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey);
        ControllerPageView.SetInputLockState(_inputLocked, shortcut);
    }

    // ================================================================== screenshot mode

    private void OnScreenshotHotkeyPressed()
    {
        if (_closing) return;
        try
        {
            // Let the keyboard hook return before we change locks and inject the shortcut.
            Dispatcher.BeginInvoke(DispatcherPriority.Send, new Action(BeginScreenshotMode));
        }
        catch
        {
            // dispatcher is shutting down
        }
    }

    /// <summary>
    /// Temporarily suspends the virtual gamepad output (the controller stays connected and active)
    /// while the Windows Snipping Tool overlay is open, also pausing Input Lock if it was on, then
    /// restores both once the screenshot is finished.
    /// </summary>
    private void BeginScreenshotMode()
    {
        if (_closing || _screenshotActive || _service is null) return;

        bool lockWasActive = _inputLocked;
        bool padWasRunning = _service.Status == GamepadStatus.Running;
        if (!padWasRunning && !lockWasActive) return;

        _screenshotActive = true;
        _screenshotPausedEmulation = padWasRunning;
        _screenshotRestoreInputLock = lockWasActive;
        _screenshotOverlaySeen = false;

        if (lockWasActive)
        {
            _inputLocked = false;
            try { _hooks?.SetInputLock(false, _settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey); } catch { /* ignored */ }
            Engine.ResetTransient();
            UpdateInputLockUi();
        }

        // Keep the virtual controller connected; only force neutral output while screenshotting.
        if (padWasRunning)
        {
            Engine.CaptureActive = true;
            Engine.ResetTransient();
        }

        // When Input Lock swallowed the original Win+Shift+S, trigger Snipping Tool ourselves.
        if (lockWasActive)
            InputHookService.InjectScreenshotHotkey();

        _screenshotClock.Restart();
        _screenshotTimer?.Start();
    }

    private void OnScreenshotTimerTick(object? sender, EventArgs e)
    {
        if (!_screenshotActive)
        {
            _screenshotTimer?.Stop();
            return;
        }

        bool overlayVisible = SystemIntegration.IsScreenshotOverlayVisible();
        double elapsed = _screenshotClock.Elapsed.TotalSeconds;
        if (overlayVisible)
        {
            _screenshotOverlaySeen = true;
            if (elapsed > ScreenshotMaxSeconds) EndScreenshotMode();
            return;
        }

        if (_screenshotOverlaySeen || elapsed > ScreenshotOverlayWaitSeconds)
            EndScreenshotMode();
    }

    private void EndScreenshotMode()
    {
        if (!_screenshotActive) return;
        _screenshotActive = false;
        _screenshotTimer?.Stop();
        _screenshotClock.Reset();

        bool pausedEmulation = _screenshotPausedEmulation;
        bool restoreLock = _screenshotRestoreInputLock;
        _screenshotPausedEmulation = false;
        _screenshotRestoreInputLock = false;
        _screenshotOverlaySeen = false;

        if (_closing || _service is null) return;

        if (pausedEmulation)
        {
            Engine.CaptureActive = false;
            Engine.ResetTransient();
        }

        if (restoreLock && !_inputLocked && _service.Status == GamepadStatus.Running &&
            _hooks is not null && _hooks.IsInstalled)
        {
            try
            {
                if (_hooks.SetInputLock(true, _settings.EmergencyHotkeyModifiers, _settings.EmergencyHotkeyKey))
                {
                    _inputLocked = true;
                    Engine.ResetTransient();
                    UpdateInputLockUi();
                }
            }
            catch
            {
                // restoring the lock is best-effort; the gamepad is already active again
            }
        }
    }

    // ================================================================== auto-update

    private void OnUpdateStartupTimerTick(object? sender, EventArgs e)
    {
        _updateStartupTimer?.Stop();
        if (!_closing)
            _ = RunAutomaticUpdateCheckAsync();
    }

    private void OnUpdatePeriodicTimerTick(object? sender, EventArgs e)
    {
        if (!_closing && _settings.AutoUpdateCheck)
            _ = RunAutomaticUpdateCheckAsync();
    }

    private void OnManualUpdateCheckRequested()
    {
        CancelAutomaticUpdateRetry();
        _ = CheckForUpdatesAsync(manual: true);
    }

    private void CancelAutomaticUpdateRetry()
    {
        var retryCts = _autoUpdateRetryCts;
        _autoUpdateRetryCts = null;
        try { retryCts?.Cancel(); }
        catch (ObjectDisposedException) { /* the retry loop already finished */ }
    }

    /// <summary>
    /// Startup checks always run and periodic checks run when automatic updates are enabled.
    /// A failed attempt (for example, network or proxy not ready yet right after login) is retried
    /// with a short backoff so an available update is still discovered without the user clicking
    /// "Check again".
    /// </summary>
    private async Task RunAutomaticUpdateCheckAsync()
    {
        if (_closing || _updates is null || _autoUpdateRetryCts is not null)
            return;

        var retryCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        _autoUpdateRetryCts = retryCts;
        var token = retryCts.Token;
        try
        {
            for (int attempt = 0; attempt <= AutoUpdateRetryDelays.Length; attempt++)
            {
                if (attempt > 0)
                    await Task.Delay(AutoUpdateRetryDelays[attempt - 1], token);

                if (token.IsCancellationRequested || _closing)
                    return;

                bool completed = await CheckForUpdatesAsync(manual: false);
                if (completed || token.IsCancellationRequested)
                    return;
                if (_closing || _updateDownloading || _updateInstalling)
                    return;
            }
        }
        catch (OperationCanceledException)
        {
            // retry cancelled by a manual check, turned off in settings, or the app is closing
        }
        finally
        {
            if (ReferenceEquals(_autoUpdateRetryCts, retryCts))
                _autoUpdateRetryCts = null;
            retryCts.Dispose();
        }
    }

    private void OnAutoUpdateSettingChanged(bool enabled)
    {
        if (_settings.AutoUpdateCheck == enabled) return;
        _settings.AutoUpdateCheck = enabled;
        SaveSettingsSafe();
        SettingsPageView.SetAutoUpdateCheck(enabled);

        if (enabled)
        {
            if (!_closing)
            {
                _updatePeriodicTimer?.Start();
                _updateStartupTimer?.Start();
            }
        }
        else
        {
            _updatePeriodicTimer?.Stop();
        }
        UpdateSettingsUpdateState();
    }

    /// <summary>Performs one update check attempt. Returns true when GitHub replied (update available or up to date).</summary>
    private async Task<bool> CheckForUpdatesAsync(bool manual)
    {
        if (_closing || _updates is null || _updateDownloading || _updateInstalling) return false;

        bool acquired = false;
        try
        {
            await _updateCheckLock.WaitAsync(_lifetimeCts.Token);
            acquired = true;

            if (_closing || _updates is null || _updateDownloading || _updateInstalling) return false;

            if (manual)
            {
                _updateSettingsStatus = UpdateUiStatus.Checking;
                UpdateSettingsUpdateState();
            }

            UpdateCheckResult result;
            try
            {
                result = await _updates.CheckAsync(_lifetimeCts.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (UpdateException)
            {
                if (manual && !_closing)
                {
                    _updateSettingsStatus = UpdateUiStatus.CheckFailed;
                    UpdateSettingsUpdateState();
                }
                return false;
            }
            catch
            {
                if (manual && !_closing)
                {
                    _updateSettingsStatus = UpdateUiStatus.CheckFailed;
                    UpdateSettingsUpdateState();
                }
                return false;
            }

            if (_closing) return false;

            if (result.Status == UpdateCheckStatus.UpdateAvailable && result.Update is { } info)
            {
                _availableUpdate = info;
                _updateSettingsStatus = UpdateUiStatus.Available;
                _updateProgressPercent = 0;
                if (_dismissedUpdateVersion != info.Version &&
                    _updateBannerMode is UpdateBannerMode.Hidden or UpdateBannerMode.Available or UpdateBannerMode.Error)
                {
                    _updateBannerMode = UpdateBannerMode.Available;
                    _updateBannerErrorKey = null;
                }
            }
            else
            {
                _availableUpdate = null;
                _verifiedInstallerPath = null;
                _verifiedInstallerVersion = null;
                _updateSettingsStatus = UpdateUiStatus.UpToDate;
                if (_updateBannerMode is UpdateBannerMode.Available or UpdateBannerMode.Error)
                {
                    _updateBannerMode = UpdateBannerMode.Hidden;
                    _updateBannerErrorKey = null;
                }
            }

            RefreshUpdateBanner();
            UpdateSettingsUpdateState();
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        finally
        {
            if (acquired)
            {
                _updateCheckLock.Release();
            }
        }
    }

    private async Task StartUpdateInstallAsync()
    {
        if (_closing || _updates is null || _updateDownloading || _updateInstalling) return;
        var update = _availableUpdate;
        if (update is null)
        {
            CancelAutomaticUpdateRetry();
            _ = CheckForUpdatesAsync(manual: true);
            return;
        }

        if (_verifiedInstallerPath is not null &&
            _verifiedInstallerVersion == update.Version &&
            File.Exists(_verifiedInstallerPath))
        {
            LaunchVerifiedInstaller(update, _verifiedInstallerPath);
            return;
        }

        _updateDownloading = true;
        _updateProgressPercent = 0;
        _updateBannerErrorKey = null;
        _updateBannerMode = UpdateBannerMode.Downloading;
        _updateSettingsStatus = UpdateUiStatus.Downloading;
        RefreshUpdateBanner();
        UpdateSettingsUpdateState();

        _downloadCts?.Dispose();
        _downloadCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        var token = _downloadCts.Token;

        var progress = new Progress<UpdateProgress>(p =>
        {
            if (!_updateDownloading || _closing) return;
            _updateProgressPercent = Math.Max(0, p.Percent);
            RefreshUpdateBanner();
            UpdateSettingsUpdateState();
        });

        string path;
        try
        {
            path = await _updates.DownloadInstallerAsync(update, progress, token);
        }
        catch (OperationCanceledException)
        {
            _updateDownloading = false;
            if (_closing) return;
            _updateProgressPercent = 0;
            _updateBannerMode = UpdateBannerMode.Available;
            _updateSettingsStatus = UpdateUiStatus.Available;
            RefreshUpdateBanner();
            UpdateSettingsUpdateState();
            return;
        }
        catch (UpdateException ex)
        {
            _updateDownloading = false;
            if (_closing) return;
            ShowUpdateError(ErrorKeyFor(ex.Kind));
            return;
        }
        catch
        {
            _updateDownloading = false;
            if (_closing) return;
            ShowUpdateError("update.errorDownload");
            return;
        }

        _updateDownloading = false;
        if (_closing) return;

        _verifiedInstallerPath = path;
        _verifiedInstallerVersion = update.Version;
        LaunchVerifiedInstaller(update, path);
    }

    private void LaunchVerifiedInstaller(UpdateInfo update, string path)
    {
        try
        {
            UpdateService.LaunchInstaller(path);
        }
        catch (UpdateException ex)
        {
            ShowUpdateError(ErrorKeyFor(ex.Kind));
            return;
        }
        catch
        {
            ShowUpdateError("update.errorLaunch");
            return;
        }

        _updateInstalling = true;
        _updateBannerMode = UpdateBannerMode.Installing;
        _updateBannerErrorKey = null;
        _updateSettingsStatus = UpdateUiStatus.Installing;
        RefreshUpdateBanner();
        UpdateSettingsUpdateState();

        // The installer kills any running sKTG instance before replacing files and relaunches it afterwards.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_closing) Close();
        }));
    }

    private static string ErrorKeyFor(UpdateErrorKind kind) => kind switch
    {
        UpdateErrorKind.ChecksumMismatch or UpdateErrorKind.MissingChecksums => "update.errorChecksum",
        UpdateErrorKind.LaunchFailed => "update.errorLaunch",
        _ => "update.errorDownload"
    };

    private void ShowUpdateError(string messageKey)
    {
        _updateBannerErrorKey = messageKey;
        _updateBannerMode = UpdateBannerMode.Error;
        _updateSettingsStatus = UpdateUiStatus.InstallFailed;
        RefreshUpdateBanner();
        UpdateSettingsUpdateState();
    }

    private void UpdateSettingsUpdateState()
    {
        if (SettingsPageView is null) return;
        SettingsPageView.SetUpdateState(
            _updateSettingsStatus,
            _availableUpdate?.Version,
            Math.Max(0, _updateProgressPercent));
    }

    private void RefreshUpdateBanner()
    {
        if (UpdateBanner is null) return;
        var loc = Loc.Instance;
        var update = _availableUpdate;
        if (_updateBannerMode == UpdateBannerMode.Hidden || update is null)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            return;
        }

        UpdateBanner.Visibility = Visibility.Visible;
        UpdateBanner.BorderBrush = _updateBannerMode == UpdateBannerMode.Error ? WarningBrush : (Brush)FindResource("Brush.Accent");
        UpdateBannerIconBg.Background = _updateBannerMode == UpdateBannerMode.Error ? WarningSoftBrush : (Brush)FindResource("Brush.AccentSoft");
        UpdateBannerIcon.Foreground = _updateBannerMode == UpdateBannerMode.Error ? WarningBrush : (Brush)FindResource("Brush.AccentHi");
        UpdateBannerIcon.Text = _updateBannerMode == UpdateBannerMode.Error ? "\uE783" : "\uE896";

        UpdateBannerProgress.Visibility = Visibility.Collapsed;
        UpdateBannerProgress.IsIndeterminate = false;
        UpdateBannerProgress.Value = 0;

        UpdateBannerPrimaryButton.Visibility = Visibility.Visible;
        UpdateBannerPrimaryButton.IsEnabled = true;
        UpdateBannerPrimaryIcon.Text = "\uE896";
        UpdateBannerSecondaryButton.Visibility = Visibility.Visible;
        UpdateBannerSecondaryButton.IsEnabled = true;
        UpdateBannerCloseButton.Visibility = Visibility.Visible;

        switch (_updateBannerMode)
        {
            case UpdateBannerMode.Available:
                UpdateBannerTitle.Text = loc.Get("update.availableTitle");
                UpdateBannerText.Text = loc.Format("update.availableBody", update.Version, SystemIntegration.AppVersion);
                UpdateBannerPrimaryText.Text = loc.Get("update.install");
                UpdateBannerSecondaryText.Text = loc.Get("update.later");
                break;

            case UpdateBannerMode.Downloading:
            {
                int percent = _updateProgressPercent;
                UpdateBannerTitle.Text = loc.Get("update.downloadingTitle");
                UpdateBannerText.Text = percent >= 0
                    ? loc.Format("update.downloadingBody", update.Version, percent)
                    : loc.Format("update.downloadingBodyUnknown", update.Version);
                UpdateBannerProgress.Visibility = Visibility.Visible;
                if (percent >= 0)
                {
                    UpdateBannerProgress.IsIndeterminate = false;
                    UpdateBannerProgress.Value = Math.Clamp(percent, 0, 100);
                }
                else
                {
                    UpdateBannerProgress.IsIndeterminate = true;
                }
                UpdateBannerPrimaryText.Text = loc.Get("settings.downloadingUpdate");
                UpdateBannerPrimaryButton.IsEnabled = false;
                UpdateBannerSecondaryText.Text = loc.Get("update.cancel");
                UpdateBannerCloseButton.Visibility = Visibility.Collapsed;
                break;
            }

            case UpdateBannerMode.Installing:
                UpdateBannerTitle.Text = loc.Get("update.installingTitle");
                UpdateBannerText.Text = loc.Get("update.installingBody");
                UpdateBannerPrimaryButton.Visibility = Visibility.Collapsed;
                UpdateBannerSecondaryButton.Visibility = Visibility.Collapsed;
                UpdateBannerCloseButton.Visibility = Visibility.Collapsed;
                break;

            case UpdateBannerMode.Error:
                UpdateBannerTitle.Text = loc.Get("update.errorTitle");
                UpdateBannerText.Text = loc.Get(_updateBannerErrorKey ?? "update.errorDownload");
                UpdateBannerPrimaryIcon.Text = "\uE72C";
                UpdateBannerPrimaryText.Text = loc.Get("update.retry");
                UpdateBannerSecondaryText.Text = loc.Get("update.openGitHub");
                break;
        }
    }

    private void OnUpdateBannerPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_updateBannerMode is UpdateBannerMode.Available or UpdateBannerMode.Error)
            _ = StartUpdateInstallAsync();
    }

    private void OnUpdateBannerSecondaryClick(object sender, RoutedEventArgs e)
    {
        switch (_updateBannerMode)
        {
            case UpdateBannerMode.Available:
                DismissUpdateBanner();
                break;
            case UpdateBannerMode.Downloading:
                try { _downloadCts?.Cancel(); } catch { /* ignored */ }
                break;
            case UpdateBannerMode.Error:
                OpenExternalUrl(_availableUpdate?.HtmlUrl ?? SettingsPage.GitHubUrl + "/releases/latest");
                break;
        }
    }

    private void OnUpdateBannerCloseClick(object sender, RoutedEventArgs e) => DismissUpdateBanner();

    private void DismissUpdateBanner()
    {
        if (_updateBannerMode is UpdateBannerMode.Downloading or UpdateBannerMode.Installing) return;
        if (_updateBannerMode == UpdateBannerMode.Available && _availableUpdate is not null)
            _dismissedUpdateVersion = _availableUpdate.Version;
        _updateBannerErrorKey = null;
        _updateBannerMode = UpdateBannerMode.Hidden;
        RefreshUpdateBanner();
    }

    private static void OpenExternalUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // opening a browser must never crash the app
        }
    }

    // ================================================================== navigation / window chrome

    private void ShowPage(Page page)
    {
        if (_currentPage == Page.Settings && page != Page.Settings)
            SettingsPageView.CancelCapture();

        _currentPage = page;
        ControllerPageView.Visibility = page == Page.Controller ? Visibility.Visible : Visibility.Collapsed;
        ProfilesPageView.Visibility = page == Page.Profiles ? Visibility.Visible : Visibility.Collapsed;
        SettingsPageView.Visibility = page == Page.Settings ? Visibility.Visible : Visibility.Collapsed;

        _navSyncing = true;
        NavController.IsChecked = page == Page.Controller;
        NavProfiles.IsChecked = page == Page.Profiles;
        NavSettings.IsChecked = page == Page.Settings;
        _navSyncing = false;

        if (page == Page.Profiles) RefreshProfilesPage();
        else if (page == Page.Settings) UpdateSettingsPage();
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_navSyncing || ControllerPageView is null) return;
        if (ReferenceEquals(sender, NavController)) ShowPage(Page.Controller);
        else if (ReferenceEquals(sender, NavProfiles)) ShowPage(Page.Profiles);
        else if (ReferenceEquals(sender, NavSettings)) ShowPage(Page.Settings);
    }

    private void OnNewProfileClick(object sender, RoutedEventArgs e) => CreateNewProfile();

    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }
        if (e.LeftButton == MouseButtonState.Pressed && WindowState != WindowState.Maximized)
        {
            try { DragMove(); } catch { /* ignored */ }
        }
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximizeClick(object sender, RoutedEventArgs e) => ToggleMaximize();
    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && LockDialogOverlay.Visibility == Visibility.Visible)
        {
            CloseLockDialog();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && DialogOverlay.Visibility == Visibility.Visible)
        {
            CloseDialog(false);
            e.Handled = true;
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (ControllerPageView is null || _service is null) return;
        _minimized = WindowState == WindowState.Minimized;
        var pad = ControllerPageView.PadView;
        if (_minimized)
        {
            pad.SetSuspended(true);
            return;
        }

        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        pad.SetSuspended(false);
        lock (_stateGate) _uiStateScheduled = false;
        pad.UpdateState(Engine.Latest);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == SystemIntegration.WmHotkey && wParam.ToInt32() == SystemIntegration.HotkeyId)
        {
            if (!_suspendInput && !_inputLocked && !_screenshotActive) ToggleGamepad();
            handled = true;
        }
        return IntPtr.Zero;
    }

    // ================================================================== shutdown

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing) return;
        _closing = true;

        try { _lockCountdownTimer?.Stop(); } catch { /* ignored */ }
        try { _screenshotTimer?.Stop(); } catch { /* ignored */ }
        try { CloseLockDialog(); } catch { /* ignored */ }
        try { ReleaseInputLock(); } catch { /* ignored */ }

        try { _saveTimer.Stop(); FlushProfileSave(); } catch { /* ignored */ }
        SaveSettingsSafe();

        try { _updateStartupTimer?.Stop(); _updatePeriodicTimer?.Stop(); } catch { /* ignored */ }
        try { _autoUpdateRetryCts?.Cancel(); } catch { /* ignored */ }
        try { _lifetimeCts.Cancel(); } catch { /* ignored */ }
        try { _downloadCts?.Cancel(); } catch { /* ignored */ }
        try { _updates?.Dispose(); } catch { /* ignored */ }

        Loc.Instance.LanguageChanged -= OnLanguageChanged;
        try { SettingsPageView?.CancelCapture(); } catch { /* ignored */ }
        try { ControllerPageView.Panel.CancelCapture(); } catch { /* ignored */ }
        try { _hooks?.Dispose(); } catch { /* ignored */ }
        try { _hwndSource?.RemoveHook(WndProc); } catch { /* ignored */ }
        if (_hotkeyRegistered && _hwnd != IntPtr.Zero)
        {
            try { SystemIntegration.UnregisterHotKey(_hwnd, SystemIntegration.HotkeyId); } catch { /* ignored */ }
            _hotkeyRegistered = false;
        }
        try { _service?.Dispose(); } catch { /* ignored */ }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
