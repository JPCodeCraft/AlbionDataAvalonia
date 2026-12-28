using Avalonia.Input;
using System;
using System.Runtime.InteropServices;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>
/// Carbon's hotkeys, still the only ones on macOS that need no Accessibility permission. The app's own event loop reports
/// the key press.
/// </summary>
internal sealed class MacHotkey : SystemHotkey
{
    private const uint Command = 0x100, Shift = 0x200, Option = 0x800, Control = 0x1000;
    private const uint AppSignature = 0x41464D43; // 'AFMC'
    private const uint KeyboardClass = 0x6B657962; // 'keyb'
    private const uint HotkeyPressed = 5;

    // Held for as long as the app runs, because the system keeps a pointer to it.
    private static readonly EventHandler Handler = OnPressed;
    private static bool handlerInstalled;
    private static Action? current;
    private readonly nint reference;

    private MacHotkey(nint reference) => this.reference = reference;

    public static new MacHotkey? TryRegister(Hotkey hotkey, Action pressed)
    {
        var target = GetEventDispatcherTarget();
        if (!handlerInstalled)
        {
            var kind = new EventType { Class = KeyboardClass, Kind = HotkeyPressed };
            if (InstallEventHandler(target, Handler, 1, in kind, 0, out _) != 0) return null;
            handlerInstalled = true;
        }

        var modifiers = (hotkey.Modifiers.HasFlag(KeyModifiers.Meta) ? Command : 0)
            | (hotkey.Modifiers.HasFlag(KeyModifiers.Shift) ? Shift : 0)
            | (hotkey.Modifiers.HasFlag(KeyModifiers.Alt) ? Option : 0)
            | (hotkey.Modifiers.HasFlag(KeyModifiers.Control) ? Control : 0);
        var id = new HotkeyId { Signature = AppSignature, Id = 1 };
        if (RegisterEventHotKey(HotkeyCodes.Places[hotkey.PhysicalKey].Mac!.Value, modifiers, id, target, 0, out var reference) != 0) return null;
        current = pressed;
        return new(reference);
    }

    public override void Dispose()
    {
        UnregisterEventHotKey(reference);
        current = null;
    }

    private static int OnPressed(nint call, nint @event, nint data)
    {
        current?.Invoke();
        return 0;
    }

    private delegate int EventHandler(nint call, nint @event, nint data);

    [StructLayout(LayoutKind.Sequential)]
    private struct EventType { public uint Class, Kind; }

    [StructLayout(LayoutKind.Sequential)]
    private struct HotkeyId { public uint Signature, Id; }

    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    [DllImport(Carbon)]
    private static extern nint GetEventDispatcherTarget();
    [DllImport(Carbon)]
    private static extern int InstallEventHandler(nint target, EventHandler handler, nuint count, in EventType kind, nint data, out nint reference);
    [DllImport(Carbon)]
    private static extern int RegisterEventHotKey(uint key, uint modifiers, HotkeyId id, nint target, uint options, out nint reference);
    [DllImport(Carbon)]
    private static extern int UnregisterEventHotKey(nint reference);
}
