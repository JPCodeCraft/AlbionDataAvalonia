using Avalonia.Controls;
using System;
using System.Runtime.InteropServices;

namespace AlbionDataAvalonia.Ui;

/// <summary>
/// Gives the title bars that Windows draws the client's own color. The main window draws its own; the meter, the map,
/// the streamer views and the dialogs keep the system's, so they move, snap and show up in OBS like any other window.
/// </summary>
internal static class WindowsTitleBar
{
    // DWMWA_CAPTION_COLOR, from Windows 11 on. Windows 10 keeps its dark title bar.
    private const int CaptionColor = 35;

    public static void Register()
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
            Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => Apply(window));
    }

    private static void Apply(Window window)
    {
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle) return;
        var color = UiPalette.Color("UiWindowColor");
        var colorRef = color.R | color.G << 8 | color.B << 16;
        _ = DwmSetWindowAttribute(handle.Handle, CaptionColor, ref colorRef, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
