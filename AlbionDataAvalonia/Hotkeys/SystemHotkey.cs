using Serilog;
using System;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>
/// A hotkey the operating system watches for, whichever window has the focus, until it is disposed. The system only
/// reports this one combination: the app never sees what else the player types, as a keyboard hook would.
/// </summary>
internal abstract class SystemHotkey : IDisposable
{
    /// <summary>
    /// Asks the system for the hotkey, or returns null when it can't have it, usually because another program does.
    /// Call it on the UI thread; <paramref name="pressed"/> can run on any thread.
    /// </summary>
    public static SystemHotkey? TryRegister(Hotkey hotkey, Action pressed)
    {
        // The settings file can be edited by hand or come from another system.
        if (Hotkey.From(hotkey.Modifiers, hotkey.Key, hotkey.PhysicalKey) is null) return null;
        try
        {
            if (OperatingSystem.IsWindows()) return WindowsHotkey.TryRegister(hotkey, pressed);
            if (OperatingSystem.IsMacOS()) return MacHotkey.TryRegister(hotkey, pressed);
            if (OperatingSystem.IsLinux()) return X11Hotkey.TryRegister(hotkey, pressed);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "The system could not watch for the hotkey {Hotkey}.", hotkey);
        }

        return null;
    }

    public abstract void Dispose();
}
