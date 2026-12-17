using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using sKTG.Core.Inputs;
using sKTG.Core.Models;
using sKTG.Localization;

namespace sKTG.Views;

public partial class ProfilesPage : UserControl
{
    public event Action? NewRequested;
    public event Action<Profile>? ProfileSelectedForDetails;
    public event Action<Profile>? UseRequested;
    public event Action<Profile>? DuplicateRequested;
    public event Action<Profile>? ResetRequested;
    public event Action<Profile>? DeleteRequested;
    public event Action<Profile, string>? RenameRequested;

    private readonly List<Profile> _profiles = new();
    private Profile? _active;
    private Profile? _selected;
    private string? _nameStatusKey;
    private bool _nameStatusSuccess;

    private static readonly Brush CardBrush = new SolidColorBrush(Color.FromRgb(0x16, 0x1A, 0x24));
    private static readonly Brush CardHoverBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x20, 0x2E));
    private static readonly Brush CardSelectedBrush = new SolidColorBrush(Color.FromRgb(0x1C, 0x21, 0x30));
    private static readonly Brush BorderBrushDim = new SolidColorBrush(Color.FromRgb(0x25, 0x2C, 0x3C));
    private static readonly Brush AccentBrush = new SolidColorBrush(Color.FromRgb(0x7C, 0x6C, 0xFF));
    private static readonly Brush TextBrush = new SolidColorBrush(Color.FromRgb(0xF2, 0xF4, 0xFA));
    private static readonly Brush MutedBrush = new SolidColorBrush(Color.FromRgb(0x99, 0xA3, 0xB8));
    private static readonly Brush AccentHiBrush = new SolidColorBrush(Color.FromRgb(0x97, 0x8B, 0xFF));
    private static readonly Brush AccentSoftBrush = new SolidColorBrush(Color.FromArgb(0x26, 0x7C, 0x6C, 0xFF));
    private static readonly Brush MutedOnAccentBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x99, 0xA3, 0xB8));

    public ProfilesPage()
    {
        InitializeComponent();
        Loc.Instance.LanguageChanged += OnLanguageChanged;
        Unloaded += (_, _) => Loc.Instance.LanguageChanged -= OnLanguageChanged;
    }

    public void SetData(IReadOnlyList<Profile> profiles, Profile? active, Profile? selected, string? nameStatusKey = null, bool nameStatusSuccess = false)
    {
        _profiles.Clear();
        _profiles.AddRange(profiles);
        _active = active;
        _selected = selected is not null && _profiles.Contains(selected) ? selected : active ?? _profiles.FirstOrDefault();
        _nameStatusKey = nameStatusKey;
        _nameStatusSuccess = nameStatusSuccess;
        RebuildList();
        LoadDetails();
    }

    public void SetNameStatus(string? key, bool success)
    {
        _nameStatusKey = key;
        _nameStatusSuccess = success;
        UpdateNameStatus();
    }

    private void OnLanguageChanged()
    {
        RebuildList();
        LoadDetails();
    }

    // ------------------------------------------------------------------ List

    private void RebuildList()
    {
        ProfileList.Children.Clear();
        foreach (var profile in _profiles)
            ProfileList.Children.Add(BuildRow(profile));
    }

    private Border BuildRow(Profile profile)
    {
        bool selected = ReferenceEquals(profile, _selected);
        bool active = ReferenceEquals(profile, _active);

        var name = new TextBlock
        {
            Text = profile.Name,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = TextBrush,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var meta = new TextBlock
        {
            Text = Loc.Instance.Format("profiles.inputsStats", profile.CountInputs(), profile.CountBoundControls())
                   + "  ·  "
                   + Loc.Instance.Format("profiles.edited", profile.UpdatedUtc.ToLocalTime().ToString("g", Loc.Instance.Culture)),
            FontSize = 11.5,
            Foreground = MutedBrush,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        textStack.Children.Add(name);
        textStack.Children.Add(meta);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(textStack);

        if (active)
        {
            var badgeText = new TextBlock
            {
                Text = Loc.Instance.Get("profiles.activeBadge"),
                FontSize = 10.5,
                FontWeight = FontWeights.Bold,
                Foreground = AccentHiBrush
            };
            var badge = new Border
            {
                Background = AccentSoftBrush,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 4, 9, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 0, 0),
                Child = badgeText
            };
            Grid.SetColumn(badge, 1);
            grid.Children.Add(badge);
        }

        var row = new Border
        {
            Background = selected ? CardSelectedBrush : CardBrush,
            BorderBrush = selected ? AccentBrush : BorderBrushDim,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(15, 13, 15, 13),
            Margin = new Thickness(0, 0, 0, 10),
            Cursor = Cursors.Hand,
            Child = grid
        };

        row.MouseEnter += (_, _) => { if (!selected) row.Background = CardHoverBrush; };
        row.MouseLeave += (_, _) => { if (!selected) row.Background = CardBrush; };
        row.MouseLeftButtonUp += (_, _) =>
        {
            if (ReferenceEquals(_selected, profile)) return;
            ProfileSelectedForDetails?.Invoke(profile);
        };
        return row;
    }

    // ------------------------------------------------------------------ Details

    private void LoadDetails()
    {
        bool has = _selected is not null;
        NoSelectionHint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        DetailsScroll.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        if (!has || _selected is null) return;

        var p = _selected;
        NameBox.Text = p.Name;
        SummaryBound.Text = Loc.Instance.Format("profiles.boundSummary", p.CountBoundControls(), GamepadControls.All.Length);
        SummaryInputs.Text = Loc.Instance.Format("profiles.inputsStats", p.CountInputs(), p.CountBoundControls());
        SummaryEdited.Text = Loc.Instance.Format("profiles.edited", p.UpdatedUtc.ToLocalTime().ToString("g", Loc.Instance.Culture));

        bool isActive = ReferenceEquals(p, _active);
        UseButton.Content = Loc.Instance.Get(isActive ? "profiles.isActive" : "profiles.use");
        UseButton.IsEnabled = !isActive;
        UseButton.Style = (Style)FindResource(isActive ? "Btn.Secondary" : "Btn.Primary");
        UseButton.Foreground = isActive ? MutedOnAccentBrush : Brushes.White;
        UseButton.Opacity = isActive ? 1.0 : 1.0;

        bool canDelete = _profiles.Count > 1;
        DeleteButton.IsEnabled = canDelete;
        DeleteButton.ToolTip = canDelete ? null : Loc.Instance.Get("profiles.deleteDisabledTooltip");
        ResetButton.IsEnabled = true;

        UpdateNameStatus();
    }

    private void UpdateNameStatus()
    {
        if (_nameStatusKey is null)
        {
            NameStatus.Text = string.Empty;
            return;
        }
        NameStatus.Text = Loc.Instance.Get(_nameStatusKey);
        NameStatus.Foreground = (Brush)FindResource(_nameStatusSuccess ? "Brush.Success" : "Brush.Danger");
    }

    private void SubmitName()
    {
        if (_selected is null) return;
        string name = NameBox.Text.Trim();
        if (name.Length == 0) { SetNameStatus("profiles.nameEmpty", false); return; }
        if (name.Length > 40) { SetNameStatus("profiles.nameTooLong", false); return; }
        if (string.Equals(name, _selected.Name, StringComparison.Ordinal))
        {
            SetNameStatus("profiles.nameSaved", true);
            return;
        }
        if (_profiles.Any(p => !ReferenceEquals(p, _selected) && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            SetNameStatus("profiles.nameDuplicate", false);
            return;
        }
        RenameRequested?.Invoke(_selected, name);
    }

    // ------------------------------------------------------------------ UI events

    private void OnNewClick(object sender, RoutedEventArgs e) => NewRequested?.Invoke();
    private void OnUseClick(object sender, RoutedEventArgs e) { if (_selected is not null) UseRequested?.Invoke(_selected); }
    private void OnDuplicateClick(object sender, RoutedEventArgs e) { if (_selected is not null) DuplicateRequested?.Invoke(_selected); }
    private void OnResetClick(object sender, RoutedEventArgs e) { if (_selected is not null) ResetRequested?.Invoke(_selected); }
    private void OnDeleteClick(object sender, RoutedEventArgs e) { if (_selected is not null) DeleteRequested?.Invoke(_selected); }
    private void OnSaveNameClick(object sender, RoutedEventArgs e) => SubmitName();

    private void OnNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            SubmitName();
            e.Handled = true;
        }
    }
}
