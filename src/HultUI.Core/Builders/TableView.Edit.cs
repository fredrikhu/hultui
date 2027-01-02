using System.Runtime.CompilerServices;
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

// Cells edited in place: one at a time, by an editor that takes the cell's place in its row.
public sealed partial class TableView<T>
{
    private readonly bool _editable;
    private TableCellEdit<T>? _edit;
    private bool _writing;
    // The column F2 goes to: the one edited last.
    private string? _editedColumn;

    // The live list and the rows it was given last, for a table with a column to edit.
    private readonly Ref<VirtualListElement<T>> _listRef = new();
    private IReadOnlyList<T>? _items;
    private Func<KeyDownEvent, bool>? _listKey;
    private Action<DoubleClickEvent>? _rowDoubleClicked;
    private Action<ClickEvent>? _rowClicked;

    /// <summary>What starts the edit of a cell: a double click (the default), a click, or only
    /// <see cref="BeginEdit"/>.</summary>
    public TableEditTrigger EditTrigger { get; set; }

    /// <summary>
    /// Names a row, when the app puts new objects in its rows' place: a row read again from a server, a record
    /// with one value changed. The edit of a cell goes on through that when the new object has the same key,
    /// and is dropped when its row is gone. Without a key a row is its object (a struct: one equal to it), or an
    /// equal one.
    /// </summary>
    public Func<T, object>? RowKey { get; set; }

    /// <summary>The cell being edited; null when none is.</summary>
    public TableCellEdit<T>? Editing => _edit;

    /// <summary>
    /// Edits a cell of <paramref name="item"/>'s row, which is brought into view: the one in
    /// <paramref name="columnId"/>, or when that is null the one in the column edited last, else in the first
    /// column that can be edited. The cell being edited is committed first (<see cref="CommitEdit"/>). The row may be one the
    /// app has just added, for the next build to show. The table has to be shown with <see cref="List"/> or
    /// <see cref="Body"/>. False, and nothing is edited, for a cell that cannot be, or while the one being edited holds a text
    /// its column refuses.
    /// </summary>
    public bool BeginEdit(T item, string? columnId = null)
    {
        var column = columnId is null ? ColumnToEdit(item) : Column(columnId);
        if (column is null || !IsVisible(column) || !CanEdit(item, column)) return false;
        if (_edit is { } open)
        {
            bool sameRow = SameRow(open.Item, item);
            if (sameRow && ReferenceEquals(open.Column, column))
            {
                FocusEditor(open);
                return true;
            }
            int count = _items?.Count ?? 0;
            if (!Commit(open, giveBack: false, andNext: true))
            {
                FocusEditor(open);
                return false;
            }
            if (sameRow)
            {
                int row = RowWritten(open, count);
                Open(row >= 0 ? _items![row] : open.Item, row, column, open.FocusBefore, rowWritten: true);
                return true;
            }
            Open(item, IndexOf(_items, item, -1), column, open.FocusBefore, rowWritten: false);
            return true;
        }
        Open(item, IndexOf(_items, item, -1), column, EditRoot?.FocusManager?.FocusedElement, rowWritten: false);
        return true;
    }

    /// <summary>
    /// Writes the cell being edited (<see cref="TableColumn{T}.SetText"/>, unless the text is as it was) and ends the edit, as Enter does
    /// and as leaving the cell does. For a save that has to have what is still in the editor. True when no cell
    /// is being edited any more; false when the column refused the text (<see cref="TableColumn{T}.Validate"/>),
    /// and the cell stays open with what is wrong under it.
    /// </summary>
    public bool CommitEdit() => _edit is not { } edit || Commit(edit, giveBack: EditorHasKeys(edit));

    /// <summary>Ends the edit and leaves the cell as it was, as Escape does.</summary>
    public void CancelEdit()
    {
        if (_edit is not { } edit) return;
        Close(edit, giveBack: EditorHasKeys(edit));
        _onChanged();
    }

    private static bool CanEdit(T item, TableColumn<T> column) =>
        column.SetText is not null && (column.CanEdit?.Invoke(item) ?? true);

    private TableColumn<T>? ColumnToEdit(T item)
    {
        TableColumn<T>? first = null;
        foreach (var column in VisibleColumns)
        {
            if (!CanEdit(item, column)) continue;
            if (column.Id == _editedColumn) return column;
            first ??= column;
        }
        return first;
    }

    private void Open(T item, int index, TableColumn<T> column, Element? focusBefore, bool rowWritten)
    {
        var edit = _edit = new TableCellEdit<T>(this, column, item, index, focusBefore) { RowWritten = rowWritten };
        _editedColumn = column.Id;
        RemakeRow(index);
        _onChanged();
        // Once the app has rebuilt the table, which may bring the row: before that frame is laid out.
        void Reveal()
        {
            if (edit.IsOpen) RevealEdited(edit);
        }
        if (EditRoot?.OverlayHost is IPreFrameHost window) window.RunBeforeNextFrame(Reveal);
        else Reveal();
    }

    /// <param name="giveBack">Whether the keyboard goes back to what had it before the edit.</param>
    /// <param name="andNext">Another cell's edit follows, and has the table built again.</param>
    private bool Commit(TableCellEdit<T> edit, bool giveBack, bool andNext = false)
    {
        // Asked for again by what it set off.
        if (_writing) return true;
        bool changed = edit.IsChanged;
        if (changed && !edit.Check()) return false;
        // What the app writes may build the table, at once or when the batch is over.
        _writing = true;
        ReactiveRuntime.BeginBatch();
        try
        {
            if (changed)
            {
                edit.RowWritten = true;
                // Thrown out of, the cell stays open with its text.
                edit.Column.SetText!(edit.Item, edit.Text);
                // The sorted copy may hold an object the app has replaced, and the order may be another.
                _sortedFrom = null;
            }
            Close(edit, giveBack);
            if (!andNext) _onChanged();
        }
        finally
        {
            _writing = false;
            if (edit.IsOpen) edit.RowWritten = false;
            ReactiveRuntime.EndBatch();
        }
        return true;
    }

    private void Close(TableCellEdit<T> edit, bool giveBack)
    {
        if (ReferenceEquals(_edit, edit)) _edit = null;
        edit.MadeHost?.End();
        RemakeRow(edit.Index);
        if (giveBack) GiveFocusBack(edit);
    }

    /// <summary>To the next cell that can be edited, in this row and then the rows after it, or to the one
    /// before. False when there is none, and Tab goes on past the table; the cell is written then too.</summary>
    private bool EditNext(TableCellEdit<T> edit, bool forward)
    {
        ReactiveRuntime.BeginBatch();
        try
        {
            int count = _items?.Count ?? 0;
            if (!Commit(edit, giveBack: false, andNext: true)) return true;
            int row = RowWritten(edit, count), next = row;
            var item = row >= 0 ? _items![row] : edit.Item;
            var visible = VisibleColumns;
            int place = PlaceOf(edit.Column.Id), step = forward ? 1 : -1;
            while (true)
            {
                place += step;
                if (place < 0 || place >= visible.Count)
                {
                    next += step;
                    if (row < 0 || next < 0 || next >= _items!.Count)
                    {
                        _onChanged();
                        return false;
                    }
                    item = _items[next];
                    place = forward ? 0 : visible.Count - 1;
                }
                if (!CanEdit(item, visible[place])) continue;
                Open(item, next, visible[place], edit.FocusBefore, rowWritten: next == row);
                return true;
            }
        }
        finally
        {
            ReactiveRuntime.EndBatch();
        }
    }

    // ──── Which row ────

    private bool SameRow(T a, T b) =>
        RowKey is { } key ? Equals(key(a), key(b))
        : typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(a, b)
        : ReferenceEquals(a, b);

    private int IndexOf(IReadOnlyList<T>? items, T item, int near)
    {
        if (items is null) return -1;
        if ((uint)near < (uint)items.Count && SameRow(items[near], item)) return near;
        for (int i = 0; i < items.Count; i++)
            if (SameRow(items[i], item)) return i;
        return -1;
    }

    /// <summary>Where the row of an edit is that has just been written; -1 when it is gone. The app may have put another
    /// object in its place in the list the table has, which had <paramref name="count"/> rows.</summary>
    private int RowWritten(TableCellEdit<T> edit, int count) =>
        edit.Index < 0 ? -1
        : IndexOf(_items, edit.Item, edit.Index) is >= 0 and var at ? at
        : _items!.Count == count ? edit.Index : -1;

    /// <summary>A build's rows: the one being edited is found among them, and when it is gone so is the
    /// edit.</summary>
    private void TakeRows(IReadOnlyList<T> items)
    {
        if (_edit is { } edit)
        {
            int at = FindEdited(edit, items);
            bool replaced = at >= 0 && !EqualityComparer<T>.Default.Equals(items[at], edit.Item);
            if (at >= 0)
            {
                edit.Index = at;
                edit.Item = items[at];
            }
            if (_writing)
            {
                // Built by what writes it: the edit is over in a moment.
                if (at < 0) edit.Index = -1;
                _items = items;
                return;
            }
            edit.RowWritten = false;
            if (at < 0 || !IsVisible(edit.Column) || (replaced && !CanEdit(edit.Item, edit.Column)))
            {
                bool hadKeys = EditorHasKeys(edit) || edit.MadeHost is null;
                Close(edit, giveBack: false);
                // Not from here, inside the app's build.
                if (hadKeys)
                    EditRoot?.OverlayHost?.RequestPostFrameCallback(() =>
                    {
                        if (_edit is null && EditRoot?.FocusManager is { FocusedElement: null }) GiveFocusBack(edit);
                    });
            }
        }
        _items = items;
    }

    private int FindEdited(TableCellEdit<T> edit, IReadOnlyList<T> items)
    {
        if (IndexOf(items, edit.Item, edit.Index) is >= 0 and var at) return at;
        if (RowKey is not null) return -1;
        if (!typeof(T).IsValueType)
            for (int i = 0; i < items.Count; i++)
                if (EqualityComparer<T>.Default.Equals(items[i], edit.Item)) return i;
        // Another cell of the row was written just now, and the app put a new object in its place: in the
        // list itself, or the one that is new in another list. At any other time a new row may be any row.
        if (!edit.RowWritten || edit.Index < 0 || _items is not { } before || items.Count != before.Count) return -1;
        if (ReferenceEquals(items, before)) return edit.Index;
        var had = new HashSet<T>(before, RowIdentity.Instance);
        int found = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (had.Contains(items[i])) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }

    private sealed class RowIdentity : IEqualityComparer<T>
    {
        public static readonly RowIdentity Instance = new();
        public bool Equals(T? x, T? y) => typeof(T).IsValueType ? EqualityComparer<T>.Default.Equals(x, y) : ReferenceEquals(x, y);
        public int GetHashCode(T item) => typeof(T).IsValueType ? item!.GetHashCode() : RuntimeHelpers.GetHashCode(item);
    }

    // ──── The list ────

    /// <summary>An element of the table that is in a window.</summary>
    private Element? EditRoot =>
        _listRef.Current is { IsHosted: true } list ? list : _headerRef.Current is { IsHosted: true } header ? header : null;

    private void RemakeRow(int index)
    {
        // For a list whose rows are kept; the others make theirs again at each build.
        if (index >= 0) _listRef.Current?.InvalidateRow(index);
    }

    private void RevealEdited(TableCellEdit<T> edit)
    {
        if (edit.Index < 0 || _listRef.Current is not { IsHosted: true } list) return;
        list.ScrollIndexIntoView(edit.Index);
        if (PlaceOf(edit.Column.Id) is >= 0 and var place) RevealColumn(place);
    }

    /// <summary>F2 on the list: its current row, else the selected one, or the row that has the
    /// keyboard itself.</summary>
    private bool OnListKey(KeyDownEvent e)
    {
        if (e.Key != KeyCode.F2 || e.Handled || EditTrigger == TableEditTrigger.None || _items is not { } items
            || (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Super)) != 0
            || _listRef.Current is not { } list) return false;
        int index = RowOf(e.Target) is { } row ? IndexOf(items, row.Item, near: -1)
            : list.CurrentIndex >= 0 ? list.CurrentIndex : list.SelectedIndex;
        if ((uint)index >= (uint)items.Count || ColumnToEdit(items[index]) is not { } column) return false;
        BeginEdit(items[index], column.Id);
        e.StopPropagation = true;
        return true;
    }

    private void OnRowDoubleClick(DoubleClickEvent e)
    {
        if (EditTrigger == TableEditTrigger.DoubleClick && EditAt(e)) e.StopPropagation = true;
    }

    // The row hears of the click too, and is selected by it.
    private void OnRowClick(ClickEvent e)
    {
        if (EditTrigger == TableEditTrigger.Click
            && (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Super)) == 0)
            EditAt(e);
    }

    private bool EditAt(PointerEvent e)
    {
        if (e.Handled || e.Button != PointerEvent.LeftButton || RowOf(e.CurrentTarget) is not { } row) return false;
        int place = 0;
        while (place < row.Children.Count && !(e.Target is { } target && FocusTraversal.Encloses(row.Children[place], target))) place++;
        if (place >= VisibleColumns.Count || !CanEdit(row.Item, VisibleColumns[place])) return false;
        BeginEdit(row.Item, VisibleColumns[place].Id);
        return true;
    }

    private RowElement? RowOf(Element? element)
    {
        for (; element is not null; element = element.Parent)
            if (element is RowElement row) return ReferenceEquals(row.Table, this) && row is not HeaderElement ? row : null;
        return null;
    }

    // ──── The keyboard ────

    private bool EditorHasKeys(TableCellEdit<T> edit) =>
        edit.MadeHost is { IsMounted: true } host && host.FocusManager?.FocusedElement is { } focused
        && FocusTraversal.Encloses(host, focused);

    private void GiveFocusBack(TableCellEdit<T> edit)
    {
        if (edit.FocusBefore is { IsHosted: true } before) before.Focus();
        else _listRef.Current?.Focus();
    }

    private void FocusEditor(TableCellEdit<T> edit)
    {
        if (edit.MadeHost is { IsHosted: true } host) host.TakeFocus();
        else
        {
            // Scrolled away, with a text its column refuses.
            edit.MadeHost?.FocusWhenDrawn();
            RevealEdited(edit);
        }
    }

    /// <summary>The focus is out of the editor: as Enter, but what has the keyboard now keeps it.</summary>
    private void EditorLeft(TableCellEdit<T> edit)
    {
        if (!edit.IsOpen) return;
        Commit(edit, giveBack: false);
        // The editor went with its row, scrolled out of view: nothing has the keyboard.
        if (EditRoot?.FocusManager is { FocusedElement: null } && edit.MadeHost is { IsMounted: false }) GiveFocusBack(edit);
    }

    // ──── Elements ────

    /// <summary>The cell being edited: a field's fill under the editor, and a ring round it in the focus ring's
    /// colour, or the error's. Not the field's border colour, which a theme whose fields have no border, or one
    /// that only tints them, leaves out.</summary>
    internal sealed class EditCellElement : CellElement
    {
        internal const float RingWidth = 2f;
        private TableCellEdit<T> _edit;
        private Color _ring, _error;

        public EditCellElement(int column, TableCellEdit<T> edit) : base(column)
        {
            _edit = edit;
            Align = edit.Column.Align;
            AddChild(edit.Host);
            // The editor's, not the row's. Here and not on the host, which a click handler made a button to a reader.
            OnOwn<PointerDownEvent>(e => e.StopPropagation = true);
            OnOwn<ClickEvent>(e => e.StopPropagation = true);
            OnOwn<DoubleClickEvent>(e => e.StopPropagation = true);
        }

        internal override void PatchFrom(Element source)
        {
            base.PatchFrom(source);
            if (source is EditCellElement cell) _edit = cell._edit;
        }

        private protected override Thickness PaddingIn(TableTheme theme) => default;

        protected internal override void ApplyTheme(Theme theme)
        {
            base.ApplyTheme(theme);
            BackgroundColor = (theme.TextInput.FocusBackground ?? theme.TextInput.Background) is { A: 255 } fill ? fill : theme.Background;
            // Not a selected row's.
            Inherited.TextColor = theme.TextColor;
            _ring = theme.FocusRing;
            _error = theme.ErrorColor;
        }

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            ctx.DrawRoundedRect(Layout.AbsoluteBorderBox, default, Color.Transparent,
                _edit.Error is null ? _ring : _error, new Thickness(RingWidth));
        }
    }

    /// <summary>
    /// Holds the editor of a cell, from the start of the edit to its end, in whichever row element a build makes.
    /// It gives the editor the keyboard once it is drawn, ends the edit when the keyboard goes elsewhere, and
    /// keeps what is typed in the editor from the row and the list, whose keys those are otherwise.
    /// </summary>
    internal sealed class EditorHost : BoxElement
    {
        private static long s_made;

        public readonly TableView<T> Table;
        public readonly TableCellEdit<T> Edit;
        private readonly Action _focusMoved;
        private FocusManager? _heard;
        private bool _hadFocus, _asksFocus = true, _ended, _wantsTip;
        private OverlayHandle _tip;

        public EditorHost(TableView<T> table, TableCellEdit<T> edit)
        {
            Table = table;
            Edit = edit;
            _focusMoved = OnFocusMoved;
            // Never patched with another edit's.
            Key = $"cell-editor-{++s_made}";
            Flex.Direction = FlexDirection.Row;
            Flex.AlignItems = AlignItems.Center;
            Flex.AlignSelf = AlignSelf.Stretch;
            Flex.FlexGrow = 1;
            Flex.FlexShrink = 1;
            Box.MinWidth = Dimension.Px(0);
            // The ring's.
            Box.Padding = new Thickness(EditCellElement.RingWidth);
            var editor = edit.Column.Editor?.Invoke(edit) ?? edit.TextField();
            if (editor.Flex.FlexGrow == 0) editor.Flex.FlexGrow = 1;
            AddChild(editor);

            OnOwn<KeyDownEvent>(OnKey);
            OnOwn<TextInputEvent>(OnText);
        }

        public static EditorHost? Of(Element? element)
        {
            for (; element is not null; element = element.Parent)
                if (element is EditorHost host) return host;
            return null;
        }

        /// <summary>What in the editor takes the keyboard, and has the error.</summary>
        private Element? Control => FocusTraversal.FindNext(this, null, wrap: false);

        private bool HasFocus => FocusManager?.FocusedElement is { } focused && FocusTraversal.Encloses(this, focused);

        public override void Render(IRenderContext ctx)
        {
            base.Render(ctx);
            if (_ended) return;
            Hear();
            if (!_asksFocus && !(_wantsTip && !_tip.IsValid)) return;
            RootHost?.RequestPostFrameCallback(() =>
            {
                if (_asksFocus) TakeFocus();
                if (_wantsTip && !_tip.IsValid) ShowTip();
            });
        }

        /// <summary>As soon as it is on screen.</summary>
        public void FocusWhenDrawn() => _asksFocus = true;

        public void TakeFocus()
        {
            if (_ended || !IsHosted) return;
            _asksFocus = false;
            Hear();
            if (Control is not { } control) return;
            if (!HasFocus)
            {
                control.AccessibleName ??= Edit.Column.Header;
                control.Focus();
            }
            _hadFocus = HasFocus;
            if (Edit.Error is { } error) ShowError(error, isNew: control.AccessibleError != error);
        }

        /// <summary>The edit is over. The row without it comes with the next frame.</summary>
        public void End()
        {
            _ended = true;
            _wantsTip = false;
            CloseTip();
            StopHearing();
        }

        protected override void OnUnmounted()
        {
            base.OnUnmounted();
            CloseTip();
            StopHearing();
        }

        // ──── The keyboard leaves ────

        private void Hear()
        {
            if (ReferenceEquals(_heard, FocusManager)) return;
            StopHearing();
            _heard = FocusManager;
            if (_heard is not null) _heard.FocusMoved += _focusMoved;
        }

        private void StopHearing()
        {
            if (_heard is not null) _heard.FocusMoved -= _focusMoved;
            _heard = null;
        }

        private void OnFocusMoved()
        {
            if (HasFocus)
            {
                _hadFocus = true;
                return;
            }
            // In a popup of the editor's, a dropdown's list or a dialog it opened, the edit goes on.
            if (!_hadFocus || _ended || Table._writing || RootHost is not { } window || window.HasPopupOpen(this)) return;
            _hadFocus = false;
            // Not from inside the change of the tree that takes it away. It may be back before the frame is over.
            if (_heard is { IsLosingElement: true }) window.RequestPostFrameCallback(Settle);
            else Table.EditorLeft(Edit);
        }

        private void Settle()
        {
            if (_ended) return;
            if (IsHosted && FocusManager is { FocusedElement: null }) TakeFocus();
            else if (!HasFocus) Table.EditorLeft(Edit);
        }

        // ──── Keys ────

        private void OnText(TextInputEvent e)
        {
            // Typed past a Tab, before the next cell's editor is there.
            if (_ended) Table._edit?.TypeAhead(e.Text);
            // One of an input method's edits is the field's only as long as no one stops it.
            if (e.IsInputMethodEdit) e.Handled = true;
            else e.StopPropagation = true;
        }

        private void OnKey(KeyDownEvent e)
        {
            // The next cell's, when this one is over and that one's editor is not there yet.
            var edit = Table._edit;
            bool chord = (e.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0;
            if (!e.Handled && !e.IsComposing && edit is not null)
                switch (e.Key)
                {
                    case KeyCode.Enter or KeyCode.NumpadEnter when (e.Modifiers & (KeyModifiers.Alt | KeyModifiers.Super)) == 0:
                        Table.Commit(edit, giveBack: true);
                        e.StopPropagation = true;
                        return;
                    case KeyCode.Escape or KeyCode.Back when !chord:
                        Table.Close(edit, giveBack: true);
                        Table._onChanged();
                        e.StopPropagation = true;
                        return;
                    case KeyCode.Tab when !chord:
                        // Past the last cell, or the first, it goes on through the window.
                        e.StopPropagation = Table.EditNext(edit, forward: (e.Modifiers & KeyModifiers.Shift) == 0);
                        return;
                    // On a D-pad an arrow the editor leaves is the way out of it.
                    case KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right
                        when !chord && FocusManager is { ArrowKeysMoveFocus: true }:
                        return;
                }
            // The app's shortcuts go on to it: a chord or a function key that nothing here used.
            if (e.Handled || e.IsComposing || (!chord && IsListKey(e.Key))) e.StopPropagation = true;
        }

        /// <summary>A key that types, moves or deletes, which a list may use as its own.</summary>
        private static bool IsListKey(KeyCode key) =>
            key is KeyCode.F2 || !(key is (>= KeyCode.F1 and <= KeyCode.F12) or (>= KeyCode.F13 and <= KeyCode.F24)
                or (>= KeyCode.ShiftLeft and <= KeyCode.SuperRight) or (>= KeyCode.CapsLock and <= KeyCode.Menu) or > KeyCode.Back);

        // ──── What is wrong ────

        /// <summary>The ring, the tip under the cell and what a reader is told.</summary>
        public void ShowError(string? error, bool isNew)
        {
            if (Control is { } control)
            {
                control.AccessibleError = error;
                // In the editor the reader says it itself.
                if (error is not null && isNew && IsHosted && !control.IsFocused)
                    Announce(HultUIStrings.Current.FieldError(Edit.Column.Header, error));
            }
            Parent?.MarkPaintDirty();
            _wantsTip = error is not null;
            if (!isNew && _tip.IsValid == _wantsTip) return;
            CloseTip();
            if (_wantsTip) ShowTip();
        }

        private void ShowTip()
        {
            if (Edit.Error is not { } error || RootHost is not { ActiveTheme: { } theme } window) return;
            var tip = new TooltipElement(error, theme.Tooltip) { BorderColor = theme.ErrorColor, LeavesEscapeTo = this };
            tip.Box.BorderWidth = new Thickness(Math.Max(1f, theme.Tooltip.BorderWidth));
            float gap = theme.Tooltip.Gap;
            _tip = window.ShowTooltip(tip, (size, view) =>
            {
                // Under the cell, or over it where the window has no room under it.
                var cell = WindowBorderBox;
                float y = cell.Bottom + gap + size.Height <= view.Height ? cell.Bottom + gap : Math.Max(0f, cell.Y - gap - size.Height);
                return new Point(Math.Clamp(cell.X, 0f, Math.Max(0f, view.Width - size.Width)), y);
            }, onDismissed: () =>
            {
                _tip = default;
                _wantsTip = false;
            });
        }

        private void CloseTip()
        {
            if (!_tip.IsValid) return;
            var tip = _tip;
            _tip = default;
            OverlayHost?.CloseOverlay(tip);
        }
    }

    /// <summary>The text field a cell is edited in: no frame, the cells' padding and text size, and its text where
    /// the column's stands.</summary>
    internal sealed class CellTextField : TextInputElement
    {
        private readonly TableCellEdit<T> _edit;

        public CellTextField(TableCellEdit<T> edit)
        {
            _edit = edit;
            TextPlace = edit.Column.Align switch { ColumnAlign.Center => 0.5f, ColumnAlign.End => 1f, _ => 0f };
            DrawsChrome = false;
            AccessibleName = edit.Column.Header;
            AutomationId = "edit-" + edit.Column.Id;
            Box.MinWidth = Dimension.Px(0);
            Flex.FlexGrow = 1;
            Flex.AlignSelf = AlignSelf.Stretch;
            Text = edit.Text;
            if (edit.TypedAhead) CursorPosition = Text.Length;
            else SelectAll();
        }

        internal override void OnValueChanged()
        {
            base.OnValueChanged();
            _edit.Text = Text;
        }

        protected internal override void ApplyTheme(Theme theme)
        {
            // The cells' text size, which they inherit, unless the app gave it one.
            var size = Inherited.FontSize;
            base.ApplyTheme(theme);
            Inherited.FontSize = size;
            FocusBackground = null;   // the cell has it
            // The cells', less what the ring takes of it.
            var cell = theme.Table.CellPadding;
            const float ring = EditCellElement.RingWidth;
            var padding = new Thickness(Math.Max(0f, cell.Top - ring), Math.Max(0f, cell.Right - ring),
                Math.Max(0f, cell.Bottom - ring), Math.Max(0f, cell.Left - ring));
            if (BoxRead.Padding == padding) return;
            Box.Padding = padding;
            MarkLayoutDirty();
        }
    }
}
