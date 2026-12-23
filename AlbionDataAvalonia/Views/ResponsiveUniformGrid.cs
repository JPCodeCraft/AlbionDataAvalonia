using Avalonia;
using Avalonia.Controls.Primitives;
using System;

namespace AlbionDataAvalonia.Views;

// Keep equal-sized cards readable as the available pane narrows.
public class ResponsiveUniformGrid : UniformGrid
{
    public static readonly StyledProperty<double> MinimumItemWidthProperty =
        AvaloniaProperty.Register<ResponsiveUniformGrid, double>(nameof(MinimumItemWidth), 160,
            validate: value => double.IsFinite(value) && value > 0);
    public static readonly StyledProperty<int> MaximumColumnsProperty =
        AvaloniaProperty.Register<ResponsiveUniformGrid, int>(nameof(MaximumColumns), 4,
            validate: value => value > 0);

    static ResponsiveUniformGrid() =>
        AffectsMeasure<ResponsiveUniformGrid>(MinimumItemWidthProperty, MaximumColumnsProperty);

    public double MinimumItemWidth
    {
        get => GetValue(MinimumItemWidthProperty);
        set => SetValue(MinimumItemWidthProperty, value);
    }

    public int MaximumColumns
    {
        get => GetValue(MaximumColumnsProperty);
        set => SetValue(MaximumColumnsProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // Hidden children take no cell, so fewer cards than columns still fill the row.
        var visible = 0;
        foreach (var child in Children) if (child.IsVisible) visible++;
        var maximum = Math.Clamp(visible, 1, MaximumColumns);
        var columns = double.IsFinite(availableSize.Width)
            ? (int)Math.Clamp(Math.Floor((availableSize.Width + ColumnSpacing) / (MinimumItemWidth + ColumnSpacing)), 1, maximum)
            : maximum;
        // Four cards that don't fit in one row look better as two and two than as three and one.
        if (columns > 2 && visible % columns == 1) columns--;
        // Set once: a second change during the same measure would measure the panel again without end.
        Columns = columns;
        return base.MeasureOverride(availableSize);
    }
}
