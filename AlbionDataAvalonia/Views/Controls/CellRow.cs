using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace AlbionDataAvalonia.Views.Controls;

/// <summary>
/// The parts of one table cell side by side, such as an amount and its icon. A table with a star column measures its
/// auto columns twice, with different widths, and Avalonia then keeps the old places of parts whose text just changed.
/// In a plain StackPanel a reused row would keep the width of its old number, and a longer one came out blank.
/// </summary>
public class CellRow : StackPanel
{
    static CellRow() => OrientationProperty.OverrideDefaultValue<CellRow>(Orientation.Horizontal);

    protected override Size MeasureOverride(Size availableSize)
    {
        InvalidateArrange();
        return base.MeasureOverride(availableSize);
    }
}
