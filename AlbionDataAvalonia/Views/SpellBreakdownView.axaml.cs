using Avalonia;
using Avalonia.Controls;
using System.Windows.Input;

namespace AlbionDataAvalonia.Views;

public partial class SpellBreakdownView : UserControl
{
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<SpellBreakdownView, bool>(nameof(IsCompact));

    public static readonly StyledProperty<ICommand?> CloseCommandProperty =
        AvaloniaProperty.Register<SpellBreakdownView, ICommand?>(nameof(CloseCommand));

    public SpellBreakdownView()
    {
        InitializeComponent();
    }

    /// <summary>Rows of name, share and amount only, for the narrow meter window.</summary>
    public bool IsCompact
    {
        get => GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    /// <summary>Closes the breakdown; the owner of the list gives it. Without one there is no Hide button.</summary>
    public ICommand? CloseCommand
    {
        get => GetValue(CloseCommandProperty);
        set => SetValue(CloseCommandProperty, value);
    }
}
