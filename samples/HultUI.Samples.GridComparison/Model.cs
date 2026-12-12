using System.Globalization;

namespace GridComparison;

/// <summary>
/// What every target shows: the viewport, the rows, the columns and the text of the cells of
/// FerroUI's comparison of its TreeDataGrid with GPUI's tables
/// (<c>tests/FerroUI.TreeDataGrid.GpuiComparison/model.rs</c> in wieslawsoltes/FerroUI), so that a
/// HultUI number here is of the same work as a FerroUI or GPUI number there.
/// </summary>
static class Viewport
{
    public const int Width = 800;
    public const int Height = 500;
    public const float RowHeight = 24f;
    public const float FontSize = 12f;

    /// <summary>FerroUI's comparison names Helvetica, which every macOS has; Windows has Arial, its
    /// metric twin, and both sides are given it here (the FerroUI side with a one-line change).</summary>
    public const string FontFamily = "Arial";
}

/// <summary>A row: the <c>RowModel(int Id, string Title)</c> of the TreeDataGrid benchmarks.</summary>
sealed record RowData(int Id, string Title)
{
    /// <summary>The row the insert/remove burst inserts at its <paramref name="i"/>-th operation.</summary>
    public static RowData Inserted(int i) => new(-i, $"Inserted {i}");
}

enum RowSet
{
    /// <summary><c>new RowModel(x, $"Item {x}")</c>.</summary>
    Items,
    /// <summary><c>new RowModel(x, $"Item {x}{new string('x', x % 20)}")</c>.</summary>
    PaddedItems,
    /// <summary><c>new Row(1000 - x)</c> titled <c>$"Row {id}"</c>, so a sort by the id reverses them.</summary>
    Descending,
}

static class RowSets
{
    public static List<RowData> Make(this RowSet set, int count)
    {
        var rows = new List<RowData>(count);
        for (int x = 0; x < count; x++)
        {
            rows.Add(set switch
            {
                RowSet.Items => new RowData(x, $"Item {x}"),
                RowSet.PaddedItems => new RowData(x, $"Item {x}{new string('x', x % 20)}"),
                _ => new RowData(count - x, $"Row {count - x}"),
            });
        }
        return rows;
    }
}

enum ColumnLayout { Fixed, Auto, Star }

enum WidthKind { Pixels, Auto, Star }

readonly record struct ColumnWidth(WidthKind Kind, float Value)
{
    public static ColumnWidth Pixels(float px) => new(WidthKind.Pixels, px);
    public static ColumnWidth Star(float weight) => new(WidthKind.Star, weight);
    public static readonly ColumnWidth Auto = new(WidthKind.Auto, 0);
}

enum CellKind { Id, Title, Suffixed }

/// <summary>A column: its header, what its cells show and its width.</summary>
sealed record ColumnDef(string Header, CellKind Cell, int Suffix, ColumnWidth Width)
{
    public string Text(RowData row) => Cell switch
    {
        CellKind.Id => row.Id.ToString(CultureInfo.InvariantCulture),
        CellKind.Title => row.Title,
        _ => $"{row.Title}-{Suffix}",
    };
}

enum ColumnSetKind { Virtualization, FirstLayout, IdTitle }

/// <summary>The columns of a scenario.</summary>
readonly record struct ColumnSet(ColumnSetKind Kind, int Count, ColumnLayout Layout)
{
    /// <summary><c>VirtualizationBenchmarks.CreateGrid</c>: an id column 80 px wide and
    /// <paramref name="columns"/> − 1 text columns 100 px wide.</summary>
    public static ColumnSet Virtualization(int columns) => new(ColumnSetKind.Virtualization, columns, ColumnLayout.Fixed);

    /// <summary><c>FirstLayoutBenchmarks.CreateGrid</c>: six text columns of the layout.</summary>
    public static ColumnSet FirstLayout(ColumnLayout layout) => new(ColumnSetKind.FirstLayout, 6, layout);

    /// <summary>An id and a title, 80 and 100 px (the sort scenarios).</summary>
    public static ColumnSet IdTitle => new(ColumnSetKind.IdTitle, 2, ColumnLayout.Fixed);

    public List<ColumnDef> Columns()
    {
        switch (Kind)
        {
            case ColumnSetKind.Virtualization:
            {
                var list = new List<ColumnDef>(Count) { new("ID", CellKind.Id, 0, ColumnWidth.Pixels(80)) };
                for (int c = 1; c < Count; c++)
                    list.Add(new($"Column {c}", CellKind.Suffixed, c, ColumnWidth.Pixels(100)));
                return list;
            }
            case ColumnSetKind.FirstLayout:
            {
                var width = Layout switch
                {
                    ColumnLayout.Fixed => ColumnWidth.Pixels(124),
                    ColumnLayout.Auto => ColumnWidth.Auto,
                    _ => ColumnWidth.Star(1),
                };
                var list = new List<ColumnDef>(6);
                for (int c = 0; c < 6; c++) list.Add(new($"Column {c}", CellKind.Suffixed, c, width));
                return list;
            }
            default:
                return
                [
                    new("ID", CellKind.Id, 0, ColumnWidth.Pixels(80)),
                    new("Title", CellKind.Title, 0, ColumnWidth.Pixels(100)),
                ];
        }
    }

    /// <summary>The <c>Layout=</c> part of the parameters, when the scenario states one.</summary>
    public string? LayoutName => Kind == ColumnSetKind.FirstLayout ? Layout.ToString() : null;
}

/// <summary>The grid a scenario creates: its rows, its columns and the offset it starts at
/// (outside the measurement).</summary>
readonly record struct GridSpec(RowSet Rows, int RowCount, ColumnSet Columns, double InitialX = 0, double InitialY = 0)
{
    /// <summary><c>Rows=.., Columns=..[, Layout=..], Text=Platform</c>: HultUI always shapes the
    /// fonts of the system (HarfBuzz), so its rows are FerroUI's <c>Text=Platform</c> rows.</summary>
    public string Parameters
    {
        get
        {
            var p = $"Rows={RowCount}, Columns={Columns.Count}";
            if (Columns.LayoutName is { } layout) p += $", Layout={layout}";
            return p + ", Text=Platform";
        }
    }
}
