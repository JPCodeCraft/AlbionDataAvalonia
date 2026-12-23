using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace AlbionDataAvalonia.Views.Controls;

/// <summary>An icon and a word, the content of toolbar buttons. The look is in Themes/ControlThemes.axaml.</summary>
public class IconText : TemplatedControl
{
    public static readonly StyledProperty<Geometry?> IconProperty =
        AvaloniaProperty.Register<IconText, Geometry?>(nameof(Icon));
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<IconText, string?>(nameof(Text));

    public Geometry? Icon { get => GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
