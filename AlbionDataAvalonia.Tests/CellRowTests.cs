using AlbionDataAvalonia.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public class CellRowTests
{
    // How a table lays out a reused row: the cell's content changes, then the cell is measured with another width and
    // put back in the same place.
    [Fact]
    public void A_wider_part_gets_its_new_width_when_the_row_stays_in_place()
    {
        var part = new Border { Width = 10, Height = 10 };
        var row = new CellRow { Children = { part } };
        row.Measure(new Size(90, 40));
        row.Arrange(new Rect(0, 0, 90, 40));

        part.Width = 20;
        row.Measure(new Size(double.PositiveInfinity, 40));
        row.Measure(new Size(90, 40));
        row.Arrange(new Rect(0, 0, 90, 40));

        Assert.Equal(20, part.Bounds.Width);
    }
}
