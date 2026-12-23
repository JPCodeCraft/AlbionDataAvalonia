using Avalonia.Controls;
using Avalonia.Interactivity;
using System;

namespace AlbionDataAvalonia.Views;

public partial class WindowButtons : UserControl
{
    public WindowButtons()
    {
        InitializeComponent();
        IsVisible = !OperatingSystem.IsMacOS();
    }

    internal static void ToggleMaximized(Window window) =>
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private Window? Window => TopLevel.GetTopLevel(this) as Window;

    private void Minimize_Click(object? sender, RoutedEventArgs args)
    {
        if (Window is { } window) window.WindowState = WindowState.Minimized;
    }

    private void Maximize_Click(object? sender, RoutedEventArgs args)
    {
        if (Window is { } window) ToggleMaximized(window);
    }

    private void Close_Click(object? sender, RoutedEventArgs args) => Window?.Close();
}
