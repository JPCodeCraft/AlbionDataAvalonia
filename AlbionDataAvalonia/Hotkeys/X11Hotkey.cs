using Avalonia.Input;
using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>
/// Grabs the key from the X server on a connection of its own, with a thread that waits for it. On Wayland the grab
/// reaches XWayland's windows, the game among them, but not the desktop's own.
/// </summary>
internal sealed class X11Hotkey : SystemHotkey
{
    private const int KeyPress = 2, KeyRelease = 3;
    private const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, AltMask = 8, NumLockMask = 16;
    private const short PollIn = 1;

    private static readonly ErrorHandler Handler = OnError;
    private static nint previousHandler;
    private static nint grabbingDisplay;
    private static bool grabFailed;
    private readonly Thread thread;
    private readonly int stopPipe;

    private X11Hotkey(Thread thread, int stopPipe) => (this.thread, this.stopPipe) = (thread, stopPipe);

    public static bool IsWayland => OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

    public static new X11Hotkey? TryRegister(Hotkey hotkey, Action pressed)
    {
        var display = XOpenDisplay(null);
        if (display == 0) return null;
        var pipe = new int[2];
        if (!TryGrab(display, hotkey) || Pipe(pipe) != 0)
        {
            _ = XCloseDisplay(display);
            return null;
        }

        // A held key then repeats its press without a release in between.
        XkbSetDetectableAutoRepeat(display, 1, 0);
        var thread = new Thread(() => Listen(display, pipe[0], pressed)) { IsBackground = true, Name = "Hotkey" };
        thread.Start();
        return new(thread, pipe[1]);
    }

    // Waits, so the same keys can be grabbed again right after.
    public override void Dispose()
    {
        _ = Close(stopPipe);
        thread.Join(TimeSpan.FromSeconds(1));
    }

    private static bool TryGrab(nint display, Hotkey hotkey)
    {
        var key = HotkeyCodes.Places[hotkey.PhysicalKey].X11;
        var modifiers = (hotkey.Modifiers.HasFlag(KeyModifiers.Shift) ? ShiftMask : 0)
            | (hotkey.Modifiers.HasFlag(KeyModifiers.Control) ? ControlMask : 0)
            | (hotkey.Modifiers.HasFlag(KeyModifiers.Alt) ? AltMask : 0);

        // The server reports a combination that another program holds through the one error handler of the process,
        // which is Avalonia's the rest of the time.
        grabFailed = false;
        grabbingDisplay = display;
        previousHandler = XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(Handler));
        // Caps Lock and Num Lock count as modifiers, so the hotkey is grabbed with and without them.
        foreach (var locks in new uint[] { 0, LockMask, NumLockMask, LockMask | NumLockMask })
            _ = XGrabKey(display, key, modifiers | locks, XDefaultRootWindow(display), 0, 1, 1);
        _ = XSync(display, 0);
        XSetErrorHandler(previousHandler);
        grabbingDisplay = 0;
        return !grabFailed;
    }

    private static int OnError(nint display, nint error)
    {
        if (display != grabbingDisplay)
            return previousHandler == 0 ? 0 : Marshal.GetDelegateForFunctionPointer<ErrorHandler>(previousHandler)(display, error);
        grabFailed = true;
        return 0;
    }

    private static void Listen(nint display, int stop, Action pressed)
    {
        var descriptors = new PollDescriptor[] { new() { File = XConnectionNumber(display), Events = PollIn }, new() { File = stop, Events = PollIn } };
        var isDown = false;
        // Closing the other end of the pipe ends the wait.
        while (descriptors[1].Happened == 0)
        {
            while (XPending(display) > 0)
            {
                _ = XNextEvent(display, out var @event);
                if (@event.Type == KeyPress && !isDown) pressed();
                isDown = @event.Type switch { KeyPress => true, KeyRelease => false, _ => isDown };
            }

            _ = Poll(descriptors, 2, -1);
        }

        _ = Close(stop);
        _ = XCloseDisplay(display); // Lets go of the key.
    }

    private delegate int ErrorHandler(nint display, nint error);

    // An XEvent is 24 longs; only its type matters here.
    [StructLayout(LayoutKind.Sequential, Size = 192)]
    private struct Event { public int Type; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PollDescriptor
    {
        public int File;
        public short Events, Happened;
    }

    private const string X11 = "libX11.so.6";

    [DllImport(X11)]
    private static extern nint XOpenDisplay(string? name);
    [DllImport(X11)]
    private static extern int XCloseDisplay(nint display);
    [DllImport(X11)]
    private static extern nint XDefaultRootWindow(nint display);
    [DllImport(X11)]
    private static extern int XConnectionNumber(nint display);
    [DllImport(X11)]
    private static extern int XGrabKey(nint display, int key, uint modifiers, nint window, int ownerEvents, int pointerMode, int keyboardMode);
    [DllImport(X11)]
    private static extern nint XSetErrorHandler(nint handler);
    [DllImport(X11)]
    private static extern int XSync(nint display, int discard);
    [DllImport(X11)]
    private static extern int XPending(nint display);
    [DllImport(X11)]
    private static extern int XNextEvent(nint display, out Event @event);
    [DllImport(X11)]
    private static extern int XkbSetDetectableAutoRepeat(nint display, int detectable, nint supported);
    [DllImport("libc", EntryPoint = "pipe")]
    private static extern int Pipe(int[] files);
    [DllImport("libc", EntryPoint = "close")]
    private static extern int Close(int file);
    [DllImport("libc", EntryPoint = "poll")]
    private static extern int Poll([In, Out] PollDescriptor[] files, nuint count, int timeout);
}
