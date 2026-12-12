using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Headless;

namespace GridComparison;

/// <summary>
/// The frames the scenarios asked for, and those of them that drew nothing. A frame of an
/// operation that dirtied nothing costs almost nothing and would make the target look fast for
/// doing no work, so the run reports them, and a benchmark with any is marked in the table.
/// </summary>
static class Frames
{
    public static long Asked;
    public static long Empty;

    public static void Pump(HeadlessSession session)
    {
        Asked++;
        if (!session.PumpFrame()) Empty++;
    }
}

/// <summary>
/// What both HultUI targets share: a headless session that paints frames into a recording
/// (<see cref="HeadlessOptions.RecordOnly"/>), a window of the viewport per grid, and a frame that
/// is one pass of the application's own frame loop (build, style, layout, the accessibility tree
/// when a reader listens, paint).
/// </summary>
abstract class HultTarget(HeadlessSession session) : IGridTarget
{
    private HeadlessWindow? _window;
    protected List<RowData> Items = [];
    protected GridSpec Spec;

    /// <summary>The grid's component, made for <see cref="Spec"/> over <see cref="Items"/>.</summary>
    protected abstract Component Make();

    /// <summary>The rows' list as it is on screen now.</summary>
    protected abstract VirtualListElement<RowData>? List { get; }

    public void Create(GridSpec spec)
    {
        Spec = spec;
        Items = spec.Rows.Make(spec.RowCount);
        var component = Make();
        _window = session.CreateWindow("grid", Viewport.Width, Viewport.Height);
        _window.SetRoot(Flex.Column().FlexGrow(1)
            .FontFamily(Viewport.FontFamily).FontSize(Viewport.FontSize)
            .Children(component.Mount()));
        session.PumpFrame();
    }

    public void Destroy()
    {
        _window?.Window.Close();
        _window = null;
        session.PumpFrame();
    }

    public void Frame() => Frames.Pump(session);

    public abstract void SetOffset(double x, double y);
    public abstract void InvalidateRows();

    /// <summary>
    /// What the crate's <c>invalidate_rows</c> asks for before each frame of
    /// <c>VerticalRowScrolls</c> and <c>ForcedStationaryVerticalLayouts</c>: "invalidate the measure
    /// of the rows presenter" (FerroUI), nothing (GPUI). Its like-for-like in HultUI is a layout
    /// of the list (<c>GRID_INVALIDATE=measure</c>); the default, as published on 2026-11-23,
    /// throws the rows away and makes them again (<see cref="VirtualListElement{T}.InvalidateRows"/>).
    /// </summary>
    protected static void TellRowsChanged(VirtualListElement<RowData>? list)
    {
        if (RemeasureOnly) list?.MarkLayoutDirty();
        else list?.InvalidateRows();
    }

    private static readonly bool RemeasureOnly = Environment.GetEnvironmentVariable("GRID_INVALIDATE") == "measure";
    public abstract void InsertRow(int index, RowData row);
    public abstract void RemoveRow(int index);
    public abstract void MoveRow(int from, int to);
    public abstract void Detach();
    public abstract void Attach();
    public abstract void SortNext();

    public int Checksum() => List?.Children.Count ?? 0;

    /// <summary>The grid's window, for <c>--shots</c>.</summary>
    public HeadlessWindow? Window => _window;

    /// <summary>A header that scrolls sideways with the rows, its scroll bar hidden.</summary>
    protected static ScrollViewElement HeaderScroller(Element header, Ref<ScrollViewElement> into)
    {
        var scroller = ScrollView.Horizontal();
        scroller.ShowScrollbarX = false;
        scroller.ShowScrollbarY = false;
        scroller.Flex.FlexShrink = 0;
        scroller.Children(header).WithRef(into);
        return scroller;
    }

    /// <summary>The width of every column together when all are fixed; 0 when one shares out
    /// the rest (the rows then fill the viewport).</summary>
    protected static float FixedWidth(List<ColumnDef> columns)
    {
        float total = 0;
        foreach (var c in columns)
        {
            if (c.Width.Kind != WidthKind.Pixels) return 0;
            total += c.Width.Value;
        }
        return total;
    }
}

/// <summary>
/// HultUI's <see cref="TableView{T}"/>: the column model (sortable, resizable, hideable columns,
/// a header with sort marks and resize grips, column state), its rows a
/// <see cref="VirtualListElement{T}"/> of <see cref="TableView{T}.Row"/>. The counterpart of
/// gpui-component's <c>DataTable</c> and of the TreeDataGrid. It realizes every column of a row:
/// it has no column virtualization. An edit is told the way the model tells its owner, with the
/// owner's rebuild (<c>MarkDirty</c>, the model's <c>onChanged</c>).
/// </summary>
sealed class TableViewTarget(HeadlessSession session) : HultTarget(session)
{
    private Grid? _grid;

    protected override Component Make() => _grid = new Grid(Spec, Items);

    protected override VirtualListElement<RowData>? List => _grid?.List.Current;

    public override void SetOffset(double x, double y)
    {
        if (List is not { } list) return;
        list.ScrollOffsetY = (float)y;
        if (list.ScrollOffsetX != (float)x)
        {
            list.ScrollOffsetX = (float)x;
            if (_grid!.Header.Current is { } header) header.ScrollOffsetX = (float)x;
        }
    }

    public override void InvalidateRows() => TellRowsChanged(List);

    public override void InsertRow(int index, RowData row) { Items.Insert(index, row); _grid!.Changed(); }
    public override void RemoveRow(int index) { Items.RemoveAt(index); _grid!.Changed(); }

    public override void MoveRow(int from, int to)
    {
        var row = Items[from];
        Items.RemoveAt(from);
        Items.Insert(to, row);
        _grid!.Changed();
    }

    public override void Detach() { _grid!.Attached = false; _grid.Changed(); }
    public override void Attach() { _grid!.Attached = true; _grid.Changed(); }

    /// <summary>The first sort is descending, as <c>SortThousandRows</c> flips before sorting.</summary>
    public override void SortNext()
    {
        var grid = _grid!;
        grid.Descending = !grid.Descending;
        grid.Table.SortBy("c0", grid.Descending ? SortDirection.Descending : SortDirection.Ascending);
    }

    /// <summary>The table's component, also shown in a real window (<c>--window</c>).</summary>
    public sealed class Grid : Component
    {
        private readonly List<RowData> _items;
        private readonly float _rowWidth;
        public readonly TableView<RowData> Table;
        public readonly Ref<VirtualListElement<RowData>> List = new();
        public readonly Ref<ScrollViewElement> Header = new();
        public bool Attached = true;
        public bool Descending;

        public Grid(GridSpec spec, List<RowData> items)
        {
            _items = items;
            var columns = spec.Columns.Columns();
            _rowWidth = FixedWidth(columns);
            Table = new TableView<RowData>(columns.Select((c, i) => new TableColumn<RowData>
            {
                Id = "c" + i,
                Header = c.Header,
                Text = c.Text,
                Width = c.Width.Kind == WidthKind.Pixels ? c.Width.Value : 120,
                Fill = c.Width.Kind == WidthKind.Star ? c.Width.Value : null,
                MinWidth = 0,
                Compare = c.Cell == CellKind.Id ? static (a, b) => a.Id.CompareTo(b.Id) : null,
            }), MarkDirty)
            {
                RowHeight = Viewport.RowHeight,
            };
        }

        public void Changed() => MarkDirty();

        public override Element Build()
        {
            if (!Attached) return BoxElement.New();
            var header = Table.Header();
            if (_rowWidth > 0) header.Width(Dimension.Px(_rowWidth));
            var body = Table.Body(_items);
            body.ShowScrollbarX = false;
            body.ShowScrollbarY = false;
            body.RowWidth = _rowWidth;
            body.FlexGrow(1).WithRef(List);
            return Flex.Column().FlexGrow(1).Children(HeaderScroller(header, Header), body);
        }
    }
}

/// <summary>
/// The least table HultUI makes: a header row and a <see cref="VirtualListElement{T}"/> of rows,
/// each a line of fixed-width text cells. No column model, no sorting UI, no resizing, no
/// selection. The counterpart of the <c>uniform_list</c> table of FerroUI's comparison, and like it
/// it virtualizes its columns itself: a row has only the cells of the columns on screen (a
/// binary search over the column edges), placed at their offset. A change of the columns on
/// screen builds the table again; an edit tells the list (<see cref="VirtualListElement{T}.InvalidateRows"/>).
/// </summary>
sealed class VirtualListTarget(HeadlessSession session) : HultTarget(session)
{
    private Grid? _grid;

    protected override Component Make() => _grid = new Grid(Spec, Items);

    protected override VirtualListElement<RowData>? List => _grid?.List.Current;

    public override void SetOffset(double x, double y)
    {
        if (List is not { } list) return;
        list.ScrollOffsetY = (float)y;
        if (list.ScrollOffsetX != (float)x)
        {
            list.ScrollOffsetX = (float)x;
            if (_grid!.Header.Current is { } header) header.ScrollOffsetX = (float)x;
            _grid.ScrolledTo((float)x);
        }
    }

    public override void InvalidateRows() => TellRowsChanged(List);

    public override void InsertRow(int index, RowData row) { Items.Insert(index, row); List?.InvalidateRows(); }
    public override void RemoveRow(int index) { Items.RemoveAt(index); List?.InvalidateRows(); }

    public override void MoveRow(int from, int to)
    {
        var row = Items[from];
        Items.RemoveAt(from);
        Items.Insert(to, row);
        List?.InvalidateRows();
    }

    public override void Detach() { _grid!.Attached = false; _grid.Changed(); }
    public override void Attach() { _grid!.Attached = true; _grid.Changed(); }

    public override void SortNext()
    {
        var grid = _grid!;
        grid.Descending = !grid.Descending;
        if (grid.Descending) Items.Sort(static (a, b) => b.Id.CompareTo(a.Id));
        else Items.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        List?.InvalidateRows();
    }

    /// <summary>The table's component, also shown in a real window (<c>--window</c>).</summary>
    public sealed class Grid : Component
    {
        private readonly float _viewportWidth;
        private readonly List<RowData> _items;
        private readonly List<ColumnDef> _columns;
        private readonly float[] _edges;          // _edges[i]: the left of column i; [^1] the total
        private readonly bool _fixed;             // every column a fixed width: virtualized
        private int _first, _end;                 // the columns on screen, [first, end)
        public readonly Ref<VirtualListElement<RowData>> List = new();
        public readonly Ref<ScrollViewElement> Header = new();
        public bool Attached = true;
        public bool Descending;

        /// <param name="viewportWidth">The width the columns on screen are found for.</param>
        public Grid(GridSpec spec, List<RowData> items, float viewportWidth = Viewport.Width)
        {
            _viewportWidth = viewportWidth;
            _items = items;
            _columns = spec.Columns.Columns();
            _fixed = FixedWidth(_columns) > 0;
            _edges = new float[_columns.Count + 1];
            for (int i = 0; i < _columns.Count; i++)
                _edges[i + 1] = _edges[i] + (_fixed ? _columns[i].Width.Value : 0);
            (_first, _end) = _fixed ? Range(0) : (0, _columns.Count);
        }

        public void Changed() => MarkDirty();

        /// <summary>The columns that reach into the viewport scrolled to <paramref name="x"/>.</summary>
        private (int First, int End) Range(float x)
        {
            int first = Math.Max(0, UpperBound(x) - 1);
            int end = Math.Min(_columns.Count, UpperBound(x + _viewportWidth - 0.001f));
            return (first, Math.Max(first + 1, end));
        }

        // The first edge index whose left is greater than x.
        private int UpperBound(float x)
        {
            int lo = 0, hi = _columns.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (_edges[mid] <= x) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        /// <summary>After a sideways scroll: when other columns are on screen, the table is built
        /// again with them (the header patched, the rows on screen made again).</summary>
        public void ScrolledTo(float x)
        {
            if (!_fixed) return;
            var range = Range(x);
            if (range == (_first, _end)) return;
            (_first, _end) = range;
            MarkDirty();
        }

        public override Element Build()
        {
            if (!Attached) return BoxElement.New();
            var header = Line(c => c.Header);
            header.Box.Height = Dimension.Px(Viewport.RowHeight);
            var list = VirtualListElement<RowData>.New()
                .Items(_items)
                .ItemHeight(Viewport.RowHeight)
                .RenderWith(Row);
            list.ShowScrollbarX = false;
            list.ShowScrollbarY = false;
            list.RowWidth = _fixed ? _edges[^1] : 0;
            list.FlexGrow(1).WithRef(List);
            return Flex.Column().FlexGrow(1).Children(HeaderScroller(header, Header), list);
        }

        private Element Row(RowData row) => Line(c => c.Text(row));

        /// <summary>The cells of the columns on screen, from the left of the first.</summary>
        private BoxElement Line(Func<ColumnDef, string> text)
        {
            var line = Flex.Row();
            line.Flex.AlignItems = AlignItems.Center;
            line.Flex.FlexShrink = 0;
            if (_fixed)
            {
                line.Box.Width = Dimension.Px(_edges[^1]);
                line.Box.Padding = new Thickness(0, 0, 0, _edges[_first]);
            }
            for (int i = _first; i < _end; i++)
            {
                var cell = TextElement.New(text(_columns[i]));
                cell.MaxLines = 1;
                cell.Overflow = TextOverflow.Clip;
                cell.Flex.FlexShrink = 0;
                if (_fixed) cell.Box.Width = Dimension.Px(_columns[i].Width.Value);
                else
                {
                    cell.Flex.FlexGrow = 1;
                    cell.Flex.FlexBasis = Dimension.Px(0);
                }
                line.AddChild(cell);
            }
            return line;
        }
    }
}
