using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;

namespace HultUI.Core.Elements;

/// <summary>
/// Virtualized list element that only materializes elements for visible items.
/// Uses a fixed item height for efficient offset calculation and element recycling, in rows,
/// or in columns (<see cref="Flow"/>).
/// Extends ScrollViewElement to reuse scroll rendering, hit testing, and scrollbar UI.
/// </summary>
public sealed class VirtualListElement<T> : ScrollViewElement, IAccessibleItemSource, IAccessibleItemSections
{
    private IReadOnlyList<T> _items = [];
    private float _itemHeight = 40f;
    private Func<T, Element>? _itemTemplate;
    // Rows that depend only on their item and whether it is selected, opt-in. Null means every
    // patch realizes the visible rows again from _itemTemplate, as it always has.
    private Func<T, bool, Element>? _itemRowTemplate;
    // Rows that depend only on their item and its ListItemState (selected, current), opt-in; kept
    // like item rows.
    private Func<T, ListItemState, Element>? _itemStateTemplate;
    // The current item: the keyboard's cursor, apart from the selection. -1 for none.
    private int _currentIndex = -1;

    // Column flow (Flow): items fill a column of _rowsPerColumn cells, ColumnWidth wide, then the
    // next column; worked out from the viewport's height in UpdateScrollExtent.
    private ListFlow _flow;
    private float _columnWidth = 200f;
    private int _rowsPerColumn = 1;
    // Row flow only: rows at least this wide, scrolled sideways by the list itself; 0 is the viewport's.
    private float _rowWidth;
    // A reveal by index in column flow, asked before the list knew its rows per column; -1 for none.
    // Held here, not in ScrollViewElement: only the list knows the column an index lands in.
    private int _pendingColumnReveal = -1;

    private const string ColumnsHaveOneHeight =
        "A list in ListFlow.Columns has one ItemHeight; ItemHeightFor is not supported there.";
    private const string ColumnsHoldNoRow =
        "A list in ListFlow.Columns holds no sticky rows; StickyRowFor is not supported there.";
    private const string ColumnsHoldNoHeader =
        "A list in ListFlow.Columns has no header; Header is supported in ListFlow.Rows.";

    // The header (Header), in the box that holds it at the top of the viewport, the last of the
    // children while there is one. Content space puts it at the top: the rows start below it, at
    // _headerHeight, its height as last laid out.
    private Element? _header;
    private ListHeaderHost? _headerHost;
    private float _headerHeight;

    /// <summary>Whether realized rows are kept across rebuilds: with <see cref="ItemRowTemplate"/>
    /// or <see cref="ItemStateTemplate"/>, which promise a row shows only its item and state.</summary>
    private bool KeepsRows => _itemRowTemplate is not null || _itemStateTemplate is not null;

    // Variable row heights, opt-in. Null means every row is _itemHeight and every path below
    // takes the original uniform arithmetic — existing lists are untouched.
    private Func<T, int, float>? _itemHeightFor;
    // Prefix sums: _offsets[i] is the Y of row i, _offsets[Count] the total height. One O(n)
    // pass per invalidation buys O(log n) scroll-offset lookups and O(1) row positions, which
    // is what lets a list of unequal rows stay as cheap to scroll as a uniform one.
    private float[]? _offsets;
    // The arrays the offsets are worked out in, kept: the last ones worked out (what _offsets is
    // while they are current) and a spare of the same length. An owner rebuilt per key hands the
    // list a new height function every build, and working its heights out into a new array cost
    // 4(n + 1) bytes a patch, twice after InvalidateRows, on the large object heap past 21,250
    // rows. They are worked out into the spare, compared with the last ones, and swapped in only
    // when one moved (EnsureOffsets).
    private float[]? _offsetsLast;
    private float[]? _offsetsSpare;

    // Sticky rows, opt-in (StickyRowFor). Null means no row is held and no path below does any of
    // this. The sticky rows' indices, ascending, are the first _stickyCount of _stickyRows, worked
    // out with one O(n) pass per invalidation, as the offsets are, and found by binary search: a
    // frame asks for the row to hold, and walking up to it costs a section's length.
    private Func<T, int, bool>? _stickyRowFor;
    private int[] _stickyRows = [];
    private int _stickyCount;
    private bool _stickyRowsCurrent;
    // The row held above the window of rows, realized with them, or -1: none is, because no row
    // is held or the held row is in the window. Children[1] when there is one, with what it
    // leaves between it and the window after it, so the flow still puts every row where it goes.
    private int _heldRow = -1;
    private BoxElement? _heldGap;

    /// <summary>
    /// Optional accessible label for an item, used by assistive tech to name each
    /// row. Should read cheaply from item data — it may be called for every item.
    /// Falls back to <c>item?.ToString()</c> when unset.
    /// <para>On item rows (<see cref="ItemRowTemplate"/>) the list keeps each item's label
    /// while the item at its index is equal to the one it was made from and this is the same
    /// delegate: the accessibility tree asks for every item's label each time it is built, and
    /// a label made on every ask is a string per item per tree. The label reads its item and
    /// nothing else: the rows made again (<see cref="InvalidateRows"/>, another theme, another
    /// display scale) keep the labels. A label that reads other state is given as a new delegate
    /// when that state changes, which makes every label again and tells a reader the ones that
    /// changed at the next frame; a lambda that captures that state is a new delegate each
    /// build, and keeps nothing.</para>
    /// </summary>
    public Func<T, string?>? AccessibleLabel
    {
        get => _accessibleLabel;
        set
        {
            if (ReferenceEquals(_accessibleLabel, value)) return;
            _accessibleLabel = value;
            if (_labels is null) return;
            // A reader was given labels made by the delegate before. The frame's walk names each item
            // again, which tells those that changed: a new delegate may come with no row made again.
            _labels = null;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        }
    }
    private Func<T, string?>? _accessibleLabel;

    // Item rows only: the label each index was named with and the item it was made from. Kept
    // while that item stays equal (EqualityComparer<T>.Default) and the delegate is the same, also
    // when the rows are made again (InvalidateRows, a theme, a scale); new Items and another
    // delegate let them all go. A patch that finds another item at an index lets its label go and
    // asks the frame's walk (KeepUnchangedRows).
    private ItemLabel[]? _labels;

    private readonly record struct ItemLabel(T Item, string? Label, bool Made);

    /// <summary>
    /// Set when one item is a <i>row of controls</i> rather than one thing — a wrap grid
    /// driven through this list, where each row holds several cards and every card is its
    /// own button.
    ///
    /// <para>Off (the default), the list publishes one <c>ListItem</c> per item, named by
    /// <see cref="AccessibleLabel"/>, including the items it has not realized — which is
    /// right for a list and wrong for a grid, where it would replace a row's buttons with
    /// a single node named after all of them. On, the accessibility tree walks the
    /// realized rows instead, so each card appears with its own name, role and automation
    /// id, exactly as it would outside a list. The trade is that off-screen rows are not
    /// in the tree; they enter it as they realize, the same way a scroll view's content
    /// does. A listening reader gets the rows of a mount in that frame's tree, and those of a
    /// change or a scroll with the layout refresh: in the frame of the change, or within
    /// its 100 ms when one came just before.</para>
    /// <para>Off, a row with a control in it needs nothing from the app: the row that holds the
    /// keyboard focus is read through its elements, under its item's node, for as long as it
    /// holds it.</para>
    /// <para>On, the cursor's row (<see cref="CurrentIndex"/>, else <see cref="SelectedIndex"/>) is
    /// what a reader's focus is on while the list holds the keyboard focus (or its focusable
    /// ancestor does, with <see cref="TakesAncestorFocus"/>): the row's node, once the row is realized
    /// and in the tree, read by its own name or, when it has none, by the texts in it. A row with no
    /// node of its own (a box with no role) leaves the focus on the list.</para>
    /// </summary>
    public bool RowsAreComposite { get; set; }

    /// <summary>
    /// Whether the list's current item (<see cref="CurrentIndex"/>, else <see cref="SelectedIndex"/>) is
    /// what a reader is told has the focus while the nearest focusable element above the list holds it: for a pane that takes the keys and walks the
    /// list's cursor without the list holding the focus (Vesper Commander's pane). A reader speaks focus
    /// moves, not selection moves, so without it a walk of the cursor is heard from no reader. Off (the
    /// default), only a focus on the list itself is read as on its item. Set it when the list is built;
    /// the accessibility tree takes it with its next build or refresh. On composite rows
    /// (<see cref="RowsAreComposite"/>) the item is the current item's row, as it is realized.
    /// </summary>
    public bool TakesAncestorFocus { get; set; }

    /// <summary>
    /// Optional handler run when assistive tech activates an item (its primary
    /// action, as a click would do). Lets a screen-reader user act on any item,
    /// including off-screen ones the list hasn't realized. Wire it to the same
    /// logic your row's click handler uses.
    /// </summary>
    public Action<T>? OnItemActivate { get; set; }

    /// <summary>
    /// Index of the selected item (-1 for none), surfaced to assistive tech as the
    /// UIA selection. Set it to keep the a11y selection in sync with your own.
    /// In multi-select mode (see <see cref="CanSelectMultiple"/>) the selection is
    /// tracked as a set instead — see <see cref="SelectedIndices"/> — and this is the keyboard
    /// cursor, on an item selected or not.
    /// </summary>
    /// <remarks>A change tells assistive technology, as a checkbox's toggle does: the item that
    /// had the selection and the one that has it change their selected state. Unless
    /// <see cref="CurrentIndex"/> is set, it is also the item the keyboard is on
    /// (<see cref="Accessibility.IAccessibleItemSource.CurrentIndex"/>): while the list
    /// holds the keyboard focus, or its focusable ancestor does and <see cref="TakesAncestorFocus"/> is
    /// set, a reader is told the focus moved to it.</remarks>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set => SetSelectedIndex(value, dropRows: true);
    }
    private int _selectedIndex = -1;

    /// <summary>Sets <see cref="SelectedIndex"/>. Kept rows drew the selection they were made with:
    /// with <paramref name="dropRows"/> the one that had it and the one that has it are made again
    /// (with the list drawing it, no row is: the highlight moves). Without, the item-rows patch
    /// compares its rows itself, against the items it brings: by the old items' indices a row that
    /// moved with its selection would be made again.</summary>
    private void SetSelectedIndex(int value, bool dropRows)
    {
        if (_selectedIndex == value) return;
        _selectedIndex = value;
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
        TellRowsSelected();
        if (dropRows) DropRowsWhoseStateChanged();
        if (_selectionHighlight is not null || _selectionOverlay is not null) MarkPaintDirty();
    }

    /// <summary>
    /// The current item: where the keyboard is, the row a cursor is drawn on and the item
    /// assistive technology's focus is on while the list has keyboard focus (or its focusable
    /// ancestor has, with <see cref="TakesAncestorFocus"/>). -1 for none, and then that item is
    /// <see cref="SelectedIndex"/>'s, as it always was.
    /// <para>It is not the selection (<see cref="SelectedIndex"/>): an app moves it with the
    /// arrows and selects, or marks, apart from it. The list never moves it itself; an index out
    /// of range means none. Setting it does not scroll: call <see cref="ScrollIndexIntoView"/>.
    /// Rows show it only with <see cref="ItemStateTemplate"/>, where a move makes the two rows
    /// again and keeps the rest; rows from the other templates show it when the owner rebuilds
    /// them. Composite rows (<see cref="RowsAreComposite"/>) have no item nodes: there a reader's
    /// focus is on the cursor's row itself, once it is realized and in the tree, read by its own
    /// name, or by the texts in it when it has none.</para>
    /// </summary>
    public int CurrentIndex
    {
        get => _currentIndex;
        set => SetCurrentIndex(value, dropRows: true);
    }

    /// <summary>Sets <see cref="CurrentIndex"/>; <paramref name="dropRows"/> as for
    /// <see cref="SetSelectedIndex"/>.</summary>
    private void SetCurrentIndex(int value, bool dropRows)
    {
        if (_currentIndex == value) return;
        _currentIndex = value;
        if (dropRows) DropRowsWhoseStateChanged();
        // The item a reader's focus moves to: an item node, or on composite rows the row's own node,
        // which the window finds once the frame's rows are in the tree.
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.CurrentItem);
    }

    /// <summary>
    /// The selection drawn by the list itself, under the selected row (each selected row on
    /// screen with <see cref="CanSelectMultiple"/>), at the row's border box and before the row
    /// is drawn; null (the default) leaves the selection to the rows, as it always was. Set by
    /// <c>.SelectionHighlight(…)</c>.
    /// <para>
    /// With it, rows are made as unselected: an item-rows template
    /// (<see cref="ItemRowTemplate"/>) is asked with <c>selected = false</c>, so a selection move
    /// makes no row again — the list only draws the highlight somewhere else. A row that drew
    /// its selection as a background draws a transparent one instead, and the pixels are the
    /// same when the highlight is the fill, radius and border the row drew (see
    /// <see cref="RowHighlight"/>). A row that shows its selection any other way — a bolder
    /// label, an icon's colour — cannot show it any more; such a list keeps the selection in its
    /// rows. A hover tint left off the selected row moves to <see cref="HoverHighlight"/>, and an
    /// affordance on the selected row to <see cref="SelectionOverlay"/>.
    /// Assistive technology reads the list's selection, not the rows', so it is told the same. On
    /// composite rows (<see cref="RowsAreComposite"/>), which it reads as they are, the list tells a
    /// row that says whether it is selected (<see cref="Element.AccessibleSelected"/> set, as made
    /// unselected) whether its item is, so the selected row still says so.
    /// </para>
    /// <para>
    /// A change of highlight is drawn on the next frame and makes no row; turning it on or off
    /// makes the rows whose selected state changes for the template (the selected ones).
    /// </para>
    /// </summary>
    public RowHighlight? SelectionHighlight
    {
        get => _selectionHighlight;
        set
        {
            if (_selectionHighlight == value) return;
            bool onOrOff = _selectionHighlight.HasValue != value.HasValue;
            _selectionHighlight = value;
            MarkPaintDirty();
            // Rows made for the template's own selection, or made unselected for the list's.
            if (onOrOff) DropRowsWhoseStateChanged();
        }
    }
    private RowHighlight? _selectionHighlight;

    /// <summary>
    /// The tint drawn by the list under the row the pointer is on, as it draws
    /// <see cref="SelectionHighlight"/>, and only under an unselected one: the selected row keeps
    /// its highlight. Null (the default) leaves hover to the rows. Set by
    /// <c>.HoverHighlight(…)</c>.
    /// <para>
    /// For rows the list keeps. A row that tints itself under the pointer has to know whether it
    /// is selected, so it is made again each time that changes, and on a list that draws the
    /// selection it would paint its tint over the highlight. A row with a background of its own
    /// (a pick the list does not draw) covers the tint, as it would have left it off.
    /// </para>
    /// <para>
    /// The row under the pointer is <see cref="Element.IsHovered"/>, read as the list draws (the
    /// window draws a frame when the pointer reaches another element), so what counts is what a
    /// row's own <c>.OnHover</c> would have seen, with one difference: a row a selection move made
    /// again lost the pointer until the next move, and a kept row does not.
    /// </para>
    /// </summary>
    public RowHighlight? HoverHighlight
    {
        get => _hoverHighlight;
        set
        {
            if (_hoverHighlight == value) return;
            _hoverHighlight = value;
            MarkPaintDirty();
        }
    }
    private RowHighlight? _hoverHighlight;

    // The tint is drawn from the row's hover, which marks nothing: the window has to know.
    internal override bool DrawsChildHover => _hoverHighlight is not null;

    /// <summary>
    /// The rows <see cref="HoverHighlight"/> is drawn under: null (the default) every row, otherwise
    /// those it is true for, so a row that took no tint of its own (a section's header, a line that
    /// says the list is empty) takes none from the list. Read for the row under the pointer as the
    /// list draws. Set by <c>.HoverHighlight(…, rows: …)</c>.
    /// </summary>
    public Func<T, int, bool>? HoverRowFor
    {
        get => _hoverRowFor;
        set
        {
            if (ReferenceEquals(_hoverRowFor, value)) return;
            _hoverRowFor = value;
            if (_hoverHighlight is not null) MarkPaintDirty();
        }
    }
    private Func<T, int, bool>? _hoverRowFor;

    private bool TakesHover(int index, Element row) =>
        row.IsEffectivelyEnabled
        && (_hoverRowFor is null || (uint)index < (uint)_items.Count && _hoverRowFor(_items[index], index));

    /// <summary>
    /// An element the list holds over the selected row (<see cref="SelectedIndex"/>), against the
    /// row's end and as tall as it, so what only the selected row shows — "Details →" — is not
    /// in a row and a selection move makes no row for it: the one element moves. Null (the
    /// default) holds nothing. Set by <c>.SelectionOverlay(…)</c>.
    /// <para>
    /// It is drawn over the rows, under the scroll bars, and clipped and scrolled as they are. Rows
    /// lay out as if it were not there, so whatever reaches the end of the selected row runs
    /// under it: give it a background (the highlight's), or the two draw over each other. It
    /// takes no pointer: a press on it is a press on the row under it. Items of a list whose rows
    /// are not composite have no children in the accessibility tree but the focused row's, and it
    /// has none either; on composite rows it is read after them.
    /// </para>
    /// <para>
    /// A rebuild may hand back the element that is on screen, which then stays, or a new one,
    /// which is patched into it. On a selection of nothing, or past the items, it is out of the
    /// tree until there is a selected row again.
    /// </para>
    /// </summary>
    public Element? SelectionOverlay
    {
        get => _selectionOverlay;
        set
        {
            if (ReferenceEquals(_selectionOverlay, value)) return;
            _selectionOverlay = value;
            MarkPaintDirty();
        }
    }
    private Element? _selectionOverlay;

    // The row-sized box that holds it, last of the children once there is a row to hold it over.
    private SelectionOverlayHost? _overlayHost;

    private bool OverlayShown => _selectionOverlay is not null && (uint)_selectedIndex < (uint)_items.Count;

    /// <summary>
    /// When true, the list manages a set of selected indices that assistive tech
    /// can extend via UIA <c>SelectionItem.AddToSelection</c> — surfaced to the
    /// container's Selection pattern as a multi-item selection.
    /// </summary>
    public bool CanSelectMultiple { get; set; }

    private readonly HashSet<int> _multiSelected = [];

    /// <summary>The current multi-selection, ascending (empty in single-select mode).</summary>
    public IReadOnlyList<int> SelectedIndices => _multiSelected.Order().ToArray();

    /// <summary>Raised after the multi-selection changes (via assistive tech or code).</summary>
    public Action<IReadOnlyList<int>>? OnSelectionChanged { get; set; }

    private void NotifySelectionChanged()
    {
        MarkPaintDirty();
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsSelected);
        TellRowsSelected();
        DropRowsWhoseStateChanged();
        OnSelectionChanged?.Invoke(SelectedIndices);
    }

    private bool IsItemSelected(int index) =>
        CanSelectMultiple ? _multiSelected.Contains(index) : index == _selectedIndex;

    /// <summary>The selected state a row is made with, and kept while: its item's, unless the
    /// list draws the selection itself (<see cref="SelectionHighlight"/>), when every row is
    /// made unselected.</summary>
    private bool RowSelected(int index) => _selectionHighlight is null && IsItemSelected(index);

    /// <summary>The state a row is made with, and kept while: <see cref="RowSelected"/>, and whether
    /// it is the cursor's, which only a state template shows (for the others it is never current).</summary>
    private ListItemState StateOf(int index) =>
        new(RowSelected(index), _itemStateTemplate is not null && index == _currentIndex);

    /// <summary>
    /// A reader reads composite rows (<see cref="RowsAreComposite"/>) as they are, and a row made
    /// unselected for a list that draws the selection (<see cref="SelectionHighlight"/>) would say
    /// it is not selected. So the list tells such a row whether its item is, on a row that says it
    /// can be (its <see cref="Element.AccessibleSelected"/> is set): as it is realized, kept, moved
    /// or patched, and when the selection moves. The other rows are left as they were made.
    /// </summary>
    private void TellSelected(Element row, int index)
    {
        if (_selectionHighlight is null || !RowsAreComposite || row.AccessibleSelected is null) return;
        row.AccessibleSelected = IsItemSelected(index);
    }

    /// <summary><see cref="TellSelected"/> for every realized row: the selection moved.</summary>
    private void TellRowsSelected()
    {
        if (_selectionHighlight is null || !RowsAreComposite) return;
        foreach (var (index, row) in _activeElements)
            TellSelected(row.Element, index);
    }

    // ── IAccessibleItemSource: exposes all items to the a11y tree, even the ones
    //    virtualization hasn't materialized as elements. ──
    int IAccessibleItemSource.ItemCount => _items.Count;
    float IAccessibleItemSource.ItemHeight => _itemHeight;
    bool IAccessibleItemSource.PublishesItemNodes => !RowsAreComposite;

    // An item's node stands where its row is drawn: what a reader's highlight shows, and what hit
    // testing goes down through to the elements of the row that holds the focus. Rows of one height
    // stack at ItemHeight. Without sticky rows the offsets are read as they are: a list served on
    // demand is asked on a reader's thread.
    // Below the header, which content space puts at the top (one height is stacked from there).
    (float Top, float Height)? IAccessibleItemSource.ItemBounds(int index)
    {
        float header = _headerHeight;
        if (_stickyRowFor is null)
            return _offsets is { } offsets && index + 1 < offsets.Length
                ? (header + offsets[index], offsets[index + 1] - offsets[index])
                : header > 0f && index >= 0 ? (header + index * _itemHeight, _itemHeight) : null;
        EnsureOffsets();
        EnsureStickyRows();
        return (header + OffsetOf(index) + (IsStickyRow(index) ? ShiftOfStickyRow(index) : 0f), HeightOf(index));
    }
    int IAccessibleItemSource.SelectedIndex => SelectedIndex;
    // The cursor when the app keeps one, else the selection, as for any item source.
    int IAccessibleItemSource.CurrentIndex => _currentIndex >= 0 ? _currentIndex : SelectedIndex;
    bool IAccessibleItemSource.TakesAncestorFocus => TakesAncestorFocus;
    bool IAccessibleItemSource.CanSelectMultiple => CanSelectMultiple;

    /// <summary>
    /// Where an item sits, for assistive technology, on both axes: its cell in column flow, and in
    /// rows wider than the list (<see cref="RowWidth"/>) or below a <see cref="Header"/> its row
    /// across the content it scrolls sideways through, at <see cref="IAccessibleItemSource.ItemBounds"/>'
    /// place (its sticky shift included). Null in other rows, which ItemBounds places, and out of
    /// range. Read as it is, on any thread: the last layout pass's rows per column. A header makes
    /// it a rect, so that whatever places an item by its index alone (the bridges' items served on
    /// demand) finds it below the header.
    /// </summary>
    Rect? IAccessibleItemSource.ItemRect(int index)
    {
        if ((uint)index >= (uint)_items.Count) return null;
        if (_flow == ListFlow.Columns) return CellRect(index, Math.Max(1, _rowsPerColumn));
        if (_rowWidth <= 0 && _headerHeight <= 0f) return null;
        var (top, height) = ((IAccessibleItemSource)this).ItemBounds(index) ?? (_headerHeight + index * _itemHeight, _itemHeight);
        return new Rect(0, top, Math.Max(Layout.AbsoluteContentBox.Width, _rowWidth), height);
    }

    float IAccessibleItemSource.ItemsCoveredAtTop => _headerHeight;

    IReadOnlyList<int> IAccessibleItemSource.SelectedIndices =>
        CanSelectMultiple ? SelectedIndices
                          : (SelectedIndex >= 0 ? new[] { SelectedIndex } : []);

    bool IAccessibleItemSource.IsItemSelected(int index) => IsItemSelected(index);

    void IAccessibleItemSource.SelectOnly(int index)
    {
        if (!CanSelectMultiple)
        {
            ((IAccessibleItemSource)this).ActivateItem(index);
            return;
        }
        _multiSelected.Clear();
        if (index >= 0 && index < _items.Count) _multiSelected.Add(index);
        NotifySelectionChanged();
    }

    void IAccessibleItemSource.SetItemSelected(int index, bool selected)
    {
        if (!CanSelectMultiple || index < 0 || index >= _items.Count) return;
        bool changed = selected ? _multiSelected.Add(index) : _multiSelected.Remove(index);
        if (changed) NotifySelectionChanged();
    }

    string? IAccessibleItemSource.GetItemLabel(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        var item = _items[index];
        // Kept on item rows, and only on the UI thread: a UI Automation client reads a long
        // list's labels on its own threads, while the UI thread may be changing what is kept.
        if (!KeepsRows || !UIThread.IsCurrent) return LabelOf(item);

        var labels = _labels;
        if (labels is null || labels.Length != _items.Count)
        {
            // The entries kept stay where they are: each is checked against its item anyway.
            Array.Resize(ref labels, _items.Count);
            _labels = labels;
        }
        ref var kept = ref labels[index];
        if (kept.Made && EqualityComparer<T>.Default.Equals(kept.Item, item))
            return kept.Label;
        var label = LabelOf(item);
        kept = new ItemLabel(item, label, true);
        return label;
    }

    /// <summary>The label kept for item <paramref name="index"/> when there is one for the item there now,
    /// else made and not kept (<see cref="IAccessibleItemSource.PeekItemLabel"/>): keeping one would size
    /// the labels kept to the items' number.</summary>
    string? IAccessibleItemSource.PeekItemLabel(int index)
    {
        if (index < 0 || index >= _items.Count) return null;
        var item = _items[index];
        if (_labels is { } labels && (uint)index < (uint)labels.Length && labels[index] is { Made: true } kept
            && EqualityComparer<T>.Default.Equals(kept.Item, item))
            return kept.Label;
        return LabelOf(item);
    }

    string? IAccessibleItemSource.GetCellText(int index, int column)
    {
        if ((uint)index >= (uint)_items.Count || AccessibleColumns is not AccessibleColumns<T> columns
            || (uint)column >= (uint)columns.Count) return null;
        if (columns.TextOf(_items[index], column) is { } text) return text;
        // A column with only a cell of the app's own making has no text to give: what the cell holds, while
        // its row is on screen. Asked on a reader's thread, whose bridge takes whatever that throws.
        return _activeElements.TryGetValue(index, out var row) && CellIn(row.Element, column + 1) is { } cell
            ? AccessibilityTreeBuilder.GetContentText(cell) : null;
    }

    bool IAccessibleItemSource.CellIsEditable(int index, int column) =>
        (uint)index < (uint)_items.Count && AccessibleColumns is AccessibleColumns<T> columns
        && (uint)column < (uint)columns.Count && columns.CanEdit(_items[index], column);

    void IAccessibleItemSource.EditCell(int index, int key)
    {
        if ((uint)index < (uint)_items.Count && AccessibleColumns is AccessibleColumns<T> columns
            && columns.IndexOf(key) is >= 0 and var column) columns.Edit(_items[index], column);
    }

    private static Element? CellIn(Element element, int column)
    {
        if (element.Semantics?.Column == column) return element;
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (CellIn(children[i], column) is { } cell) return cell;
        return null;
    }

    private string? LabelOf(T item) => _accessibleLabel is { } label ? label(item) : item?.ToString();

    int IAccessibleItemSource.ItemOfRow(Element row)
    {
        foreach (var (index, realized) in _activeElements)
            if (ReferenceEquals(realized.Element, row)) return index;
        return -1;
    }

    int IAccessibleItemSource.ItemOfRowId(ElementId row)
    {
        foreach (var (index, realized) in _activeElements)
            if (realized.Element.Id == row) return index;
        return -1;
    }

    Element? IAccessibleItemSource.RowOfItem(int index) =>
        _activeElements.TryGetValue(index, out var row) ? row.Element : null;

    // A sticky row is a section's header (StickyRowFor): a reader counts a row among its section's items,
    // the header in no set. Without sticky rows the list is one set. A binary search of the sticky rows.
    (int At, int Of) IAccessibleItemSections.PlaceOfItem(int index)
    {
        int count = _items.Count;
        if ((uint)index >= (uint)count) return default;
        if (_stickyRowFor is null) return (index + 1, count);
        EnsureStickyRows();
        int place = StickyPlaceOf(index);
        if (place >= 0 && _stickyRows[place] == index) return default;
        int first = place < 0 ? 0 : _stickyRows[place] + 1;
        int end = place + 1 < _stickyCount ? _stickyRows[place + 1] : count;
        return (index - first + 1, end - first);
    }

    void IAccessibleItemSource.ActivateItem(int index)
    {
        if (index >= 0 && index < _items.Count)
            OnItemActivate?.Invoke(_items[index]);
    }

    // Visible range tracking
    private int _visibleStart = -1;
    private int _visibleEnd = -1;

    // The spacer element pushes visible items to their correct virtual positions
    private readonly BoxElement _spacer = new();

    // Element recycling pool
    private readonly List<Element> _recyclePool = [];

    // Currently materialized rows (index → row)
    private readonly Dictionary<int, Row> _activeElements = [];

    /// <summary>A realized row and what it was made from. With <see cref="ItemRowTemplate"/> a
    /// rebuild keeps the row while its item and its selected state are still these.</summary>
    private readonly record struct Row(Element Element, T Item, ListItemState State);

    /// <summary>Stands for a row whose template threw: empty, and never kept by a rebuild, which
    /// tries the template again.</summary>
    private sealed class FailedRow : BoxElement;

    // The indices of rows about to be let go, gathered before the dictionary is changed. Kept
    // so that letting go of a row or two on a selection move allocates nothing.
    private readonly List<int> _dropping = [];

    // Rows held back across an invalidation, by their Key. A row whose template gives it a
    // key is reconciled with the next realization of that key instead of being replaced by
    // it — so a text field inside a row keeps its focus, caret and selection through the
    // rebuilds the rest of the tree goes through on every keystroke. Cleared once the next
    // window of rows has been realized: a key that did not come back is gone.
    private Dictionary<string, Element>? _retained;

    // Item rows a patch let go of because another item stands at their index now
    // (KeepUnchangedRows). The next realization hands each back, as it is, to an index where an
    // equal item stands in the same selected state, before the template is asked: an insertion,
    // a removal or a filter moves the rows it shifts, and makes only the rows that come into the
    // window. A moved row stays mounted, so a field in it keeps its focus. Cleared once the
    // window has been realized, and by whatever says the rows show more than their item.
    private List<Row>? _moving;
    // Where the next search of _moving starts: the row after the last one handed back, since a
    // shift hands them back in the order they stood.
    private int _movingNext;
    // Set by InvalidateRow until the window has been realized: the row it names shows something
    // beside its item that the app follows by place, and a row moved there would bring the old
    // look. Told before the patch, the indices are the new list's and the rows the old one's.
    private bool _rowsToldByPlace;

    /// <summary>The rows are realized here, from the template — never handed in by a
    /// build — so the reconciler must not clear them when it patches the list.</summary>
    internal override bool ManagesOwnChildren => true;

    // Captured during normal pipeline phases for inline child processing
    private Theme? _activeTheme;
    private LayoutEngine? _childLayoutEngine;

    /// <summary>
    /// When true (and the list is focused), Up/Down scroll by one item, PageUp/PageDown
    /// by a viewport, and Home/End jump to the ends. Off by default so a list whose
    /// owner already drives selection from these keys doesn't get double handling.
    /// A list that is not focusable and has no cursor needs it not: Tab stops at it, and the
    /// same keys scroll it (docs/FOCUS.md, "Scrolling with the keys").
    /// </summary>
    /// <remarks>
    /// Chorded keys are deliberately left alone: a key held with Shift, Ctrl, Alt or
    /// Super bubbles untouched, so application shortcuts still reach their handler
    /// even while the list has focus. (Only those four count — <c>KeyModifiers</c> also
    /// carries CapsLock/NumLock, which are lock states that must not suppress scrolling.)
    /// </remarks>
    public bool KeyboardScrollEnabled { get; set; }

    /// <summary>
    /// The keys that move rows wider than the list (<see cref="RowWidth"/>) sideways, a wheel
    /// notch (<see cref="ScrollViewElement.ScrollSpeed"/>) a press: none (the default), Left and
    /// Right (<see cref="Elements.SidewaysKeys.Arrows"/>), or the two with Shift
    /// (<see cref="Elements.SidewaysKeys.ShiftArrows"/>), for rows that take the plain arrows.
    /// Apart from <see cref="KeyboardScrollEnabled"/>. Set by <c>.SidewaysKeys(…)</c>.
    /// <para>
    /// The key reaches the list from the list itself or anything in it that holds the focus, after
    /// the row: a row that handles it keeps it. A press that moves nothing, the rows fitting or
    /// already at that end, goes on to whoever is around the list. In a D-pad window
    /// (<see cref="FocusManager.ArrowKeysMoveFocus"/>) the plain arrows on a row move the focus, as
    /// they do for <see cref="KeyboardScrollEnabled"/>. Rows only: a list in
    /// <see cref="ListFlow.Columns"/> moves sideways with its own keys.
    /// </para>
    /// </summary>
    public SidewaysKeys SidewaysKeys { get; set; }

    /// <summary>
    /// Whether a finger moves rows wider than the list (<see cref="RowWidth"/>) sideways. Off by
    /// default: a list whose rows are a little too wide stays put across under a finger, as a list
    /// should; the wheel, the bar and <see cref="SidewaysKeys"/> move them whatever this says. On,
    /// a swipe moves the rows one way, down or across, whichever it starts along
    /// (docs/design/GESTURES.md §3), so a swipe down a table does not drift sideways, and the
    /// header (<see cref="Header"/>) goes with them. A list in <see cref="ListFlow.Columns"/>, which
    /// scrolls only sideways, pans without it. Set by <c>.PansSideways()</c>.
    /// </summary>
    public bool PansSideways { get; set; }

    private protected override bool FingerPansAcross =>
        PansSideways || _flow == ListFlow.Columns || base.FingerPansAcross;

    internal override bool PansOneAxisAtATime => PansSideways && _flow == ListFlow.Rows;

    public VirtualListElement()
    {
        // Column direction so children stack vertically
        Flex.Direction = FlexDirection.Column;
    }

    /// <summary>
    /// A list the app made focusable without <see cref="KeyboardScrollEnabled"/>, one whose ancestor takes
    /// its keys, and one with a cursor (<see cref="CurrentIndex"/>, else <see cref="SelectedIndex"/>) under
    /// a key handler, as a palette's rows under its field: the arrows move the cursor there, and the list
    /// follows it.
    /// </summary>
    internal override bool AppHasKeys
    {
        get
        {
            if (KeyboardScrollEnabled) return false;
            if (IsFocusable || TakesAncestorFocus) return true;
            if (KeyboardIndex < 0) return false;
            for (Element? e = this; e is not null; e = e.Parent)
                if (e.HasAppHandler<KeyDownEvent>()) return true;
            return false;
        }
    }

    /// <summary>A key that reached the list, for the table whose rows these are
    /// (<see cref="Builders.TableView{T}.Body"/>): true when it used it. Not a handler of the app's
    /// (<see cref="AppHasKeys"/>).</summary>
    internal Func<KeyDownEvent, bool>? TableKey { get; set; }

    private protected override void OnKeyDown(KeyDownEvent e)
    {
        if (TableKey?.Invoke(e) == true) return;
        if (ScrollSidewaysByKey(e)) return;
        if (!KeyboardScrollEnabled) { base.OnKeyDown(e); return; }
        if (!IsScrollKey(e)) return;   // not ours, or someone else's shortcut; let it bubble
        bool across = e.Key is KeyCode.Left or KeyCode.Right;
        if (across != (_flow == ListFlow.Columns) && (across || e.Key is KeyCode.Up or KeyCode.Down)) return;
        // On a D-pad (ArrowKeysMoveFocus) an arrow pressed on a focused row inside is the focus's: it
        // moves to the next row, which the window scrolls into view. docs/design/DPAD-FOCUS.md §4.
        if (e.Key is KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right
            && !ReferenceEquals(e.Target, this) && FocusManager is { ArrowKeysMoveFocus: true })
            return;
        e.StopPropagation = true;
        ScrollByKey(e.Key);
    }

    /// <summary>A row an arrow and a viewport less a row a page; in <see cref="ListFlow.Columns"/> the
    /// same across, by columns, and Up and Down are not the list's.</summary>
    private protected override bool ScrollByKey(KeyCode key)
    {
        float beforeX = _scrollOffsetX, beforeY = _scrollOffsetY;
        if (_flow == ListFlow.Columns)
        {
            // Sideways: a column per arrow, a viewport less a column per page.
            float pageX = Math.Max(_columnWidth, Layout.AbsoluteContentBox.Width - _columnWidth);
            switch (key)
            {
                case KeyCode.Right: MoveOffsetX(beforeX + _columnWidth); break;
                case KeyCode.Left: MoveOffsetX(beforeX - _columnWidth); break;
                case KeyCode.PageDown: MoveOffsetX(beforeX + pageX); break;
                case KeyCode.PageUp: MoveOffsetX(beforeX - pageX); break;
                case KeyCode.Home: MoveOffsetX(0); break;
                case KeyCode.End: MoveOffsetX(float.MaxValue); break;   // it clamps
                default: return false;
            }
        }
        else
        {
            // A page keeps one row of context, matching how editors page. With unequal rows the
            // step follows whichever row is at the top, so a line-at-a-time key moves a line.
            float step = _offsets is null ? _itemHeight : HeightOf(IndexAt(_scrollOffsetY));
            float page = Math.Max(step, RowsViewHeight - step);
            // The user's, so the list moves now (MoveOffsetY), as the wheel moves it.
            switch (key)
            {
                case KeyCode.Down: MoveOffsetY(beforeY + step); break;
                case KeyCode.Up: MoveOffsetY(beforeY - step); break;
                case KeyCode.PageDown: MoveOffsetY(beforeY + page); break;
                case KeyCode.PageUp: MoveOffsetY(beforeY - page); break;
                case KeyCode.Home: MoveOffsetY(0); break;
                case KeyCode.End: MoveOffsetY(_contentHeight); break;   // it clamps
                // Rows wider than the list, unless the app chose the keys that move them across.
                default: return SidewaysKeys == SidewaysKeys.None && base.ScrollByKey(key);
            }
        }
        bool moved = _scrollOffsetX != beforeX || _scrollOffsetY != beforeY;
        NotifyUserScrolled(beforeX, beforeY);
        return moved;
    }

    /// <summary><see cref="SidewaysKeys"/>: whether the key moved the rows across, and is then
    /// spent.</summary>
    private bool ScrollSidewaysByKey(KeyDownEvent e)
    {
        if (SidewaysKeys == SidewaysKeys.None || _flow != ListFlow.Rows) return false;
        if (e.Key is not (KeyCode.Left or KeyCode.Right)) return false;
        var held = SidewaysKeys == SidewaysKeys.ShiftArrows ? KeyModifiers.Shift : KeyModifiers.None;
        if ((e.Modifiers & ChordModifiers) != held) return false;
        if (held == KeyModifiers.None && !ReferenceEquals(e.Target, this)
            && FocusManager is { ArrowKeysMoveFocus: true }) return false;   // the D-pad's focus move
        float beforeX = _scrollOffsetX;
        MoveOffsetX(beforeX + (e.Key == KeyCode.Right ? SidewaysWheelStep : -SidewaysWheelStep));
        if (_scrollOffsetX == beforeX) return false;
        e.StopPropagation = true;
        NotifyUserScrolled(beforeX, _scrollOffsetY);
        return true;
    }

    public static new VirtualListElement<T> New([OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new VirtualListElement<T>().WithOrigin(file, line);

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        // Kept rows were made with the colours of the theme in force then. Another theme makes
        // them again (their labels stay); this runs on every style pass, so only a different
        // theme object counts.
        if (KeepsRows && _activeTheme is not null && !ReferenceEquals(theme, _activeTheme))
            InvalidateItems(keepLabels: true);
        _activeTheme = theme;
    }

    /// <summary>Kept rows were made at the display scale in force then: a glyph an app cuts at the
    /// scale (Junction's icons) is a raster for that scale, which the app's cache retires when the
    /// scale changes and frees at the next change. Another scale makes them again, as another theme
    /// does, so a row whose shape forgot the scale cannot keep a freed raster (Junction History,
    /// junction-v1.20.0: every icon gone after a move to 150 % and back). The items' labels stay.</summary>
    internal override void OnDisplayScaleChanged()
    {
        if (KeepsRows) InvalidateItems(keepLabels: true);
    }

    /// <summary>The rows' heights were measured in the face their family found before.</summary>
    internal override void OnFontsChanged() => InvalidateHeights();

    /// <summary>The rows and the items' labels may hold words of the language before.</summary>
    internal override void OnStringsChanged() => InvalidateItems();

    /// <summary>Measured without its rows: a parent's measurement of the list is its own size, and
    /// the rows are laid out once, at the list's width (ScrollViewElement.MeasuredAsLeaf).</summary>
    internal override bool MeasuredAsLeaf => true;

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        _childLayoutEngine ??= new LayoutEngine(ctx);
        return base.MeasureContent(availableWidth, availableHeight, ctx);
    }

    public IReadOnlyList<T> Items
    {
        get => _items;
        set
        {
            _items = value ?? [];
            InvalidateItems();
        }
    }

    public float ItemHeight
    {
        get => _itemHeight;
        set
        {
            if (_itemHeight == value) return;
            _itemHeight = value;
            InvalidateItems();
        }
    }

    /// <summary>
    /// Builds a row from its item. Every rebuild of the owner realizes the visible rows again
    /// from it, so a row may show anything the owner's state holds. Setting it clears
    /// <see cref="ItemRowTemplate"/> and <see cref="ItemStateTemplate"/>.
    /// </summary>
    public Func<T, Element>? ItemTemplate
    {
        get => _itemTemplate;
        set
        {
            _itemTemplate = value;
            if (value is not null)
            {
                _itemRowTemplate = null;
                _itemStateTemplate = null;
            }
            InvalidateItems();
        }
    }

    /// <summary>
    /// Builds a row from its item and whether that item is selected — and from nothing else,
    /// which is what lets the list keep the row. Set by <c>.RenderWith((item, selected) => …)</c>;
    /// setting it clears <see cref="ItemTemplate"/> and <see cref="ItemStateTemplate"/>.
    /// <para>
    /// With it, a rebuild of the owner keeps every realized row whose item at that index is
    /// still equal to the one it was made from (<see cref="EqualityComparer{T}.Default"/>:
    /// the same object for a class, equal values for a record or a struct) and whose selected
    /// state (<see cref="SelectedIndex"/>, or the multi-selection) is unchanged. Only the other
    /// rows are made again — a selection move makes two. A kept row is the same element, so
    /// it keeps its hover, focus and layout.
    /// </para>
    /// <para>
    /// The contract: a row that shows anything else — the owner's state, data that arrives
    /// later for an unchanged item, a window width, a setting — must be told when that changes,
    /// with <see cref="InvalidateRows"/> on the mounted list (before the owner's rebuild, through
    /// its ref, or after it), or with <see cref="InvalidateRow"/> for the rows it changed when it
    /// changes only a few. Otherwise the kept rows go on showing what they showed when they
    /// were made, until they scroll out and back in. A switch to another <see cref="Theme"/>
    /// object makes the rows again by itself, and so does a change of the window's display scale
    /// (<see cref="Element.OnDisplayScaleChanged"/>); a theme changed in place does not. Handlers in a
    /// kept row are the ones it was made with, so they should read live state rather than
    /// capture what the build saw.
    /// </para>
    /// <para>
    /// The items' accessible labels (<see cref="AccessibleLabel"/>) have a contract of their own:
    /// a label reads its item and nothing else. The list keeps each item's label while the item
    /// is equal and the label is the same delegate, also when the rows are made again
    /// (<see cref="InvalidateRows"/>, another theme or scale), and lets them all go on new
    /// <see cref="Items"/> or another delegate. A label that reads other state is a new delegate
    /// when that state changes (see <see cref="InvalidateRows"/>).
    /// </para>
    /// </summary>
    public Func<T, bool, Element>? ItemRowTemplate
    {
        get => _itemRowTemplate;
        set
        {
            _itemRowTemplate = value;
            if (value is not null)
            {
                _itemTemplate = null;
                _itemStateTemplate = null;
            }
            InvalidateItems();
        }
    }

    /// <summary>
    /// Builds a row from its item and its <see cref="ListItemState"/> — whether it is selected
    /// and whether it is the <see cref="CurrentIndex"/> — and from nothing else. Set by
    /// <c>.RenderWithState((item, state) => …)</c>; setting it clears <see cref="ItemTemplate"/>
    /// and <see cref="ItemRowTemplate"/>.
    /// <para>The list keeps rows exactly as with <see cref="ItemRowTemplate"/>, under the same
    /// contract, and also when the cursor moves: a move makes the row it left and the row it
    /// reached again, with no rebuild of the owner. With <see cref="SelectionHighlight"/> rows are
    /// made unselected, as item rows are, so a selection move makes none.</para>
    /// </summary>
    public Func<T, ListItemState, Element>? ItemStateTemplate
    {
        get => _itemStateTemplate;
        set
        {
            _itemStateTemplate = value;
            if (value is not null)
            {
                _itemTemplate = null;
                _itemRowTemplate = null;
            }
            InvalidateItems();
        }
    }

    /// <summary>
    /// Per-row height, for lists whose rows are not all the same size — a wrapped diff, say,
    /// where a long line occupies several rows' worth. Called once per row per invalidation
    /// (not per frame), so it must be cheap but need not be free. Leave it null and the list
    /// keeps its uniform <see cref="ItemHeight"/> behaviour exactly.
    /// <para>
    /// The height returned is the height the row is <b>given</b> — the list forces it, as it
    /// does with <see cref="ItemHeight"/>, less the row's own top and bottom margins, which are
    /// laid out inside it (as its side margins are inside the list's width). It has to match
    /// what the row would lay out to, or the row is clipped or leaves a gap.
    /// </para>
    /// </summary>
    public Func<T, int, float>? ItemHeightFor
    {
        get => _itemHeightFor;
        set
        {
            if (value is not null && _flow == ListFlow.Columns)
                throw new InvalidOperationException(ColumnsHaveOneHeight);
            _itemHeightFor = value;
            InvalidateItems();
        }
    }

    /// <summary>
    /// How the items are placed: <see cref="ListFlow.Rows"/> (the default), or
    /// <see cref="ListFlow.Columns"/>, where every item is <see cref="ItemHeight"/> tall and
    /// <see cref="ColumnWidth"/> wide, a column holds <see cref="RowsPerColumn"/> of them, and the
    /// list scrolls sideways only. A change goes back to the start. Columns refuse
    /// <see cref="ItemHeightFor"/>: unequal heights in columns have no stable geometry.
    /// </summary>
    public ListFlow Flow
    {
        get => _flow;
        set
        {
            if (_flow == value) return;
            if (value == ListFlow.Columns && _itemHeightFor is not null)
                throw new InvalidOperationException(ColumnsHaveOneHeight);
            if (value == ListFlow.Columns && _stickyRowFor is not null)
                throw new InvalidOperationException(ColumnsHoldNoRow);
            if (value == ListFlow.Columns && _header is not null)
                throw new InvalidOperationException(ColumnsHoldNoHeader);
            _flow = value;
            _scrollOffsetX = 0;
            _scrollOffsetY = 0;
            _pendingColumnReveal = -1;
            InvalidateItems(keepLabels: true);
        }
    }

    /// <summary>The width of a column in <see cref="ListFlow.Columns"/>, at least 1; default 200.
    /// Read in columns only.</summary>
    public float ColumnWidth
    {
        get => _columnWidth;
        set
        {
            value = Math.Max(1f, value);
            if (_columnWidth == value) return;
            _columnWidth = value;
            InvalidateItems(keepLabels: true);
        }
    }

    /// <summary>
    /// In <see cref="ListFlow.Rows"/>, the least width a row is laid out at; wider than the
    /// viewport, the list scrolls sideways itself (<see cref="ScrollViewElement.ScrollOffsetX"/>)
    /// and its rows are stretched to the viewport when it is wider. 0, the default, is the
    /// viewport's width. Not read in columns.
    /// </summary>
    public float RowWidth
    {
        get => _rowWidth;
        set
        {
            value = Math.Max(0f, value);
            if (_rowWidth == value) return;
            _rowWidth = value;
            _headerHost?.FitTo(value);
            InvalidateItems(keepLabels: true);
        }
    }

    /// <summary>
    /// A header the list holds above its rows: a table's column heads. Set by
    /// <c>.Header(element)</c>; null (the default) has none. Rows only: a list in
    /// <see cref="ListFlow.Columns"/> refuses it.
    /// <para>
    /// It is laid out as wide as a row (the viewport, or <see cref="RowWidth"/> when that is wider),
    /// as tall as it lays out to, and the rows start below it. It stays at the top while the rows
    /// scroll down under it, and scrolls sideways with them: one offset moves both, by the wheel,
    /// a key, a bar, a reveal, code or assistive technology, so the header is always over its
    /// columns. The vertical bar runs beside the rows only, below it. It is drawn and hit over the
    /// rows, which are cut off below it, so one with no fill of its own never shows a row through
    /// it. Sticky rows (<see cref="StickyRowFor"/>) are held below it.
    /// </para>
    /// <para>
    /// <see cref="ItemRect"/> and the offsets count it: content space has it at the top, so row 0
    /// is at <see cref="HeaderHeight"/>, and a reveal (<see cref="ScrollIndexIntoView"/>,
    /// <see cref="ScrollViewElement.ScrollRangeIntoView(float, float)"/>) shows a row below it. A
    /// reveal of a control in it scrolls sideways only. Tab reaches its controls before the list,
    /// and assistive technology reads it before the list's items, as the list's siblings; the
    /// list's node is the rows below it.
    /// </para>
    /// <para>
    /// A rebuild may hand back the element that is on screen, which then stays, or a new one,
    /// which is patched into it, as a keyed row is, so a column head keeps its focus.
    /// </para>
    /// </summary>
    public Element? Header
    {
        get => _header;
        set
        {
            if (ReferenceEquals(_header, value)) return;
            if (value is not null && _flow == ListFlow.Columns)
                throw new InvalidOperationException(ColumnsHoldNoHeader);
            _header = value;
            if (value is null)
            {
                if (_headerHost is { } gone && ReferenceEquals(gone.Parent, this)) RemoveChild(gone);
                _headerHeight = 0f;
            }
            else
            {
                // A child at once, not with the next window of rows: the layout pass that comes
                // first measures it, and a reveal it applies counts its height.
                var host = _headerHost ??= new ListHeaderHost();
                host.FitTo(_rowWidth);
                host.ReplaceChildren(value);
                if (host.Parent is null) AddChild(host);
            }
            _visibleStart = -1;
            _visibleEnd = -1;
            MarkLayoutDirty();
            MarkPaintDirty();
        }
    }

    /// <summary>The height of <see cref="Header"/> as last laid out, where the rows start in content
    /// space; 0 without a header, and before its first layout.</summary>
    public float HeaderHeight => _headerHeight;

    /// <summary>The header's box, while it is one of the children.</summary>
    private ListHeaderHost? HeaderHost =>
        _headerHost is { } host && ReferenceEquals(host.Parent, this) ? host : null;

    /// <summary>The band the header takes at the top of the viewport, which the rows scroll under.</summary>
    private protected override float ViewportTopInset => _headerHeight;

    /// <summary>Keeps the header at the top of the viewport: in content space it stands at the offset
    /// down, and the scroll moves it sideways with the rows.</summary>
    private protected override void OffsetsMoved() => PositionHeader();

    private void PositionHeader()
    {
        if (HeaderHost is not { } host) return;
        var contentBox = Layout.AbsoluteContentBox;
        SetAbsolutePosition(host, contentBox.X, contentBox.Y + _scrollOffsetY);
    }

    /// <summary>Takes the header's height from its box as laid out; when it moved, the rows are placed
    /// again below it.</summary>
    private void ReadHeaderHeight()
    {
        float height = HeaderHost is { } host ? host.Layout.Height : 0f;
        if (height == _headerHeight) return;
        _headerHeight = height;
        _visibleStart = -1;
        _visibleEnd = -1;
    }

    /// <summary>Lays the header's box out when it needs it (its width follows the viewport's, and
    /// what it holds changes), and puts it at the top of the viewport. At render time, as rows are.</summary>
    private void PlaceHeader()
    {
        if (HeaderHost is not { } host) return;
        if (_childLayoutEngine is not null)
        {
            var contentBox = Layout.AbsoluteContentBox;
            if ((host.DirtyFlags & DirtyFlags.Style) != 0)
                StyleResolver.ResolveUnder(host, ResolvedInherited, _activeTheme);
            float across = Math.Max(contentBox.Width, _rowWidth);
            if ((host.DirtyFlags & DirtyFlags.Layout) != 0 || Math.Abs(host.Layout.Width - across) > 0.01f)
                _childLayoutEngine.PerformLayout(host, contentBox.Width, contentBox.Height, forceRootFill: false);
        }
        PositionHeader();
        ReadHeaderHeight();
    }

    /// <summary>In <see cref="ListFlow.Columns"/>, how many items a column holds (at least 1),
    /// from the viewport's height; in rows, every item.</summary>
    public int RowsPerColumn => _flow == ListFlow.Columns ? CurrentRowsPerColumn : _items.Count;

    /// <summary>
    /// The rows per column the next layout pass gives the items the list holds now. Everything
    /// asked between passes reads this, not <see cref="_rowsPerColumn"/>: Reconcile assigns new
    /// items before OnAfterBuild, and when they make the columns overflow the bar's room can take
    /// a row, so the last pass's count would put a reveal or a cursor move in the wrong column.
    /// </summary>
    private int CurrentRowsPerColumn
    {
        get
        {
            var box = Layout.AbsoluteContentBox;
            return RowsFor(box.Height, box.Width);
        }
    }

    /// <summary>Columns needed for <paramref name="count"/> items at <paramref name="rows"/> a column.</summary>
    private static int ColumnsFor(int count, int rows) => count == 0 ? 0 : (count + rows - 1) / rows;

    /// <summary>
    /// Rows per column for a viewport of this size: as many whole items as fit, at least one; and
    /// when the columns then overflow the width with the horizontal bar on, as many as fit above
    /// the bar, so it never covers the last row (fewer rows only make more columns, so the overflow
    /// still holds). The bar's reach is kept, not its width at rest: it takes a press that far up,
    /// and is drawn that tall while hovered. One while the viewport has no height.
    /// </summary>
    private int RowsFor(float height, float width)
    {
        if (height <= 0) return 1;
        int rows = Math.Max(1, (int)(height / _itemHeight));
        if (ShowScrollbarX && ColumnsFor(_items.Count, rows) * _columnWidth > width)
            rows = Math.Max(1, (int)((height - HorizontalBarReach) / _itemHeight));
        return rows;
    }

    /// <summary>
    /// Where item <paramref name="index"/> sits in content space, as
    /// <see cref="ScrollViewElement.ScrollRangeIntoView(float, float)"/> takes it: its column and
    /// row in <see cref="ListFlow.Columns"/>, its row's offset and height in rows. UI thread.
    /// </summary>
    public Rect ItemRect(int index)
    {
        if ((uint)index >= (uint)_items.Count) throw new ArgumentOutOfRangeException(nameof(index));
        if (_flow == ListFlow.Columns) return CellRect(index, CurrentRowsPerColumn);
        EnsureOffsets();
        return new Rect(0, _headerHeight + OffsetOf(index), Math.Max(Layout.AbsoluteContentBox.Width, _rowWidth), HeightOf(index));
    }

    /// <inheritdoc/>
    /// <remarks>The row (its cell in <see cref="ListFlow.Columns"/>) of the item the keyboard is on —
    /// <see cref="CurrentIndex"/>, else <see cref="SelectedIndex"/> — while any of it is in view; the
    /// list's own box otherwise.</remarks>
    public override Rect ContextMenuAnchor
    {
        get
        {
            int index = KeyboardIndex;
            return index >= 0 && RowInView(index, out var row) ? row : base.ContextMenuAnchor;
        }
    }

    /// <summary>The realized row of the item the keyboard is on (<see cref="ContextMenuAnchor"/>'s);
    /// when none of it is in view, scrolled in the least and realized now, where a click would find
    /// it. Null when the list has no such item, or no room laid out to show it in.</summary>
    internal override Element? KeyboardContextMenuRow()
    {
        int index = KeyboardIndex;
        if (index < 0) return null;
        if (!_activeElements.ContainsKey(index) || !RowInView(index, out _))
        {
            ScrollIndexIntoView(index);
            UpdateContentSize();
        }
        return _activeElements.TryGetValue(index, out var row) ? row.Element : null;
    }

    /// <summary>The item the keyboard is on: <see cref="CurrentIndex"/>, else
    /// <see cref="SelectedIndex"/>; -1 when neither is an item.</summary>
    private int KeyboardIndex =>
        (uint)_currentIndex < (uint)_items.Count ? _currentIndex
        : (uint)_selectedIndex < (uint)_items.Count ? _selectedIndex : -1;

    /// <summary>Item <paramref name="index"/>'s row in window coordinates, and whether any of it is
    /// in view.</summary>
    private bool RowInView(int index, out Rect row)
    {
        var r = ItemRect(index);
        var content = WindowContentBox;
        row = new Rect(content.X + r.X - ScrollOffsetX, content.Y + r.Y - ScrollOffsetY, r.Width, r.Height);
        // In view below the header, where the rows show.
        var rows = _headerHeight <= 0f ? content
            : new Rect(content.X, content.Y + _headerHeight, content.Width, Math.Max(0f, content.Height - _headerHeight));
        return row.IntersectsWith(rows);
    }

    private Rect CellRect(int index, int rows) =>
        new(index / rows * _columnWidth, index % rows * _itemHeight, _columnWidth, _itemHeight);

    /// <summary>
    /// The index a cursor move from <paramref name="index"/> lands on, for this list's flow and
    /// size, clamped to the items; -1 for an empty list. In columns Left and Right move a column
    /// (so Left in the first goes to the first item and Right in the last to the last), and a page
    /// is every whole column the viewport shows; in rows Left and Right stay, and a page is the
    /// rows a viewport shows less one. Up, Down, Home and End are the same in both. An index
    /// outside the items, -1 for no current item included, is first taken as the nearest end, so
    /// Down from -1 lands on item 1.
    /// </summary>
    public int IndexAfter(int index, ListMove move)
    {
        int count = _items.Count;
        if (count == 0) return -1;
        index = Math.Clamp(index, 0, count - 1);
        int rows = CurrentRowsPerColumn;
        int target;
        switch (move)
        {
            case ListMove.Up: target = index - 1; break;
            case ListMove.Down: target = index + 1; break;
            case ListMove.Home: target = 0; break;
            case ListMove.End: target = count - 1; break;
            case ListMove.Left or ListMove.Right when _flow == ListFlow.Columns:
                target = move == ListMove.Left ? index - rows : index + rows;
                break;
            case ListMove.Left or ListMove.Right: target = index; break;
            case ListMove.PageUp or ListMove.PageDown when _flow == ListFlow.Columns:
            {
                int columns = Math.Max(1, (int)(Layout.AbsoluteContentBox.Width / _columnWidth));
                int page = rows * columns;
                target = move == ListMove.PageUp ? index - page : index + page;
                break;
            }
            default: target = PageInRows(index, move == ListMove.PageDown); break;
        }
        return Math.Clamp(target, 0, count - 1);
    }

    /// <summary>A page in row flow: the rows a viewport shows less one, at least one row. The
    /// viewport's rows: below the header and above the horizontal bar.</summary>
    private int PageInRows(int index, bool down)
    {
        float viewportHeight = RowsViewHeight;
        EnsureOffsets();
        if (_offsets is null)
        {
            int step = Math.Max(1, (int)(viewportHeight / _itemHeight) - 1);
            return down ? index + step : index - step;
        }
        float reach = viewportHeight - HeightOf(index);
        int landed = IndexAt(Math.Max(0, OffsetOf(index) + (down ? reach : -reach)));
        if (landed == index) landed = down ? index + 1 : index - 1;
        return landed;
    }

    /// <summary>
    /// Which rows are sticky: a section's header among its rows, in one list. Set by
    /// <c>.StickyRows((item, index) => …)</c>. Null (the default) holds no row, and a list without
    /// it pays for none of this. Called once per row per invalidation, as
    /// <see cref="ItemHeightFor"/> is, so it must be cheap but need not be free; it reads the item
    /// and the index, as a row of <see cref="ItemRowTemplate"/> does.
    /// <para>
    /// The list keeps the last sticky row at or above the first row on screen realized, however far
    /// above the rows on screen it stands, and holds it at the top of the list until the next
    /// sticky row reaches it and pushes it off: what <see cref="Builders.ElementExtensions.Sticky{T}"/>
    /// does for a header in a column of its own, for rows that are not elements. It moves as a
    /// sticky element moves, when it is drawn, hit and read, never in layout, and it is drawn over
    /// the other rows. Give the row a background, or what scrolls under it shows through.
    /// </para>
    /// <para>
    /// Everything else a row does, a held row does. It is told from the items as any row is; on
    /// item rows it is kept while its item is, so a rebuild makes it no more often than another
    /// row. <see cref="SelectionHighlight"/> and <see cref="HoverHighlight"/> go on its background,
    /// under its content, where it is drawn; <see cref="SelectionOverlay"/> goes with it, over it.
    /// <see cref="ScrollViewElement.ScrollRangeIntoView(float, float)"/> leaves a row clear of the row held at the top.
    /// With <see cref="RowsAreComposite"/> the held row is in the accessibility tree where it is
    /// drawn, before the rows on screen; otherwise its item's node is told where it is drawn.
    /// </para>
    /// <para>
    /// With <see cref="RowsAreComposite"/> a reader counts a row among its section's rows, the ones
    /// between the sticky row before it and the next, and a sticky row in no set, as a native list with
    /// groups counts its items within their group (UIA's PositionInSet and SizeOfSet).
    /// </para>
    /// </summary>
    public Func<T, int, bool>? StickyRowFor
    {
        get => _stickyRowFor;
        set
        {
            if (value is not null && _flow == ListFlow.Columns)
                throw new InvalidOperationException(ColumnsHoldNoRow);
            _stickyRowFor = value;
            InvalidateItems();
        }
    }

    /// <summary>
    /// Recomputes row heights when they change without the items changing — the usual cause
    /// being a resize, which re-wraps every row. Cheaper than reassigning Items, and it keeps
    /// the scroll position.
    /// </summary>
    public void InvalidateHeights()
    {
        _offsets = null;
        _visibleStart = -1;
        _visibleEnd = -1;
        MarkLayoutDirty();
        MarkPaintDirty();
    }

    /// <summary>
    /// Throws away the realized rows so the next frame rebuilds them from the template. Use
    /// it when the rows' <i>appearance</i> depends on state the list cannot see — a shared
    /// horizontal offset, say — since a recycled row is otherwise reused as-is. The scroll
    /// position is kept. With <see cref="ItemRowTemplate"/> this is how anything a row shows
    /// beyond its item and its selected state reaches the rows the list keeps.
    /// <para>
    /// It keeps the items' accessible labels (<see cref="AccessibleLabel"/>). With a reader
    /// listening, the accessibility tree asks for every item's label (up to 2,000) after the rows
    /// are made again, and a list whose rows are often told what they show around them made every
    /// label again each time: Junction's History (the graph, the remotes, the stats, the window's
    /// width) 1,000 labels, 217 KB, four times as it started. A label reads its item and nothing
    /// else. One that reads other state is passed as a new delegate when that state changes,
    /// beside this call when the rows show it too: Meridian's history names a send by its time
    /// against today ("yesterday 23:59"), so at a day change it calls this and hands the list a
    /// new label delegate, which makes every label again and tells a reader the ones that changed.
    /// Until plan 17 round 13 this let the labels go with the rows.
    /// </para>
    /// </summary>
    public void InvalidateRows() => InvalidateItems(keepLabels: true);

    /// <summary>
    /// Scrolls item <paramref name="index"/> into view: in rows, its row, left where
    /// <paramref name="alignment"/> says (by default the least scroll that shows it whole); in
    /// <see cref="ListFlow.Columns"/>, its column, by the least scroll sideways, whatever the
    /// alignment. An index out of range is taken as the nearest end; an empty list does nothing.
    /// Works from <c>OnAfterBuild</c>, before layout, as
    /// <see cref="ScrollViewElement.ScrollRangeIntoView(float, float)"/> does; call it after
    /// <see cref="Items"/> is set, since it measures the items the list holds.
    /// </summary>
    public void ScrollIndexIntoView(int index, ScrollAlignment alignment = ScrollAlignment.Nearest)
    {
        if (_items.Count == 0) return;
        index = Math.Clamp(index, 0, _items.Count - 1);
        _pendingColumnReveal = -1;   // a later reveal replaces a held one
        if (_flow == ListFlow.Columns)
        {
            // The column comes from the rows per column, which the layout pass works out: before
            // it, the reveal waits for it. In columns the reveal is the least scroll sideways.
            var box = Layout.AbsoluteContentBox;
            if (box.Width <= 0 || box.Height <= 0)
            {
                _pendingColumnReveal = index;
                return;
            }
            var cell = ItemRect(index);
            ScrollRangeIntoViewHorizontal(cell.X, cell.Width);
            return;
        }
        var row = ItemRect(index);
        ScrollRangeIntoView(row.Y, row.Height, alignment);
    }

    /// <summary>
    /// <see cref="InvalidateRows"/> for one item: throws away the realized row at
    /// <paramref name="index"/>, and (unlike <see cref="InvalidateRows"/>) the item's kept
    /// accessible label, so the next frame makes them again from the latest template and label;
    /// every other row stays as it is. For item rows (<see cref="ItemRowTemplate"/>) that show
    /// something beside their item and selected
    /// state which only a row or two show at a time and which moves — a second highlight that
    /// follows another list's cursor, say — when the app knows which rows it left and reached:
    /// told through <see cref="InvalidateRows"/>, each move made every row on screen again.
    /// An index whose row is not realized lets go of its label only; one outside the items the
    /// list holds now does nothing (no row is realized there). The scroll position is kept. Like
    /// <see cref="InvalidateRows"/> it can be called through the list's ref at the top of the
    /// owner's build, before the list is patched, or after it. Since what it tells follows a
    /// place, the rows that patch moves (see <see cref="ItemRowTemplate"/>) are made again
    /// instead of following their item, until the next frame has realized the window.
    /// </summary>
    public void InvalidateRow(int index)
    {
        // What the app follows by place moved, perhaps to an index the old items did not reach:
        // until the window has been realized, no row moves to another index (see _moving).
        if (KeepsRows)
        {
            _rowsToldByPlace = true;
            _moving?.Clear();
        }
        if ((uint)index >= (uint)_items.Count) return;
        if (_labels is { } labels && index < labels.Length) labels[index] = default;
        if (!_activeElements.ContainsKey(index)) return;
        _dropping.Add(index);
        DropGathered();
    }

    /// <param name="keepLabels">The rows are made again for what they show (InvalidateRows, a theme,
    /// a scale): the items' labels, which read the items alone, stay. Each is checked against its
    /// item when asked for anyway.</param>
    private void InvalidateItems(bool keepLabels = false)
    {
        _offsets = null;
        if (!keepLabels) _labels = null;
        _stickyRowsCurrent = false;
        _visibleStart = -1;
        _visibleEnd = -1;
        foreach (var row in _activeElements.Values)
            Retain(row.Element);
        _activeElements.Clear();
        _moving?.Clear();
        _recyclePool.Clear();
        MarkLayoutDirty();
        MarkPaintDirty();
    }

    /// <summary>Holds a keyed row back for the next realization of its key (see <see cref="_retained"/>).</summary>
    private void Retain(Element element)
    {
        if (element.Key is { } key)
            (_retained ??= new Dictionary<string, Element>(StringComparer.Ordinal))[key] = element;
    }

    /// <summary>
    /// With kept rows, lets go of the realized rows whose state (selected, current) is not the
    /// one they were made with (<see cref="StateOf"/>), so the next frame makes them again; the
    /// rest stay.
    /// </summary>
    private void DropRowsWhoseStateChanged()
    {
        if (!KeepsRows || _activeElements.Count == 0) return;
        foreach (var (index, row) in _activeElements)
            if (row.State != StateOf(index))
                _dropping.Add(index);
        DropGathered();
    }

    /// <summary>Lets go of the rows gathered in <see cref="_dropping"/>, and has the next frame
    /// realize the window again — the kept rows as they are, the others from the template.</summary>
    /// <remarks>Paint, not layout, and a reader's refresh. Nothing around the list depends on its
    /// rows (a parent measures it as a leaf, <see cref="MeasuredAsLeaf"/>), and the frame's drawing
    /// realizes the window again (<see cref="UpdateContentSize"/>, with the window unset here): it
    /// works out the extent, makes the rows let go of, lays them out at their places and places
    /// every row. A place's height comes from <see cref="ItemHeight"/> or
    /// <see cref="ItemHeightFor"/>, which a drop does not run again: heights that move go through
    /// <see cref="InvalidateHeights"/>, a patch's height check (KeepUnchangedRows) or new items,
    /// which mark layout themselves. Marked for layout, a row whose state changed measured every
    /// box around the list again: a Junction Files tree key onto a folder laid out 65 boxes and
    /// measured 227 containers and 176 leaves, for 8, 0 and 14 (plan 17 round 19).</remarks>
    private void DropGathered()
    {
        if (_dropping.Count == 0) return;
        foreach (int index in _dropping)
        {
            if (_activeElements.Remove(index, out var row))
                Retain(row.Element);
        }
        _dropping.Clear();
        _visibleStart = -1;
        _visibleEnd = -1;
        MarkPaintDirty();
        // A reader hears of the rows made again on the schedule a layout change has (the tree walked
        // in place, coalesced), as a scroll does: what the layout mark used to ask of the window for it.
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.BoundingRect);
    }

    // ── Row geometry. With no height function these all reduce to the uniform arithmetic. ──

    /// <summary>
    /// Works the row offsets out when they are not current. Returns whether they moved from the
    /// last ones worked out: true when there were none, or when there is no height function (and
    /// so no offsets) now.
    /// </summary>
    private bool EnsureOffsets()
    {
        if (_itemHeightFor is null)
        {
            _offsets = _offsetsLast = _offsetsSpare = null;
            return true;
        }
        int length = _items.Count + 1;
        if (_offsets is not null && _offsets.Length == length) return false;

        var offsets = _offsetsSpare is { } spare && spare.Length == length ? spare : new float[length];
        float y = 0f;
        for (int i = 0; i < _items.Count; i++)
        {
            offsets[i] = y;
            // A row of zero height would make scroll-offset lookups ambiguous and let an item
            // hide behind its neighbour, so every row occupies at least a pixel.
            y += Math.Max(1f, _itemHeightFor(_items[i], i));
        }
        offsets[_items.Count] = y;

        if (_offsetsLast is { } last && last.Length == length && last.AsSpan().SequenceEqual(offsets))
        {
            // The heights did not move: the array that holds them stays, and this one stays spare.
            _offsetsSpare = offsets;
            _offsets = last;
            return false;
        }
        _offsetsSpare = _offsetsLast is { } previous && previous.Length == length ? previous : null;
        _offsets = _offsetsLast = offsets;
        return true;
    }

    private float HeightOf(int index) =>
        _offsets is { } o && index >= 0 && index < _items.Count
            ? o[index + 1] - o[index]
            : _itemHeight;

    /// <summary>The height <paramref name="row"/> is given at <paramref name="index"/>: its place's,
    /// less its own vertical margins, which are laid out inside the place.</summary>
    private float RowHeight(Element row, int index) =>
        Math.Max(0f, HeightOf(index) - row.BoxRead.Margin.Vertical);

    private float OffsetOf(int index) =>
        _offsets is { } o
            ? o[Math.Clamp(index, 0, _items.Count)]
            : index * _itemHeight;

    private float TotalHeight =>
        _offsets is { } o ? o[^1] : _items.Count * _itemHeight;

    /// <summary>A wheel notch moves a column in column flow.</summary>
    protected override float SidewaysWheelStep => _flow == ListFlow.Columns ? _columnWidth : ScrollSpeed;

    /// <summary>Clamped against the items the list holds now, as <see cref="ClampY"/> is: the
    /// columns they need, or the row width.</summary>
    protected override float ClampX(float value)
    {
        var box = Layout.AbsoluteContentBox;
        float width = _flow == ListFlow.Columns
            ? ColumnsFor(_items.Count, CurrentRowsPerColumn) * _columnWidth
            : RowsExtent(box).Width;
        return Math.Clamp(value, 0, Math.Max(0, width - box.Width));
    }

    /// <summary>
    /// How far the content reaches in row flow, from the rows the list holds now: as wide as a row
    /// (the viewport, or <see cref="RowWidth"/> when wider) and as tall as the header and the rows,
    /// each with the room it keeps at its end for the other bar while it scrolls under it
    /// (<see cref="ScrollViewElement.RoomForHorizontalBar"/>): the last row clear of the horizontal
    /// bar, the end of a wide row clear of the vertical one.
    /// </summary>
    private (float Width, float Height) RowsExtent(in Rect box)
    {
        EnsureOffsets();
        float width = Math.Max(box.Width, _rowWidth);
        float height = _headerHeight + TotalHeight + RoomForHorizontalBar(width, box.Width);
        return (width + RoomForVerticalBar(width, height, box.Width, box.Height), height);
    }

    /// <summary>From the rows, as a reveal before layout reads them; none in columns, which hold as
    /// many rows as fit above the bar (<see cref="RowsFor"/>).</summary>
    private protected override float RevealRoomBottom
    {
        get
        {
            if (_flow == ListFlow.Columns) return 0f;
            float viewportWidth = Layout.AbsoluteContentBox.Width;
            return RoomForHorizontalBar(Math.Max(viewportWidth, _rowWidth), viewportWidth);
        }
    }

    /// <summary>The height of the viewport the rows show clear: below the header and above the
    /// horizontal bar while it is drawn over them. What a page is worked out from.</summary>
    private float RowsViewHeight =>
        Math.Max(0f, Layout.AbsoluteContentBox.Height - _headerHeight - RevealRoomBottom);

    /// <summary>
    /// How far this list can scroll comes from the rows it holds <i>now</i>, not from the
    /// extent the last layout pass left behind. Reconcile assigns the new items before a
    /// component's OnAfterBuild runs, and OnAfterBuild — the natural place for "reveal the
    /// selected row" — runs before the next layout. Clamping against the stale extent
    /// therefore swallowed the request whole whenever the list had just grown: a pane that
    /// listed a folder and asked to land on its 60th file stayed at the top, because at the
    /// moment it asked, the extent still said the list was empty.
    /// </summary>
    protected override float ClampY(float value)
    {
        if (_flow == ListFlow.Columns) return 0;
        var box = Layout.AbsoluteContentBox;
        return Math.Clamp(value, 0, Math.Max(0, RowsExtent(box).Height - box.Height));
    }

    /// <summary>The rows' height (with the header and the bar's room), what <see cref="ClampY"/>
    /// clamps against, for the same reason: an offset set on a list whose rows just came is applied
    /// at once, not held for the layout (<see cref="ScrollViewElement.ScrollOffsetY"/>).</summary>
    private protected override float ScrollExtentY => RowsExtent(Layout.AbsoluteContentBox).Height;

    /// <summary>The row containing <paramref name="y"/> in content coordinates.</summary>
    private int IndexAt(float y)
    {
        if (_offsets is not { } o) return (int)(y / _itemHeight);
        int lo = 0, hi = _items.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (o[mid] <= y) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    // ── Sticky rows. Nothing here runs without a StickyRowFor. ──

    /// <summary>Works the sticky rows out when they are not current, over the array they were in.
    /// Returns whether they moved from the ones worked out last.</summary>
    private bool EnsureStickyRows()
    {
        if (_stickyRowsCurrent) return false;
        _stickyRowsCurrent = true;
        int count = 0;
        bool moved = false;
        if (_stickyRowFor is { } sticky)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (!sticky(_items[i], i)) continue;
                if (count == _stickyRows.Length) Array.Resize(ref _stickyRows, Math.Max(8, count * 2));
                moved |= count >= _stickyCount || _stickyRows[count] != i;
                _stickyRows[count++] = i;
            }
        }
        moved |= count != _stickyCount;
        _stickyCount = count;
        return moved;
    }

    /// <summary>The place among the sticky rows of the last one at or above <paramref name="index"/>,
    /// or -1 when none is.</summary>
    private int StickyPlaceOf(int index)
    {
        int lo = 0, hi = _stickyCount - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_stickyRows[mid] <= index) { found = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return found;
    }

    private bool IsStickyRow(int index) =>
        StickyPlaceOf(index) is >= 0 and var place && _stickyRows[place] == index;

    /// <summary>The row held at the offset the list is at, or -1 when no sticky row is at or above
    /// the first row on screen.</summary>
    private int HeldRowNow()
    {
        int place = StickyPlaceOf(IndexAt(_scrollOffsetY));
        return place < 0 ? -1 : _stickyRows[place];
    }

    /// <summary>Where the room of sticky row <paramref name="place"/> ends: the next one's top, or the
    /// end of the rows.</summary>
    private float StickyRoomEnd(int place) =>
        place + 1 < _stickyCount ? OffsetOf(_stickyRows[place + 1]) : TotalHeight;

    /// <summary><see cref="Element.StickyShift"/> worked out from the rows, for a sticky row that
    /// may not be an element: pushed down to the offset, never past the next sticky row.</summary>
    private float ShiftOfStickyRow(int index)
    {
        float top = OffsetOf(index);
        if (top >= _scrollOffsetY) return 0f;
        float end = StickyRoomEnd(StickyPlaceOf(index));
        return MathF.Min(_scrollOffsetY - top, MathF.Max(0f, end - top - HeightOf(index)));
    }

    /// <summary>A row of this list goes no further than the next sticky row. Other children of a
    /// list do not exist, and a row the template made sticky by itself is held as any child is.</summary>
    internal override Rect StickyRoom(in Rect box, in Rect view)
    {
        if (_stickyRowFor is null) return base.StickyRoom(box, view);
        EnsureOffsets();
        EnsureStickyRows();
        // A little over its top, so the sum its layout box came from cannot miss the row itself.
        // The rows start below the header.
        float end = StickyRoomEnd(StickyPlaceOf(IndexAt(box.Y - view.Y - _headerHeight + 0.5f)));
        return new Rect(view.X, view.Y, MathF.Max(view.Width, ContentWidth), _headerHeight + end);
    }

    /// <summary>The row held at the offset the list is at covers the top of the viewport, unless the
    /// band is that row. Worked out from the rows: a reveal moves the offset first, and the rows of
    /// that offset are realized with the next frame.</summary>
    /// <remarks>In content space, the header's band above the rows: a reveal already shows the band
    /// below it (<see cref="ViewportTopInset"/>), so the reach is what a held row adds under it.</remarks>
    private protected override float StuckHeaderReach(float top)
    {
        if (_stickyRowFor is null) return base.StuckHeaderReach(top);
        EnsureOffsets();
        EnsureStickyRows();
        int held = HeldRowNow();
        if (held < 0 || _headerHeight + OffsetOf(held) >= top - 0.5f) return 0f;
        return _headerHeight + OffsetOf(held) + ShiftOfStickyRow(held) + HeightOf(held) - _scrollOffsetY;
    }

    /// <summary>The extent comes from the row geometry rather than from the children, because
    /// the children here are only the realized window onto the items. Safe to run from the
    /// layout pass: it measures and clamps, and touches no children.</summary>
    internal override void UpdateScrollExtent()
    {
        var box = Layout.AbsoluteContentBox;
        if (_flow == ListFlow.Columns)
        {
            int rows = RowsFor(box.Height, box.Width);
            if (rows != _rowsPerColumn)
            {
                // Every cell moves: the window is realized again, the cells kept are re-placed.
                _rowsPerColumn = rows;
                _visibleStart = -1;
                _visibleEnd = -1;
            }
            _contentHeight = box.Height;
            _contentWidth = ColumnsFor(_items.Count, rows) * _columnWidth;
            SetOffsets(ClampX(_scrollOffsetX), 0);
            ApplyHeldOffsets();
            ApplyPendingReveal();
            // A reveal by index held for the rows per column (ScrollIndexIntoView): its column, by
            // the least scroll sideways.
            if (_pendingColumnReveal >= 0 && box.Width > 0 && box.Height > 0)
            {
                int index = _pendingColumnReveal;
                _pendingColumnReveal = -1;
                if (_items.Count > 0)
                {
                    var cell = CellRect(Math.Min(index, _items.Count - 1), rows);
                    float target = cell.X < _scrollOffsetX ? cell.X
                        : cell.Right > _scrollOffsetX + box.Width ? cell.Right - box.Width
                        : _scrollOffsetX;
                    SetOffsets(ClampX(target), 0);
                }
            }
            return;
        }

        // The header was laid out with the list's other children, just before this.
        ReadHeaderHeight();
        (_contentWidth, _contentHeight) = RowsExtent(box);

        SetOffsets(ClampX(_scrollOffsetX), ClampY(_scrollOffsetY));
        ApplyHeldOffsets();
        ApplyPendingReveal();
        // The layout pass put it at the top of the content; it stands at the offset.
        PositionHeader();
    }

    internal override void UpdateContentSize()
    {
        // First: its height is where the rows start, which the extent and the window read.
        PlaceHeader();
        UpdateScrollExtent();

        // Compute which items are visible and sync children
        int prevStart = _visibleStart;
        int prevEnd = _visibleEnd;
        HostSelectionOverlay();
        SyncVisibleItems();

        // Children are created during the render pass, after the normal
        // style/layout phases have completed. Run inline style resolution
        // and layout so the children are renderable immediately.
        if (_visibleStart != prevStart || _visibleEnd != prevEnd)
            LayoutVisibleChildren();
        PlaceSelectionOverlay();
    }

    /// <summary>Puts <see cref="SelectionOverlay"/> in its box, and has the window of rows realized
    /// again when the box comes into the children or leaves them.</summary>
    private void HostSelectionOverlay()
    {
        if (!OverlayShown)
        {
            if (_overlayHost is { Parent: not null }) _visibleStart = -1;
            return;
        }
        var host = _overlayHost ??= new SelectionOverlayHost();
        if (host.Children.Count == 0 || !ReferenceEquals(host.Children[0], _selectionOverlay))
            host.ReplaceChildren(_selectionOverlay!);
        if (host.Parent is null) _visibleStart = -1;
    }

    /// <summary>Lays the box out when it needs it, as a row is, and puts it over the selected row.
    /// A move of the selection comes here and goes no further than the position: no layout.</summary>
    private void PlaceSelectionOverlay()
    {
        if (!OverlayShown || _overlayHost is not { } host || !ReferenceEquals(host.Parent, this) || _childLayoutEngine is null)
            return;
        float height = HeightOf(_selectedIndex);
        if (host.Box.Height != Dimension.Px(height))
        {
            host.Box.Height = height;
            host.MarkLayoutDirty();
        }
        // In columns, over the selected cell: one column wide; in rows, as wide as a row: the host's
        // own width, or the rows' when they are wider than the list (RowWidth).
        bool columns = _flow == ListFlow.Columns;
        var contentBox = Layout.AbsoluteContentBox;
        float across = columns ? _columnWidth : Math.Max(contentBox.Width, _rowWidth);
        var width = columns || _rowWidth > 0 ? Dimension.Px(across) : Dimension.Percent(100);
        if (host.Box.Width != width)
        {
            host.Box.Width = width;
            host.MarkLayoutDirty();
        }
        if ((host.DirtyFlags & DirtyFlags.Style) != 0)
            StyleResolver.ResolveUnder(host, ResolvedInherited, _activeTheme);
        if ((host.DirtyFlags & DirtyFlags.Layout) != 0)
            _childLayoutEngine.PerformLayout(host, across, height);
        if (columns)
        {
            var cell = CellRect(_selectedIndex, _rowsPerColumn);
            SetAbsolutePosition(host, contentBox.X + cell.X, contentBox.Y + cell.Y);
            return;
        }
        float y = _headerHeight + OffsetOf(_selectedIndex);
        if (_stickyRowFor is not null)
        {
            // With a selected row that is held: where it is drawn, and over it, as it is over any
            // row. Over any other row a held row is drawn over the box too, as over that row.
            EnsureStickyRows();
            bool sticky = IsStickyRow(_selectedIndex);
            if (sticky) y += ShiftOfStickyRow(_selectedIndex);
            host.Position.ZIndex = sticky ? 1 : 0;
        }
        SetAbsolutePosition(host, contentBox.X, contentBox.Y + y);
    }

    /// <summary>Composite rows are what the accessibility tree reads, and drawing, which realizes
    /// them, comes after the frame's accessibility phase: a tree built in that phase had the rows of
    /// the frame before, or none. Item rows are served from the data and need nothing here, but for
    /// a keyed row held back across an invalidation, which may be the one that holds the focus, and
    /// a row a patch moved or let go of that holds it: that row is read through its elements, at its
    /// new item, and what had the focus in the one let go of may go on in the one made for it (the
    /// editor of a table's cell).
    /// Only a listening reader's walks ask; the frame's drawing then finds the rows made.</summary>
    internal override void RealizeForAccessibility()
    {
        if (RowsAreComposite || _retained is not null || StaleRowHoldsFocus()) UpdateContentSize();
    }

    /// <summary>The tint under the pointer (<see cref="HoverHighlight"/>) and the selection, when
    /// the list draws them (<see cref="SelectionHighlight"/>): at the rows on screen, under them,
    /// as a box would draw its own background and border. Rows are realized by now
    /// (<see cref="UpdateContentSize"/> runs first).</summary>
    internal override void RenderUnderContent(IRenderContext ctx)
    {
        if (_activeElements.Count == 0) return;
        if (_hoverHighlight is { } hover)
        {
            foreach (var (index, row) in _activeElements)
                if (row.Element.IsHovered && !IsItemSelected(index) && !DrawsOverItsFill(row.Element) && TakesHover(index, row.Element))
                    DrawHighlight(ctx, in hover, row.Element);
        }
        if (_selectionHighlight is not { } highlight) return;
        if (!CanSelectMultiple)
        {
            if (_selectedIndex >= 0 && _activeElements.TryGetValue(_selectedIndex, out var row)
                && !DrawsOverItsFill(row.Element))
                DrawHighlight(ctx, in highlight, row.Element);
            return;
        }
        if (_multiSelected.Count == 0) return;
        foreach (var (index, row) in _activeElements)
            if (_multiSelected.Contains(index) && !DrawsOverItsFill(row.Element))
                DrawHighlight(ctx, in highlight, row.Element);
    }

    /// <summary>A sticky row has a fill of its own, which would cover what is drawn under the rows,
    /// and rows going by under it would cover it where it is held. Its highlights are drawn on
    /// that fill (<see cref="RenderOverStickyRow"/>).</summary>
    private bool DrawsOverItsFill(Element row) =>
        _stickyRowFor is not null && row.PositionRead.Type == PositionType.Sticky;

    internal override void RenderOverStickyRow(IRenderContext ctx, Element row)
    {
        if (_stickyRowFor is null) return;
        // Which row it is, from where it is laid out: a list holds few of these.
        int index = IndexAt(row.Layout.AbsoluteBorderBox.Y - Layout.AbsoluteContentBox.Y - _headerHeight + 0.5f);
        bool selected = IsItemSelected(index);
        if (_hoverHighlight is { } hover && row.IsHovered && !selected && TakesHover(index, row))
            DrawHighlight(ctx, in hover, row);
        if (_selectionHighlight is { } highlight && selected)
            DrawHighlight(ctx, in highlight, row);
    }

    /// <summary>A frozen column in a row (<c>.Sticky(left: 0)</c>) needs a fill to hide the cells
    /// scrolled under it, and that fill covers what the list drew under the row: the row's
    /// highlights are drawn again on it, clipped to it, so the tint under the pointer and the
    /// selection reach it from anywhere on the row. One with no fill of its own shows them as they
    /// are under it.</summary>
    internal override void RenderOverStickyCell(IRenderContext ctx, Element cell, Element row)
    {
        if (_hoverHighlight is null && _selectionHighlight is null) return;
        if (_flow == ListFlow.Columns || cell is not BoxElement box
            || (box.BackgroundColor.A == 0 && box.BackgroundGradient is null)) return;
        // Which row it is, from where it is laid out, and only one of the rows the list keeps.
        int index = IndexAt(row.Layout.AbsoluteBorderBox.Y - Layout.AbsoluteContentBox.Y - _headerHeight + 0.5f);
        if (!_activeElements.TryGetValue(index, out var kept) || !ReferenceEquals(kept.Element, row)) return;
        bool selected = IsItemSelected(index);
        RowHighlight highlight;
        if (selected && _selectionHighlight is { } chosen) highlight = chosen;
        else if (!selected && _hoverHighlight is { } hover && row.IsHovered && TakesHover(index, row)) highlight = hover;
        else return;
        // The context is moved by the cell's shift: clipped where the cell is drawn, the row's
        // highlight is drawn where the row is.
        var shift = cell.StickyShift;
        if (box.CornerRadius.IsZero) ctx.PushClip(cell.Layout.AbsoluteBorderBox);
        else ctx.PushRoundedClip(cell.Layout.AbsoluteBorderBox, box.CornerRadius);
        ctx.PushTranslate(-shift.X, -shift.Y);
        DrawHighlight(ctx, in highlight, row);
        ctx.Pop();
        ctx.Pop();
    }

    // BoxElement.Render's calls for a background with a solid border, or none: one call for a
    // uniform width, and for widths per side the fill and then the border on its own.
    private static void DrawHighlight(IRenderContext ctx, in RowHighlight highlight, Element row)
    {
        var box = row.Layout.AbsoluteBorderBox;
        var w = highlight.Widths;
        bool ring = highlight.BorderColor.A > 0 && (w.Top > 0 || w.Right > 0 || w.Bottom > 0 || w.Left > 0);
        if (highlight.Background.A == 0 && !ring) return;
        if (ring && !(w.Top == w.Right && w.Right == w.Bottom && w.Bottom == w.Left))
        {
            if (highlight.Background.A > 0)
                ctx.DrawRoundedRect(box, highlight.CornerRadius, highlight.Background, Color.Transparent, default);
            ctx.DrawBorder(box, highlight.CornerRadius, highlight.BorderColor, w, BorderStyle.Solid);
            return;
        }
        ctx.DrawRoundedRect(box, highlight.CornerRadius, highlight.Background,
            ring ? highlight.BorderColor : Color.Transparent,
            ring ? w : default);
    }

    private void LayoutVisibleChildren()
    {
        if (_childLayoutEngine is null || Children.Count == 0)
            return;

        var contentBox = Layout.AbsoluteContentBox;
        var viewportWidth = contentBox.Width;
        bool columns = _flow == ListFlow.Columns;
        // A row is laid out at least RowWidth wide; a cell at its column's width.
        float rowWidth = Math.Max(viewportWidth, _rowWidth);

        // Style-resolve and layout only newly created children (those still dirty).
        // Reused elements already have valid internal layout from a prior frame.
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child == _overlayHost || child == _headerHost) continue;   // PlaceSelectionOverlay, PlaceHeader
            if ((child.DirtyFlags & DirtyFlags.Style) != 0)
            {
                // Under this list, as the style pass resolves a row whenever it next passes
                // through, and as it resolves any other child. Resolved under the theme's
                // defaults instead, a row inherited nothing set above the list, and the next
                // style pass changed its font size (the theme's 16 px to the 12–13 px apps set
                // above their lists) and marked every box and icon of every row for layout.
                StyleResolver.ResolveUnder(child, ResolvedInherited, _activeTheme);
            }

            // A row's margins are laid out inside its place: as wide as the list less its
            // horizontal margins, as tall as its place less its vertical ones (RealizeRow).
            if ((child.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                var margin = child.BoxRead.Margin;
                if (!columns)
                    _childLayoutEngine.PerformLayout(child, rowWidth - margin.Horizontal,
                        (child == _spacer || child == _heldGap ? _itemHeight : HeightOf(RowOfChild(i))) - margin.Vertical);
                else if (child == _spacer)
                    _childLayoutEngine.PerformLayout(child, 0, 0);
                else
                    _childLayoutEngine.PerformLayout(child, _columnWidth - margin.Horizontal, _itemHeight - margin.Vertical);
            }
        }

        if (columns)
        {
            // Every cell at its column and row, in content space, its margins inside its place.
            for (int i = 0; i < Children.Count; i++)
            {
                var child = Children[i];
                if (child == _overlayHost) continue;   // PlaceSelectionOverlay
                if (child == _spacer)
                {
                    SetAbsolutePosition(child, contentBox.X, contentBox.Y);
                    continue;
                }
                var cell = CellRect(RowOfChild(i), _rowsPerColumn);
                var margin = child.BoxRead.Margin;
                SetAbsolutePosition(child, contentBox.X + cell.X + margin.Left, contentBox.Y + cell.Y + margin.Top);
            }
            return;
        }

        // Position every child at its exact virtual Y coordinate, the rows below the header.
        // Using analytical positions (index * itemHeight) avoids two pitfalls:
        //  - accumulating from Layout.Height would use stale cached spacer height
        //  - additive offsetting would double-shift reused elements
        float rowsTop = contentBox.Y + _headerHeight;
        for (int i = 0; i < Children.Count; i++)
        {
            var child = Children[i];
            if (child == _overlayHost || child == _headerHost) continue;
            float targetY = child == _spacer ? contentBox.Y
                : child == _heldGap ? rowsTop + OffsetOf(_heldRow + 1)
                : rowsTop + OffsetOf(RowOfChild(i));

            var margin = child.BoxRead.Margin;
            SetAbsolutePosition(child, contentBox.X + margin.Left, targetY + margin.Top);
        }
    }

    /// <summary>The row at <paramref name="child"/> among the children: Children[0] is the spacer and
    /// item k of the window sits at Children[1 + k], or behind a row held above the window and
    /// its gap.</summary>
    private int RowOfChild(int child) =>
        _heldRow < 0 ? _visibleStart + (child - 1)
        : child == 1 ? _heldRow
        : _visibleStart + (child - 3);

    private static void SetAbsolutePosition(Element element, float targetAbsX, float targetAbsY)
    {
        float dx = targetAbsX - element.Layout.AbsoluteX;
        float dy = targetAbsY - element.Layout.AbsoluteY;

        if (dx == 0 && dy == 0) return;

        element.Layout = element.Layout with
        {
            AbsoluteX = element.Layout.AbsoluteX + dx,
            AbsoluteY = element.Layout.AbsoluteY + dy
        };
        OffsetDescendants(element, dx, dy);
    }

    private static void OffsetDescendants(Element element, float dx, float dy)
    {
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            child.Layout = child.Layout with
            {
                AbsoluteX = child.Layout.AbsoluteX + dx,
                AbsoluteY = child.Layout.AbsoluteY + dy
            };
            OffsetDescendants(child, dx, dy);
        }
    }

    /// <summary>The array the last window's children were handed over in, made again only when their
    /// count changes: a wheel notch moves the window by a row or two and keeps the count.</summary>
    private Element[]? _childArray;

    private void SyncVisibleItems()
    {
        if ((_itemTemplate is null && _itemRowTemplate is null && _itemStateTemplate is null) || _items.Count == 0)
        {
            // No rows; a table with none still shows its header.
            if (HeaderHost is { } onlyHeader)
            {
                // HeaderHost is a child, so a list with one child holds it alone.
                if (Children.Count != 1) ReplaceChildren(onlyHeader);
            }
            else if (Children.Count > 0)
                ReplaceChildren();
            _childArray = null;   // it held the rows just let go
            _visibleStart = -1;
            _visibleEnd = -1;
            _heldRow = -1;
            _moving?.Clear();
            _rowsToldByPlace = false;
            return;
        }

        var viewport = Layout.AbsoluteContentBox;
        if (viewport.Height <= 0) return;
        bool columns = _flow == ListFlow.Columns;
        if (columns && viewport.Width <= 0) return;

        // Calculate visible range with 1-item overscan on each side
        int newStart, newEnd;
        if (columns)
        {
            // The columns the viewport shows, partly shown ones included, and no more: they are
            // realized in the same render pass that moved the offset.
            int rows = _rowsPerColumn;
            int firstColumn = (int)(_scrollOffsetX / _columnWidth);
            int lastColumn = (int)((_scrollOffsetX + viewport.Width) / _columnWidth);
            newStart = Math.Min(_items.Count, firstColumn * rows);
            newEnd = Math.Min(_items.Count, (lastColumn + 1) * rows);
        }
        else if (_offsets is null)
        {
            // The offset down is the rows' own (they start below the header); they show in the
            // viewport less the header.
            newStart = Math.Max(0, (int)(_scrollOffsetY / _itemHeight) - 1);
            int maxVisible = (int)Math.Ceiling((viewport.Height - _headerHeight) / _itemHeight) + 3;
            newEnd = Math.Min(_items.Count, newStart + maxVisible);
        }
        else
        {
            // Unequal rows: find the first by binary search, then walk to the viewport's
            // bottom. Walking costs one step per visible row, not per row in the list.
            newStart = Math.Max(0, IndexAt(_scrollOffsetY) - 1);
            float bottom = _scrollOffsetY + viewport.Height - _headerHeight;
            newEnd = newStart;
            while (newEnd < _items.Count && OffsetOf(newEnd) < bottom) newEnd++;
            newEnd = Math.Min(_items.Count, newEnd + 2);   // overscan below
        }

        // The same window holds the same row: both follow the first row on screen.
        if (newStart == _visibleStart && newEnd == _visibleEnd)
            return;

        // The held row, when it stands above the window: it is realized with it.
        int held = -1;
        if (_stickyRowFor is not null)
        {
            EnsureStickyRows();
            held = HeldRowNow();
            if (held >= newStart) held = -1;
        }

        // Return elements that are no longer visible to the recycle pool
        foreach (var (index, row) in _activeElements)
        {
            if ((index < newStart || index >= newEnd) && index != held)
            {
                _recyclePool.Add(row.Element);
                _dropping.Add(index);
            }
        }

        // Remove stale entries
        foreach (var index in _dropping)
            _activeElements.Remove(index);
        _dropping.Clear();

        // Create or reuse elements for newly visible items
        var making = Components.Making.Now;
        making.Push(this);
        try
        {
            if (held >= 0) RealizeRow(held, making);
            for (int i = newStart; i < newEnd; i++)
                RealizeRow(i, making);
        }
        finally
        {
            making.Pop();
        }
        // Whatever was held back and not asked for again has left the viewport for good.
        _retained = null;
        _moving?.Clear();
        _movingNext = 0;
        _rowsToldByPlace = false;

        // Update spacer height to push items to correct virtual positions, below the header; in
        // columns the cells are placed absolutely and it takes no room.
        _spacer.Box.Height = columns ? 0 : _headerHeight + OffsetOf(held >= 0 ? held : newStart);
        _spacer.Box.Width = columns ? Dimension.Px(0) : Dimension.Auto;
        _spacer.Flex.FlexShrink = 0;
        _spacer.BackgroundColor = Color.Transparent;
        if (held >= 0)
        {
            var gap = _heldGap ??= new BoxElement { BackgroundColor = Color.Transparent };
            gap.Box.Height = OffsetOf(newStart) - OffsetOf(held + 1);
            gap.Flex.FlexShrink = 0;
        }

        // Kept rows, all of them, in the order they stand: only a height moved, and replacing
        // the children with themselves would tell assistive technology the structure changed.
        if (KeepsRows && ChildrenAreRealized(newStart, newEnd, held))
        {
            MarkLayoutDirty();
            _visibleStart = newStart;
            _visibleEnd = newEnd;
            _heldRow = held;
            return;
        }

        // Build children array: spacer + the row held above the window and its gap + visible
        // items in order, the overlay's box over them, and the header's last
        var host = OverlayShown ? _overlayHost : null;
        var header = HeaderHost;
        int firstRow = held >= 0 ? 3 : 1;
        int count = firstRow + (newEnd - newStart) + (host is null ? 0 : 1) + (header is null ? 0 : 1);
        // The list's own array again while the count holds: ReplaceChildren copies it into the
        // child list and keeps nothing of it, and every slot is written below. Taken out of the
        // field while in use, in case anything the replace runs comes back here.
        var children = _childArray is { } kept && kept.Length == count ? kept : new Element[count];
        _childArray = null;
        children[0] = _spacer;
        if (held >= 0)
        {
            children[1] = _activeElements[held].Element;
            children[2] = _heldGap!;
        }
        for (int i = newStart; i < newEnd; i++)
            children[firstRow + i - newStart] = _activeElements[i].Element;
        if (host is not null) children[firstRow + newEnd - newStart] = host;
        if (header is not null) children[^1] = header;

        ReplaceChildren(children);
        _childArray = children;

        _visibleStart = newStart;
        _visibleEnd = newEnd;
        _heldRow = held;
    }

    /// <summary>Makes row <paramref name="index"/> when it is not realized, and forces it to what the
    /// list decides about it.</summary>
    private void RealizeRow(int index, Components.Making making)
    {
        if (_activeElements.TryGetValue(index, out var live))
        {
            // A kept cell moves to another column and row when the rows per column change.
            if (_flow == ListFlow.Columns)
            {
                if (PlaceCell(live.Element, index)) live.Element.MarkLayoutDirty();
                TellSelected(live.Element, index);
                return;
            }
            // A kept row's height can move without its item changing (a height function
            // rebuilt with the owner); it is forced again, the way a new row is below.
            if (KeepsRows && live.Element.Box.Height != Dimension.Px(RowHeight(live.Element, index)))
            {
                live.Element.Box.Height = RowHeight(live.Element, index);
                live.Element.MarkLayoutDirty();
            }
            if (_stickyRowFor is not null) MarkSticky(live.Element, index);
            TellSelected(live.Element, index);
            return;
        }

        // Recycle: take from pool, but recreate from template
        // (recycled element structure may differ)
        if (_recyclePool.Count > 0)
            _recyclePool.RemoveAt(_recyclePool.Count - 1);
        var item = _items[index];
        var state = KeepsRows ? StateOf(index) : default;

        // A row the patch moved off this item's old index comes back unmade.
        if (_moving is { Count: > 0 } && TakeMovingRow(item, state) is { } moved)
        {
            if (_flow == ListFlow.Columns)
            {
                if (PlaceCell(moved, index)) moved.MarkLayoutDirty();
            }
            else if (moved.Box.Height != Dimension.Px(RowHeight(moved, index)))
            {
                moved.Box.Height = RowHeight(moved, index);
                moved.MarkLayoutDirty();
            }
            if (_stickyRowFor is not null) MarkSticky(moved, index);
            TellSelected(moved, index);
            _activeElements[index] = new Row(moved, item, state);
            return;
        }

        Element element;
        int mark = making.Mark;
        try
        {
            element = _itemStateTemplate is { } stateTemplate ? stateTemplate(item, state)
                : _itemRowTemplate is { } rowTemplate ? rowTemplate(item, state.IsSelected)
                : _itemTemplate!(item);
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e, this, UnhandledExceptionSource.Build))
        {
            making.Lose(mark);
            // Told once the rows are made: the application's answer may change this list.
            UnhandledExceptions.Hold(e, UnhandledExceptionSource.Build, this);
            element = new FailedRow();
        }

        // A keyed row that was on screen before the invalidation is patched from the
        // fresh one and kept, the way the reconciler keeps a keyed child: same object,
        // same focus, same caret. Its layout is stale, so it is laid out again below.
        if (element.Key is { } key && _retained is { } retained
            && retained.Remove(key, out var kept) && Components.TreeDiffer.TryPatch(kept, element))
        {
            element = kept;
            element.MarkLayoutDirty();
            // Taken by its key, it cannot also be handed back for an item equal to its old one.
            if (_moving is { Count: > 0 } moving)
                for (int m = 0; m < moving.Count; m++)
                    if (ReferenceEquals(moving[m].Element, kept)) { moving.RemoveAt(m); break; }
        }

        if (_flow == ListFlow.Columns)
        {
            // A cell: one column wide and one item tall, less its margins, placed at its column and row.
            var margin = element.BoxRead.Margin;
            element.Box.Width = Math.Max(0f, _columnWidth - margin.Horizontal);
            element.Box.Height = Math.Max(0f, _itemHeight - margin.Vertical);
            element.Flex.FlexShrink = 0;
            element.Position.Type = PositionType.Absolute;
            PlaceCell(element, index);
        }
        else
        {
            // Force item to its row height, full width (at least RowWidth): its place's, less its
            // margins, which are laid out inside the place (LayoutVisibleChildren).
            element.Box.Height = RowHeight(element, index);
            element.Flex.FlexShrink = 0;
            if (_rowWidth > 0)
                element.Box.MinWidth = Dimension.Px(Math.Max(0f, _rowWidth - element.BoxRead.Margin.Horizontal));
        }
        if (_stickyRowFor is not null) MarkSticky(element, index);
        TellSelected(element, index);

        _activeElements[index] = new Row(element, item, state);
    }

    /// <summary>Whether a row a patch let go of may move to another index: not one the pointer is on
    /// or pressed on, unless the focus is in it, since it would take its hover tint or its press
    /// away from the pointer until the pointer moves. Made again, as before, it comes back without
    /// them.</summary>
    private bool CanMove(Element row) => !(row.IsHovered || row.IsPressed) || RowOfFocus() == row;

    /// <summary>The child of this list the focused element is in, or null.</summary>
    private Element? RowOfFocus()
    {
        if (FocusManager?.FocusedElement is not { } below) return null;
        for (var above = below.Parent; above is not null; below = above, above = above.Parent)
            if (ReferenceEquals(above, this)) return below;
        return null;
    }

    /// <summary>Whether the focus is in a row that stands for no item until the window is realized: one a
    /// patch moved, which the frame's accessibility tree reads at its new item, or one let go of.</summary>
    private bool StaleRowHoldsFocus() =>
        _visibleStart < 0 && RowOfFocus() is { } row && row is not ListHeaderHost
        && ((IAccessibleItemSource)this).ItemOfRow(row) < 0;

    /// <summary>Takes out of <see cref="_moving"/> a row made from an item equal to
    /// <paramref name="item"/> in the <paramref name="state"/> it is made in at its new index, or null. The search starts
    /// after the row handed back last: a shift hands them back in the order they stood, so each is
    /// found at once.</summary>
    private Element? TakeMovingRow(T item, ListItemState state)
    {
        var moving = _moving!;
        var comparer = EqualityComparer<T>.Default;
        int count = moving.Count;
        int start = _movingNext < count ? _movingNext : 0;
        for (int n = 0; n < count; n++)
        {
            int m = start + n < count ? start + n : start + n - count;
            var row = moving[m];
            if (row.State != state || !comparer.Equals(row.Item, item)) continue;
            moving.RemoveAt(m);
            _movingNext = m;
            // Held back by its key as well (DropGathered): it is taken, and no other realization
            // may have it.
            if (row.Element.Key is { } key && _retained is { } retained
                && retained.TryGetValue(key, out var held) && ReferenceEquals(held, row.Element))
                retained.Remove(key);
            return row.Element;
        }
        return null;
    }

    /// <summary>Makes <paramref name="row"/> sticky or not, as <see cref="StickyRowFor"/> says of
    /// <paramref name="index"/>: what the renderer, the hit tester and the accessibility tree move.</summary>
    private void MarkSticky(Element row, int index)
    {
        var type = IsStickyRow(index) ? PositionType.Sticky : PositionType.Relative;
        // Held below the header, where the rows' part of the viewport starts.
        var top = Dimension.Px(_headerHeight);
        var position = row.PositionRead;
        if (position.Type == type && (type != PositionType.Sticky || position.Top == top)) return;
        row.Position.Type = type;
        if (type == PositionType.Sticky) row.Position.Top = top;
    }

    /// <summary>Puts a cell of column flow at its column and row, in content space, its margins
    /// inside its place as <see cref="LayoutVisibleChildren"/> puts it (the layout pass places an
    /// absolute child by Left and Top alone). True when it moved.</summary>
    private bool PlaceCell(Element cell, int index)
    {
        var margin = cell.BoxRead.Margin;
        var left = Dimension.Px(index / _rowsPerColumn * _columnWidth + margin.Left);
        var top = Dimension.Px(index % _rowsPerColumn * _itemHeight + margin.Top);
        var position = cell.Position;
        if (position.Left == left && position.Top == top) return false;
        position.Left = left;
        position.Top = top;
        return true;
    }

    /// <summary>Whether the children are already the spacer, the row held above the window and its gap
    /// when there is one, and rows <paramref name="start"/> to <paramref name="end"/> as realized, in
    /// order, the overlay's box when it is shown, and the header's when there is one.</summary>
    private bool ChildrenAreRealized(int start, int end, int held)
    {
        var children = Children;
        var host = OverlayShown ? _overlayHost : null;
        var header = HeaderHost;
        int firstRow = held >= 0 ? 3 : 1;
        if (children.Count != firstRow + (end - start) + (host is null ? 0 : 1) + (header is null ? 0 : 1)
            || children[0] != _spacer)
            return false;
        if (held >= 0 && (children[1] != _activeElements[held].Element || children[2] != _heldGap))
            return false;
        if (host is not null && children[firstRow + end - start] != host)
            return false;
        if (header is not null && children[^1] != header)
            return false;
        for (int i = start; i < end; i++)
            if (children[firstRow + i - start] != _activeElements[i].Element)
                return false;
        return true;
    }

    // Of what it copies below, the rows' heights reach layout, and every path that changes them
    // marks it: InvalidateItems and the height check in KeepUnchangedRows. The rows themselves are
    // made, laid out and placed as the list is drawn (DropGathered marks paint). An item-rows list
    // patched by a rebuild that changed none of its heights keeps its layout, and so do the boxes
    // around it.
    private protected override bool PatchMarksOwnLayout => true;

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is VirtualListElement<T> vl)
        {
            // Rows are kept only from item rows to item rows, or state rows to state rows, of the
            // same height; anything else makes them another way, and they are all made again.
            bool keepRows = ((_itemRowTemplate is not null && vl._itemRowTemplate is not null)
                    || (_itemStateTemplate is not null && vl._itemStateTemplate is not null))
                && _itemHeight == vl._itemHeight
                && _flow == vl._flow && _columnWidth == vl._columnWidth && _rowWidth == vl._rowWidth;
            // The fields, not the setters: a flow arrived at by a rebuild keeps the offset it has
            // (clamped to the new geometry), and every row is made again below. A column reveal
            // held for the old flow is dropped, as the setter drops it.
            if (_flow != vl._flow) _pendingColumnReveal = -1;
            _flow = vl._flow;
            _columnWidth = vl._columnWidth;
            _rowWidth = vl._rowWidth;
            _headerHost?.FitTo(_rowWidth);
            // A new header is patched into the one on screen, as a keyed row is, so a column head
            // keeps its focus; one handed back stays; anything else takes its place.
            if (_header is not { Parent: not null } liveHeader || vl._header is not { } header
                || ReferenceEquals(liveHeader, header) || !Components.TreeDiffer.TryPatch(liveHeader, header))
                Header = vl._header;
            bool heightsFromFunction = _itemHeightFor is not null || vl._itemHeightFor is not null;
            _itemTemplate = vl._itemTemplate;
            _itemRowTemplate = vl._itemRowTemplate;
            _itemStateTemplate = vl._itemStateTemplate;
            _itemHeight = vl._itemHeight;
            // The height function closes over the freshly built row model, so it must ride
            // across the patch like the template does — keeping the old one would measure
            // the previous render's rows. Its offsets are dropped so they rebuild.
            if (!ReferenceEquals(_itemHeightFor, vl._itemHeightFor))
            {
                _itemHeightFor = vl._itemHeightFor;
                _offsets = null;
            }
            // Rows realized as sticky elements go when a list stops holding them; otherwise they
            // are told again over the rows the patch brings, as the heights are worked out.
            if (_stickyRowFor is not null && vl._stickyRowFor is null) InvalidateItems(keepLabels: true);
            _stickyRowFor = vl._stickyRowFor;

            // First: it decides the selected state rows are made with, which the selection
            // below and the kept rows' check compare against.
            SelectionHighlight = vl.SelectionHighlight;
            HoverHighlight = vl.HoverHighlight;
            HoverRowFor = vl.HoverRowFor;
            // A new overlay is patched into the one on screen, as a keyed row is; one handed back
            // stays; anything else goes in its place on the next frame.
            if (_selectionOverlay is not { Parent: not null } live || vl._selectionOverlay is not { } overlay
                || ReferenceEquals(live, overlay) || !Components.TreeDiffer.TryPatch(live, overlay))
                SelectionOverlay = vl._selectionOverlay;
            // Accessibility state is rebuilt fresh each render in declarative UIs,
            // so it must ride across the patch — otherwise the a11y selection and
            // activation wiring freeze at their first-mount values.
            SetSelectedIndex(vl.SelectedIndex, dropRows: !keepRows);
            // The cursor rides across the same way, before rows are kept or dropped: the kept
            // rows' check below compares the state each row is made in, cursor included.
            SetCurrentIndex(vl.CurrentIndex, dropRows: !keepRows);
            OnItemActivate = vl.OnItemActivate;
            AccessibleLabel = vl.AccessibleLabel;
            RowsAreComposite = vl.RowsAreComposite;
            TakesAncestorFocus = vl.TakesAncestorFocus;
            CanSelectMultiple = vl.CanSelectMultiple;
            OnSelectionChanged = vl.OnSelectionChanged;
            // Handlers aren't copied on patch, but this flag gates the mounted
            // instance's own handler, so it has to ride across.
            KeyboardScrollEnabled = vl.KeyboardScrollEnabled;
            TableKey = vl.TableKey;
            // The live multi-selection lives on the mounted instance (it's mutated
            // by AT, not rebuilt), so only adopt the rebuilt set when it carries one.
            if (vl._multiSelected.Count > 0)
            {
                _multiSelected.Clear();
                foreach (var i in vl._multiSelected) _multiSelected.Add(i);
                TellRowsSelected();
            }

            if (keepRows)
            {
                KeepUnchangedRows(vl._items, heightsFromFunction);
                return;
            }

            // Adopt the rebuilt items and re-realize the visible window on every
            // patch — not only when the Items reference changed. The tree differ
            // wipes our internally-realized rows on each reconcile (the incoming
            // element carries no children; rows are created during render), so if
            // we skip InvalidateItems here, SyncVisibleItems' early-out sees an
            // unchanged visible range and never rebuilds — leaving the rows blank
            // after any MarkDirty() rebuild that reused the same list instance.
            // Re-realizing spans only the viewport (~dozens of rows), so it's cheap
            // even for large lists, and it refreshes each row's template closure so
            // captured per-row state (cursor/selection/marks) can't go stale.
            _items = vl._items;
            InvalidateItems();
        }
    }

    /// <summary>
    /// The item-rows patch: adopts the rebuilt items and lets go of only the realized rows that
    /// no longer match what they were made from — another item at their index (compared with
    /// <see cref="EqualityComparer{T}.Default"/>, also when the same list came back, since it
    /// may have been changed in place), another selected state, or an index past the end. The
    /// rest stay as they are, children of this list, laid out; the next frame realizes only the
    /// gaps. A row let go of goes to <see cref="_moving"/>, and the next frame hands it back to
    /// an index where an equal item stands in the same selected state: an insertion above the
    /// rows, a removal or a filter moves the rows it shifts instead of making them again.
    /// </summary>
    /// <param name="heightsFromFunction">Whether row heights came, or now come, from
    /// <see cref="ItemHeightFor"/>: then they are worked out again.</param>
    private void KeepUnchangedRows(IReadOnlyList<T> items, bool heightsFromFunction)
    {
        _items = items;
        var comparer = EqualityComparer<T>.Default;
        // An item a reader was given the label of, and another item at its index now (or none): the
        // frame's walk makes its node again and tells its new name, or that it is gone, as a build
        // would. A row made again asks the walk (the list's children change), but the item's row may
        // be off screen, not an element, and then only the kept label knows; a change of the list's
        // name asks it. Labels are kept only by the tree's builds and walks on the UI thread: with
        // no reader, none.
        if (_labels is { } told && ForgetReplaced(told, items, comparer))
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        foreach (var (index, row) in _activeElements)
        {
            // Not made at all: made again, wherever its item is now.
            if (row.Element is FailedRow)
            {
                _dropping.Add(index);
                continue;
            }
            if (index < items.Count && comparer.Equals(row.Item, items[index]))
            {
                // The same item: kept, or made again in its other state.
                if (row.State != StateOf(index)) _dropping.Add(index);
                continue;
            }
            _dropping.Add(index);
            if (!_rowsToldByPlace && CanMove(row.Element)) (_moving ??= []).Add(row);
        }
        DropGathered();

        // A height function closes over the rebuilt rows, so its heights are worked out again,
        // as every patch has always done. When one moved, the window is realized again so the
        // spacer and the kept rows take them (without re-making a row whose item did not change),
        // and the list is laid out again; the same when a list stops using one and every row goes
        // back to ItemHeight. When none moved there is nothing to redo: a diff list patched by a
        // rebuild for something beside it laid out itself and everything around it on every key.
        // They are compared with the last ones worked out, also when the app told the list with
        // InvalidateRows first (which lays the window out again by itself), and the ones worked
        // out here are the ones the layout pass uses: it worked them out a second time.
        if (heightsFromFunction)
        {
            _offsets = null;
            if (EnsureOffsets())
            {
                _visibleStart = -1;
                _visibleEnd = -1;
                MarkLayoutDirty();
                MarkPaintDirty();
            }
        }

        // The same for the sticky rows, over the rebuilt rows: moved, the window is realized
        // again, which tells each kept row what it is.
        if (_stickyRowFor is not null || _stickyCount > 0)
        {
            _stickyRowsCurrent = false;
            if (EnsureStickyRows())
            {
                _visibleStart = -1;
                _visibleEnd = -1;
                MarkLayoutDirty();
                MarkPaintDirty();
            }
        }
    }

    /// <summary>Lets go of each kept label whose item is no longer equal to the item at its index, or
    /// whose index is past the items' end now, and says whether one of them has no row this patch makes
    /// again: a row made again asks the walk itself, at the time it always has. Each label would be made
    /// again when asked for anyway; let go, it does not ask for another walk at the next patch when none
    /// asks for the labels (a list over 2,000 items serves them from the list). O(n) comparisons,
    /// nothing made. Says so too for items added past the labels kept when the first of them has no
    /// row, and grows the labels kept to the items' number.</summary>
    private bool ForgetReplaced(ItemLabel[] told, IReadOnlyList<T> items, EqualityComparer<T> comparer)
    {
        bool ask = false;
        for (int i = 0; i < told.Length; i++)
        {
            if (!told[i].Made || i < items.Count && comparer.Equals(told[i].Item, items[i])) continue;
            told[i] = default;
            if (!_activeElements.TryGetValue(i, out var row) || i < items.Count && comparer.Equals(row.Item, items[i]))
                ask = true;
        }
        // Items added past the end of what a reader was given, the first of them with no row (below
        // the window): no row is made, so nothing else asks for the walk, and a reader's list stayed
        // short until something else walked or built the tree. The walk makes their nodes and tells
        // them, as a build would. The labels kept grow to the items' number, so a list whose labels the
        // walk does not ask for (over 2,000 items, served on demand) asks once, not at every patch.
        if (told.Length < items.Count && !_activeElements.ContainsKey(told.Length))
        {
            Array.Resize(ref _labels, items.Count);
            ask = true;
        }
        return ask;
    }
}

/// <summary>Holds a list's <see cref="VirtualListElement{T}.Header"/>: as wide as a row (the
/// viewport's width, at least the list's RowWidth), as tall as the header lays out, its header
/// stretched across it. Placed by the list at the top of the viewport in content space, drawn and hit
/// over the rows and the selection's overlay.</summary>
internal sealed class ListHeaderHost : BoxElement
{
    public ListHeaderHost()
    {
        Position.Type = PositionType.Absolute;
        Position.Top = Dimension.Px(0);
        Position.Left = Dimension.Px(0);
        Position.ZIndex = 2;
        Box.Width = Dimension.Percent(100);
        Flex.Direction = FlexDirection.Column;
        Flex.AlignItems = AlignItems.Stretch;
    }

    /// <summary>At least <paramref name="rowWidth"/> wide (none at 0), as the rows are.</summary>
    public void FitTo(float rowWidth)
    {
        var min = rowWidth > 0f ? Dimension.Px(rowWidth) : Dimension.None;
        if (BoxRead.MinWidth == min) return;
        Box.MinWidth = min;
        MarkLayoutDirty();
    }

    /// <summary>
    /// The header box of <paramref name="element"/>, a list with a header: the last of its children
    /// while it has one. Walks that go in reading order (Tab's, the accessibility tree's) meet it
    /// before the list, where it stands on screen, rather than after the rows as a child.
    /// </summary>
    internal static ListHeaderHost? Of(Element element)
    {
        if (element is not ScrollViewElement) return null;
        var children = element.Children;
        return children.Count > 0 && children[children.Count - 1] is ListHeaderHost host ? host : null;
    }
}

/// <summary>Holds a list's <see cref="VirtualListElement{T}.SelectionOverlay"/>: as wide as a row,
/// given the selected row's height, its content against the end. The pointer goes through it, and
/// through what it holds, to the row under it.</summary>
internal sealed class SelectionOverlayHost : BoxElement
{
    public SelectionOverlayHost()
    {
        Position.Type = PositionType.Absolute;
        Position.Top = Dimension.Px(0);
        Position.Left = Dimension.Px(0);
        Box.Width = Dimension.Percent(100);
        Flex.Direction = FlexDirection.Row;
        Flex.JustifyContent = JustifyContent.FlexEnd;
        Flex.AlignItems = AlignItems.Stretch;
    }

    public override bool HitTest(Point point) => false;
}
