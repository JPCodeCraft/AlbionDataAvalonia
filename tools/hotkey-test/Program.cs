using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using AlbionDataAvalonia;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Hotkeys;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.ViewModels;
using AlbionDataAvalonia.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

// The real app: records hotkeys with real key presses and presses them again, in the app and with another program in front.
var results = new List<string>();
void Say(string text) { lock (results) results.Add(text); Console.WriteLine("RESULT " + text); File.WriteAllLines("results.txt", results); }
Task<T> Ui<T>(Func<T> action) => Dispatcher.UIThread.InvokeAsync(action).GetTask();
_ = Task.Run(async () =>
{
    try
    {
        while (Application.Current?.ApplicationLifetime is null) await Task.Delay(50);
        MainViewModel? vm = null; Window window = null!;
        while (vm is null)
        {
            await Task.Delay(200);
            await Ui(() => { var main = (Application.Current!.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow; if (main?.IsVisible == true) { window = main; vm = main.DataContext as MainViewModel; } return 0; });
        }
        while (await Ui(() => vm.IsInitializing)) await Task.Delay(100);
        await Seed.StoredAsync();
        await Dispatcher.UIThread.InvokeAsync(() => Seed.ActivityAsync(Application.Current!, vm));
        var player = (PlayerState)Seed.Field(vm, "_playerState")!;
        _ = Task.Run(async () => { while (true) { player.LastPacketTime = DateTime.UtcNow; await Task.Delay(200); } });
        var tracker = (ActivityTrackerService)Seed.Field(Application.Current!, "_activityTracker")!;
        await Ui(() => { window.Width = 1100; window.Height = 760; vm.ShowSettingsCommand.Execute(null); ((SettingsViewModel)vm.CurrentPage!).SelectedTabIndex = 2; window.Activate(); return 0; });
        await Task.Delay(1500);
        var settings = (SettingsViewModel)vm.CurrentPage!;
        var button = await Ui(() => window.GetVisualDescendants().OfType<HotkeyButton>().First());
        Say($"{RuntimeInformation.OSDescription}, window active {await Ui(() => window.IsActive)}, session {tracker.CurrentPlaySessionId is not null}");

        async Task<Hotkey?> Record(uint code, KeyModifiers modifiers)
        {
            await Ui(() => { settings.SessionHotkey.Hotkey = null; button.Focus(); button.IsRecording = true; return 0; });
            await Keys.Press(code, modifiers); await Task.Delay(60);
            var hotkey = await Ui(() => settings.SessionHotkey.Hotkey);
            await Ui(() => { button.IsRecording = false; return 0; });
            return hotkey;
        }
        async Task<bool> Ends(uint code, KeyModifiers modifiers)
        {
            if (tracker.CurrentPlaySessionId is null) await Ui(() => { tracker.StartSession(); return 0; });
            if (tracker.CurrentPlaySessionId is null) throw new("no session to end");
            await Keys.Press(code, modifiers);
            for (var i = 0; i < 20 && tracker.CurrentPlaySessionId is not null; i++) await Task.Delay(20);
            return tracker.CurrentPlaySessionId is null;
        }

        var mac = OperatingSystem.IsMacOS();
        var with = mac ? KeyModifiers.Control | KeyModifiers.Shift : KeyModifiers.Control;
        var failed = new List<string>(); var count = 0;
        foreach (var (physical, place) in HotkeyCodes.Places)
        {
            var key = physical.ToQwertyKey();
            if (mac && place.Mac is null || !mac && key == Key.F12) continue;
            // Ctrl with F1 to F8 moves the Mac's keyboard focus to the menu bar and the like.
            if (mac) with = place.Mac < 0x33 ? KeyModifiers.Control | KeyModifiers.Shift : KeyModifiers.Meta | KeyModifiers.Alt | KeyModifiers.Control;
            var code = mac ? place.Mac!.Value : HotkeyCodes.Windows(key);
            count++;
            var hotkey = await Record(code, with);
            if (hotkey is null || (mac ? hotkey.PhysicalKey != physical : hotkey.Key != key) || hotkey.Modifiers != with) { failed.Add($"{physical} recorded as {hotkey?.PhysicalKey}/{hotkey?.Key} {hotkey?.Modifiers}"); continue; }
            if (!await Ends(code, with)) failed.Add($"{physical} did not end the session, unavailable {await Ui(() => settings.SessionHotkey.Text)}");
        }
        Say($"{count} keys recorded and pressed, failed {failed.Count}: {string.Join("; ", failed)}");

        // With another program in front.
        var other = Process.Start(mac ? new ProcessStartInfo("open", ["-a", "TextEdit", Path.GetFullPath("results.txt")]) : new ProcessStartInfo("notepad.exe"));
        await Task.Delay(4000);
        Say($"other program in front: {!await Ui(() => window.IsActive)} {Keys.Front()}");
        uint f9 = mac ? 0x65u : 0x78u, k = mac ? 0x28u : 0x4Bu;
        foreach (var (name, code, physical, key, modifiers) in new[]
        {
            ("F9", f9, PhysicalKey.F9, Key.F9, KeyModifiers.None), ("Shift+F9", f9, PhysicalKey.F9, Key.F9, KeyModifiers.Shift), ("Alt+F9", f9, PhysicalKey.F9, Key.F9, KeyModifiers.Alt),
            ("Ctrl+Shift+K", k, PhysicalKey.K, Key.K, KeyModifiers.Control | KeyModifiers.Shift), ("Ctrl+Alt+K", k, PhysicalKey.K, Key.K, KeyModifiers.Control | KeyModifiers.Alt),
            mac ? ("Cmd+Shift+K", k, PhysicalKey.K, Key.K, KeyModifiers.Meta | KeyModifiers.Shift) : ("Alt+K", k, PhysicalKey.K, Key.K, KeyModifiers.Alt)
        })
        {
            await Ui(() => { settings.SessionHotkey.Hotkey = new Hotkey(modifiers, key, physical); return 0; });
            var ended = await Ends(code, modifiers);
            var wrong = await Ends(code, modifiers == KeyModifiers.Control ? KeyModifiers.Shift : modifiers ^ KeyModifiers.Shift);
            Say($"{name} shown as {await Ui(() => $"{settings.SessionHotkey.Hotkey}")}: ended {ended}, other modifiers ended {wrong}, in front still {!await Ui(() => window.IsActive)}");
        }
        await Ui(() => { settings.SessionHotkey.Hotkey = null; return 0; });
        Say($"after removing it: ended {await Ends(k, mac ? KeyModifiers.Meta | KeyModifiers.Shift : KeyModifiers.Alt)}");
        if (!mac)
        {
            var taken = await Ui(() => Keys.RegisterHotKey(0, 77, 2, 0x4A)); // Ctrl+J, held by another thread
            await Ui(() => { settings.SessionHotkey.Hotkey = new Hotkey(KeyModifiers.Control, Key.J, PhysicalKey.J); return 0; });
            Say($"Ctrl+J held elsewhere {taken}: {await Ui(() => settings.SessionHotkey.Text)}");
        }
        await Ui(() => { settings.SessionHotkey.Hotkey = new Hotkey(KeyModifiers.Control | KeyModifiers.Shift, Key.F9, PhysicalKey.F9); window.Activate(); return 0; });
        Say($"sound file {File.Exists(Path.Combine(AppData.LocalPath, "cache", "session-ended.wav"))}");
        await Task.Delay(1000);
        Say("DONE");
    }
    catch (Exception e) { Say("FAILED " + e); }
});
AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTextWriter(Console.Out, Avalonia.Logging.LogEventLevel.Warning).StartWithClassicDesktopLifetime([]);

/// <summary>Real key presses, as the keyboard sends them.</summary>
static class Keys
{
    public static async Task Press(uint code, KeyModifiers modifiers)
    {
        if (OperatingSystem.IsWindows())
        {
            var held = new List<byte>();
            if (modifiers.HasFlag(KeyModifiers.Control)) held.Add(0x11);
            if (modifiers.HasFlag(KeyModifiers.Alt)) held.Add(0x12);
            if (modifiers.HasFlag(KeyModifiers.Shift)) held.Add(0x10);
            foreach (var key in held) keybd_event(key, (byte)MapVirtualKey(key, 0), 0, 0);
            uint extended = code is >= 0x21 and <= 0x2E or 0x6F ? 1u : 0;
            keybd_event((byte)code, (byte)MapVirtualKey(code, 0), extended, 0); await Task.Delay(30); keybd_event((byte)code, (byte)MapVirtualKey(code, 0), extended | 2, 0);
            foreach (var key in held.AsEnumerable().Reverse()) keybd_event(key, (byte)MapVirtualKey(key, 0), 2, 0);
            await Task.Delay(30);
            return;
        }
        ulong flags = (modifiers.HasFlag(KeyModifiers.Control) ? 1ul << 18 : 0) | (modifiers.HasFlag(KeyModifiers.Shift) ? 1ul << 17 : 0)
            | (modifiers.HasFlag(KeyModifiers.Alt) ? 1ul << 19 : 0) | (modifiers.HasFlag(KeyModifiers.Meta) ? 1ul << 20 : 0);
        // Real keyboards mark function and navigation keys with fn, and macOS only matches their hotkeys with it.
        if (HotkeyCodes.Places.Any(x => x.Value.Mac == code && (x.Key.ToString() is ['F', _, ..] || x.Key is PhysicalKey.Home or PhysicalKey.End or PhysicalKey.PageUp or PhysicalKey.PageDown or PhysicalKey.Delete))) flags |= 1ul << 23;
        foreach (var down in new[] { true, false })
        {
            var e = CGEventCreateKeyboardEvent(0, (ushort)code, down); CGEventSetFlags(e, flags); CGEventPost(0, e); CFRelease(e);
            await Task.Delay(40);
        }
    }

    public static string Front()
    {
        if (!OperatingSystem.IsWindows()) return "";
        GetWindowThreadProcessId(GetForegroundWindow(), out var id);
        return Process.GetProcessById((int)id).ProcessName;
    }

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, nint extra);
    private const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    [DllImport(CG)] private static extern nint CGEventCreateKeyboardEvent(nint source, ushort key, [MarshalAs(UnmanagedType.I1)] bool down);
    [DllImport(CG)] private static extern void CGEventSetFlags(nint e, ulong flags);
    [DllImport(CG)] private static extern void CGEventPost(uint tap, nint e);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] private static extern void CFRelease(nint o);
}
