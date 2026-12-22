using sKTG.Core.Inputs;
using sKTG.Core.Storage;
using Xunit;

namespace sKTG.Tests;

public class AppSettingsTests
{
    [Fact]
    public void LoadSettings_MigratesLegacyAutomaticUpdatesOff()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sktg-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(dir);
            File.WriteAllText(store.SettingsPath,
                """{ "schemaVersion": 1, "language": "pl", "autoUpdateCheck": true }""");
            var legacy = store.LoadSettings();
            Assert.Equal(AppSettings.CurrentSchemaVersion, legacy.SchemaVersion);
            Assert.False(legacy.AutoUpdateCheck);

            File.WriteAllText(store.SettingsPath,
                """{ "schemaVersion": 2, "language": "pl", "autoUpdateCheck": true }""");
            var current = store.LoadSettings();
            Assert.True(current.AutoUpdateCheck);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignored */ }
        }
    }

    [Fact]
    public void Defaults_UseCtrlAltGAndSuppression()
    {
        var settings = new AppSettings();
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl | AppSettings.ModifierAlt, settings.HotkeyModifiers);
        Assert.Equal(0x47, settings.HotkeyKey);
        Assert.Equal(AppSettings.ModifierControl | AppSettings.ModifierAlt, settings.EmergencyHotkeyModifiers);
        Assert.Equal(0x51, settings.EmergencyHotkeyKey);
        Assert.True(settings.SuppressGameBar);
    }

    [Fact]
    public void Normalize_KeepsCustomEmergencyHotkey()
    {
        var settings = new AppSettings
        {
            EmergencyHotkeyModifiers = AppSettings.ModifierControl | AppSettings.ModifierShift,
            EmergencyHotkeyKey = 0x45 // E
        };
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl | AppSettings.ModifierShift, settings.EmergencyHotkeyModifiers);
        Assert.Equal(0x45, settings.EmergencyHotkeyKey);
    }

    [Theory]
    [InlineData(0, 0x51)]
    [InlineData(AppSettings.ModifierControl, 0)]
    [InlineData(AppSettings.ModifierControl, 0x11)]
    [InlineData(AppSettings.ModifierControl, 0xA5)]
    [InlineData(AppSettings.ModifierAlt, 0x100)]
    public void Normalize_RepairsInvalidEmergencyHotkey(int modifiers, int key)
    {
        var settings = new AppSettings { EmergencyHotkeyModifiers = modifiers, EmergencyHotkeyKey = key };
        settings.Normalize();
        Assert.Equal(AppSettings.DefaultEmergencyModifiers, settings.EmergencyHotkeyModifiers);
        Assert.Equal(AppSettings.DefaultEmergencyKey, settings.EmergencyHotkeyKey);
    }

    [Fact]
    public void Normalize_KeepsEmergencyDistinctFromToggleHotkey()
    {
        var settings = new AppSettings
        {
            HotkeyModifiers = AppSettings.ModifierControl | AppSettings.ModifierAlt,
            HotkeyKey = 0x51, // Q collides with the default emergency shortcut
        };
        settings.Normalize();
        Assert.Equal(0x51, settings.HotkeyKey);
        Assert.False(settings.HotkeyModifiers == settings.EmergencyHotkeyModifiers &&
                     settings.HotkeyKey == settings.EmergencyHotkeyKey);
        Assert.Equal(AppSettings.DefaultHotkeyModifiers, settings.EmergencyHotkeyModifiers);
        Assert.Equal(AppSettings.DefaultHotkeyKey, settings.EmergencyHotkeyKey);
    }

    [Fact]
    public void Normalize_DoesNotLetEmergencyShadowToggleHotkey()
    {
        var settings = new AppSettings
        {
            EmergencyHotkeyModifiers = AppSettings.DefaultHotkeyModifiers,
            EmergencyHotkeyKey = AppSettings.DefaultHotkeyKey,
        };
        settings.Normalize();
        Assert.Equal(AppSettings.DefaultEmergencyModifiers, settings.EmergencyHotkeyModifiers);
        Assert.Equal(AppSettings.DefaultEmergencyKey, settings.EmergencyHotkeyKey);
    }

    [Fact]
    public void Normalize_SeparatesCustomCollidingShortcuts()
    {
        var modifiers = AppSettings.ModifierControl | AppSettings.ModifierShift;
        var settings = new AppSettings
        {
            HotkeyModifiers = modifiers,
            HotkeyKey = 0x48, // H
            EmergencyHotkeyModifiers = modifiers,
            EmergencyHotkeyKey = 0x48,
        };
        settings.Normalize();
        Assert.Equal(0x48, settings.HotkeyKey);
        Assert.Equal(modifiers, settings.HotkeyModifiers);
        Assert.False(settings.HotkeyModifiers == settings.EmergencyHotkeyModifiers &&
                     settings.HotkeyKey == settings.EmergencyHotkeyKey);
        Assert.Equal(AppSettings.DefaultEmergencyModifiers, settings.EmergencyHotkeyModifiers);
        Assert.Equal(AppSettings.DefaultEmergencyKey, settings.EmergencyHotkeyKey);
    }

    [Fact]
    public void Normalize_StripsUnknownEmergencyModifierBits()
    {
        var settings = new AppSettings
        {
            EmergencyHotkeyModifiers = AppSettings.ModifierControl | 0x4000 | 0x2000,
            EmergencyHotkeyKey = 0x45
        };
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl, settings.EmergencyHotkeyModifiers);
        Assert.Equal(0x45, settings.EmergencyHotkeyKey);
    }

    [Fact]
    public void Normalize_KeepsCustomHotkey()
    {
        var settings = new AppSettings
        {
            HotkeyModifiers = AppSettings.ModifierControl | AppSettings.ModifierShift,
            HotkeyKey = 0x48 // H
        };
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl | AppSettings.ModifierShift, settings.HotkeyModifiers);
        Assert.Equal(0x48, settings.HotkeyKey);
    }

    [Theory]
    [InlineData(0, 0x47)]          // no modifiers
    [InlineData(AppSettings.ModifierControl, 0)]        // invalid virtual key
    [InlineData(AppSettings.ModifierControl, 0x11)]     // modifier used as the main key
    [InlineData(AppSettings.ModifierControl, 0xA5)]     // right Alt as the main key
    [InlineData(AppSettings.ModifierAlt, 0x100)]        // out of range
    public void Normalize_RepairsInvalidHotkeys(int modifiers, int key)
    {
        var settings = new AppSettings { HotkeyModifiers = modifiers, HotkeyKey = key };
        settings.Normalize();
        Assert.Equal(AppSettings.DefaultHotkeyModifiers, settings.HotkeyModifiers);
        Assert.Equal(AppSettings.DefaultHotkeyKey, settings.HotkeyKey);
    }

    [Fact]
    public void Normalize_StripsUnknownModifierBits()
    {
        var settings = new AppSettings
        {
            HotkeyModifiers = AppSettings.ModifierControl | 0x4000 | 0x2000,
            HotkeyKey = 0x41
        };
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl, settings.HotkeyModifiers);
    }

    [Fact]
    public void Normalize_KeepsValidUniqueInputLockExceptions()
    {
        var settings = new AppSettings
        {
            InputLockExceptions = new List<InputId>
            {
                InputId.FromKey(0x1B),
                InputId.FromMouseButton(MouseButton.Left),
                InputId.FromKey(0x1B),                          // duplicate
                InputId.FromMouseButton(MouseButton.Right),
                InputId.FromWheel(WheelDirection.Up),
                InputId.FromWheel(WheelDirection.Left),
                InputId.MouseMove,                              // not a button
                InputId.FromKey(0),                             // invalid key code
                InputId.FromKey(0x300),                         // out of range
                InputId.FromMouseButton((MouseButton)99),       // invalid mouse button
                InputId.FromWheel((WheelDirection)99),          // invalid wheel direction
            }
        };
        settings.Normalize();

        Assert.Equal(new[]
        {
            InputId.FromKey(0x1B),
            InputId.FromMouseButton(MouseButton.Left),
            InputId.FromMouseButton(MouseButton.Right),
            InputId.FromWheel(WheelDirection.Up),
            InputId.FromWheel(WheelDirection.Left),
        }, settings.InputLockExceptions);
    }

    [Fact]
    public void SaveAndLoadSettings_RoundTripsInputLockExceptions()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sktg-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProfileStore(dir);
            var settings = new AppSettings
            {
                Language = "pl",
                InputLockExceptions = new List<InputId>
                {
                    InputId.FromKey(0x1B),
                    InputId.FromKey(0x0D),
                    InputId.FromMouseButton(MouseButton.Middle),
                    InputId.FromMouseButton(MouseButton.X1),
                    InputId.FromWheel(WheelDirection.Down),
                }
            };
            store.SaveSettings(settings);

            var loaded = store.LoadSettings();
            Assert.Equal(settings.InputLockExceptions, loaded.InputLockExceptions);

            File.WriteAllText(store.SettingsPath, """{ "schemaVersion": 2, "language": "pl", "inputLockExceptions": null }""");
            Assert.Empty(store.LoadSettings().InputLockExceptions);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignored */ }
        }
    }

    [Theory]
    [InlineData("EN", "en")]
    [InlineData("pl", "pl")]
    [InlineData("system", "system")]
    [InlineData("nonsense", "system")]
    [InlineData(null, "system")]
    public void Normalize_ValidatesLanguage(string? language, string expected)
    {
        var settings = new AppSettings { Language = language! };
        settings.Normalize();
        Assert.Equal(expected, settings.Language);
    }
}
