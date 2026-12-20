using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using sKTG.Core.Engine;
using sKTG.Core.Inputs;
using sKTG.Core.Models;
using sKTG.Localization;

namespace sKTG.Views;

/// <summary>
/// Right-hand panel: shows the bindings of the selected controller control and handles input capture.
/// All hook callbacks arrive on the UI thread via <see cref="HandleInputDown"/> / <see cref="HandleMouseMoved"/>.
/// </summary>
public partial class BindingPanel : UserControl
{
    public const double MouseMoveThreshold = 100.0;   // px of cumulative movement required to bind
    public const double MouseMoveTimeout = 4.5;       // seconds allowed

    private static readonly InputId EscKey = InputId.FromKey(0x1B);

    public event EventHandler? CloseRequested;
    public event EventHandler? ProfileChanged;

    public EmulationEngine? Engine { get; set; }
    public GamepadControl? SelectedControl => _control;

    private enum CaptureKind { None, Listening, MovingMouse, MouseFailed, Success, MouseSuccess }
    private enum TargetKind { ButtonInputs, TriggerInputs, Direction, StickMouse, MouseDirection }
    private enum CaptureWarning { None, AlreadyHere, AssignedElsewhere, MouseAlsoOtherStick }
    private readonly record struct CaptureTarget(TargetKind Kind, GamepadControl Control, StickDirection Direction);
    private readonly record struct ChipRef(InputId Id, CaptureTarget? Target);

    private Profile? _profile;
    private GamepadControl? _control;

    private GamepadControl? ClickControl => _control switch
    {
        GamepadControl.LeftStick => GamepadControl.LeftStickClick,
        GamepadControl.RightStick => GamepadControl.RightStickClick,
        _ => null
    };

    private CaptureKind _capture = CaptureKind.None;
    private CaptureTarget _target;
    private InputId _boundInput;
    private CaptureWarning _warning;
    private double _mouseDistance;
    private readonly double[] _mouseDirDistance = new double[4];
    private readonly Stopwatch _mouseWatch = new();
    private readonly DispatcherTimer _mouseTimer;
    private bool _loading;

    private static readonly Brush ChipBackground = new SolidColorBrush(Color.FromRgb(0x1D, 0x23, 0x32));
    private static readonly Brush ChipText = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xFA));
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x99, 0xA3, 0xB8));
    private static readonly Brush WarningBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xB5, 0x47));
    private static readonly Brush SuccessBrush = new SolidColorBrush(Color.FromRgb(0x3E, 0xD5, 0x98));

    public BindingPanel()
    {
        InitializeComponent();
        _mouseTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(50) };
        _mouseTimer.Tick += OnMouseTimerTick;
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) =>
        {
            Loc.Instance.LanguageChanged -= OnLanguageChanged;
            StopMouseTimer();
        };
    }

    // ------------------------------------------------------------------ Loading / showing

    public void ShowControl(Profile? profile, GamepadControl? control)
    {
        if (_capture != CaptureKind.None) EndCaptureInternal();
        _profile = profile;
        _control = control;

        if (profile is null || control is null)
        {
            EmptyState.Visibility = Visibility.Visible;
            DetailState.Visibility = Visibility.Collapsed;
            _control = null;
            return;
        }

        EmptyState.Visibility = Visibility.Collapsed;
        DetailState.Visibility = Visibility.Visible;
        LoadControlUi();
    }

    /// <summary>Re-reads the profile (e.g. after a profile switch) without changing the selection.</summary>
    public void RefreshFromProfile() => ShowControl(_profile, _control);

    /// <summary>Aborts any capture (used when switching profiles or closing the app).</summary>
    public void CancelCapture()
    {
        if (_capture != CaptureKind.None) EndCaptureInternal();
    }

    private void LoadControlUi()
    {
        if (_profile is null || _control is null) return;
        var control = _control.Value;

        HeaderControlName.Text = Loc.Instance.ControlName(control);
        HeaderControlKind.Text = Loc.Instance.Get(GamepadControls.KindLocKey(control));

        bool digital = GamepadControls.IsDigitalButton(control);
        bool trigger = GamepadControls.IsTrigger(control);
        bool stick = GamepadControls.IsStick(control);

        InputsSection.Visibility = digital || trigger ? Visibility.Visible : Visibility.Collapsed;
        BehaviorSection.Visibility = digital ? Visibility.Visible : Visibility.Collapsed;
        ClickSection.Visibility = stick ? Visibility.Visible : Visibility.Collapsed;
        MouseSection.Visibility = stick ? Visibility.Visible : Visibility.Collapsed;
        DirectionsSection.Visibility = stick ? Visibility.Visible : Visibility.Collapsed;
        FineTuningSection.Visibility = trigger || stick ? Visibility.Visible : Visibility.Collapsed;

        if (stick && ClickControl is GamepadControl clickControl)
            ClickSectionTitle.Text = Loc.Instance.Get(clickControl == GamepadControl.LeftStickClick
                ? "binding.stickClickLeft" : "binding.stickClickRight");

        if (trigger || stick) LoadAxes();

        RefreshChips();
        RefreshClickSection();
        RefreshModeButtons();
        RefreshMouseSection();
    }

    private AxisSettings? CurrentAxis
    {
        get
        {
            if (_profile is null || _control is null) return null;
            var c = _control.Value;
            if (GamepadControls.IsStick(c)) return _profile.GetStick(c).Axis;
            if (GamepadControls.IsTrigger(c)) return _profile.GetTrigger(c).Axis;
            return null;
        }
    }

    private void LoadAxes()
    {
        var axis = CurrentAxis;
        if (axis is null || _control is null) return;
        bool trigger = GamepadControls.IsTrigger(_control.Value);

        _loading = true;
        DeadzoneSlider.Maximum = trigger ? AxisLimits.DeadzoneMaxTrigger : AxisLimits.DeadzoneMaxStick;
        DeadzoneSlider.Value = axis.Deadzone;
        OuterDeadzoneSlider.Maximum = AxisLimits.OuterDeadzoneMax;
        OuterDeadzoneSlider.Value = axis.OuterDeadzone;
        SensitivitySlider.Value = axis.Sensitivity;
        SmoothingSlider.Value = axis.Smoothing;
        _loading = false;

        UpdateAxisTexts(axis);
        SensitivityDesc.Text = Loc.Instance.Get(trigger ? "binding.sensitivityDescTrigger" : "binding.sensitivityDescStick");
    }

    private void UpdateAxisTexts(AxisSettings axis)
    {
        DeadzoneValue.Text = Math.Round(axis.Deadzone * 100).ToString("0", Loc.Instance.Culture) + "%";
        OuterDeadzoneValue.Text = Math.Round(axis.OuterDeadzone * 100).ToString("0", Loc.Instance.Culture) + "%";
        SensitivityValue.Text = axis.Sensitivity.ToString("0.00", Loc.Instance.Culture) + "×";
        SmoothingValue.Text = Math.Round(axis.Smoothing * 100).ToString("0", Loc.Instance.Culture) + "%";
    }

    // ------------------------------------------------------------------ Chips

    private void RefreshChips()
    {
        if (_profile is null || _control is null) return;
        var c = _control.Value;

        if (GamepadControls.IsStick(c))
        {
            var stick = _profile.GetStick(c);
            FillDirectionChips(DirChips_Up, stick.Up, c, StickDirection.Up);
            FillDirectionChips(DirChips_Down, stick.Down, c, StickDirection.Down);
            FillDirectionChips(DirChips_Left, stick.Left, c, StickDirection.Left);
            FillDirectionChips(DirChips_Right, stick.Right, c, StickDirection.Right);
            return;
        }

        if (GamepadControls.IsTrigger(c))
        {
            FillInputChips(_profile.GetTrigger(c).Inputs);
            return;
        }

        if (GamepadControls.IsDigitalButton(c))
        {
            FillInputChips(_profile.GetButton(c).Inputs);
        }
    }

    private void FillInputChips(List<InputId> inputs)
    {
        InputChips.Items.Clear();
        foreach (var id in inputs) InputChips.Items.Add(BuildChip(id));
        bool any = inputs.Count > 0;
        InputChips.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        NoInputsText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        AddInputButton.Content = Loc.Instance.Get(any ? "binding.addAnother" : "binding.addInput");
    }

    private void RefreshClickSection()
    {
        if (_profile is null || ClickControl is not GamepadControl click) return;
        var binding = _profile.GetButton(click);
        ClickChips.Items.Clear();
        foreach (var id in binding.Inputs)
            ClickChips.Items.Add(BuildChip(id, new CaptureTarget(TargetKind.ButtonInputs, click, default)));
        bool any = binding.Inputs.Count > 0;
        ClickChips.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        ClickNoInputsText.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        AddClickInputButton.Content = Loc.Instance.Get(any ? "binding.addAnother" : "binding.addInput");

        bool toggle = binding.Mode == ButtonMode.Toggle;
        ApplyModeStyle(ClickHoldButton, !toggle);
        ApplyModeStyle(ClickToggleButton, toggle);
    }

    private void FillDirectionChips(WrapPanel panel, List<InputId> inputs, GamepadControl control, StickDirection direction)
    {
        panel.Children.Clear();
        if (inputs.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "—",
                Foreground = MutedBrush,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            });
            return;
        }
        foreach (var id in inputs)
            panel.Children.Add(BuildChip(id, new CaptureTarget(TargetKind.Direction, control, direction)));
    }

    private Border BuildChip(InputId id, CaptureTarget? target = null)
    {
        var text = new TextBlock
        {
            Text = Loc.Instance.InputName(id),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = ChipText,
            VerticalAlignment = VerticalAlignment.Center
        };
        var remove = new Button
        {
            Style = (Style)FindResource("Btn.Icon"),
            Width = 22,
            Height = 22,
            FontSize = 8,
            Content = "\uE711",
            Tag = new ChipRef(id, target),
            Focusable = false,
            ToolTip = Loc.Instance.Get("binding.removeInputTooltip"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0)
        };
        remove.Click += OnRemoveInputClick;

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(text);
        row.Children.Add(remove);

        return new Border
        {
            Background = ChipBackground,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 4, 3, 4),
            Margin = new Thickness(0, 0, 6, 6),
            Child = row
        };
    }

    private void RefreshBindingUi()
    {
        RefreshChips();
        if (GamepadControls.IsStick(_control ?? default)) RefreshClickSection();
    }

    private List<InputId>? GetTargetList(CaptureTarget target)
    {
        if (_profile is null) return null;
        return target.Kind switch
        {
            TargetKind.ButtonInputs => _profile.GetButton(target.Control).Inputs,
            TargetKind.TriggerInputs => _profile.GetTrigger(target.Control).Inputs,
            TargetKind.Direction => _profile.GetStick(target.Control).GetDirection(target.Direction),
            TargetKind.MouseDirection => _profile.GetStick(target.Control).GetDirection(target.Direction),
            _ => null
        };
    }

    private void RemoveInputFromCurrentControl(InputId id)
    {
        if (_profile is null || _control is null) return;
        var c = _control.Value;
        bool removed = false;

        if (GamepadControls.IsDigitalButton(c)) removed = _profile.GetButton(c).Inputs.Remove(id);
        else if (GamepadControls.IsTrigger(c)) removed = _profile.GetTrigger(c).Inputs.Remove(id);
        else if (GamepadControls.IsStick(c))
        {
            var stick = _profile.GetStick(c);
            removed = stick.Up.Remove(id) | stick.Down.Remove(id) | stick.Left.Remove(id) | stick.Right.Remove(id);
        }

        if (!removed) return;
        RaiseProfileChanged();
        RefreshChips();
    }

    private void RemoveTargetInput(CaptureTarget target, InputId id)
    {
        var list = GetTargetList(target);
        if (list is null || !list.Remove(id)) return;
        RaiseProfileChanged();
        RefreshBindingUi();
    }

    // ------------------------------------------------------------------ Behavior (hold / toggle)

    private void RefreshModeButtons()
    {
        if (_profile is null || _control is null || !GamepadControls.IsDigitalButton(_control.Value)) return;
        bool toggle = _profile.GetButton(_control.Value).Mode == ButtonMode.Toggle;
        ApplyModeStyle(HoldButton, !toggle);
        ApplyModeStyle(ToggleButton, toggle);
    }

    private void ApplyModeStyle(Button button, bool selected)
    {
        button.Background = (Brush)FindResource(selected ? "Brush.AccentSoft" : "Brush.Input");
        button.BorderBrush = (Brush)FindResource(selected ? "Brush.Accent" : "Brush.Border");
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || _control is null || !GamepadControls.IsDigitalButton(_control.Value)) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;
        var mode = tag == "Toggle" ? ButtonMode.Toggle : ButtonMode.Hold;
        var binding = _profile.GetButton(_control.Value);
        if (binding.Mode == mode) return;
        binding.Mode = mode;
        RefreshModeButtons();
        RaiseProfileChanged();
    }

    // ------------------------------------------------------------------ Mouse movement on sticks

    private void RefreshMouseSection()
    {
        if (_profile is null || _control is null || !GamepadControls.IsStick(_control.Value)) return;
        bool bound = _profile.GetStick(_control.Value).MouseMove;
        MouseStateText.Text = Loc.Instance.Get(bound ? "binding.mouseBound" : "binding.notAssigned");
        MouseStateText.Foreground = (Brush)FindResource(bound ? "Brush.Text" : "Brush.TextMuted");
        MouseStateIcon.Foreground = bound ? SuccessBrush : MutedBrush;
        MouseActionButton.Content = Loc.Instance.Get(bound ? "binding.removeMouseTooltip" : "binding.bindMouse");
        MouseActionButton.Style = (Style)FindResource(bound ? "Btn.Danger" : "Btn.Secondary");
    }

    private void OnMouseActionClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || _control is null || !GamepadControls.IsStick(_control.Value)) return;
        var stick = _profile.GetStick(_control.Value);
        if (stick.MouseMove)
        {
            stick.MouseMove = false;
            if (_capture != CaptureKind.None) EndCaptureInternal();
            RaiseProfileChanged();
            RefreshMouseSection();
            return;
        }
        StartMouseCapture(_control.Value);
    }

    private void StartMouseCapture(GamepadControl control)
    {
        if (_profile is null) return;
        _target = new CaptureTarget(TargetKind.StickMouse, control, default);
        BeginMouseMoveCapture();
    }

    private void StartMouseDirectionCapture(GamepadControl control, StickDirection direction)
    {
        if (_profile is null || !GamepadControls.IsStick(control)) return;
        _target = new CaptureTarget(TargetKind.MouseDirection, control, direction);
        BeginMouseMoveCapture();
    }

    private void BeginMouseMoveCapture()
    {
        _mouseDistance = 0;
        Array.Clear(_mouseDirDistance, 0, _mouseDirDistance.Length);
        _warning = CaptureWarning.None;
        _capture = CaptureKind.MovingMouse;
        if (Engine is not null) Engine.CaptureActive = true;
        _mouseWatch.Restart();
        _mouseTimer.Start();
        UpdateCaptureCard();
    }

    private void OnMouseTimerTick(object? sender, EventArgs e)
    {
        if (_capture != CaptureKind.MovingMouse)
        {
            StopMouseTimer();
            return;
        }
        if (_mouseWatch.Elapsed.TotalSeconds >= MouseMoveTimeout)
        {
            StopMouseTimer();
            _capture = CaptureKind.MouseFailed;
            UpdateCaptureCard();
            return;
        }
        UpdateCaptureCard();
    }

    private void StopMouseTimer()
    {
        _mouseTimer.Stop();
        _mouseWatch.Stop();
    }

    // ------------------------------------------------------------------ Capture state machine

    private void StartListening(CaptureTarget target)
    {
        if (_profile is null || _control is null) return;
        _target = target;
        _warning = CaptureWarning.None;
        _capture = CaptureKind.Listening;
        if (Engine is not null) Engine.CaptureActive = true;
        UpdateCaptureCard();
    }

    /// <summary>Called by the main window for every key / mouse button down seen by the global hook.</summary>
    public void HandleInputDown(InputId id)
    {
        if (_capture == CaptureKind.None || _profile is null || _control is null) return;

        // Esc always aborts while actively listening / measuring movement.
        if (_capture is CaptureKind.Listening or CaptureKind.MovingMouse)
        {
            if (id == EscKey)
            {
                EndCaptureInternal();
                return;
            }
        }

        if (_capture != CaptureKind.Listening) return;
        if (!id.IsPressable) return;

        // Only the capture card's own action buttons (Cancel / Try again / Done) stay clickable while
        // listening; every other mouse click — including clicks on the pad or panel — is a binding.
        if (!id.IsKey && IsPointerOverCaptureButtons()) return;

        // Esc is reserved for cancelling capture.
        if (id == EscKey)
        {
            EndCaptureInternal();
            return;
        }

        var list = GetTargetList(_target);
        if (list is null) return;

        _boundInput = id;
        _warning = CaptureWarning.None;
        if (list.Contains(id))
        {
            _warning = CaptureWarning.AlreadyHere;
        }
        else
        {
            // Assigning the same input to several controls is allowed; show a warning instead of blocking.
            list.Add(id);
            if (FindOtherAssignments(id, list).Count > 0) _warning = CaptureWarning.AssignedElsewhere;
            RaiseProfileChanged();
            RefreshBindingUi();
        }

        _capture = CaptureKind.Success;
        UpdateCaptureCard();
    }

    /// <summary>Called by the main window for raw relative mouse movement.</summary>
    public void HandleMouseMoved(int dx, int dy)
    {
        if (_capture != CaptureKind.MovingMouse) return;

        _mouseDistance += Math.Sqrt((double)dx * dx + (double)dy * dy);
        // Track how far the mouse travelled in each screen direction (raw input: +X right, +Y down).
        if (dx > 0) _mouseDirDistance[(int)StickDirection.Right] += dx;
        else if (dx < 0) _mouseDirDistance[(int)StickDirection.Left] += -dx;
        if (dy > 0) _mouseDirDistance[(int)StickDirection.Down] += dy;
        else if (dy < 0) _mouseDirDistance[(int)StickDirection.Up] += -dy;

        if (_mouseDistance < MouseMoveThreshold) return;
        if (_profile is null) return;

        StopMouseTimer();
        if (_target.Kind == TargetKind.MouseDirection) CompleteMouseDirectionBind();
        else CompleteAnalogMouseBind();
        UpdateCaptureCard();
    }

    private void CompleteAnalogMouseBind()
    {
        if (_profile is null) return;
        var stick = _profile.GetStick(_target.Control);
        stick.MouseMove = true;

        var other = _target.Control == GamepadControl.LeftStick ? _profile.RightStick : _profile.LeftStick;
        _warning = other.MouseMove ? CaptureWarning.MouseAlsoOtherStick : CaptureWarning.None;
        _capture = CaptureKind.MouseSuccess;
        RaiseProfileChanged();
        RefreshMouseSection();
    }

    private void CompleteMouseDirectionBind()
    {
        if (_profile is null) return;

        // Bind the dominant direction of the captured mouse movement.
        int best = 0;
        for (int i = 1; i < _mouseDirDistance.Length; i++)
            if (_mouseDirDistance[i] > _mouseDirDistance[best]) best = i;

        var inputId = InputId.FromMouseMoveDirection((StickDirection)best);
        // The movement direction decides which stick direction row receives the binding.
        _target = new CaptureTarget(TargetKind.MouseDirection, _target.Control, (StickDirection)best);
        _boundInput = inputId;
        _warning = CaptureWarning.None;

        var list = GetTargetList(_target);
        if (list is not null)
        {
            if (list.Contains(inputId))
            {
                _warning = CaptureWarning.AlreadyHere;
            }
            else
            {
                list.Add(inputId);
                if (FindOtherAssignments(inputId, list).Count > 0) _warning = CaptureWarning.AssignedElsewhere;
                RaiseProfileChanged();
                RefreshBindingUi();
            }
        }

        _capture = CaptureKind.Success;
    }

    /// <summary>
    /// Names of other controls that already use <paramref name="id"/> (the target list itself is skipped).
    /// Used for the non-blocking "already assigned" warning.
    /// </summary>
    private List<string> FindOtherAssignments(InputId id, List<InputId> targetList)
    {
        var names = new List<string>();
        if (_profile is null) return names;
        var loc = Loc.Instance;

        foreach (var c in GamepadControls.DigitalButtons)
        {
            var list = _profile.GetButton(c).Inputs;
            if (ReferenceEquals(list, targetList)) continue;
            if (list.Contains(id)) names.Add(loc.ControlName(c));
        }
        foreach (var trigger in new[] { GamepadControl.LeftTrigger, GamepadControl.RightTrigger })
        {
            var list = _profile.GetTrigger(trigger).Inputs;
            if (ReferenceEquals(list, targetList)) continue;
            if (list.Contains(id)) names.Add(loc.ControlName(trigger));
        }
        foreach (var stickControl in new[] { GamepadControl.LeftStick, GamepadControl.RightStick })
        {
            var stick = _profile.GetStick(stickControl);
            foreach (var dir in GamepadControls.Directions)
            {
                var list = stick.GetDirection(dir);
                if (ReferenceEquals(list, targetList)) continue;
                if (list.Contains(id))
                    names.Add(loc.ControlName(stickControl) + " (" + loc.DirectionName(dir) + ")");
            }
        }
        return names;
    }

    private void OnAddInputClick(object sender, RoutedEventArgs e)
    {
        if (_control is null || _profile is null) return;
        var c = _control.Value;
        if (GamepadControls.IsDigitalButton(c)) StartListening(new CaptureTarget(TargetKind.ButtonInputs, c, default));
        else if (GamepadControls.IsTrigger(c)) StartListening(new CaptureTarget(TargetKind.TriggerInputs, c, default));
    }

    private void OnAddClickInputClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || ClickControl is not GamepadControl click) return;
        StartListening(new CaptureTarget(TargetKind.ButtonInputs, click, default));
    }

    private void OnClickModeClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || ClickControl is not GamepadControl click) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;
        var mode = tag == "Toggle" ? ButtonMode.Toggle : ButtonMode.Hold;
        var binding = _profile.GetButton(click);
        if (binding.Mode == mode) return;
        binding.Mode = mode;
        RefreshClickSection();
        RaiseProfileChanged();
    }

    private void OnAddDirectionClick(object sender, RoutedEventArgs e)
    {
        if (_control is null || _profile is null) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || !Enum.TryParse<StickDirection>(tag, out var dir)) return;
        if (!GamepadControls.IsStick(_control.Value)) return;
        StartListening(new CaptureTarget(TargetKind.Direction, _control.Value, dir));
    }

    private void OnAddDirectionMouseClick(object sender, RoutedEventArgs e)
    {
        if (_control is null || _profile is null) return;
        if (sender is not FrameworkElement fe || fe.Tag is not string tag || !Enum.TryParse<StickDirection>(tag, out var dir)) return;
        if (!GamepadControls.IsStick(_control.Value)) return;
        StartMouseDirectionCapture(_control.Value, dir);
    }

    private void OnRemoveInputClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not ChipRef chip) return;
        if (chip.Target is CaptureTarget target) RemoveTargetInput(target, chip.Id);
        else RemoveInputFromCurrentControl(chip.Id);
    }

    private void OnTryAgainClick(object sender, RoutedEventArgs e)
    {
        if (_target.Kind == TargetKind.StickMouse) StartMouseCapture(_target.Control);
        else if (_target.Kind == TargetKind.MouseDirection) StartMouseDirectionCapture(_target.Control, _target.Direction);
        else StartListening(_target);
    }

    private void OnCancelCaptureClick(object sender, RoutedEventArgs e) => EndCaptureInternal();
    private void OnDoneCaptureClick(object sender, RoutedEventArgs e) => EndCaptureInternal();

    private void EndCaptureInternal()
    {
        StopMouseTimer();
        _capture = CaptureKind.None;
        _warning = CaptureWarning.None;
        if (Engine is not null) Engine.CaptureActive = false;
        UpdateCaptureCard();
    }

    private void UpdateCaptureCard()
    {
        if (_capture == CaptureKind.None)
        {
            CaptureCard.Visibility = Visibility.Collapsed;
            return;
        }

        CaptureCard.Visibility = Visibility.Visible;
        CaptureProgress.Visibility = Visibility.Collapsed;
        CaptureSecondaryButton.Visibility = Visibility.Collapsed;
        CaptureDoneButton.Visibility = Visibility.Collapsed;
        CaptureCancelButton.Visibility = Visibility.Collapsed;
        CaptureSub.Foreground = MutedBrush;
        CaptureSub.Visibility = Visibility.Visible;

        var loc = Loc.Instance;
        switch (_capture)
        {
            case CaptureKind.Listening:
                CaptureIcon.Text = "\uE765";
                CaptureTitle.Text = loc.Get("binding.pressKey");
                CaptureSub.Text = loc.Get("binding.pressKeySub");
                CaptureCancelButton.Visibility = Visibility.Visible;
                break;

            case CaptureKind.MovingMouse:
            {
                double pct = Math.Min(100.0, _mouseDistance / MouseMoveThreshold * 100.0);
                bool directional = _target.Kind == TargetKind.MouseDirection;
                CaptureIcon.Text = "\uE962";
                CaptureTitle.Text = loc.Get(directional ? "binding.moveMouseDir" : "binding.moveMouse");
                CaptureSub.Text = loc.Format(directional ? "binding.moveMouseDirSub" : "binding.moveMouseSub", (int)pct);
                CaptureProgress.Visibility = Visibility.Visible;
                CaptureProgress.Value = pct;
                CaptureCancelButton.Visibility = Visibility.Visible;
                break;
            }

            case CaptureKind.MouseFailed:
                CaptureIcon.Text = "\uE7BA";
                CaptureTitle.Text = loc.Get("binding.mouseFailed");
                CaptureSub.Text = loc.Get("binding.mouseFailedSub");
                CaptureSecondaryButton.Visibility = Visibility.Visible;
                CaptureCancelButton.Visibility = Visibility.Visible;
                break;

            case CaptureKind.Success:
                CaptureIcon.Text = "\uE73E";
                CaptureTitle.Text = loc.Format("binding.boundTo", loc.InputName(_boundInput));
                ShowCaptureWarning();
                CaptureSecondaryButton.Visibility = Visibility.Visible;
                CaptureDoneButton.Visibility = Visibility.Visible;
                break;

            case CaptureKind.MouseSuccess:
                CaptureIcon.Text = "\uE73E";
                CaptureTitle.Text = loc.Get("binding.mouseSuccess");
                if (_warning == CaptureWarning.MouseAlsoOtherStick)
                {
                    CaptureSub.Text = loc.Get("binding.mouseAlsoOtherStick");
                    CaptureSub.Foreground = WarningBrush;
                    CaptureSub.Visibility = Visibility.Visible;
                }
                else
                {
                    CaptureSub.Visibility = Visibility.Collapsed;
                }
                CaptureSecondaryButton.Visibility = Visibility.Visible;
                CaptureDoneButton.Visibility = Visibility.Visible;
                break;
        }
    }

    private void ShowCaptureWarning()
    {
        var loc = Loc.Instance;
        string? warning = _warning switch
        {
            CaptureWarning.AlreadyHere => loc.Get("binding.alreadyHere"),
            CaptureWarning.AssignedElsewhere => loc.Format("binding.assignedElsewhere",
                string.Join(", ", FindOtherAssignments(_boundInput, GetTargetList(_target) ?? new List<InputId>()))),
            _ => null
        };
        if (string.IsNullOrEmpty(warning))
        {
            CaptureSub.Visibility = Visibility.Collapsed;
            return;
        }
        CaptureSub.Text = warning;
        CaptureSub.Foreground = WarningBrush;
        CaptureSub.Visibility = Visibility.Visible;
    }

    /// <summary>True while the mouse pointer is over an action button of the capture card (Cancel / Try again / Done).</summary>
    private bool IsPointerOverCaptureButtons()
    {
        var d = Mouse.DirectlyOver as DependencyObject;
        bool overButton = false;
        while (d is not null)
        {
            if (d is ButtonBase) overButton = true;
            if (ReferenceEquals(d, CaptureCard)) return overButton;
            d = d is Visual or Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    // ------------------------------------------------------------------ Axis sliders

    private void OnDeadzoneChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var axis = CurrentAxis;
        if (axis is null || _control is null) return;
        double max = GamepadControls.IsTrigger(_control.Value) ? AxisLimits.DeadzoneMaxTrigger : AxisLimits.DeadzoneMaxStick;
        axis.Deadzone = Math.Clamp(Math.Round(e.NewValue, 3), 0.0, max);
        UpdateAxisTexts(axis);
        RaiseProfileChanged();
    }

    private void OnOuterDeadzoneChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var axis = CurrentAxis;
        if (axis is null) return;
        axis.OuterDeadzone = AxisLimits.ClampOuterDeadzone(Math.Round(e.NewValue, 3));
        UpdateAxisTexts(axis);
        RaiseProfileChanged();
    }

    private void OnSensitivityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var axis = CurrentAxis;
        if (axis is null) return;
        axis.Sensitivity = AxisLimits.ClampSensitivity(Math.Round(e.NewValue, 2));
        UpdateAxisTexts(axis);
        RaiseProfileChanged();
    }

    private void OnSmoothingChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var axis = CurrentAxis;
        if (axis is null) return;
        axis.Smoothing = AxisLimits.ClampSmoothing(Math.Round(e.NewValue, 2));
        UpdateAxisTexts(axis);
        RaiseProfileChanged();
    }

    private void OnResetTuningClick(object sender, RoutedEventArgs e)
    {
        if (_profile is null || _control is null) return;
        var c = _control.Value;
        if (GamepadControls.IsStick(c)) _profile.GetStick(c).Axis = AxisDefaults.Stick();
        else if (GamepadControls.IsTrigger(c)) _profile.GetTrigger(c).Axis = AxisDefaults.Trigger();
        else return;
        LoadAxes();
        RaiseProfileChanged();
    }

    // ------------------------------------------------------------------ Misc events

    private void OnCloseClick(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    private void OnLanguageChanged()
    {
        if (_profile is not null && _control is not null)
        {
            LoadControlUi();
            UpdateCaptureCard();
        }
    }

    private void RaiseProfileChanged() => ProfileChanged?.Invoke(this, EventArgs.Empty);
}
