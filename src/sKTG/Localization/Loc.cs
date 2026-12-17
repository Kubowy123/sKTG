using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using sKTG.Core.Inputs;
using sKTG.Core.Storage;

namespace sKTG.Localization;

/// <summary>
/// Runtime localization with English, Polish and "system" (experimental) language modes.
/// Bind XAML text with: {Binding [some.key], Source={x:Static loc:Loc.Instance}}
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    private Dictionary<string, string> _en = new();
    private Dictionary<string, string> _pl = new();
    private Dictionary<string, string> _current = new();

    private Loc()
    {
        LoadDictionaries();
        _current = _en;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    /// <summary>The selected mode: "system", "en" or "pl".</summary>
    public string Setting { get; private set; } = "system";

    /// <summary>The resolved language: "en" or "pl".</summary>
    public string ResolvedLanguage { get; private set; } = "en";

    private static readonly CultureInfo PlCulture = new("pl-PL");
    private static readonly CultureInfo EnCulture = new("en-US");

    public CultureInfo Culture => ResolvedLanguage == "pl" ? PlCulture : EnCulture;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (_current.TryGetValue(key, out var value)) return value;
        if (_en.TryGetValue(key, out value)) return value;
        return key;
    }

    public string Format(string key, params object?[] args) => string.Format(Culture, Get(key), args);

    public string InputName(InputId id)
    {
        var key = InputCatalog.GetLocKey(id);
        if (key is not null && _current.TryGetValue(key, out var value)) return value;
        return InputCatalog.GetName(id);
    }

    public string ControlName(GamepadControl control) => Get(GamepadControls.LocKey(control));
    public string DirectionName(StickDirection direction) => Get(GamepadControls.DirectionLocKey(direction));

    public void SetLanguage(string? setting, bool raiseEvents = true)
    {
        setting = (setting ?? "system").Trim().ToLowerInvariant();
        if (!AppSettings.ValidLanguages.Contains(setting)) setting = "system";

        Setting = setting;
        ResolvedLanguage = setting switch
        {
            "pl" => "pl",
            "en" => "en",
            _ => string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "pl", StringComparison.OrdinalIgnoreCase) ? "pl" : "en"
        };
        _current = ResolvedLanguage == "pl" ? _pl : _en;

        if (raiseEvents)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ResolvedLanguage)));
            LanguageChanged?.Invoke();
        }
    }

    public static string ResolveSystemLanguageName() =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "pl", StringComparison.OrdinalIgnoreCase) ? "Polski" : "English";

    private void LoadDictionaries()
    {
        _en = LoadEmbedded("sKTG.Localization.en.json");
        _pl = LoadEmbedded("sKTG.Localization.pl.json");
    }

    private static Dictionary<string, string> LoadEmbedded(string resourceName)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) return new Dictionary<string, string>();
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
        }
        catch
        {
            return new Dictionary<string, string>();
        }
    }
}
