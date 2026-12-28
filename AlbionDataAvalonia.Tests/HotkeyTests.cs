using AlbionDataAvalonia.Hotkeys;
using AlbionDataAvalonia.Settings;
using Avalonia.Input;
using System.Text.Json;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public sealed class HotkeyTests
{
    // The system takes a hotkey away from every program, so a wrong rule here would stop a key from typing.
    [Theory]
    [InlineData(KeyModifiers.None, Key.F9, PhysicalKey.F9, true)]
    [InlineData(KeyModifiers.Control | KeyModifiers.Shift, Key.E, PhysicalKey.E, true)]
    [InlineData(KeyModifiers.Control, Key.NumPad5, PhysicalKey.NumPad5, true)]
    [InlineData(KeyModifiers.None, Key.E, PhysicalKey.E, false)]
    [InlineData(KeyModifiers.Shift, Key.E, PhysicalKey.E, false)]
    [InlineData(KeyModifiers.Control, Key.LeftCtrl, PhysicalKey.ControlLeft, false)]
    [InlineData(KeyModifiers.Alt, Key.F4, PhysicalKey.F4, false)]
    public void OnlyKeysThatDoNotTypeWorkWithoutCtrlOrAlt(KeyModifiers modifiers, Key key, PhysicalKey physicalKey, bool allowed) =>
        Assert.Equal(allowed, Hotkey.From(modifiers, key, physicalKey) is not null);

    [Fact]
    public void TheHotkeyIsSaved()
    {
        var settings = new UserSettings { EndSessionHotkey = Hotkey.From(KeyModifiers.Control | KeyModifiers.Shift, Key.F9, PhysicalKey.F9) };
        var loaded = new UserSettings();
        loaded.UpdateFrom(JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(settings))!);

        Assert.NotNull(loaded.EndSessionHotkey);
        Assert.Equal(settings.EndSessionHotkey, loaded.EndSessionHotkey);
    }
}
