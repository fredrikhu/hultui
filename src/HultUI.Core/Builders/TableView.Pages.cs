using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;

namespace HultUI.Core.Builders;

public sealed partial class TableView<T>
{
    /// <summary>
    /// The table for a PDF or for paper (docs/PDF.md): every row of <paramref name="items"/>, in the table's sort unless
    /// <paramref name="sort"/> is false, in a plain column, under a header that is drawn again on each page. A virtual list
    /// (<see cref="Body"/>, <see cref="List"/>) makes only the rows in view, and no row where nothing scrolls. A row is at
    /// least <see cref="RowHeight"/> tall, and taller where a <see cref="TableColumn{T}.Cell"/> wraps.
    /// <para>The columns have the widths they have on screen. Where they add up to more than the page has
    /// (<see cref="ColumnsWidth"/>), lay the content out at that width: <c>PdfOptions.Width</c> is made to fit the page.</para>
    /// </summary>
    public Element ForPages(IReadOnlyList<T> items, bool sort = true)
    {
        var column = Flex.Column();
        column.AddChild(MakeHeader().RepeatOnPages());
        foreach (var item in sort ? Sort(items) : items)
        {
            var row = Row(item);
            // On screen the list gives a row its height, and its cells fill it and centre what is in them.
            row.Grid.RowTemplate = [GridTrack.Auto];
            foreach (var cell in row.Children) cell.Box.MinHeight = Dimension.Px(RowHeight);
            column.AddChild(row);
        }
        return column;
    }
}
