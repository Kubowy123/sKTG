using sKTG.Core.Storage;
using Xunit;

namespace sKTG.Tests;

public class AppSettingsTests
{
    [Fact]
    public void Defaults_UseCtrlAltGAndSuppression()
    {
        var settings = new AppSettings();
        settings.Normalize();
        Assert.Equal(AppSettings.ModifierControl | AppSettings.ModifierAlt, settings.HotkeyModifiers);
        Assert.Equal(0x47, settings.HotkeyKey);
        Assert.True(settings.SuppressGameBar);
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
