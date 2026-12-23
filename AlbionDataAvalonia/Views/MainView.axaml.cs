using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using System;

namespace AlbionDataAvalonia.Views;

/// <summary>The main window's frame: the pages in a slim rail, the client's status in the title bar, and the open page.</summary>
public partial class MainView : UserControl
{
    public MainView()
    {
        InitializeComponent();
        // The window's own buttons sit in the top left corner on macOS, so the logo starts below them.
        if (OperatingSystem.IsMacOS()) LogoBar.Padding = new Thickness(0, 34, 0, 12);
        // Windows and macOS move, snap and maximize the window from its title bar by themselves. On Linux the role only
        // moves it, so there the view does both.
        if (!OperatingSystem.IsLinux()) return;
        foreach (var bar in new[] { LogoBar, TitleBar })
        {
            bar.ClearValue(WindowDecorationProperties.ElementRoleProperty);
            bar.PointerPressed += TitleBar_PointerPressed;
            bar.PointerMoved += TitleBar_PointerMoved;
            bar.PointerReleased += (_, _) => _titleBarPress = null;
        }
    }

    private PointerPressedEventArgs? _titleBarPress;

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs args)
    {
        if (!args.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var isDoubleClick = args.ClickCount == 2;
        _titleBarPress = isDoubleClick ? null : args;
        if (isDoubleClick && TopLevel.GetTopLevel(this) is Window window) WindowButtons.ToggleMaximized(window);
    }

    // The move starts with the first few pixels, not with the press: once it starts, the system keeps the next click.
    private void TitleBar_PointerMoved(object? sender, PointerEventArgs args)
    {
        if (_titleBarPress is not { } press || TopLevel.GetTopLevel(this) is not Window window) return;
        var moved = args.GetPosition(this) - press.GetPosition(this);
        if (Math.Abs(moved.X) < 4 && Math.Abs(moved.Y) < 4) return;
        _titleBarPress = null;
        window.BeginMoveDrag(press);
    }
}
