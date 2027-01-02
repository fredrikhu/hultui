using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

// The order of the columns: moved by a drag of a header, by its menu, by Ctrl+Shift+Left and Right, and by code.
public sealed partial class TableView<T>
{
    private static readonly KeyChord MoveLeftKey = new(KeyCode.Left, KeyModifiers.Ctrl | KeyModifiers.Shift);
    private static readonly KeyChord MoveRightKey = new(KeyCode.Right, KeyModifiers.Ctrl | KeyModifiers.Shift);

    private const string DragKey = "HultUI.TableView.Column";

    /// <summary>What a dragged header carries: only the table it is from takes it.</summary>
    private sealed record ColumnDrag(TableView<T> Table, string ColumnId);

    // The gap between the columns shown that a dragged one would go in (before the column at that place), and
    // whether the mark for it is at the end of the column before it. -1 while there is none. Drawn by the
    // header's cells, which ask for it as they draw.
    private int _dropGap = -1;
    private bool _dropMarkAtEnd;

    // Where each column shown can go; made again when others are shown or in another order.
    private (int First, int Last)[]? _places;

    private Action<DragOverEvent>? _dragOver;
    private Action<DropEvent>? _drop;
    private Action<DragLeaveEvent>? _dragLeave;

    /// <summary>
    /// Moves a column to <paramref name="place"/> among the columns shown, from 0, as the user does from its
    /// header. It goes as far that way as it can: not past a column that stays where it is
    /// (<see cref="TableColumn{T}.CanMove"/>), nor out of the frozen columns or in among them. A column that
    /// is hidden or stays where it is does not move.
    /// </summary>
    public void MoveColumn(string id, int place)
    {
        int from = PlaceOf(id);
        if (from < 0) return;
        var (first, last) = PlacesOf(from);
        place = Math.Clamp(place, first, last);
        if (place == from) return;
        // An edge that a click picked up is placed first, where it is.
        if (_dragColumn is not null) PlaceEdge();
        var column = VisibleColumns[from];
        int to = _columns.IndexOf(VisibleColumns[place]);
        // Taken out, those after it stand one nearer: it lands after the one it passed going right, before it going left.
        _columns.Remove(column);
        _columns.Insert(to, column);
        ShownChanged();
        Changed(settled: true);
    }

    /// <summary>The places among the columns shown that the one at <paramref name="place"/> can be moved to,
    /// its own among them.</summary>
    private (int First, int Last) PlacesOf(int place) => (_places ??= Places())[place];

    /// <summary><see cref="PlacesOf"/> for every column shown. Those that can be moved past each other stand side by
    /// side, the hidden ones among them: a hidden column that stays where it is keeps them apart too.</summary>
    private (int First, int Last)[] Places()
    {
        var visible = VisibleColumns;
        var places = new (int First, int Last)[visible.Count];
        int at = 0, first = 0;
        for (int i = 0; i < _columns.Count; i++)
        {
            if (i > 0 && !(_columns[i].CanMove && Passable(_columns[i - 1], _columns[i]))) first = at;
            if (at == visible.Count || !ReferenceEquals(_columns[i], visible[at])) continue;
            for (int k = first; k <= at; k++) places[k] = (first, at);
            at++;
        }
        return places;
    }

    /// <summary>Whether any column shown has another place to go.</summary>
    private bool HasMovable()
    {
        foreach (var (first, last) in _places ??= Places())
            if (first < last) return true;
        return false;
    }

    /// <summary>Whether <paramref name="column"/>, which can be moved, can be moved past <paramref name="other"/>.</summary>
    private static bool Passable(TableColumn<T> other, TableColumn<T> column) => other.CanMove && other.Frozen == column.Frozen;

    /// <summary>Other columns are shown, or in another order.</summary>
    private void ShownChanged()
    {
        _visible = null;
        _places = null;
        _told = null;
    }

    /// <summary>The ids of all the columns in the order they are in; empty while that is the app's own.</summary>
    private List<string> SavedOrder() =>
        _columns.SequenceEqual(_declared) ? [] : _columns.ConvertAll(column => column.Id);

    /// <summary>Puts the columns in a saved order as far as they can be moved. One it does not name, new in this
    /// version of the app, goes after the column it was made after.</summary>
    private void RestoreOrder(IReadOnlyList<string>? order)
    {
        _columns.Clear();
        if (order is not { Count: > 0 })
        {
            _columns.AddRange(_declared);
            return;
        }
        for (int i = 0; i < _declared.Length;)
        {
            // The columns that can be moved past each other, which stand side by side.
            int end = i + 1;
            if (_declared[i].CanMove)
                while (end < _declared.Length && Passable(_declared[end], _declared[i])) end++;
            int start = _columns.Count;
            var run = _declared.AsSpan(i, end - i);
            foreach (var id in order)
                foreach (var column in run)
                    if (column.Id == id && !_columns.Contains(column)) _columns.Add(column);
            for (int k = 0; k < run.Length; k++)
                if (!_columns.Contains(run[k]))
                    _columns.Insert(k == 0 ? start : _columns.IndexOf(run[k - 1]) + 1, run[k]);
            i = end;
        }
    }

    /// <summary>Moves a column from its header, by a drop, a key or the menu: a reader hears where it is now, and
    /// it is brought into view in a table that scrolls sideways.</summary>
    private void MoveFromHeader(string id, int place)
    {
        int from = PlaceOf(id);
        if (from < 0) return;
        var host = _headerRef.Current?.OverlayHost;
        MoveColumn(id, place);
        if (PlaceOf(id) == from) return;
        // Once the app has rebuilt the table.
        host?.RequestPostFrameCallback(() =>
        {
            if (PlaceOf(id) is not (>= 0 and var at)) return;
            HeaderOf(id)?.Announce(HultUIStrings.Current.ColumnMoved(VisibleColumns[at].Header, at + 1, VisibleColumns.Count));
            RevealColumn(at);
        });
    }

    /// <summary>Scrolls the list the header is in sideways, by the least, for a column to be in view, clear of
    /// the frozen ones.</summary>
    private void RevealColumn(int place)
    {
        if (ListOfHeader() is not { } list) return;
        float view = list.Layout.AbsoluteContentBox.Width;
        float to = Told().RevealOffset(place, Math.Max(view, ColumnsWidth), view, list.ScrollOffsetX);
        if (to != list.ScrollOffsetX) list.ScrollOffsetX = Math.Max(0f, to);
    }

    /// <summary>The list that has the header as its own (<see cref="List"/>); null for a header above its list.</summary>
    private ScrollViewElement? ListOfHeader()
    {
        if (_headerRef.Current is not { IsHosted: true } header) return null;
        for (var e = header.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement view) return view.InHeader(header) ? view : null;
        return null;
    }

    // ──── Dragging a header ────

    /// <summary>Lets the header cell of a column that has somewhere to go be dragged there.</summary>
    private void MakeDraggable(HeaderCellElement cell, TableColumn<T> column)
    {
        cell.Draggable = true;
        cell.On<DragStartEvent>(e =>
        {
            e.DragData.Set(DragKey, new ColumnDrag(this, column.Id));
            e.DragVisual = new DraggedHeaderElement(column.Header, column.Align, HeaderOf(column.Id)?.Layout.AbsoluteBorderBox ?? default);
        });
        cell.On<DragEndEvent>(_ => ShowGap(-1, false));
    }

    /// <summary>Takes a dragged header on the header row and on the rows under it: a hand that moves along the
    /// header wanders off it.</summary>
    private void TakeColumns(Element target)
    {
        target.On(_dragOver ??= OnDragOver);
        target.On(_drop ??= OnDrop);
        target.On(_dragLeave ??= OnDragLeave);
    }

    private bool IsOurs(DragDropEvent e, out string id)
    {
        id = "";
        if (!e.DragData.TryGet<ColumnDrag>(DragKey, out var drag) || !ReferenceEquals(drag!.Table, this)) return false;
        id = drag.ColumnId;
        return true;
    }

    private void OnDragOver(DragOverEvent e)
    {
        if (!IsOurs(e, out var id)) return;
        e.Accepted = true;
        e.StopPropagation = true;
        // Scrolled first, so the mark is where the drop that may follow at once will go.
        EdgeScroll(e.Position.X);
        if (PlaceOf(id) is not (>= 0 and var from)) return;
        var (gap, first) = GapAt(from, e.Position.X);
        if (gap == from || gap == from + 1) ShowGap(-1, false);
        else ShowGap(gap, atEnd: gap > first);
    }

    private void OnDrop(DropEvent e)
    {
        if (!IsOurs(e, out var id)) return;
        e.StopPropagation = true;
        ShowGap(-1, false);
        if (PlaceOf(id) is not (>= 0 and var from)) return;
        var (gap, _) = GapAt(from, e.Position.X);
        MoveFromHeader(id, gap > from ? gap - 1 : gap);
    }

    // A leave bubbles from whatever the drag left, a cell or a row too: over another of them the mark is shown again.
    private void OnDragLeave(DragLeaveEvent e)
    {
        if (IsOurs(e, out _)) ShowGap(-1, false);
    }

    /// <summary>The gap nearest to <paramref name="x"/>, of those the column at <paramref name="from"/> can go in: before the first
    /// header whose middle the pointer has not passed. With the first of those gaps.</summary>
    private (int Gap, int First) GapAt(int from, float x)
    {
        var (first, last) = PlacesOf(from);
        if (_headerRef.Current is not { IsHosted: true } header || header.Children.Count <= last) return (from, first);
        var cells = header.Children;
        // Over the frozen columns, the nearest gap in view, not one scrolled under them.
        if (!VisibleColumns[from].Frozen && first > 0 && VisibleColumns[first - 1].Frozen)
            x = Math.Max(x, cells[first - 1].WindowBorderBox.Right);
        for (int i = first; i <= last; i++)
        {
            var box = cells[i].WindowBorderBox;
            if (x < box.X + box.Width / 2f) return (i, first);
        }
        return (last + 1, first);
    }

    private void EdgeScroll(float x)
    {
        if (ListOfHeader() is not { } list) return;
        const float edge = 24f, step = 12f;
        var box = list.WindowBorderBox;
        float by = x < box.X + edge ? -step : x > box.Right - edge ? step : 0f;
        if (by != 0f) list.ScrollBy(by, 0f);
    }

    private void ShowGap(int gap, bool atEnd)
    {
        if (_dropGap == gap && _dropMarkAtEnd == atEnd) return;
        _dropGap = gap;
        _dropMarkAtEnd = atEnd;
        _headerRef.Current?.MarkPaintDirty();
    }

    /// <summary>Where the insertion mark is while a header is dragged, for tests: the gap, or -1.</summary>
    internal int ShownDropGap => _dropGap;

    /// <summary>What follows the pointer: the header cell with a fill of its own, as the live one shows the
    /// header's through it.</summary>
    private sealed class DraggedHeaderElement : BoxElement
    {
        public DraggedHeaderElement(string header, ColumnAlign align, Rect live)
        {
            Flex.Direction = FlexDirection.Row;
            Flex.AlignItems = AlignItems.Center;
            if (live.Width > 0f) Box.Width = live.Width;
            if (live.Height > 0f) Box.Height = live.Height;
            AddChild(CellText(header, align));
        }

        protected internal override void ApplyTheme(Theme theme)
        {
            var t = theme.Table;
            Box.Padding = t.CellPadding;
            Box.BorderWidth = new Thickness(1f);
            BackgroundColor = Over(t.HeaderHoverBackground ?? theme.SurfaceVariant, theme.Background);
            BorderColor = t.Divider ?? theme.Border;
            Inherited.TextColor = t.HeaderText ?? theme.Secondary;
            Inherited.FontSize = t.HeaderFontSize;
            Inherited.FontWeight = t.HeaderFontWeight;
            Inherited.LetterSpacing = t.HeaderLetterSpacing;
        }
    }
}
