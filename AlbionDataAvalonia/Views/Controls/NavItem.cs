using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AlbionDataAvalonia.Views.Controls;

/// <summary>A button in the main window's rail that opens a page: an icon and the page's name. The Active class marks the open page.</summary>
public class NavItem : Button
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<NavItem, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<NavItem, string?>(nameof(Text));

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
