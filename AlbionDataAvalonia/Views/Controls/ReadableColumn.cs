using Avalonia;
using Avalonia.Controls;
using System;

namespace AlbionDataAvalonia.Views.Controls;

/// <summary>Keeps a page's rows readable on a wide window, so a switch never ends up far from its name: its content fills
/// the space it gets, up to a width, from the left. It goes inside the page's scroll viewer, which keeps its scrollbar at
/// the window's edge.</summary>
public class ReadableColumn : Decorator
{
    private const double MaxContentWidth = 1132;

    protected override Size MeasureOverride(Size availableSize) =>
        base.MeasureOverride(availableSize.WithWidth(Math.Min(availableSize.Width, MaxContentWidth)));

    protected override Size ArrangeOverride(Size finalSize)
    {
        base.ArrangeOverride(finalSize.WithWidth(Math.Min(finalSize.Width, MaxContentWidth)));
        return finalSize;
    }
}
