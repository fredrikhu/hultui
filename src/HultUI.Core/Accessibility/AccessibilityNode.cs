using System.Runtime.CompilerServices;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Accessibility;

public sealed class AccessibilityNode
{
    public ElementId ElementId { get; }
    public AccessibilityRole Role { get; }
    public string? Name { get; }
    public string? Description => _extras?.Description;

    /// <summary>The node's box on screen, in layout units: every scroll container above it
    /// subtracted (<see cref="ScrollOffset"/>), and cut to what the boxes above it in the same scroll
    /// view's content that hide their overflow leave of it: what is drawn of it. Of no size when they
    /// hide all of it (it is <see cref="IsOffscreen"/> then).</summary>
    /// <remarks>Worked out from the node's place in its scroll views' content
    /// (<see cref="UnscrolledRect"/>) less the offsets of the scroll views above it, read up its
    /// <see cref="Parent"/>s: a scroll changes one node's offset, and every box under it reads
    /// the move from there. A scroll view's viewport does not cut the boxes under it, which scroll.</remarks>
    public Rect BoundingRect
    {
        get
        {
            var rect = ReadUnscrolledRect();
            var above = ScrollAbove();
            return new Rect(rect.X - above.X, rect.Y - above.Y, rect.Width, rect.Height);
        }
    }

    /// <summary>
    /// The node's box where it sits in the content of the scroll views above it, in layout units,
    /// cut as <see cref="BoundingRect"/> is: that with their offsets added back. What the builder makes and the
    /// differ compares: a scroll moves a node on screen and leaves this as it was. UI thread, the
    /// one that moves it (<see cref="MoveTo"/>).
    /// </summary>
    internal Rect UnscrolledRect => new(_x, _y, _width, _height);

    // The node's box in its scroll views' content (UnscrolledRect). A layout refresh that finds
    // the node where it was in the tree moves it in place (MoveTo) while readers on other threads
    // read it: _rectVersion is odd while it is written, and a reader that saw it odd or changed
    // reads again, so each read is the old box or the new, whole. In the node's spare bytes: it is
    // still 80 bytes.
    private float _x, _y, _width, _height;
    private int _rectVersion;

    /// <summary>The node's box in its scroll views' content, whole, on any thread (see
    /// <see cref="MoveTo"/>).</summary>
    private Rect ReadUnscrolledRect()
    {
        var spinner = new SpinWait();
        while (true)
        {
            int version = Volatile.Read(ref _rectVersion);
            if ((version & 1) == 0)
            {
                // Each read an acquire: none of them moves after the second read of the version.
                var rect = new Rect(Volatile.Read(ref _x), Volatile.Read(ref _y),
                    Volatile.Read(ref _width), Volatile.Read(ref _height));
                if (Volatile.Read(ref _rectVersion) == version) return rect;
            }
            spinner.SpinOnce();
        }
    }

    /// <summary>
    /// Moves the node to <paramref name="unscrolledRect"/> in a tree that is out (UI thread): a
    /// layout refresh found it moved or resized in its scroll views' content. A reader on another
    /// thread reads the box it had or this one, whole (<see cref="BoundingRect"/>).
    /// </summary>
    internal void MoveTo(Rect unscrolledRect)
    {
        // Odd, with a full fence: none of the writes below moves before it.
        Interlocked.Increment(ref _rectVersion);
        _x = unscrolledRect.X;
        _y = unscrolledRect.Y;
        _width = unscrolledRect.Width;
        _height = unscrolledRect.Height;
        // Even again, a release: none of the writes above moves after it.
        Volatile.Write(ref _rectVersion, _rectVersion + 1);
    }

    /// <summary>
    /// How far the scroll views above this node are scrolled, summed: the offsets of its
    /// <see cref="Parent"/>s, added from the root down, in the order the builder adds them while it
    /// walks down, so <see cref="BoundingRect"/> comes out as the builder's subtraction did.
    /// </summary>
    internal Point ScrollAbove()
    {
        var parent = Parent;
        if (parent is null) return default;
        var above = parent.ScrollAbove();
        var offset = parent.ScrollOffset;
        return new Point(above.X + offset.X, above.Y + offset.Y);
    }

    /// <summary>
    /// How far this node's content is scrolled, in layout units: a scroll view's (a virtual
    /// list's) offset; zero for anything that does not scroll. Across, it is to the left where that is
    /// where the content goes on from the start (<see cref="AccessibleScrollExtent.RightToLeft"/>), and
    /// negative then. Its descendants' bounds have it
    /// subtracted (<see cref="BoundingRect"/>), so a scroll moves them on screen and leaves them
    /// where they were within it (<see cref="UnscrolledRect"/>).
    /// </summary>
    public Point ScrollOffset
    {
        get => _extras?.Scroll?.Offset ?? default;
        internal set
        {
            if (_extras?.Scroll is null && value == default) return;
            Scroll.Offset = value;
        }
    }

    /// <summary>
    /// A scroll view's (a virtual list's) box its content scrolls in, on screen in layout units —
    /// the scroll of the views above it applied, not its own — and the size of that content, as
    /// this tree was built: what UI Automation's Scroll pattern answers, on the client's thread.
    /// Null for anything that does not scroll.
    /// </summary>
    public AccessibleScrollExtent? ScrollExtent
    {
        get
        {
            if (_extras?.Scroll is not { IsScrollView: true } s) return null;
            // Kept where it sits in the content of the views above, as the node's box is.
            var above = ScrollAbove();
            var viewport = s.Viewport;
            return new AccessibleScrollExtent(
                new Rect(viewport.X - above.X, viewport.Y - above.Y, viewport.Width, viewport.Height), s.Content) { RightToLeft = s.RightToLeft };
        }
    }

    /// <summary>
    /// The list a node of a list stands for (<see cref="IAccessibleItemSource"/>): its items' nodes
    /// are this node's children, or, for a list over <c>MaxEagerVirtualItems</c>
    /// (<see cref="IsVirtualItemContainer"/>), a bridge asks it for them by index when a reader
    /// does. Null for anything else. It is the live list, read on the bridge's thread: only what is
    /// served on demand is read from it, never what the tree carries.
    /// </summary>
    public IAccessibleItemSource? ItemSource
    {
        get => _extras?.Scroll?.Items;
        internal set
        {
            if (_extras?.Scroll is null && value is null) return;
            Scroll.Items = value;
        }
    }

    /// <summary>
    /// For a container whose items are its choices — a list or a menu over an
    /// <see cref="IAccessibleItemSource"/> that publishes item nodes, a menu bar — the item the keyboard
    /// is on (<see cref="IAccessibleItemSource.CurrentIndex"/>, a menu bar's highlighted title): its index
    /// among the container's items, its children or the items it serves on demand. -1 for none, and for
    /// anything else (<see cref="TracksCurrentItem"/>). While the container holds the keyboard focus, a
    /// reader is told this item has it (<see cref="AccessibilityFocus"/>). A move of it rebuilds no tree:
    /// the window writes it on the applied tree's node in place (<see cref="ReplaceCurrentItem"/>), and no
    /// diff reports it; a bridge reads it again once the frame's changes are told
    /// (<see cref="IAccessibilityBridge.NotifyChangesApplied"/>).
    /// </summary>
    public int CurrentItem => _extras?.Scroll?.CurrentItem ?? -1;

    /// <summary>
    /// The boxes of a node that is not one rectangle, in layout units from the corner of its own
    /// (<see cref="AccessibleContentNode.Parts"/>): a link that wraps. Null for any other, and for one whose
    /// box is cut by what hides overflow above it. Set as the node is made.
    /// </summary>
    internal Rect[]? Parts => _extras?.Scroll?.Parts;

    internal void SetParts(Rect[]? parts)
    {
        if (parts is not null) Scroll.Parts = parts;
    }

    /// <summary>Whether <paramref name="point"/>, in layout units, is on the node: in its box, and in one of
    /// its <see cref="Parts"/> when it has them. Any thread.</summary>
    internal bool Covers(Point point)
    {
        if (!BoundingRect.Contains(point)) return false;
        if (Parts is not { } parts) return true;
        var inside = new Point(point.X - BoundingRect.X, point.Y - BoundingRect.Y);
        foreach (var part in parts)
            if (part.Contains(inside)) return true;
        return false;
    }

    /// <summary>Whether the node is a container that has a <see cref="CurrentItem"/>, -1 or not.</summary>
    internal bool TracksCurrentItem => (_flags & CurrentItemsBit) != 0;

    /// <summary>
    /// For a list whose current item stands for the focus of the nearest focusable element above it
    /// (<see cref="IAccessibleItemSource.TakesAncestorFocus"/>): that element's id. Default for any other
    /// node. Set as the tree is built.
    /// </summary>
    internal ElementId FocusHolder => (_flags & TakesFocusBit) != 0 ? _extras!.Scroll!.FocusHolder : default;

    /// <summary>Gives a container its current item (-1 for none), while the tree is built.</summary>
    internal void SetCurrentItem(int index)
    {
        SetFlag(CurrentItemsBit, true);
        Scroll.CurrentItem = index;
    }

    /// <summary>Marks a list as the one whose current item stands for <paramref name="holder"/>'s
    /// focus, while the tree is built.</summary>
    internal void SetFocusHolder(ElementId holder)
    {
        SetFlag(TakesFocusBit, true);
        Scroll.FocusHolder = holder;
    }

    /// <summary>
    /// Gives a container in a tree that is out its current item now (UI thread): one int write into the
    /// fields it was built with, which a reader on another thread reads as it was or as it is. The
    /// fields are its own from the build (<see cref="SetCurrentItem"/>); a stand-in made before
    /// (<see cref="ScrollStandIn"/>) shares them, and no bridge reads a stand-in's current item.
    /// </summary>
    internal void ReplaceCurrentItem(int index)
    {
        if (_extras?.Scroll is not { } scroll) return;
        Volatile.Write(ref scroll.CurrentItem, index);
    }

    /// <summary>
    /// For a list whose rows a reader reads as they are (<see cref="IAccessibleItemSource.PublishesItemNodes"/>
    /// false: <c>RowsAreComposite</c>), which has no item nodes: the realized row the keyboard is on
    /// (<see cref="IAccessibleItemSource.CurrentIndex"/>), as its index among this node's children, -1 for
    /// none (no cursor, a row not realized, or one with no node of its own). While the list holds the
    /// keyboard focus, or the element whose focus it takes does (<see cref="FocusHolder"/>), a reader is told
    /// this row has it (<see cref="AccessibilityFocus"/>), as it is told a plain list's current item has. A
    /// build or a layout refresh finds it among the children it makes; a move of the cursor among the rows
    /// the tree has is written in place (<see cref="ReplaceCurrentRow"/>), and no diff reports it.
    /// </summary>
    internal int CurrentRow => _extras?.Scroll?.CurrentRow ?? -1;

    /// <summary>Whether the node is a list of composite rows that has a <see cref="CurrentRow"/>, -1 or not.</summary>
    internal bool TracksCurrentRow => (_flags & CurrentRowsBit) != 0;

    /// <summary>Gives a list of composite rows its current row (-1 for none), while the tree is built.</summary>
    internal void SetCurrentRow(int index)
    {
        SetFlag(CurrentRowsBit, true);
        Scroll.CurrentRow = index;
    }

    /// <summary>Gives a list of composite rows in a tree that is out its current row now (UI thread), as
    /// <see cref="ReplaceCurrentItem"/> gives a list its current item.</summary>
    internal void ReplaceCurrentRow(int index)
    {
        if (_extras?.Scroll is not { } scroll) return;
        Volatile.Write(ref scroll.CurrentRow, index);
    }

    /// <summary>
    /// For a list of composite rows (<see cref="TracksCurrentRow"/>): which item each of its children is
    /// the row of, and its place in its set, as the build or the layout refresh that made its children
    /// found them; null for anything else. A reader's place in the set of a row is its item's among all
    /// the list's, or among its section's in a list of sections (<see cref="IAccessibleItemSections"/>),
    /// not its place among the rows on screen (<see cref="TryRowPlace"/>).
    /// </summary>
    internal AccessibleRowPlaces? RowPlaces => _extras?.Scroll?.RowPlaces;

    /// <summary>Whether the node <paramref name="row"/> is the row of one of this list of composite rows'
    /// items, and if so its place in its set, 1-based, and how many the set has: (0, 0) for a section's
    /// header, which is in no set. False for a node that is no row's (a part of a row with no node of its
    /// own), or a list with none. A scan of the rows on screen. Any thread.</summary>
    internal bool TryRowPlace(ElementId row, out (int At, int Of) place)
    {
        place = default;
        if (_extras?.Scroll is not { } scroll || Volatile.Read(ref scroll.RowPlaces) is not { } places) return false;
        foreach (var r in places.Rows)
        {
            if (r.Row != row) continue;
            if (r.At < 0) return false;
            place = (r.At, r.Of);
            return true;
        }
        return false;
    }

    /// <summary>Gives a list of composite rows its rows' places, while the tree is built.</summary>
    internal void SetRowPlaces(AccessibleRowPlaces? places)
    {
        if (places is null && _extras?.Scroll is null) return;
        Scroll.RowPlaces = places;
    }

    /// <summary>Gives a list of composite rows in a tree that is out its rows' places now (UI thread):
    /// one reference write, as <see cref="ReplaceCurrentRow"/> writes its current row.</summary>
    internal void ReplaceRowPlaces(AccessibleRowPlaces? places)
    {
        if (_extras?.Scroll is not { } scroll) return;
        Volatile.Write(ref scroll.RowPlaces, places);
    }

    /// <summary>
    /// For a list whose items are served on demand (<see cref="IsVirtualItemContainer"/>): how many
    /// items it has and which of them are selected, as this tree was built or as last told, read
    /// whole on any thread. Its items have no nodes, so what a reader is told of them (how many
    /// there are, which is selected) is the list node's: a move of the selection, or another number
    /// of items, is told as the list's own change (<see cref="AccessibilityProperties.ItemSelection"/>,
    /// <see cref="AccessibilityProperties.ItemCount"/>), and a bridge answers from here, as an item
    /// node's state answers for it. Empty for anything else.
    /// </summary>
    internal ServedItems Served => _extras?.Scroll is { } s ? new ServedItems(s.ItemCount, s.SelectedItems) : default;

    /// <summary>Gives a list served on demand its items' number and selection (ascending), while the
    /// tree is built.</summary>
    internal void SetServedItems(int count, int[] selected)
    {
        var scroll = Scroll;
        scroll.ItemCount = count;
        scroll.SelectedItems = selected;
    }

    /// <summary>
    /// Gives a list served on demand in a tree that is out its items' number and selection now (UI
    /// thread): one reference write of new fields in place of the old, as a scroll's
    /// (<see cref="ReplaceScrollView"/>), so a reader on another thread reads the two as they were or
    /// as they are. A stand-in made before (<see cref="ScrollStandIn"/>) keeps the old ones.
    /// </summary>
    internal void ReplaceServedItems(int count, int[] selected)
    {
        var extras = Extras;
        var scroll = extras.Scroll?.Copy() ?? new ScrollFields();
        scroll.ItemCount = count;
        scroll.SelectedItems = selected;
        Volatile.Write(ref extras.Scroll, scroll);
    }

    /// <summary>
    /// Where item <paramref name="index"/> of a list served on demand is, when a reader asks: its box
    /// on screen in layout units — in the list's viewport at its place
    /// (<see cref="IAccessibleItemSource.ItemBounds"/>, or stacked at
    /// <see cref="IAccessibleItemSource.ItemHeight"/>), moved by the list's scroll, as the builder
    /// places an eager list's item nodes — and whether it is out of the viewport. From the list's
    /// node (its viewport, its scroll, its items' number as told) and the list (its items' heights),
    /// on any thread. False for an item the list does not have, or a list that does not scroll.
    /// </summary>
    internal bool TryGetServedItemBox(int index, out Rect box, out bool offscreen)
    {
        // Once: the UI thread may put new fields in place meanwhile.
        if (_extras?.Scroll is { } s) return TryGetItemBox(s, index, s.ItemCount, out box, out offscreen);
        box = default;
        offscreen = true;
        return false;
    }

    /// <summary>How many rows a table has: its item nodes, or the items it serves on demand.</summary>
    internal int RowCount => IsVirtualItemContainer ? Served.Count : _children.Length;

    /// <summary>The node of a row of this table; null for one the table serves on demand, or does not have. Its
    /// children are read once: the UI thread may take rows away while a reader asks.</summary>
    internal AccessibilityNode? RowAt(int row)
    {
        if (IsVirtualItemContainer) return null;
        var rows = _children;
        return (uint)row < (uint)rows.Length ? rows[row] : null;
    }

    /// <summary>The node of the cell of <paramref name="column"/> under this row's, which only the row that
    /// holds the focus has; null for none.</summary>
    internal AccessibilityNode? CellNodeAt(int column)
    {
        foreach (var child in _children)
        {
            if (child.Column == column) return child;
            if (child.CellNodeAt(column) is { } found) return found;
        }
        return null;
    }

    /// <summary>
    /// Where a cell of this table is, when a reader asks: its box on screen in layout units, in its row as
    /// <see cref="TryGetServedItemBox"/> places one, whether the row has a node or not, and whether it is out
    /// of view: with its row, scrolled out sideways or under the frozen columns. On any thread. False for a
    /// cell the table does not have.
    /// </summary>
    internal bool TryGetCellBox(int row, int column, out Rect box, out bool offscreen)
    {
        box = default;
        offscreen = true;
        if (Columns is not { } columns || (uint)column >= (uint)columns.Count
            || _extras?.Scroll is not { } s || !TryGetItemBox(s, row, RowCount, out var line, out offscreen))
            return false;
        (box, bool across) = columns.Place(column, line, OnScreen(s.Viewport), Math.Abs(s.Offset.X), s.RightToLeft);
        offscreen |= across;
        return true;
    }

    /// <summary>The column of this table's cell at <paramref name="x"/> on screen, in <paramref name="row"/>;
    /// -1 for none.</summary>
    internal int ColumnAt(int row, float x) =>
        Columns is { } columns && _extras?.Scroll is { } s && TryGetItemBox(s, row, RowCount, out var line, out _)
            ? columns.ColumnAt(x, line, OnScreen(s.Viewport), Math.Abs(s.Offset.X), s.RightToLeft) : -1;

    /// <summary>A box in the content of the scroll views above, on screen.</summary>
    private Rect OnScreen(Rect inContent)
    {
        var above = ScrollAbove();
        return inContent.Translate(-above.X, -above.Y);
    }

    private bool TryGetItemBox(ScrollFields s, int index, int count, out Rect box, out bool offscreen)
    {
        box = default;
        offscreen = true;
        if (s is not { IsScrollView: true, Items: { } source } || (uint)index >= (uint)count)
            return false;
        float top, height, covered;
        Rect? placed;
        try
        {
            float itemHeight = source.ItemHeight;
            covered = source.ItemsCoveredAtTop;
            placed = source.ItemRect(index);
            (top, height) = placed is { } r ? (r.Y, r.Height) : source.ItemBounds(index) ?? (index * itemHeight, itemHeight);
        }
        catch
        {
            return false;   // the live list, read on a reader's thread
        }
        var above = ScrollAbove();
        var viewport = s.Viewport;
        float scrolled = top - s.Offset.Y;
        if (placed is { } cell)
        {
            // Placed on both axes (a list in columns): out of the viewport when it misses it on either.
            // Its place is from the side the content starts on.
            float across = cell.X - Math.Abs(s.Offset.X);
            box = new Rect(viewport.X - above.X + (s.RightToLeft ? viewport.Width - across - cell.Width : across),
                viewport.Y - above.Y + scrolled, cell.Width, height);
            offscreen = across + cell.Width <= 0f || across >= viewport.Width || scrolled + height <= covered || scrolled >= viewport.Height;
            return true;
        }
        box = new Rect(viewport.X - above.X - s.Offset.X, viewport.Y - above.Y + scrolled, viewport.Width, height);
        // Wholly under a header the items scroll beneath is out of view too.
        offscreen = scrolled + height <= covered || scrolled >= viewport.Height;
        return true;
    }

    /// <summary>Gives the node its scroll view's geometry (<see cref="ScrollExtent"/>) and offset. The
    /// viewport is where it sits in the content of the scroll views above, as the node's own box
    /// (<see cref="UnscrolledRect"/>). While the tree is built.</summary>
    internal void SetScrollView(Point offset, Rect viewport, Size content, bool rightToLeft = false)
    {
        var scroll = Scroll;
        scroll.Offset = offset;
        scroll.Viewport = viewport;
        scroll.Content = content;
        scroll.RightToLeft = rightToLeft;
        scroll.IsScrollView = true;
    }

    /// <summary>Whether the node's scroll view has <paramref name="offset"/>,
    /// <paramref name="viewport"/> (in the content of the views above) and
    /// <paramref name="content"/> now.</summary>
    internal bool HasScrollView(Point offset, Rect viewport, Size content, bool rightToLeft) =>
        _extras?.Scroll is { IsScrollView: true } s && s.Offset == offset && s.Viewport == viewport && s.Content == content
            && s.RightToLeft == rightToLeft;

    /// <summary>
    /// Gives a scroll view's node in a tree that is out its scroll view's offset and geometry now
    /// (UI thread): one reference write of new fields in place of the old, so a reader on another
    /// thread reads the offset, the viewport and the content as they were or as they are, each
    /// set whole. The list it stands for stays.
    /// </summary>
    internal void ReplaceScrollView(Point offset, Rect viewport, Size content, bool rightToLeft = false)
    {
        var extras = Extras;
        // The list it stands for, and the items it serves on demand, stay.
        var scroll = extras.Scroll?.Copy() ?? new ScrollFields();
        scroll.Offset = offset;
        scroll.Viewport = viewport;
        scroll.Content = content;
        scroll.RightToLeft = rightToLeft;
        scroll.IsScrollView = true;
        Volatile.Write(ref extras.Scroll, scroll);
    }

    /// <summary>
    /// A node of no tree standing for this one as its scroll view is now, before a layout refresh
    /// gives it another offset in place (<see cref="ReplaceScrollView"/>), or a list served on demand
    /// is given its items' number and selection now (<see cref="ReplaceServedItems"/>): what the
    /// refresh or the patch hands a bridge as the change's previous node, which a diff takes from the
    /// previous tree. It carries what a bridge reads of such a previous node — the offset and the
    /// geometry, the items served (<see cref="Served"/>) — and the id, the role and the name. Its
    /// fields are the node's, which are never written again once out.
    /// </summary>
    internal AccessibilityNode ScrollStandIn() =>
        new(ElementId, Role, Name, description: null, BoundingRect)
        {
            _extras = new RareFields { Scroll = _extras?.Scroll },
        };

    /// <summary>The value the node was built with: no text made on request (<see cref="Value"/>
    /// makes one).</summary>
    internal string? BuiltValue => _extras?.Value;

    /// <summary>The text the node was built with, made with the tree: none made on request
    /// (<see cref="Text"/> makes one).</summary>
    internal AccessibleText? BuiltText => _extras?.Text;

    /// <summary>Whether it can take the keyboard focus, or has it: a scroll view that Tab stops at to scroll
    /// it is no other time a thing to focus (<see cref="ScrollViewElement"/>).</summary>
    public bool IsFocusable => (_flags & (FocusableBit | FocusedBit)) != 0;

    /// <summary>Whether its element was focusable when the node was made.</summary>
    internal bool WasMadeFocusable => (_flags & FocusableBit) != 0;

    /// <summary>
    /// Whether the node's element has the keyboard focus. One of the two properties that change
    /// after the tree is built (with a list item's <see cref="IsSelected"/>): a focus move
    /// rebuilds no tree, so the window marks the move on the applied tree's two nodes in place
    /// (UI thread), and the next diff does not report it again.
    /// </summary>
    public bool IsFocused
    {
        get => (_flags & FocusedBit) != 0;
        internal set => SetFlag(FocusedBit, value);
    }

    public bool IsEnabled => (_flags & EnabledBit) != 0;

    /// <summary>
    /// Toggle state for checkboxes and switch-like elements. <c>null</c> for
    /// elements that don't have a toggle concept (mapped to UIA
    /// <c>ToggleState.Indeterminate</c> or "pattern not supported" depending on
    /// role).
    /// </summary>
    public bool? IsToggled => GetTriState(ToggledShift);

    /// <summary>
    /// String value for elements that expose UIA's ValueProvider — text inputs
    /// and (later) sliders. <c>null</c> for elements without a value concept.
    /// An element whose text is made on request (<see cref="IVersionedAccessibleTextSource"/>, a
    /// long document's) makes its value on the first ask too.
    /// </summary>
    public string? Value => _extras is { } x ? x.Value ?? x.TextVersion?.Value : null;

    /// <summary>The value in a range of a slider, a progress bar or a number field
    /// (<see cref="IRangeValueElement"/>), as this tree was built; null for anything else.</summary>
    public AccessibleRange? Range
    {
        get => _extras?.Range;
        internal set
        {
            if (_extras is null && value is null) return;
            Extras.Range = value;
        }
    }

    /// <summary>A password field: its <see cref="Value"/> is the bullets on screen, never the
    /// text, and a reader says what it is (UIA's IsPassword, AT-SPI's password-text role).</summary>
    public bool IsPassword => (_flags & PasswordBit) != 0;

    /// <summary>Stable automation identifier (UIA AutomationId), for test selectors.</summary>
    public string? AutomationId => _extras?.AutomationId;

    /// <summary>
    /// The heading's level, 1 to 9 (<see cref="Element.HeadingLevel"/>); 2 for a heading with none given,
    /// as a browser tells one (ARIA's default for <c>role="heading"</c>); 0 for a node that is no heading.
    /// </summary>
    public int HeadingLevel =>
        _extras?.Semantics is { HeadingLevel: > 0 } semantics ? semantics.HeadingLevel
        : Role == AccessibilityRole.Heading ? DefaultHeadingLevel : 0;

    private const int DefaultHeadingLevel = 2;

    /// <summary>
    /// The language of the node's words, as the element or the nearest one above it was given
    /// (<see cref="Element.Language"/>); null when none was. A bridge then tells the app's
    /// (<see cref="Localization.Strings.Language"/>), but not of what a field holds: the user wrote that.
    /// </summary>
    public string? Language
    {
        get
        {
            // The items of a list and an element's described content have none of their own: their owner's.
            for (var node = this; node is not null; node = node.Parent)
                if (node._extras?.Semantics?.Language is { } language) return language;
            return null;
        }
    }

    /// <summary>Whether the field has to be filled in (<see cref="Element.AccessibleRequired"/>): UIA's
    /// IsRequiredForForm, AT-SPI's <c>required</c> state.</summary>
    public bool IsRequired => _extras?.Semantics is { Required: true };

    /// <summary>Whether the user can read the field's value but not change it (its <c>ReadOnly</c>, such as
    /// <see cref="TextInputElement.ReadOnly"/>): UIA's Value and RangeValue IsReadOnly, AT-SPI's
    /// <c>read-only</c> state.</summary>
    public bool IsReadOnly => _extras?.Semantics is { ReadOnly: true };

    /// <summary>What is wrong with what the field holds (<see cref="Element.AccessibleError"/>); null when
    /// nothing is. A node with one is invalid: UIA's IsDataValidForForm is false, and AT-SPI has the
    /// <c>invalid-entry</c> state.</summary>
    public string? Error => _extras?.Semantics?.Error;

    /// <summary>What a reader says after the name, for a platform with one text for it (UIA's HelpText,
    /// AT-SPI's description): what is wrong, which is why a reader is back at the field, and then the
    /// <see cref="Description"/>. The last alone when nothing is wrong.</summary>
    internal string? ErrorAndDescription
    {
        get
        {
            if (Error is not { } error) return Description;
            if (string.IsNullOrEmpty(Description) || Description == error) return error;
            return char.IsPunctuation(error[^1]) ? $"{error} {Description}" : $"{error}. {Description}";
        }
    }

    /// <summary>The node of the text that labels this one, whose words are its <see cref="Name"/>
    /// (<see cref="TextElement.LabelFor{T}"/>): UIA's LabeledBy, AT-SPI's <c>labelled-by</c>. Null for none.
    /// The tree may have no node with that id: a label can be hidden from it.</summary>
    public ElementId? LabelledBy =>
        _extras?.Semantics is { IsLabel: false, Related: var label } && label != default ? label : null;

    /// <summary>The node of the field this text labels, the other way of <see cref="LabelledBy"/>:
    /// AT-SPI's <c>label-for</c>.</summary>
    public ElementId? LabelFor =>
        _extras?.Semantics is { IsLabel: true, Related: var labelled } && labelled != default ? labelled : null;

    /// <summary>A table's columns: its rows' cells are made from them when a reader asks. Null for a node that
    /// is no table (also for a list with columns that was given another role).</summary>
    internal AccessibleColumns? Columns => Role == AccessibilityRole.Table ? _extras?.Semantics?.Columns : null;

    /// <summary>A cell's column, by its place among those shown; -1 for a node that is no cell of a table's
    /// row.</summary>
    internal int Column => _extras?.Semantics is { Column: > 0 } semantics && Role == AccessibilityRole.Cell
        ? semantics.Column - 1 : -1;

    /// <summary>What the element says of itself beyond its role, its name and its states, the element's
    /// own object, which never changes; null for most. Set as the tree is built.</summary>
    internal AccessibleSemantics? Semantics
    {
        get => _extras?.Semantics;
        set
        {
            if (_extras is null && value is null) return;
            Extras.Semantics = value;
        }
    }

    /// <summary>
    /// The key that moves to the element or opens it, as UI Automation's AccessKey gives it: a menu bar's
    /// title has its mnemonic ("Alt+f"), the bar "Alt", as a Win32 menu bar's have. Only the framework's
    /// own controls set one (<see cref="Element.AccessibleAccessKey"/>); null for anything else. Set as the
    /// tree is built.
    /// </summary>
    internal string? AccessKey
    {
        get => _extras?.AccessKey;
        set
        {
            if (_extras is null && value is null) return;
            Extras.AccessKey = value;
        }
    }

    /// <summary>Expanded state for an expandable node, or null if not expandable.</summary>
    public bool? Expanded => GetTriState(ExpandedShift);

    /// <summary>Selected state for one of a set — a radio button, a tab, an item of a list —
    /// or null for a node that is not selectable that way. A list's item nodes take it from
    /// their list (<see cref="IAccessibleItemSource.IsItemSelected"/>), and a move of the list's
    /// selection rebuilds no tree: the window marks it on the applied tree's item nodes in place
    /// (UI thread), as it marks a focus move, and the next diff does not report it again.</summary>
    public bool? IsSelected
    {
        get => GetTriState(SelectedShift);
        // One store of both bits: a reader on another thread sees the old state or the new.
        internal set => _flags = (ushort)((_flags & ~(3 << SelectedShift)) | TriState(value, SelectedShift));
    }

    /// <summary>True when the node is scrolled/clipped out of the visible viewport.</summary>
    public bool IsOffscreen
    {
        get => (_flags & OffscreenBit) != 0;
        internal set => SetFlag(OffscreenBit, value);
    }

    public AccessibilityNode? Parent { get; private set; }

    /// <summary>The node's children, in order. Never changes once the tree is built, but for a
    /// node whose own properties changed: the window makes its node again and puts it in its
    /// place in the applied tree (<see cref="ReplaceChild"/>), one reference write, so a reader on
    /// another thread finds the old node there or its new one, each whole, with the same id and
    /// parent (a node with children carries them over, <see cref="CarryChildrenOf"/>); and for
    /// children added, gone or in another order, which a layout refresh puts in place of the old ones
    /// all at once (<see cref="ReplaceChildren"/>), one reference write too.</summary>
    public IReadOnlyList<AccessibilityNode> Children => _children;

    /// <summary>
    /// True when this node is a virtualized list whose items are provided on
    /// demand rather than as child nodes (used for very large lists). The bridge
    /// synthesizes item providers by index instead of walking <see cref="Children"/>.
    /// </summary>
    public bool IsVirtualItemContainer
    {
        get => (_flags & VirtualItemsBit) != 0;
        internal set => SetFlag(VirtualItemsBit, value);
    }

    /// <summary>
    /// Content with an accessibility tree of its own, in windows of its own — a web page's.
    /// The bridge makes that tree this node's children and sends hit tests inside the node
    /// there. Empty for everything else.
    /// </summary>
    public NativeAccessibleContent NativeContent
    {
        get => _extras?.NativeContent?.Value ?? default;
        internal set
        {
            if (value.IsEmpty && _extras?.NativeContent is null) return;
            Extras.NativeContent = new(value);
        }
    }

    /// <summary>
    /// The text a reader can move through (UIA's text pattern, AT-SPI's Text), as it was when
    /// this tree was built; null for an element that offers none. The differ compares it to
    /// tell bridges the text, caret or selection changed. An element whose text is costly to make
    /// on every rebuild gives the tree a <see cref="TextVersion"/> instead, and the text is made
    /// from it on the first ask.
    /// </summary>
    public AccessibleText? Text
    {
        get => _extras is { } x ? x.Text ?? x.TextVersion?.Text : null;
        internal set
        {
            if (_extras is null && value is null) return;
            Extras.Text = value;
        }
    }

    /// <summary>The text as this tree was built with it, not yet made (see <see cref="Text"/>);
    /// null for a node whose text was made with the tree, or that has none. One of the properties
    /// that change after the tree is built (with <see cref="IsFocused"/> and a list item's
    /// <see cref="IsSelected"/>): a move of the caret or the selection rebuilds no tree, so the
    /// window puts the text's new version on the applied tree's node in place
    /// (<see cref="ReplaceTextVersion"/>), and the next diff does not report the move again.</summary>
    internal AccessibleTextVersion? TextVersion
    {
        get => _extras?.TextVersion;
        set
        {
            if (_extras is null && value is null) return;
            Extras.TextVersion = value;
        }
    }

    /// <summary>Whether a reader may select in the node's text, or place its caret: in an enabled field,
    /// read-only or not, but no password, and in an enabled label whose text can be selected. A terminal's or a
    /// canvas's text is only read.</summary>
    internal bool TakesSelection => IsEnabled && !IsPassword
        && (Role == AccessibilityRole.TextInput || TextVersion is { IsLabel: true });

    /// <summary>Puts a newer version of the same text on a node of a tree that is out (UI thread),
    /// one reference write: a bridge's thread reading the node meanwhile reads the old version or
    /// the new, each whole.</summary>
    internal void ReplaceTextVersion(AccessibleTextVersion version) =>
        Volatile.Write(ref Extras.TextVersion, version);

    /// <summary>
    /// A node of no tree standing for this one as it was with <paramref name="previous"/>, an
    /// earlier version of its text: what a patched caret move hands a bridge as the change's
    /// previous node, which a diff takes from the previous tree. It carries what a bridge reads of
    /// a previous node for a text change — the text and where to read it — and the id and role.
    /// </summary>
    internal AccessibilityNode TextStandIn(AccessibleTextVersion previous) =>
        new(ElementId, Role, Name, description: null, BoundingRect)
        {
            TextSource = TextSource,
            TextVersion = previous,
        };

    /// <summary>Where a bridge reads the text as it is now, from its own thread, between
    /// rebuilds; null with <see cref="Text"/>.</summary>
    public IAccessibleTextSource? TextSource
    {
        get => _extras?.TextSource;
        internal set
        {
            if (_extras is null && value is null) return;
            Extras.TextSource = value;
        }
    }

    /// <summary>The text now: the source's, or the snapshot this tree was built with.</summary>
    public AccessibleText? CurrentText => _extras is { } x ? x.TextSource?.AccessibleText ?? x.Text : null;

    /// <summary>Whether the node offers text a reader moves through (UIA's text pattern, AT-SPI's
    /// Text): a change of it is told as a text change, never as a change of its
    /// <see cref="Value"/>.</summary>
    internal bool OffersText => _extras is { } x && (x.TextSource is not null || x.Text is not null || x.TextVersion is not null);

    // An array of the exact length: a tree is rebuilt in full on every change an assistive
    // technology can see, and most nodes are leaves, which share the one empty array.
    private AccessibilityNode[] _children = [];

    /// <summary>
    /// The fields most nodes leave empty, in one object that only the nodes that set one of them
    /// get: a description, a value, an automation id, a scroll offset, native content, text. A
    /// tree is rebuilt in full on every change a reader can see, and these were 64 bytes of every
    /// node (136 → 80) for the few that use them: a text field, a scroll view, a described control.
    /// Written while the tree is built, on the UI thread; once it is out, only a text's version
    /// (<see cref="ReplaceTextVersion"/>) and a scroll view's fields (<see cref="ReplaceScrollView"/>)
    /// are, each one reference write.
    /// </summary>
    private sealed class RareFields
    {
        public string? Description;
        public string? Value;
        public string? AutomationId;
        public string? AccessKey;
        public ScrollFields? Scroll;
        public AccessibleSemantics? Semantics;
        // In a box: two handles in every one of these for a window's one web view.
        public StrongBox<NativeAccessibleContent>? NativeContent;
        public AccessibleText? Text;
        public IAccessibleTextSource? TextSource;
        public AccessibleTextVersion? TextVersion;
        public AccessibleRange? Range;
    }

    /// <summary>
    /// A scroll view's or a list's fields, in an object of their own that only those nodes get: the
    /// offset was the one of them a rare field had, and RareFields stays the size it was for every
    /// other node that has one (a text field, a described control). Written while the tree is
    /// built, never once it is out: a layout refresh or a selection move puts new ones in place
    /// (<see cref="ReplaceScrollView"/>, <see cref="ReplaceServedItems"/>).
    /// </summary>
    private sealed class ScrollFields
    {
        public Point Offset;
        public Rect Viewport;
        public Size Content;
        public bool IsScrollView;
        public bool RightToLeft;
        public IAccessibleItemSource? Items;
        // A list served on demand: its items' number and the selected ones, ascending (Served).
        public int ItemCount;
        public int[]? SelectedItems;
        // A container's current item (CurrentItem), -1 for none; and, for a list that takes the focus
        // of the element above it, that element (FocusHolder).
        public int CurrentItem = -1;
        public ElementId FocusHolder;
        // A list of composite rows: its current row among the node's children (CurrentRow), -1 for none;
        // and which item each row is (RowPlaces).
        public int CurrentRow = -1;
        public AccessibleRowPlaces? RowPlaces;
        // A link that wraps: its boxes, from the corner of the node's (Parts). As rare as a list, and
        // no node is both.
        public Rect[]? Parts;

        public ScrollFields Copy() => (ScrollFields)MemberwiseClone();
    }

    private RareFields? _extras;

    private RareFields Extras => _extras ??= new RareFields();

    private ScrollFields Scroll => Extras.Scroll ??= new ScrollFields();

    /// <summary>Whether this node or <paramref name="other"/> carries any of the rarely set
    /// fields; when neither does, the differ has none of them to compare.</summary>
    internal bool EitherHasRareFields(AccessibilityNode other) => _extras is not null || other._extras is not null;

    // The node's states in one field, for the same reason: six bools and three nullable bools
    // were 12 bytes of every node, and ScrollOffset took their place. A nullable state is two
    // bits, whether it has a value and the value. Written on the UI thread only; IsFocused and
    // a list item's IsSelected are the ones written once the tree is out, and a reader on another
    // thread sees every other bit unchanged either side of such a write.
    private ushort _flags;
    private const int FocusableBit = 1 << 0, FocusedBit = 1 << 1, EnabledBit = 1 << 2, PasswordBit = 1 << 3,
        OffscreenBit = 1 << 4, VirtualItemsBit = 1 << 5;
    private const int ToggledShift = 6, ExpandedShift = 8, SelectedShift = 10;
    // Set as the tree is built, never after: a container with a current item, a list that takes the
    // focus of the element above it.
    private const int CurrentItemsBit = 1 << 12, TakesFocusBit = 1 << 13;
    // Set as the tree is built, only while a bridge asks for it: a long press means something here.
    private const int LongPressBit = 1 << 14;
    // Set as the tree is built, never after: a list of composite rows, which has a current row.
    private const int CurrentRowsBit = 1 << 15;

    /// <summary>
    /// Whether a long press means something on the node: its element or one above it handles one, or
    /// has a context menu, as a finger's long press finds them (Android's long-click action, which
    /// TalkBack performs on a double tap held). A list's items have their list's. Set as the tree is
    /// built, and only while a bridge asks for it (<see cref="AccessibilityTreeBuilder.MarksLongPress"/>):
    /// false otherwise. No diff tells a change of it.
    /// </summary>
    internal bool OffersLongPress
    {
        get => (_flags & LongPressBit) != 0;
        set => SetFlag(LongPressBit, value);
    }

    /// <summary>Every state at once, for the differ: equal when none of them differs.</summary>
    internal int States => _flags;

    private void SetFlag(int bit, bool on) =>
        _flags = (ushort)(on ? _flags | bit : _flags & ~bit);

    private bool? GetTriState(int shift) =>
        ((_flags >> shift) & 1) == 0 ? null : ((_flags >> shift) & 2) != 0;

    private static int TriState(bool? value, int shift) =>
        value is { } v ? (v ? 3 : 1) << shift : 0;

    /// <param name="unscrolledRect">The node's box in the content of the scroll views above it
    /// (<see cref="UnscrolledRect"/>); a node that is no tree's, or the root's, is on screen there.</param>
    internal AccessibilityNode(
        ElementId elementId,
        AccessibilityRole role,
        string? name,
        string? description,
        Rect unscrolledRect,
        bool isFocusable = false,
        bool isFocused = false,
        bool isEnabled = true,
        bool? isToggled = null,
        string? value = null,
        string? automationId = null,
        bool? expanded = null,
        bool isPassword = false,
        bool? isSelected = null)
    {
        ElementId = elementId;
        Role = role;
        Name = name;
        _x = unscrolledRect.X;
        _y = unscrolledRect.Y;
        _width = unscrolledRect.Width;
        _height = unscrolledRect.Height;
        if (description is not null || value is not null || automationId is not null)
            _extras = new RareFields { Description = description, Value = value, AutomationId = automationId };
        _flags = (ushort)((isFocusable ? FocusableBit : 0) | (isFocused ? FocusedBit : 0)
            | (isEnabled ? EnabledBit : 0) | (isPassword ? PasswordBit : 0)
            | TriState(isToggled, ToggledShift) | TriState(expanded, ExpandedShift)
            | TriState(isSelected, SelectedShift));
    }

    /// <summary>Makes <paramref name="children"/> this node's children, in place of any it had.
    /// The node keeps the array: the caller must not change it afterwards.</summary>
    internal void SetChildren(AccessibilityNode[] children)
    {
        foreach (var child in children)
            child.Parent = this;
        _children = children;
    }

    /// <summary>Puts <paramref name="child"/> in place of the child at <paramref name="index"/>, in
    /// a tree that is out (UI thread): a node made again for a change of its own properties
    /// (<see cref="AccessibilityTreeBuilder.RemakeLeaf"/>, a layout refresh's), with the id of the
    /// one it replaces and no children, or that one's children (<see cref="CarryChildrenOf"/>); or an
    /// open overlay's part of the tree built again, under the root node. One reference write into the
    /// array readers on other threads walk.</summary>
    internal void ReplaceChild(int index, AccessibilityNode child)
    {
        child.Parent = this;
        Volatile.Write(ref _children[index], child);
    }

    /// <summary>
    /// A node made again for a change of its own properties (a pane named after its folder) while
    /// its children stay, before it is in any tree (a layout refresh's walk,
    /// <see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>): it takes the children of
    /// <paramref name="applied"/>, the node it replaces, the same array, and <paramref name="parent"/>,
    /// the node it goes under, so the walk reads the children through it and finds the scroll views
    /// above it. Nothing of a tree is written: the children take it as their parent as it goes in
    /// (<see cref="AdoptChildren"/>), and the array is written only as the applied node's would have
    /// been (<see cref="ReplaceChild"/>), or replaced (<see cref="ReplaceChildren"/>).
    /// </summary>
    internal void CarryChildrenOf(AccessibilityNode applied, AccessibilityNode parent)
    {
        _children = applied._children;
        Parent = parent;
    }

    /// <summary>Makes this node its children's parent: a node made again with the children of the one
    /// it replaces (<see cref="CarryChildrenOf"/>), just before it is put in that one's place. Its own
    /// parent is set already, so a reader on another thread that goes up from a child meanwhile reaches
    /// the old node or this one, each with the nodes above it. Nothing for a leaf.</summary>
    internal void AdoptChildren()
    {
        var children = _children;
        for (int i = 0; i < children.Length; i++) children[i].Parent = this;
    }

    /// <summary>
    /// Puts <paramref name="children"/> in place of the node's children, in a tree that is out (UI
    /// thread): a layout refresh found children added, gone or in another order
    /// (<see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>). The ones kept are the same nodes;
    /// the new ones take this node as their parent. One reference write of a new array: a reader on
    /// another thread walks the old children or the new, each whole. The old array is never written
    /// again (a stand-in made before, <see cref="ChildrenStandIn"/>, keeps it). The node keeps the
    /// array: the caller must not change it afterwards.
    /// </summary>
    internal void ReplaceChildren(AccessibilityNode[] children)
    {
        foreach (var child in children)
            child.Parent = this;
        Volatile.Write(ref _children, children);
    }

    /// <summary>The array of the node's children, which a caller that replaced them may put back
    /// (<see cref="ReplaceChildren"/>): the window's overlay parts swapped in before a walk that then
    /// could not be made in place.</summary>
    internal AccessibilityNode[] ChildArray => _children;

    /// <summary>
    /// A node of no tree standing for this one with the children it has now, before a layout
    /// refresh puts others in their place (<see cref="ReplaceChildren"/>): what the refresh hands a
    /// bridge as the parent of each child it removed, which a diff takes from the previous tree, and
    /// where a bridge reads the child's place among its parent's children as they were. It carries
    /// the id, the role, the name, the parent and the children.
    /// </summary>
    internal AccessibilityNode ChildrenStandIn() =>
        new(ElementId, Role, Name, description: null, UnscrolledRect)
        {
            _children = _children,
            Parent = Parent,
        };

    /// <summary>Adds one child after the others. Copies the children each time: for the odd
    /// node added after a build (an overlay's tree under the window's root), not for building.</summary>
    internal void AddChild(AccessibilityNode child)
    {
        var children = new AccessibilityNode[_children.Length + 1];
        _children.CopyTo(children, 0);
        children[^1] = child;
        child.Parent = this;
        _children = children;
    }
}

/// <summary>
/// The items of a list served on demand as an accessibility tree carries them
/// (<see cref="AccessibilityNode.Served"/>): how many, and which are selected, ascending. Default
/// for a node that is no such list: none, none selected.
/// </summary>
internal readonly struct ServedItems(int count, int[]? selected)
{
    public int Count => count;

    /// <summary>The selected items' indices, ascending.</summary>
    public ReadOnlySpan<int> Selected => selected;

    /// <summary>The same, for a reader to keep: the array is never written once out.</summary>
    public int[] SelectedArray => selected ?? [];

    public bool IsSelected(int index) => selected is not null && Array.BinarySearch(selected, index) >= 0;

    /// <summary>The items whose selected state differs from <paramref name="was"/> to
    /// <paramref name="now"/>, in item order, each with its state in <paramref name="now"/>: what a
    /// diff of item nodes reports as their <see cref="AccessibilityProperties.IsSelected"/> changes.
    /// O(the two selections), allocating nothing.</summary>
    public static SelectionChanges Changes(ServedItems was, ServedItems now) => new(was.Selected, now.Selected);

    /// <summary>See <see cref="Changes"/>: a merge of two ascending selections.</summary>
    internal ref struct SelectionChanges(ReadOnlySpan<int> was, ReadOnlySpan<int> now)
    {
        private readonly ReadOnlySpan<int> _was = was, _now = now;
        private int _i, _j;

        public (int Index, bool Selected) Current { get; private set; }

        public bool MoveNext()
        {
            while (_i < _was.Length || _j < _now.Length)
            {
                if (_j >= _now.Length || (_i < _was.Length && _was[_i] < _now[_j]))
                {
                    Current = (_was[_i++], false);
                    return true;
                }
                if (_i >= _was.Length || _now[_j] < _was[_i])
                {
                    Current = (_now[_j++], true);
                    return true;
                }
                // Selected before and after.
                _i++;
                _j++;
            }
            return false;
        }

        public readonly SelectionChanges GetEnumerator() => this;
    }
}

/// <summary>A scroll view as an accessibility tree was built with it
/// (<see cref="AccessibilityNode.ScrollExtent"/>).</summary>
/// <param name="Viewport">The box its content scrolls in, on screen in layout units: the scroll of
/// the views above it applied, not its own (<see cref="AccessibilityNode.ScrollOffset"/>).</param>
/// <param name="Content">How big the content that scrolls in it is.</param>
public readonly record struct AccessibleScrollExtent(Rect Viewport, Size Content)
{
    /// <summary>Whether the content starts on the right and goes on to the left: a scroll view in a
    /// right-to-left part of an app.</summary>
    public bool RightToLeft { get; init; }

    /// <summary>How far the content is scrolled across from its left end, for a platform that counts from
    /// there whichever side it starts on, where the node is at <paramref name="offset"/>
    /// (<see cref="AccessibilityNode.ScrollOffset"/>).</summary>
    public float ScrolledFromLeft(Point offset) =>
        RightToLeft ? Math.Max(0f, Content.Width - Viewport.Width) + offset.X : offset.X;
}

/// <summary>
/// The rows of a list of composite rows as a reader counts them (<see cref="AccessibilityNode.RowPlaces"/>):
/// one for each child node. Never written once made.
/// </summary>
internal sealed class AccessibleRowPlaces(AccessibleRowPlace[] rows)
{
    public AccessibleRowPlace[] Rows { get; } = rows;
}

/// <summary>A child node of a list of composite rows as a reader counts it: its element, and the place in its
/// set of the item it is the row of, from 1, with the set's size; <paramref name="At"/> 0 (and
/// <paramref name="Of"/> 0) for a section's header, which is in no set (<see cref="IAccessibleItemSections"/>),
/// and -1 for a node that is no row's (a part of a row with no node of its own, such as a header's label).
/// 16 bytes, one for each child node.</summary>
internal readonly record struct AccessibleRowPlace(ElementId Row, int At, int Of)
{
    /// <summary>A node that is no row's.</summary>
    public static AccessibleRowPlace NoRow(ElementId row) => new(row, -1, 0);
}
