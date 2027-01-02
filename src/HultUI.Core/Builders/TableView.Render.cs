using System.Globalization;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Builders;

public sealed partial class TableView<T>
{
    // The edge being moved, by a drag or picked up by a click: which column's, where the pointer was,
    // how wide the column was and the width it had been given (none: its own) when it was grabbed, and
    // which way makes it wider. Held here rather than on the grip, which a rebuild may patch into
    // another column's.
    private readonly EdgeDrag _edge = new();
    private string? _dragColumn;
    private float _dragFrom;
    private float _dragWidth;
    private float? _dragGiven;
    private float _dragSign;
    private Action<Element>? _gripLeft;

    /// <summary>How much a key or a choice in the header's menu widens or narrows a column.</summary>
    private const float WidthStep = 20f;

    private static readonly KeyChord WiderKey = new(KeyCode.Right, KeyModifiers.Ctrl);
    private static readonly KeyChord NarrowerKey = new(KeyCode.Left, KeyModifiers.Ctrl);

    // The live header row, for announcing the app's answer to a press from the pressed column's cell.
    private readonly Ref<Element> _headerRef = new();

    /// <summary>Whether Tab stops on the headers that do something: sort (Enter or Space), resize
    /// (Ctrl+Left and Ctrl+Right), move (with Shift), or open a menu (the Menu key or Shift+F10). On by
    /// default. Off for a list that owns Tab itself (a two-pane file manager switches panes): it offers the
    /// same another way, with <see cref="SortBy"/>, <see cref="SetWidth"/>, <see cref="FitWidth"/>,
    /// <see cref="MoveColumn"/> and <see cref="SetVisible"/>.</summary>
    public bool HeadersTakeFocus { get; set; } = true;

    /// <summary>
    /// The header row: each visible column's name on the table's grid, the sorted one with its
    /// mark. A press on a sortable header sorts by it (again: the other way; in
    /// <see cref="TableSortMode.External"/> mode, asks the app: <see cref="SortRequested"/>); dragging the grip
    /// at a fixed column's end resizes it, a click on the grip picks the edge up until the next click
    /// places it (Escape puts it back), and a double click puts the column's own width back. Dragging the
    /// header itself moves the column (<see cref="TableColumn{T}.CanMove"/>). A header's
    /// context menu makes its column wider, narrower or as wide as what it shows, moves it left or right, and lists the columns
    /// to show or hide; on the focused header Ctrl+Left and Ctrl+Right resize, and with Shift they move.
    /// </summary>
    public Element Header()
    {
        var header = new HeaderElement { Columns = Tracks(), Table = this };
        var visible = VisibleColumns;
        bool pastFill = false, movable = false;
        float frozenAt = 0f;
        for (int i = 0; i < visible.Count; i++)
        {
            var (first, last) = PlacesOf(i);
            movable |= first < last;
            var cell = HeaderCell(visible[i], pastFill, movable: first < last);
            cell.Table = this;
            cell.Place = i;
            cell.Last = i == visible.Count - 1;
            Freeze(cell, visible, i, ref frozenAt);
            header.AddChild(cell.GridColumn(i));
            pastFill |= visible[i].IsFill;
        }
        if (movable) TakeColumns(header);
        header.WithRef(_headerRef);
        return header;
    }

    /// <summary>Tells a reader the sort a press on a header brought (the table's own, or the app's
    /// once it has answered), from the pressed column's header cell (the row, when that column is hidden now).</summary>
    private void AnnounceSort(string columnId)
    {
        if (_headerRef.Current is { IsDetached: false } row)
            (HeaderOf(columnId) ?? row).Announce(SortSummary());
    }

    /// <summary>The live header cell of a column; null when it is not shown.</summary>
    private Element? HeaderOf(string columnId)
    {
        if (_headerRef.Current is not { IsDetached: false } row) return null;
        string automationId = "column-" + columnId;
        foreach (var child in row.Children)
            if (child.AutomationId == automationId) return child;
        return null;
    }

    /// <summary>A column's place among the ones shown, which its cells have in every row; -1 for one hidden.</summary>
    private int PlaceOf(string columnId)
    {
        var visible = VisibleColumns;
        for (int i = 0; i < visible.Count; i++)
            if (visible[i].Id == columnId) return i;
        return -1;
    }

    /// <summary>The rows' height, for <see cref="Body"/>.</summary>
    public float RowHeight { get; set; } = 28f;

    /// <summary>
    /// The rows: a virtual list of <paramref name="items"/> in the table's sort — in
    /// <see cref="TableSortMode.External"/> mode, or with <paramref name="sort"/> false, as given —
    /// each a <see cref="Row"/> of <see cref="RowHeight"/>, named for assistive technology by
    /// <see cref="RowLabel"/>. To a screen reader the list is a table
    /// (<see cref="AccessibilityRole.Table"/>), whose cells say their column's
    /// <see cref="TableColumn{T}.Text"/>. Selection, activation and anything else a row does are the app's
    /// to add to the list it gets back; an app that sorts its own rows passes them sorted and
    /// leaves <see cref="SortColumn"/> to say how.
    /// </summary>
    public VirtualListElement<T> Body(IReadOnlyList<T> items, bool sort = true)
    {
        var list = VirtualListElement<T>.New()
            .Items(sort ? Sort(items) : items)
            .RenderWith(Row)
            .AccessibleItemLabel(RowLabel)
            .ItemHeight(RowHeight);
        list.AccessibleColumns = Told();
        if (HasMovable()) TakeColumns(list);
        if (_editable)
        {
            TakeRows(list.Items);
            list.TableKey = _listKey ??= OnListKey;
            list.WithRef(_listRef);
        }
        return list;
    }

    /// <summary>
    /// The whole table as one virtual list, in place of <see cref="Header"/> placed above
    /// <see cref="Body"/>: the rows with the header as the list's own
    /// (<see cref="VirtualListElement{T}.Header"/>), each row at least <see cref="ColumnsWidth"/>
    /// wide (<see cref="VirtualListElement{T}.RowWidth"/>). The header stays at the top as the rows
    /// scroll down and moves sideways with them, however they are scrolled: the wheel, a bar, a
    /// reveal, a screen reader. A list narrower than the columns scrolls sideways; a wider one gives
    /// the room left to the fill columns. Selection, activation and the rest are the app's to add,
    /// as for <see cref="Body"/>.
    /// </summary>
    public VirtualListElement<T> List(IReadOnlyList<T> items, bool sort = true) =>
        Body(items, sort).Header(Header()).RowWidth(ColumnsWidth);

    /// <summary>The visible columns' widths added up (<see cref="WidthOf"/>; a fill column's minimum):
    /// how wide a row is at the least before the table scrolls sideways.</summary>
    public float ColumnsWidth
    {
        get
        {
            float width = 0f;
            foreach (var column in VisibleColumns) width += WidthOf(column);
            return width;
        }
    }

    /// <summary>
    /// One row's cells on the table's grid: each visible column's <see cref="TableColumn{T}.Cell"/>,
    /// or its <see cref="TableColumn{T}.Text"/> on one line. Use as a virtual list's template;
    /// the row's fill, selection and height stay with the list and the app.
    /// </summary>
    public Element Row(T item)
    {
        var row = new RowElement { Columns = Tracks(), Table = this, Item = item };
        if (_editable && EditTrigger == TableEditTrigger.DoubleClick) row.On(_rowDoubleClicked ??= OnRowDoubleClick);
        else if (_editable && EditTrigger == TableEditTrigger.Click) row.On(_rowClicked ??= OnRowClick);
        var edit = _edit is { } open && SameRow(open.Item, item) ? open : null;
        var visible = VisibleColumns;
        float frozenAt = 0f;
        for (int i = 0; i < visible.Count; i++)
        {
            var column = visible[i];
            CellElement cell;
            if (edit is not null && ReferenceEquals(column, edit.Column))
                cell = new EditCellElement(i, edit);
            else
            {
                cell = new CellElement(i) { Align = column.Align };
                cell.AddChild(column.Cell is { } build ? build(item) : CellText(column.Text?.Invoke(item) ?? "", column.Align));
            }
            Freeze(cell, visible, i, ref frozenAt);
            row.AddChild(cell.GridColumn(i));
        }
        return row;
    }

    /// <summary>
    /// A frozen column's cell (<see cref="TableColumn{T}.Frozen"/>), in a row or the header: held
    /// at the table's start, past the frozen columns before it, while the list it is in scrolls
    /// sideways; the list is its nearest scroll view and the row bounds it. <paramref name="frozenAt"/>
    /// moves on by the column's width. The last frozen column draws the rule at its end.
    /// </summary>
    private void Freeze(CellElement cell, IReadOnlyList<TableColumn<T>> visible, int i, ref float frozenAt)
    {
        var column = visible[i];
        if (!column.Frozen) return;
        cell.Frozen = true;
        cell.FrozenEdge = i + 1 == visible.Count || !visible[i + 1].Frozen;
        cell.Sticky(top: null, left: frozenAt);
        frozenAt += WidthOf(column);
    }

    /// <summary><paramref name="top"/> laid over <paramref name="under"/>: a header's fill or its
    /// tint under the pointer over a frozen cell's, which has to hide what scrolls under it.</summary>
    private static Color Over(Color top, Color under) =>
        top.A == 255 ? top
        : top.A == 0 ? under
        : Animation.Lerp.Color(under, new Color(top.R, top.G, top.B), top.A / 255f);

    /// <summary>
    /// A row's name for assistive technology: each column's header and value, the way a reader
    /// speaks a table row ("Name a.txt, Size 100"). For a virtual list's
    /// <see cref="VirtualListElement{T}.AccessibleLabel"/>. Columns with only a custom cell are
    /// left out, having no text to give.
    /// </summary>
    public string RowLabel(T item)
    {
        var parts = new List<string>(VisibleColumns.Count);
        foreach (var column in VisibleColumns)
            if (column.Text?.Invoke(item) is { Length: > 0 } text)
                parts.Add(parts.Count == 0 ? text : $"{column.Header} {text}");
        return string.Join(", ", parts);
    }

    private static TextElement CellText(string text, ColumnAlign align)
    {
        var label = TextElement.New(text);
        label.MaxLines = 1;
        label.Overflow = TextOverflow.Ellipsis;
        label.Inherited.TextAlign = AlignOf(align);
        label.Flex.FlexGrow = 1;
        label.Flex.FlexShrink = 1;
        return label;
    }

    private static TextAlign AlignOf(ColumnAlign align) => align switch
    {
        ColumnAlign.Center => TextAlign.Center,
        ColumnAlign.End => TextAlign.End,
        _ => TextAlign.Start,
    };

    /// <param name="pastFill">Whether a fill column comes before this one. The fixed columns
    /// after a fill are pinned to the table's end, so their end edges cannot follow a drag: they
    /// resize from the start edge, the divider they share with the fill.</param>
    /// <param name="movable">Whether it can be moved: it may be, and there is another place for it.</param>
    private HeaderCellElement HeaderCell(TableColumn<T> column, bool pastFill, bool movable)
    {
        int rank = RankOf(column.Id);
        bool sortable = CanSortBy(column);
        var cell = new HeaderCellElement { Align = column.Align, Sortable = sortable };
        cell.Role = AccessibilityRole.ColumnHeader;
        cell.AccessibleName = rank < 0 ? column.Header
            : _sortKeys.Length == 1 ? HultUIStrings.Current.TableHeaderSorted(column.Header, _sortKeys[rank].Direction)
            : HultUIStrings.Current.TableHeaderSorted(column.Header, _sortKeys[rank].Direction, rank + 1, _sortKeys.Length);
        cell.AutomationId = "column-" + column.Id;
        // Its own from build to build: the keyboard stays with a column when another is shown beside it.
        cell.Key = cell.AutomationId;

        var label = CellText(column.Header, column.Align);
        // The name, not the mark, gives way when the column is narrow.
        label.Flex.FlexGrow = 0;
        // The key's place is drawn by the mark, not added as text: a reader would hear "Size 2".
        var mark = new SortMarkElement
        {
            Direction = rank >= 0 ? _sortKeys[rank].Direction : null,
            Priority = rank >= 0 && _sortKeys.Length > 1 ? rank + 1 : 0,
        };
        // The mark sits after the name — before it in a right-aligned column, so the names of
        // numeric columns stay flush with their numbers.
        if (column.Align == ColumnAlign.End) cell.ReplaceChildren(mark, label);
        else cell.ReplaceChildren(label, mark);

        bool resizable = column.Resizable && !column.IsFill;
        bool menu = resizable || movable || _columns.Exists(c => c.CanHide);
        if (menu) cell.ContextMenuItems = () => HeaderMenu(column);
        if (sortable || menu)
        {
            cell.IsFocusable = HeadersTakeFocus;
            cell.ShowsFocusVisual = HeadersTakeFocus;
        }
        if (sortable)
        {
            cell.On<ClickEvent>(e =>
            {
                if (e.Target is GripElement) return;
                Activate(column, e.Modifiers);
            });
        }
        if (movable) MakeDraggable(cell, column);
        if (sortable || resizable || movable)
        {
            cell.On<KeyDownEvent>(e =>
            {
                if (!ReferenceEquals(e.Target, e.CurrentTarget)) return;
                bool right = MoveRightKey.Matches(e);
                if (movable && (right || MoveLeftKey.Matches(e)))
                {
                    // Stopped at the ends too, so the key does nothing else there.
                    MoveFromHeader(column.Id, PlaceOf(column.Id) + (right ? 1 : -1));
                    e.StopPropagation = true;
                    return;
                }
                bool wider = WiderKey.Matches(e);
                if (resizable && (wider || NarrowerKey.Matches(e)))
                {
                    ResizeFrom(e.CurrentTarget, column, WidthOf(column) + (wider ? WidthStep : -WidthStep));
                    e.StopPropagation = true;
                    return;
                }
                if (!sortable || e.Key is not (KeyCode.Enter or KeyCode.Space)) return;
                // No modifiers; Shift too where the app sorts, for its next key.
                var held = e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super | KeyModifiers.Shift);
                if (held != KeyModifiers.None && !(held == KeyModifiers.Shift && _sortMode == TableSortMode.External)) return;
                Activate(column, e.Modifiers);
                e.StopPropagation = true;
            });
        }

        if (resizable) cell.AddChild(Grip(column, atStart: pastFill));
        return cell;
    }

    /// <summary>A press on a sortable header: the table sorts by it, or, where the app sorts,
    /// asks it to.</summary>
    private void Activate(TableColumn<T> column, KeyModifiers modifiers)
    {
        if (_sortMode == TableSortMode.Internal)
        {
            SortBy(column.Id);
            AnnounceSort(column.Id);
        }
        else Request(column, null, modifiers, fromHeader: true);
    }

    /// <summary>The menu of <paramref name="column"/>'s header: its width, when it can be resized, its place,
    /// when it can be moved, and every column that can be hidden, checked when shown.</summary>
    private List<ContextMenuItem> HeaderMenu(TableColumn<T> column)
    {
        var items = new List<ContextMenuItem>();
        if (column.Resizable && !column.IsFill)
        {
            var words = HultUIStrings.Current;
            float width = WidthOf(column);
            ContextMenuItem Resize(string label, KeyChord? chord, bool disabled, Func<float?> to) => new()
            {
                Label = label,
                // Only where the keys work: on a header that takes the focus.
                Chord = HeadersTakeFocus ? chord : null,
                IsDisabled = disabled,
                Action = () => { if (to() is { } next) ResizeFrom(HeaderOf(column.Id), column, next); },
            };
            items.Add(Resize(words.ColumnWider, WiderKey, width >= column.MaxWidth, () => WidthOf(column) + WidthStep));
            items.Add(Resize(words.ColumnNarrower, NarrowerKey, width <= column.MinWidth, () => WidthOf(column) - WidthStep));
            items.Add(Resize(words.ColumnFit, null, false, () => ContentWidth(column)));
        }
        if (PlaceOf(column.Id) is >= 0 and var place && PlacesOf(place) is var (from, to) && from < to)
        {
            var words = HultUIStrings.Current;
            ContextMenuItem Move(string label, KeyChord chord, bool disabled, int by) => new()
            {
                Label = label,
                Chord = HeadersTakeFocus ? chord : null,
                IsDisabled = disabled,
                Action = () => MoveFromHeader(column.Id, PlaceOf(column.Id) + by),
            };
            if (items.Count > 0) items.Add(ContextMenuItem.Separator());
            items.Add(Move(words.MoveColumnLeft, MoveLeftKey, place == from, -1));
            items.Add(Move(words.MoveColumnRight, MoveRightKey, place == to, 1));
        }
        bool first = items.Count > 0;
        foreach (var shown in _columns)
        {
            if (!shown.CanHide) continue;
            if (first) items.Add(ContextMenuItem.Separator());
            first = false;
            string id = shown.Id;
            bool visible = IsVisible(shown);
            items.Add(new ContextMenuItem
            {
                Label = shown.Header,
                IsChecked = visible,
                Action = () => SetVisibleFromMenu(id, !visible),
            });
        }
        return items;
    }

    /// <summary>Resizes a column from its header, by a key or the menu, and says its width now: a column
    /// is no range to a reader, which would tell of it by itself.</summary>
    private void ResizeFrom(Element? header, TableColumn<T> column, float width)
    {
        // An edge that a click picked up is placed first, where it is.
        if (_dragColumn is not null) PlaceEdge();
        float before = WidthOf(column);
        if (Math.Clamp(width, column.MinWidth, column.MaxWidth) != before) SetWidth(column.Id, width);
        header?.Announce(HultUIStrings.Current.ColumnWidth(column.Header, (int)MathF.Round(WidthOf(column))));
    }

    /// <summary>Shows or hides a column. When its own header had the keyboard, the one now in its place
    /// takes it.</summary>
    private void SetVisibleFromMenu(string id, bool visible)
    {
        int place = PlaceOf(id);
        var host = HeaderOf(id) is { IsFocused: true } header ? header.OverlayHost : null;
        SetVisible(id, visible);
        host?.RequestPostFrameCallback(() =>
        {
            if (_headerRef.Current is { IsHosted: true, Children: { Count: > 0 } cells })
                cells[Math.Min(place, cells.Count - 1)].Focus();
        });
    }

    /// <summary>How wide a column has to be for its header and its cells in the rows on screen, padding
    /// included; null when nothing says.</summary>
    private float? ContentWidth(TableColumn<T> column)
    {
        int at = PlaceOf(column.Id);
        if (at < 0 || _headerRef.Current is not { IsHosted: true } header || TextMeasure.Context is not { } context) return null;
        var engine = new LayoutEngine(context);
        float width = 0f;
        void Take(RowElement row)
        {
            if (at < row.Children.Count && engine.MaxContentWidth(row.Children[at]) is var w && float.IsFinite(w))
                width = Math.Max(width, w);
        }
        Take((RowElement)header);
        // The rows are the list's, which the table does not hold: the nearest elements around the header
        // with rows of this table in them, for a header inside its list and for one above it.
        bool found = false;
        void Look(Element e, Element? but)
        {
            if (e is RowElement row)
            {
                if (!ReferenceEquals(row.Table, this) || row is HeaderElement) return;
                found = true;
                Take(row);
                return;
            }
            for (int i = 0; i < e.Children.Count; i++)
                if (!ReferenceEquals(e.Children[i], but)) Look(e.Children[i], null);
        }
        Element from = header;
        for (var e = header.Parent; e is not null && !found; e = e.Parent)
        {
            Look(e, from);
            from = e;
        }
        // Up to a whole unit: a label a fraction too narrow is cut with an ellipsis.
        return width > 0f ? MathF.Ceiling(width) : null;
    }

    private void MoveEdge(Point to)
    {
        _edge.Move(to);
        SetWidth(_dragColumn!, WidthAt(to), settled: false);
    }

    private float WidthAt(Point at) => _dragWidth + _dragSign * (at.X - _dragFrom);

    /// <summary>Leaves a picked-up edge where it is.</summary>
    private void PlaceEdge()
    {
        _edge.End();
        _dragColumn = null;
        Changed(settled: true);
    }

    /// <summary>Puts a picked-up edge back where the click found it.</summary>
    private void PutEdgeBack()
    {
        if (_dragColumn is not { } id) return;
        _edge.End();
        _dragColumn = null;
        if (_dragGiven is { } given) _widths[id] = given;
        else _widths.Remove(id);
    }

    /// <summary>A grip left the window: the edge goes back when it was the one picked up.</summary>
    private void GripLeft(Element grip)
    {
        if (!_edge.HasPickedUp(grip)) return;
        PutEdgeBack();
        // Not from here, inside the build that took it away, where the owner's own is dropped.
        grip.OverlayHost?.RequestPostFrameCallback(_onChanged);
    }

    private GripElement Grip(TableColumn<T> column, bool atStart)
    {
        string id = column.Id;
        var grip = new GripElement
        {
            AtStart = atStart,
            PickedUp = _dragColumn == id && _edge.IsPickedUp,
            Left = _gripLeft ??= GripLeft,
        };
        // The moves and the release are the held column's, whichever this one is by then.
        grip.On<PointerDownEvent>(e =>
        {
            // A second finger reaches the capture holder too (docs/design/POINTER-IDENTITY.md §2):
            // the edge follows the first.
            if ((e.Button != PointerEvent.LeftButton && !_edge.IsPickedUp) || !e.IsPrimary) return;
            e.StopPropagation = true;
            if (!_edge.Press(e.CurrentTarget, e))
            {
                // Picked up: the press that places it brings it along, which a finger's needs.
                MoveEdge(e.Position);
                return;
            }
            e.CapturePointer();
            _dragColumn = id;
            _dragFrom = e.Position.X;
            _dragWidth = WidthOf(column);
            _dragGiven = _widths.TryGetValue(id, out float given) ? given : null;
            // At the start edge, moving right makes the column narrower.
            _dragSign = atStart ? -1f : 1f;
        });
        grip.On<PointerMoveEvent>(e =>
        {
            if (_dragColumn is not null && e.IsPrimary) MoveEdge(e.Position);
        });
        grip.On<PointerUpEvent>(e =>
        {
            if (_dragColumn is not { } dragged || !e.IsPrimary) return;
            if (!_edge.Release(e))
            {
                _onChanged();   // a click picked it up: a build shows it so
                return;
            }
            _dragColumn = null;
            SetWidth(dragged, WidthAt(e.Position), settled: true);
        });
        // Escape puts a picked-up edge back. One the system took from a drag settles where it is, as a
        // release does.
        grip.On<PointerCancelEvent>(e =>
        {
            if (_dragColumn is not { } dragged || !e.IsPrimary) return;
            if (_edge.Cancel())
            {
                PutEdgeBack();
                _onChanged();
                return;
            }
            _dragColumn = null;
            SetWidth(dragged, WidthAt(e.Position), settled: true);
        });
        grip.On<DoubleClickEvent>(e =>
        {
            _widths.Remove(id);
            Changed(settled: true);
            e.StopPropagation = true;
        });
        return grip;
    }

    // ──── Elements ────

    /// <summary>A row of cells on the table's grid tracks.</summary>
    internal class RowElement : BoxElement
    {
        /// <summary>Whose row it is, for finding the rows on screen (<see cref="ContentWidth"/>).</summary>
        public TableView<T>? Table;

        /// <summary>The row's item; none for the header.</summary>
        public T Item = default!;

        public GridTrack[] Columns
        {
            set
            {
                Grid.ColumnTemplate = value;
                Grid.RowTemplate = [GridTrack.Fr(1)];
            }
        }

        public RowElement()
        {
            Flex.FlexShrink = 0;
        }

        // Its tracks are grid styles, compared by the base; whose it is lays nothing out.
        private protected override bool PatchMarksOwnLayout => GetType() == typeof(RowElement);

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is not RowElement row) return;
            Table = row.Table;
            Item = row.Item;
        }
    }

    /// <summary>The header row: the grid, its rule underneath, its fill and its text style.</summary>
    internal sealed class HeaderElement : RowElement
    {
        // Its height and rule are the theme's, compared on a themed twin.
        private protected override bool PatchMarksOwnLayout => true;
        private protected override bool PatchThemesTwin => true;

        protected internal override void ApplyTheme(Theme theme)
        {
            var t = theme.Table;
            var box = BoxRead;
            var height = Dimension.Px(t.HeaderHeight);
            var rule = new Thickness(0, 0, 1, 0);
            if (box.Height != height || box.BorderWidth != rule)
            {
                Box.Height = height;
                Box.BorderWidth = rule;
                MarkLayoutDirty();
            }
            BackgroundColor = t.HeaderBackground ?? Color.Transparent;
            BorderColor = t.Divider ?? theme.Border;
            Inherited.TextColor = t.HeaderText ?? theme.Secondary;
            Inherited.FontSize = t.HeaderFontSize;
            Inherited.FontWeight = t.HeaderFontWeight;
            Inherited.LetterSpacing = t.HeaderLetterSpacing;
        }
    }

    /// <summary>A cell: the theme's padding, its content centred down the row and placed across
    /// it by the column's alignment.</summary>
    internal class CellElement : BoxElement
    {
        public ColumnAlign Align;
        /// <summary>In a frozen column: filled, so what scrolls under it is hidden.</summary>
        public bool Frozen;
        /// <summary>In the last frozen column: a rule at its end, where the rest scrolls under.</summary>
        public bool FrozenEdge;
        private protected Color FrozenFill;
        private Color _rule;

        /// <param name="column">Its column's place among those shown.</param>
        public CellElement(int column) : this() => SetAccessibleColumn(column);

        private protected CellElement()
        {
            Flex.Direction = FlexDirection.Row;
            Flex.AlignItems = AlignItems.Center;
            Flex.FlexShrink = 1;
            Box.OverflowX = Overflow.Hidden;
        }

        private protected virtual Thickness PaddingIn(TableTheme theme) => theme.CellPadding;

        // Its padding and placement are the theme's and its alignment's, compared on a themed twin
        // (which carries the incoming alignment).
        private protected override bool PatchMarksOwnLayout => GetType() == typeof(CellElement);
        private protected override bool PatchThemesTwin => GetType() == typeof(CellElement);

        protected internal override void ApplyTheme(Theme theme)
        {
            var t = theme.Table;
            if (t.CellFontSize is { } size && this is not HeaderCellElement) Inherited.FontSize = size;
            var justify = Align switch
            {
                ColumnAlign.Center => JustifyContent.Center,
                ColumnAlign.End => JustifyContent.FlexEnd,
                _ => JustifyContent.FlexStart,
            };
            var padding = PaddingIn(t);
            if (BoxRead.Padding != padding || FlexRead.JustifyContent != justify)
            {
                Box.Padding = padding;
                Flex.JustifyContent = justify;
                MarkLayoutDirty();
            }
            FrozenFill = t.FrozenBackground ?? theme.Background;
            _rule = t.Divider ?? theme.Border;
            BackgroundColor = Frozen ? FrozenFill : Color.Transparent;
        }

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is CellElement cell)
            {
                Align = cell.Align;
                Frozen = cell.Frozen;
                FrozenEdge = cell.FrozenEdge;
            }
        }

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            if (!FrozenEdge) return;
            // Down the whole cell, so the rule runs unbroken from the header to the last row.
            var box = Layout.AbsoluteBorderBox;
            float x = MathF.Round(box.Right) - 0.5f;
            ctx.DrawLine(new Point(x, box.Y), new Point(x, box.Bottom), _rule, 1f);
        }
    }

    /// <summary>A header cell: a cell that lights under the pointer when it sorts, with a mark
    /// between it and the next.</summary>
    internal sealed class HeaderCellElement : CellElement
    {
        public bool Sortable;
        /// <summary>The last column has no neighbour to be divided from.</summary>
        public bool Last;
        /// <summary>Whose header it is in, and its place there: a header dragged between two is marked by one of
        /// them.</summary>
        public TableView<T>? Table;
        public int Place;
        private Color _hover, _divider, _fill, _dropMark;
        private bool _dividers;

        public HeaderCellElement()
        {
            Flex.Gap = 4f;
            // No clip: the grip sits in the padding at the end, which a clip to the content box
            // cuts out of reach. The name ellipsizes on its own.
            Box.OverflowX = Overflow.Visible;
            AddHoverStyle(static e => ((HeaderCellElement)e).Lit());
        }

        private void Lit()
        {
            if (Sortable) BackgroundColor = Frozen ? Over(_hover, _fill) : _hover;
        }

        // A cell's geometry, compared on a themed twin; what it copies below is paint and cursor.
        private protected override bool PatchMarksOwnLayout => true;
        private protected override bool PatchThemesTwin => true;

        protected internal override void ApplyTheme(Theme theme)
        {
            base.ApplyTheme(theme);
            var t = theme.Table;
            _hover = t.HeaderHoverBackground ?? theme.SurfaceVariant;
            _divider = t.Divider ?? theme.Border;
            _dropMark = theme.Primary;
            _dividers = t.ColumnDividers;
            Inherited.Cursor = Sortable ? CursorType.Pointer : CursorType.Default;
            // A frozen header cell is the header's fill over the frozen fill; any other shows the
            // header's own through it.
            _fill = Over(t.HeaderBackground ?? Color.Transparent, FrozenFill);
            BackgroundColor = Frozen ? _fill : Color.Transparent;
            RefreshInteractionAfterPatch();
        }

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is HeaderCellElement cell)
            {
                Sortable = cell.Sortable;
                Last = cell.Last;
                Table = cell.Table;
                Place = cell.Place;
            }
        }

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            var box = Layout.AbsoluteBorderBox;
            if (Table is { _dropGap: >= 0 and var gap } table && gap == (table._dropMarkAtEnd ? Place + 1 : Place))
            {
                const float width = 2f;
                ctx.DrawRect(new Rect(table._dropMarkAtEnd ? box.Right - width : box.X, box.Y, width, box.Height), _dropMark);
                return;
            }
            // The last frozen column has its rule; the mark would be drawn over it.
            if (!_dividers || Last || FrozenEdge) return;
            // A short mark at the cell's end, a third of its height in from top and bottom.
            float inset = box.Height / 3f;
            float x = MathF.Round(box.Right) - 0.5f;
            ctx.DrawLine(new Point(x, box.Y + inset), new Point(x, box.Bottom - inset), _divider, 1f);
        }
    }

    /// <summary>The ▲ or ▼ by the sorted column's name, and the key's place (1, 2, 3) after it
    /// when the rows are sorted by several; takes no room when the column is not sorted.</summary>
    internal sealed class SortMarkElement : Element
    {
        public SortDirection? Direction;
        /// <summary>The key's place, from 1, when there are several keys; 0 draws none.</summary>
        public int Priority;
        private string? _priorityText;
        private Color _color;

        public SortMarkElement() => Flex.FlexShrink = 0;

        // Its patch marks layout when the direction or the place, all it measures, changes.
        private protected override bool PatchMarksOwnLayout => true;

        protected internal override void ApplyTheme(Theme theme) =>
            _color = theme.Table.SortMark ?? theme.Table.HeaderText ?? theme.Secondary;

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is not SortMarkElement mark) return;
            if (mark.Direction != Direction)
            {
                Direction = mark.Direction;
                MarkLayoutDirty();
            }
            if (mark.Priority != Priority)
            {
                Priority = mark.Priority;
                _priorityText = null;
                MarkLayoutDirty();
            }
        }

        internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
        {
            if (Direction is null) return new Size(0, 0);
            if (Priority == 0) return new Size(8, 8);
            _priorityText ??= Priority.ToString(CultureInfo.InvariantCulture);
            var t = ctx.MeasureText(_priorityText, ResolvedInherited, float.PositiveInfinity, 1);
            return new Size(8 + 2 + t.Width, Math.Max(8, t.Height));
        }

        internal override float MeasureMaxContentWidth(IMeasureContext ctx) =>
            MeasureContent(LayoutSpace.Unbounded, LayoutSpace.Unbounded, ctx).Width;

        public override void Render(IRenderContext ctx)
        {
            if (Direction is not { } direction) return;
            var box = Layout.AbsoluteContentBox;
            // The chevron in the first 8 px: with no place drawn that is the whole box, as before.
            float cx = box.X + 4f, cy = box.Y + box.Height / 2f;
            float half = 3.5f, rise = direction == SortDirection.Ascending ? -1.75f : 1.75f;
            // A stroked chevron: up for ascending, down for descending.
            var left = new Point(cx - half, cy - rise);
            var tip = new Point(cx, cy + rise);
            var right = new Point(cx + half, cy - rise);
            ctx.DrawLine(left, tip, _color, 1.25f);
            ctx.DrawLine(tip, right, _color, 1.25f);
            if (Priority > 0)
            {
                _priorityText ??= Priority.ToString(CultureInfo.InvariantCulture);
                ctx.DrawText(_priorityText, new Rect(box.X + 10, box.Y, box.Width - 10, box.Height),
                    ResolvedInherited, TextOverflow.Clip, 1);
            }
        }
    }

    /// <summary>The grab area at a fixed column's end — or its start, past a fill column —
    /// inside the column: the neighbouring header cell would take a press on any part of it
    /// hanging over the edge.</summary>
    internal sealed class GripElement : BoxElement
    {
        public bool AtStart;
        /// <summary>A click picked the edge up: a line along it, in the focus ring's colour.</summary>
        public bool PickedUp;
        /// <summary>Told when it leaves the window.</summary>
        public Action<Element>? Left;
        private Color _line;

        public GripElement()
        {
            Position.Type = PositionType.Absolute;
            Position.Top = Dimension.Px(0);
            // Top and bottom together do not stretch an absolute box; the height does.
            Box.Height = Dimension.Percent(100);
            ExtendsHitArea = true;
            Inherited.Cursor = CursorType.ColResize;
        }

        // Its width and place are the theme's and its end's, compared on a themed twin (which
        // carries the incoming end).
        private protected override bool PatchMarksOwnLayout => true;
        private protected override bool PatchThemesTwin => true;

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is not GripElement grip) return;
            AtStart = grip.AtStart;
            PickedUp = grip.PickedUp;
            Left = grip.Left;
        }

        protected override void OnUnmounted()
        {
            base.OnUnmounted();
            Left?.Invoke(this);
        }

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            if (!PickedUp) return;
            const float width = 2f;
            var box = Layout.AbsoluteBorderBox;
            ctx.DrawRect(new Rect(AtStart ? box.X : box.Right - width, box.Y, width, box.Height), _line);
        }

        protected internal override void ApplyTheme(Theme theme)
        {
            _line = theme.FocusRing;
            var t = theme.Table;
            var width = Dimension.Px(t.ResizeGrip);
            var pos = PositionRead;
            // Placed from the cell's content box; out through its padding to the real edge.
            var edge = Dimension.Px(AtStart ? -t.CellPadding.Left : -t.CellPadding.Right);
            if (BoxRead.Width == width && (AtStart ? pos.Left : pos.Right) == edge) return;
            Box.Width = width;
            if (AtStart) Position.Left = edge;
            else Position.Right = edge;
            MarkLayoutDirty();
        }
    }
}
