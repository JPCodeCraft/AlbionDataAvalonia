using Avalonia.Input;
using System;
using System.Collections.Generic;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>
/// A key with its modifiers, saved in the settings. Windows knows a key by what it types; macOS and X11 by its place on
/// the keyboard, which <see cref="PhysicalKey"/> keeps.
/// </summary>
public sealed record Hotkey(KeyModifiers Modifiers, Key Key, PhysicalKey PhysicalKey)
{
    /// <summary>
    /// The pressed keys as a hotkey, or null when they can't be one. The system takes a hotkey away from every program,
    /// so a key that types or moves the cursor needs Ctrl or Alt (Cmd or Ctrl on macOS, which can refuse Option alone).
    /// </summary>
    public static Hotkey? From(KeyModifiers modifiers, Key key, PhysicalKey physicalKey)
    {
        var isMac = OperatingSystem.IsMacOS();
        if (HotkeyCodes.Windows(key) == 0) return null;
        if (isMac && HotkeyCodes.Places.GetValueOrDefault(physicalKey).Mac is null) return null;
        if (OperatingSystem.IsLinux() && !HotkeyCodes.Places.ContainsKey(physicalKey)) return null;
        // Windows and Linux desktops keep the Windows key for themselves.
        if (!isMac && modifiers.HasFlag(KeyModifiers.Meta)) return null;
        // Alt+F4 closes windows, and Windows keeps F12 for debuggers.
        if (key == Key.F4 && modifiers == KeyModifiers.Alt || key == Key.F12 && OperatingSystem.IsWindows()) return null;
        var needed = isMac ? KeyModifiers.Meta | KeyModifiers.Control : KeyModifiers.Control | KeyModifiers.Alt;
        var worksAlone = key is >= Key.F1 and <= Key.F24 or Key.Pause or Key.Scroll;
        return worksAlone || (modifiers & needed) != 0 ? new(modifiers, key, physicalKey) : null;
    }

    /// <summary>The keys as this computer's menus write them, such as Ctrl+Shift+F9.</summary>
    public override string ToString() => new KeyGesture(Key, Modifiers).ToString("p", null);
}

/// <summary>The keys a hotkey can use, by the number each system gives them.</summary>
internal static class HotkeyCodes
{
    internal readonly record struct Place(int X11, uint? Mac = null);

    /// <summary>The Windows virtual key, or 0 for a key that can't be a hotkey.</summary>
    public static uint Windows(Key key) => key switch
    {
        >= Key.A and <= Key.Z => 0x41u + (uint)(key - Key.A),
        >= Key.D0 and <= Key.D9 => 0x30u + (uint)(key - Key.D0),
        >= Key.NumPad0 and <= Key.NumPad9 => 0x60u + (uint)(key - Key.NumPad0),
        >= Key.F1 and <= Key.F24 => 0x70u + (uint)(key - Key.F1),
        Key.Multiply => 0x6A,
        Key.Add => 0x6B,
        Key.Subtract => 0x6D,
        Key.Decimal => 0x6E,
        Key.Divide => 0x6F,
        Key.PageUp => 0x21,
        Key.PageDown => 0x22,
        Key.End => 0x23,
        Key.Home => 0x24,
        Key.Insert => 0x2D,
        Key.Delete => 0x2E,
        Key.Pause => 0x13,
        Key.Scroll => 0x91,
        _ => 0
    };

    /// <summary>X11's key codes (evdev's plus 8) and Carbon's virtual key codes. Macs have no Insert, Pause, Scroll Lock or F21 to F24.</summary>
    public static readonly IReadOnlyDictionary<PhysicalKey, Place> Places = new Dictionary<PhysicalKey, Place>
    {
        [PhysicalKey.A] = new(38, 0x00), [PhysicalKey.B] = new(56, 0x0B), [PhysicalKey.C] = new(54, 0x08),
        [PhysicalKey.D] = new(40, 0x02), [PhysicalKey.E] = new(26, 0x0E), [PhysicalKey.F] = new(41, 0x03),
        [PhysicalKey.G] = new(42, 0x05), [PhysicalKey.H] = new(43, 0x04), [PhysicalKey.I] = new(31, 0x22),
        [PhysicalKey.J] = new(44, 0x26), [PhysicalKey.K] = new(45, 0x28), [PhysicalKey.L] = new(46, 0x25),
        [PhysicalKey.M] = new(58, 0x2E), [PhysicalKey.N] = new(57, 0x2D), [PhysicalKey.O] = new(32, 0x1F),
        [PhysicalKey.P] = new(33, 0x23), [PhysicalKey.Q] = new(24, 0x0C), [PhysicalKey.R] = new(27, 0x0F),
        [PhysicalKey.S] = new(39, 0x01), [PhysicalKey.T] = new(28, 0x11), [PhysicalKey.U] = new(30, 0x20),
        [PhysicalKey.V] = new(55, 0x09), [PhysicalKey.W] = new(25, 0x0D), [PhysicalKey.X] = new(53, 0x07),
        [PhysicalKey.Y] = new(29, 0x10), [PhysicalKey.Z] = new(52, 0x06), [PhysicalKey.Digit0] = new(19, 0x1D),
        [PhysicalKey.Digit1] = new(10, 0x12), [PhysicalKey.Digit2] = new(11, 0x13), [PhysicalKey.Digit3] = new(12, 0x14),
        [PhysicalKey.Digit4] = new(13, 0x15), [PhysicalKey.Digit5] = new(14, 0x17), [PhysicalKey.Digit6] = new(15, 0x16),
        [PhysicalKey.Digit7] = new(16, 0x1A), [PhysicalKey.Digit8] = new(17, 0x1C), [PhysicalKey.Digit9] = new(18, 0x19),
        [PhysicalKey.F1] = new(67, 0x7A), [PhysicalKey.F2] = new(68, 0x78), [PhysicalKey.F3] = new(69, 0x63),
        [PhysicalKey.F4] = new(70, 0x76), [PhysicalKey.F5] = new(71, 0x60), [PhysicalKey.F6] = new(72, 0x61),
        [PhysicalKey.F7] = new(73, 0x62), [PhysicalKey.F8] = new(74, 0x64), [PhysicalKey.F9] = new(75, 0x65),
        [PhysicalKey.F10] = new(76, 0x6D), [PhysicalKey.F11] = new(95, 0x67), [PhysicalKey.F12] = new(96, 0x6F),
        [PhysicalKey.F13] = new(191, 0x69), [PhysicalKey.F14] = new(192, 0x6B), [PhysicalKey.F15] = new(193, 0x71),
        [PhysicalKey.F16] = new(194, 0x6A), [PhysicalKey.F17] = new(195, 0x40), [PhysicalKey.F18] = new(196, 0x4F),
        [PhysicalKey.F19] = new(197, 0x50), [PhysicalKey.F20] = new(198, 0x5A), [PhysicalKey.F21] = new(199),
        [PhysicalKey.F22] = new(200), [PhysicalKey.F23] = new(201), [PhysicalKey.F24] = new(202),
        [PhysicalKey.NumPad0] = new(90, 0x52), [PhysicalKey.NumPad1] = new(87, 0x53), [PhysicalKey.NumPad2] = new(88, 0x54),
        [PhysicalKey.NumPad3] = new(89, 0x55), [PhysicalKey.NumPad4] = new(83, 0x56), [PhysicalKey.NumPad5] = new(84, 0x57),
        [PhysicalKey.NumPad6] = new(85, 0x58), [PhysicalKey.NumPad7] = new(79, 0x59), [PhysicalKey.NumPad8] = new(80, 0x5B),
        [PhysicalKey.NumPad9] = new(81, 0x5C), [PhysicalKey.NumPadDecimal] = new(91, 0x41),
        [PhysicalKey.NumPadMultiply] = new(63, 0x43), [PhysicalKey.NumPadAdd] = new(86, 0x45),
        [PhysicalKey.NumPadSubtract] = new(82, 0x4E), [PhysicalKey.NumPadDivide] = new(106, 0x4B), [PhysicalKey.Insert] = new(118),
        [PhysicalKey.Delete] = new(119, 0x75), [PhysicalKey.Home] = new(110, 0x73), [PhysicalKey.End] = new(115, 0x77),
        [PhysicalKey.PageUp] = new(112, 0x74), [PhysicalKey.PageDown] = new(117, 0x79), [PhysicalKey.Pause] = new(127),
        [PhysicalKey.ScrollLock] = new(78)
    };
}
