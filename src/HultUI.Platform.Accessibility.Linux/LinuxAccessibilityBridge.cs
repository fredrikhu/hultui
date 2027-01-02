using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.Versioning;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;

namespace HultUI.Platform.Accessibility.Linux;

/// <summary>
/// AT-SPI2 accessibility bridge. Connects to the a11y bus discovered via
/// <c>org.a11y.Bus.GetAddress</c>, registers the application root with the
/// registry through <c>Socket.Embed</c>, and exports every accessible node
/// under <c>/org/a11y/atspi/accessible/&lt;id&gt;</c> (the root at the
/// well-known <c>…/accessible/root</c>).
/// </summary>
/// <remarks>
/// <para>
/// The exported objects are kept by element, from apply to apply, as UI Automation's bridge keeps
/// its wrappers (plan 17, round 6): <see cref="ApplyChanges"/> points every object at its node in
/// the new tree and takes what changed, with a walk that allocates nothing, makes an object only for
/// a node that is new, keeps a parent's list of children while its children's ids stay the same,
/// and lets go of the objects of nodes the tree no longer has. Each apply made every object again,
/// about 265 bytes a node: 797 KB to tell a dialog's label ticked over 3,006 nodes. The D-Bus method
/// handlers run on the bus receive thread and read the objects lock-free, each property written
/// whole (<see cref="AtSpiAccessible"/>); a focus move
/// (<see cref="NotifyFocusChanged(AccessibilityNode?, AccessibilityNode?)"/>) sets the focused state
/// of its two objects, and a list's selection move (<see cref="ApplyPatchedProperties"/>) the
/// selected state of its two items, all on the UI thread; a keystroke or a caret move in text made
/// on request is told through the same call, with nothing in the objects to change. The
/// <see cref="TreeDiff"/> drives which change signals to emit — the same delta
/// the render side already computed, reused as the AT-SPI event stream. It is read during the
/// call and nothing of it is kept (<see cref="ITreeDiffBorrower"/>): the window lends the bridge
/// one diff for its patches, emptied after each call.
/// </para>
/// <para>
/// <b>Active only while assistive technology is on.</b> The bus is reachable in every GNOME and
/// KDE session, screen reader or not, and an active bridge rebuilds the tree and sends AT-SPI its
/// changes on every change a reader could see: a keystroke in a 603-node form cost 385 KB
/// against 3.2 KB with no bridge. So the bridge connects and registers, and is
/// <see cref="IsActive"/> only while <c>org.a11y.Status</c> says <c>IsEnabled</c> or
/// <c>ScreenReaderEnabled</c>, which Orca and accerciser set, as Qt does; or while
/// <see cref="AccessibilityClients.Force"/> (<c>HULTUI_ACCESSIBILITY=1</c>) says so, for clients
/// that never set the status: a plain pyatspi script, <c>samples/AtSpiVerify</c>. When the status
/// turns on, the window builds the tree afresh and the bridge publishes all of it (cache-add for
/// every object, cache-remove for any it published before that is gone now) and takes the focus the
/// tree marks, with no signal, so the next move is told; when it turns off,
/// nothing is built or sent.
/// </para>
/// </remarks>
[SupportedOSPlatform("linux")]
public sealed class LinuxAccessibilityBridge : IAccessibilityBridge, ITreeDiffBorrower, IEagerItemsLimit, IAtSpiTree, IDisposable
{
    /// <summary>
    /// The most items a list has as item nodes in this bridge's trees; past it they are served on
    /// demand (<see cref="IEagerItemsLimit"/>). 2,000, where UI Automation's is 200: an AT-SPI client
    /// keeps a copy of each item it read (libatspi's cache), so a change in an item has to be told, and a
    /// served item's rename is not; and Orca has not been checked with lists served on demand. Kept until
    /// it is.
    /// </summary>
    internal const int MaxEagerVirtualItems = 2000;

    int IEagerItemsLimit.MaxEagerVirtualItems => MaxEagerVirtualItems;

    // The published objects, by element: one for every node of the applied tree but the root. Written
    // on the UI thread, read on the bus thread. One lock: the UI thread is the only writer, reads take
    // none, and Count, which every apply reads, takes them all. A default map grows its locks with its
    // table, to 1,024–2,047 of them at a few hundred objects (17 µs a Count on a 28-thread desk).
    private readonly ConcurrentDictionary<ElementId, AtSpiAccessible> _objects = new(concurrencyLevel: 1, capacity: 31);
    // The window's object, the tree's root's: null before the first build.
    private volatile AtSpiAccessible? _window;
    // The lists whose items are served on demand, by the list's element, in the tree's order: their
    // items are found here, not among the objects. Null when there are none. Replaced whole when the
    // lists change, never changed in place.
    private volatile Dictionary<ElementId, AtSpiServedItems>? _served;
    // The apply passes, counted: an object the walk did not reach in this one is gone. UI thread.
    private int _generation;

    // Reused by every apply, on the UI thread. The served lists the walk found, in its order.
    private readonly List<AtSpiAccessible> _lists = [];
    // The objects this apply let go, by element: a signal names a gone node by its object's path.
    private readonly Dictionary<ElementId, AtSpiAccessible> _retired = [];
    // What the client was told of each list served on demand, or that may be one now, before this
    // apply: how many children it had (ChildrenOf).
    private readonly Dictionary<ElementId, int> _servedBefore = [];
    // Each reordered parent's children before this apply, as the client was told; null when the
    // parent is new. In the diff's order.
    private readonly List<IReadOnlyList<string>?> _reorderedBefore = [];
    // Each property change's object's expanded state before this apply, when it had an object. In
    // the diff's order.
    private readonly List<(bool Known, bool? Value)> _expandedBefore = [];

    private readonly AtSpiBus? _bus;
    // Where the signals go: the bus, or a test's recorder.
    private readonly IAtSpiSignals? _signals;
    private readonly IAccessibilityActionHost? _actionHost;
    private readonly IAccessibilityGeometryHost? _geometryHost;
    private readonly bool _registered;
    // Whether assistive technology is on (org.a11y.Status). Null for a test's bridge with no
    // status, which is always on. Written on the watcher's thread, read on the UI thread.
    private readonly IAtSpiStatus? _status;
    private volatile bool _statusOn;
    // Set once the watch is set up: the first status, read while the bridge is made, wakes nobody.
    private volatile bool _statusWatched;
    private bool _hasBuilt;
    // The object a client was told has the focus (state-changed:focused): the reader's focus
    // (AccessibilityFocus), the current item of the node that holds the focus where it is a list, a
    // menu or a menu bar that has one, or of a list that takes its focus; else that node's.
    private string? _focusedPath;
    // The node that holds the focus, as the window last told it, or as a tree built from nothing marks
    // it: its element (default for none), or the window's root node. UI thread.
    private ElementId _holderId;
    private bool _holderIsRoot;
    // The focus was taken from a tree built from nothing, and no signal has told it yet: a move the
    // window tells in that frame (one that landed before the tree, on an element with no node then)
    // is told even onto the node the tree marked. UI thread.
    private bool _focusUntold;
    // The lists whose current item stands for the focus of an element above them
    // (AccessibilityNode.FocusHolder): that element's id → the list's. Kept by the apply's walk; an
    // entry whose list has gone, or names another holder now, is read as none. UI thread.
    private readonly Dictionary<ElementId, ElementId> _focusTakers = [];
    private int _applicationId;
    private bool _disposed;

    /// <param name="actionHost">
    /// Routes AT-triggered actions (button click, checkbox toggle) back onto the
    /// live element on the UI thread. When null, <c>DoAction</c> is a no-op.
    /// </param>
    public LinuxAccessibilityBridge(IAccessibilityActionHost? actionHost = null) : this(actionHost, connect: true) { }

    /// <summary>For tests: a bridge that does not connect, whose tree is set by <see cref="Publish"/>.</summary>
    internal LinuxAccessibilityBridge(IAccessibilityActionHost? actionHost, bool connect)
    {
        _actionHost = actionHost;
        // The windowing layer's host implements both capabilities on one object.
        _geometryHost = actionHost as IAccessibilityGeometryHost;
        if (!connect) return;
        // With no synchronization context. The bus is opened and the application registered with
        // blocking waits on D-Bus calls, and the connection takes the calling thread's context
        // for its own work: on a thread with HultUI's (a headless session's, the loop's once it
        // runs, so a window made then) that work went to the UI thread's queue, which nothing
        // drains while the thread waits, and the constructor never returned (samples/AtSpiVerify
        // hung at start). The handlers below run on the bus's receive thread, as they must.
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            // Eager connect. If no AT-SPI bus answers we stay inactive, matching the
            // "is anyone listening" contract the null bridge expresses everywhere.
            _signals = _bus = AtSpiBus.Open();
            if (_bus is null) return;

            _bus.AddMethodHandler(new AtSpiObjectHandler(this));
            _bus.AddMethodHandler(new AtSpiCacheHandler(this));

            // The application's object answers from here on: the registry probes it during
            // the Embed round-trip, on the bus receive thread, while this ctor thread is
            // still blocked in the call. The first ApplyChanges gives it its window.
            _registered = _bus.RegisterApplication();

            // Whether anyone listens: what makes this bridge active, and what content costly to
            // describe reads (seam W11).
            WatchStatus(_status = _bus);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(context);
        }
    }

    /// <summary>For tests: a bridge registered with no bus, whose signals go to
    /// <paramref name="signals"/>, active whenever <paramref name="status"/> says assistive
    /// technology is on; always active with no status.</summary>
    internal LinuxAccessibilityBridge(IAtSpiSignals signals, IAccessibilityActionHost? actionHost = null,
        IAtSpiStatus? status = null)
    {
        _actionHost = actionHost;
        _geometryHost = actionHost as IAccessibilityGeometryHost;
        _signals = signals;
        _registered = true;
        if (status is not null) WatchStatus(_status = status);
    }

    // The watch subscribes first and then reads (AtSpiStatusReader.Watch). The status was read
    // here and the watch subscribed after it: a change in between was never read.
    private void WatchStatus(IAtSpiStatus status)
    {
        status.WatchStatus(on =>
        {
            _statusOn = on;
            AccessibilityClients.Report(on);
            // A change, on a thread-pool thread (AtSpiStatusReader): the window's loop, which
            // reads IsActive in its frames, is waiting for a deadline or a wake, and turning on is
            // what builds and publishes the whole tree.
            if (_statusWatched) _actionHost?.ActiveChanged();
        });
        _statusWatched = true;
    }

    /// <summary>The application's object: childless until the first build, and then its window's parent.
    /// Orca finds the window with the focus among an application's children, so the window is an object
    /// of its own; the controls were the application's children, and Orca, with no window, was silent
    /// about every change in the focused control (plan 25, step 3.6).</summary>
    private readonly AtSpiAccessible _application = new()
    {
        ElementId = default,
        Path = AtSpiConstants.RootPath,
        IsRoot = true,
        Role = AtSpiConstants.RoleApplication,
        Name = AtSpiAccessible.ApplicationName,
        IndexInParent = -1,
    };

    /// <summary>Registered, and assistive technology is on: <c>org.a11y.Status</c>, unless
    /// <see cref="AccessibilityClients.Force"/> says otherwise. Polled by the window every frame.</summary>
    public bool IsActive => _registered && (_status is null || (AccessibilityClients.Force ?? _statusOn));

    // Diagnostics for the verification harness — cheap counters, no bus needed.
    public int DebugApplyChangesCalls { get; private set; }
    public int DebugSignalsEmitted { get; private set; }

    // ───────────────────────────────────────────────────────── IAtSpiTree

    string IAtSpiTree.BusName => _bus?.BusName ?? "";
    (string BusName, string Path) IAtSpiTree.Desktop =>
        _bus?.Desktop ?? (AtSpiConstants.RegistryService, AtSpiConstants.RegistryRootPath);
    AtSpiAccessible? IAtSpiTree.Root => _application;

    AtSpiAccessible? IAtSpiTree.Find(string path)
    {
        if (path == AtSpiConstants.RootPath) return _application;
        if (path == AtSpiConstants.WindowPath) return _window;
        if (!TryParseId(path, out var id)) return CellAt(path);
        // The object's own path: the same id written with leading zeros is not it.
        return _objects.TryGetValue(id, out var acc) && acc.Path.Length == path.Length ? acc : ServedItem(_served, id);
    }

    /// <summary>The element an object path names, for any path under the accessible prefix.</summary>
    private static bool TryParseId(string path, out ElementId id)
    {
        id = default;
        if (!path.StartsWith(AtSpiConstants.AccessiblePathPrefix, StringComparison.Ordinal)
            || !ulong.TryParse(path.AsSpan(AtSpiConstants.AccessiblePathPrefix.Length), NumberStyles.None,
                CultureInfo.InvariantCulture, out ulong value))
            return false;
        id = new ElementId(value);
        return true;
    }

    /// <summary>The object of the item of a list served on demand with element <paramref name="id"/>,
    /// made the first time a client asks; null when it is no such item, or the item is gone.</summary>
    private static AtSpiAccessible? ServedItem(Dictionary<ElementId, AtSpiServedItems>? served, ElementId id)
    {
        if (served is null
            || !VirtualItemId.TryDecode(id, out var listId, out int index)
            || !served.TryGetValue(listId, out var items))
            return null;
        return items.Item(index);
    }

    // The cells of tables' rows a client may hold, by path: made on the bus thread when it asks, let go on
    // the UI thread when they are gone (LetGoOfCells).
    private readonly ConcurrentDictionary<string, AtSpiAccessible> _cells = new(concurrencyLevel: 1, capacity: 31);

    // Whether a client has asked for a cell. Asked for each row a sort renames: the dictionary's own IsEmpty
    // takes its locks.
    private volatile bool _cellsAsked;

    /// <summary>The object of a cell of a table's row that has no node (<see cref="AtSpiTableCells"/>), made
    /// the first time a client asks for its path; null when it is no such cell's, or the cell is gone.</summary>
    private AtSpiAccessible? CellAt(string path)
    {
        if (_cells.TryGetValue(path, out var made) && IsThere(made)) return made;
        int at = path.LastIndexOf('_');
        if (at < 0 || !TryParseId(path[..at], out var rowId)
            || !int.TryParse(path.AsSpan(at + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int key)
            || !VirtualItemId.TryDecode(rowId, out var tableId, out int row)
            || !_objects.TryGetValue(tableId, out var table)
            || AtSpiTableCells.Make(table, rowId, row, key) is not { } cell || cell.Path != path) return null;
        _cellsAsked = true;
        // Not in place of one that is gone and not told so yet: that is still to be told.
        _cells.TryAdd(path, cell);
        return cell;
    }

    private static bool IsThere(AtSpiAccessible cell) => ((AtSpiTableCells)cell.ItemOf!).TableOf(cell.ItemIndex) is not null;

    /// <summary>
    /// Tells a client that the cells it may hold are gone, those that are (a cache-remove, which libatspi
    /// disposes them on): with their table or their row, with the columns they were made among, or because
    /// the row holds the focus now and has nodes for its cells. libatspi takes a disposed object out of its
    /// parent's children only when it knows the parent, and a child it got by its index does not: where the
    /// row stays, a children-changed:remove takes the cell out of it first, or the client would read a dead
    /// one there.
    /// </summary>
    private void LetGoOfCells()
    {
        if (!_cellsAsked) return;
        foreach (var (path, cell) in _cells)
        {
            if (IsThere(cell) || !_cells.TryRemove(path, out _)) continue;
            if (_objects.ContainsKey(cell.ElementId) || Serves(cell.ElementId))
            {
                _signals!.EmitChildrenChanged(cell.ParentPath, path, cell.IndexInParent, isAdd: false);
                DebugSignalsEmitted++;
            }
            _signals!.EmitCacheRemove(path);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>A row says something else now, and so may its cells: the names of those a client may hold,
    /// which it keeps (libatspi).</summary>
    private void TellCellNames(AtSpiAccessible row)
    {
        if (!_cellsAsked || row.Cells is not { } columns) return;
        for (int i = 0; i < columns.Count; i++)
        {
            if (!_cells.TryGetValue(AtSpiTableCells.PathFor(row.Path, columns.KeyOf(i)), out var cell)) continue;
            _signals!.EmitPropertyChange(cell.Path, AtSpiConstants.PropAccessibleName, cell.Name);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>
    /// The rows whose children are others than a client was told: every row of a table that shows other
    /// columns, and a row that got nodes for its cells with the focus or lost them. Each is published again
    /// (cache-add), which sizes the client's list of its children to their number now. The cells it held
    /// went (<see cref="LetGoOfCells"/>).
    /// </summary>
    private void TellRowsOfOtherCells(TreeDiff diff)
    {
        HashSet<ElementId>? told = null;
        foreach (var removed in diff.BoundaryRemoved())
            if (removed.Parent is { } row) Tell(row.Role, row.ElementId);
        foreach (var added in diff.BoundaryAdded())
            if (added.Parent is { } row) Tell(row.Role, row.ElementId);
        foreach (var change in diff.PropertyChanged)
            if (change.PropertyName == AccessibilityProperties.Columns && change.Node.Role is AccessibilityRole.Table or AccessibilityRole.List)
                TellRows(change.Node);

        void Tell(AccessibilityRole role, ElementId id)
        {
            if (role != AccessibilityRole.Row || !_objects.TryGetValue(id, out var row) || !(told ??= []).Add(id)) return;
            _signals!.EmitCacheAdd(this, row);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>Publishes a table's rows again: those with nodes, or those of a long table's a client may
    /// hold.</summary>
    private void TellRows(AccessibilityNode table)
    {
        if (table.IsVirtualItemContainer)
        {
            if (_served?.GetValueOrDefault(table.ElementId) is not { } items) return;
            foreach (var row in items.Made)
            {
                _signals!.EmitCacheAdd(this, row);
                DebugSignalsEmitted++;
            }
            return;
        }
        for (int i = 0; i < table.Children.Count; i++)
        {
            if (ObjectOf(table.Children[i]) is not { } row) continue;
            _signals!.EmitCacheAdd(this, row);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>Whether <paramref name="id"/> is an item served on demand now: a node of an item of a
    /// list that went past 2,000 items is gone from the tree, and its object stays.</summary>
    private bool Serves(ElementId id) =>
        _served is { } served && VirtualItemId.TryDecode(id, out var listId, out int index)
        && served.TryGetValue(listId, out var items) && (uint)index < (uint)items.Count;

    // The bulk fetch: every object, in the tree's order. Made when a client asks (on connecting).
    IReadOnlyCollection<AtSpiAccessible> IAtSpiTree.All => Published();
    int IAtSpiTree.ApplicationId
    {
        get => _applicationId;
        set => _applicationId = value;
    }

    bool IAtSpiTree.GrabFocus(AtSpiAccessible node)
    {
        if (_actionHost is null || !node.Focusable) return false;
        _actionHost.FocusElement(node.ElementId);
        return true;
    }

    bool IAtSpiTree.SetCurrentValue(AtSpiAccessible node, double value)
    {
        if (_actionHost is null || node.Range is not { IsReadOnly: false }) return false;
        _actionHost.SetRangeValue(node.ElementId, value);
        return true;
    }

    bool IAtSpiTree.SetSelection(AtSpiAccessible node, int anchor, int caret, Action done)
    {
        if (_actionHost is not IAccessibilityEditActions edits
            || node.Node is not { TakesSelection: true })
            return false;
        edits.SetSelection(node.ElementId, anchor, caret, done);
        return true;
    }

    bool IAtSpiTree.DoAction(AtSpiAccessible node)
    {
        if (_actionHost is null || node.Action is not { } action) return false;
        // Runs on the bus receive thread; the host enqueues and the Window drains
        // it on the UI thread, so this only needs to be enqueue-safe (it is).
        switch (action)
        {
            case AtSpiActionKind.Click: _actionHost.InvokeElement(node.ElementId); return true;
            case AtSpiActionKind.Toggle: _actionHost.ToggleElement(node.ElementId); return true;
            case AtSpiActionKind.Select: _actionHost.SelectElement(node.ElementId); return true;
            case AtSpiActionKind.Edit:
                if (AtSpiTable.PlaceOf(node) is not var (table, row, column) || table.Columns is not { } columns
                    || (uint)column >= (uint)columns.Count) return false;
                _actionHost.EditCell(table.ElementId, row, columns.KeyOf(column));
                return true;
            default: return false;
        }
    }

    // ─────────────────────────────────────────────────── IAccessibilityBridge

    public void ApplyChanges(TreeDiff diff, AccessibilityNode root)
    {
        if (!_registered || _signals is null) return;
        DebugApplyChangesCalls++;

        // A tree from nothing: the first, or the first since the bridge went inactive (the
        // window drops its tree then, and builds it afresh when assistive technology is on
        // again). The cache-adds below publish all of it; what was published before and is not
        // in it any more went while nobody was told, and goes now, in the order it was published.
        bool fromNothing = diff.Added.Count > 0 && diff.Added[0].Parent is null && diff.Removed.Count == 0;
        var published = fromNothing ? Published() : null;

        // What the client was told before this apply that the signals below are worked out from, and
        // the objects lose as they take the new tree: the lists served on demand and their children's
        // number, each reordered parent's children, each expanded state that changed.
        var wasServed = _served;
        _servedBefore.Clear();
        if (wasServed is not null)
            foreach (var (listId, items) in wasServed) _servedBefore[listId] = ChildrenOf(items.List);
        _reorderedBefore.Clear();
        foreach (var parent in diff.Reordered) _reorderedBefore.Add(ObjectOf(parent)?.ChildPaths);
        _expandedBefore.Clear();
        foreach (var change in diff.PropertyChanged)
            _expandedBefore.Add(change.PropertyName == AccessibilityProperties.IsExpanded && ObjectOf(change.Node) is { } was
                ? (true, was.Expanded) : default);

        Update(root, _geometryHost?.Scale ?? 1f, diff);

        bool firstBuild = !_hasBuilt;
        _hasBuilt = true;

        // The object the bridge last marked focused may be gone too: the focus is the one the new
        // tree marks.
        if (published is not null)
        {
            foreach (var acc in published)
            {
                if (acc.IsRoot || acc.IsWindow || _objects.ContainsKey(acc.ElementId) || Serves(acc.ElementId)) continue;
                _signals.EmitCacheRemove(acc.Path);
                DebugSignalsEmitted++;
            }
            // The node that holds the focus is the one the tree marks, as the client finds it (Orca, as it
            // starts, looks for the focused object in the active window), taken as it is, with no signal,
            // as UI Automation's bridge takes it: a reader attached, or the status turned on, after the
            // focus last moved. The window tells only a move onto an element that had no node. With no
            // holder, nothing about the focus was told until it moved again: a walk in the list that had
            // it sent no focused state, and a selection move only its selected states (plan 17, round 17).
            var holder = FocusedNode(diff);
            string? was = _focusedPath;
            _holderId = holder?.ElementId ?? default;
            _holderIsRoot = holder is { Parent: null };
            _focusedPath = holder is null ? null : TargetPath();
            _focusUntold = _focusedPath is not null;
            // An object took its focused state from its node; an item served on demand has none, and the
            // one the client was told had the focus before kept it.
            if (was is not null && was != _focusedPath && was != AtSpiConstants.WindowPath) SetFocused(was, false);
        }
        // The objects took their focused state from the tree, which marks the node that holds the
        // focus: the reader's focus is its current item while it has one, as the client was told (or,
        // on a tree from nothing, as the client finds it).
        if (_focusedPath is { } told && told != AtSpiConstants.WindowPath) SetFocused(told, true);
        KeepHolderUnfocused(_focusedPath);

        // What a caching client (libatspi, which Orca runs on) does with these signals, seen live
        // in WSL with a pyatspi client in Atspi.event_main (plan 17, round 3, step 15): a cache-add
        // puts its object at its index in the parent's cached children, in place of whatever is
        // there, and grows the list when the index is past its end; a children-changed:add takes
        // the child out of the list and puts it back at the index it names; a children-changed:remove
        // takes it out; a cache-remove disposes the object, which leaves its parent's list. So the
        // order matters. The cache-adds came first and one children-changed:add per parent after
        // them, and an object added anywhere but at the end took a sibling's place: [A, B, C] with
        // X inserted after A read [A, X, C]; with X and Y, [A, X, Y]. Now the gone objects go
        // first, then each added object is put in its place, and each child of a reordered parent
        // that is out of place (plan 17, round 4: a reorder sent nothing, and the client kept the
        // old order), then the cache-adds fill those places.

        if (firstBuild)
        {
            // The application has its window now: a client may have read that it had none.
            _signals.EmitChildrenChanged(AtSpiConstants.RootPath, AtSpiConstants.WindowPath, 0, isAdd: true);
            DebugSignalsEmitted++;
        }

        // Gone objects only. One the tree still has moved to another parent (a box that gained a
        // name takes its children): the diff removes it from the old parent and adds it under the
        // new, and its cache-add below tells the client where it is. Removing it made libatspi
        // dispose an object it still holds — the client lost it, and saw it go defunct. Its old
        // parent learns of the move from a children-changed:remove.
        // An item node of a list that went past 2,000 items is not gone either: the list serves it on
        // demand now, at the same path, and the object a client holds stays its object.
        foreach (var removed in diff.Removed)
        {
            if (IsLive(removed.Node) || Serves(removed.Node.ElementId)) continue;
            _signals.EmitCacheRemove(PathOfNode(removed.Node));
            DebugSignalsEmitted++;
        }
        LetGoOfCells();

        // Interior nodes (a parent that is itself in the diff) carry no structural signal: a
        // client learns of them from their parent's cache-add and child count. Skipped on the first
        // build: the client has no tree yet, and the cache-adds convey the whole initial tree.
        if (!firstBuild)
        {
            EmitRemovedChildNudges(diff.BoundaryRemoved());
            // A reordered parent's children are all put in place by its own pass, added ones with
            // them; every other parent's added children by theirs. A list that served its items on
            // demand and has item nodes now is put right as a whole below (TellServedLists): the
            // client's list of its children is as long as it had items.
            HashSet<ElementId>? reordered = null;
            foreach (var parent in diff.Reordered) (reordered ??= []).Add(parent.ElementId);
            if (wasServed is not null)
                foreach (var listId in wasServed.Keys) (reordered ??= []).Add(listId);
            EmitAddedChildNudges(diff.BoundaryAdded(), reordered);
            for (int i = 0; i < diff.Reordered.Count; i++) EmitReorderNudges(diff.Reordered[i], _reorderedBefore[i]);
        }

        // Cache-add is genuinely per-node: it populates the AT client's object cache (the first
        // build's diff carries the whole tree) so navigation is instant and libatspi never treats a
        // later-signalled node as transient and marks it defunct. AT-SPI's Cache interface adds one
        // item at a time — unlike UIA, which the client pulls on demand — so every added node is
        // cached. Each lands in the place its children-changed:add made, or one past the end.
        foreach (var added in diff.Added)
        {
            if (ObjectOf(added.Node) is not { } acc) continue;
            _signals.EmitCacheAdd(this, acc);
            DebugSignalsEmitted++;
        }

        if (!firstBuild)
        {
            TellServedLists(wasServed);
            TellRowsOfOtherCells(diff);
            _leavingPath = LeavingPath();
            for (int i = 0; i < diff.PropertyChanged.Count; i++)
            {
                var change = diff.PropertyChanged[i];
                var acc = ObjectOf(change.Node);
                string path = acc?.Path ?? PathOf(change.Node);
                if (change.PropertyName == AccessibilityProperties.ItemCount)
                {
                    // Told from the lists above, with every other list whose items' number changed;
                    // a patch applied as a diff here has the same tree on both sides, and tells it from
                    // the change.
                    if (!_servedTold.Contains(change.Node.ElementId) && acc is { Served: { } items })
                        TellServedCount(acc, items, change.Node.Served.Count, change.Previous?.Served.Count ?? 0, retire: false);
                    continue;
                }
                // An expanded state is told from the object as it was published: whether it was
                // expandable at all is a state of its own.
                if (EmitPropertyChange(change, path, _expandedBefore[i])) DebugSignalsEmitted++;
            }
        }
        _retired.Clear();
        // A window that came to the front before there was a tree, or while nobody was told.
        if (fromNothing && _geometryHost is { IsWindowActive: true }) NotifyWindowActivated();
    }

    /// <summary>
    /// The lists that serve their items on demand before this apply (<paramref name="was"/>) or now,
    /// whose children changed in number: a list served on demand with another number of items, one
    /// that went past 2,000 (its item nodes are gone and the list serves them now, at the same paths)
    /// or came back under it (it has item nodes again), and one that is gone with its items. Each is
    /// told as <see cref="TellServedCount"/> tells it; a list gone, by a cache-remove of each item a
    /// client may hold (the list's own went with the diff's). How many children each had is what the
    /// apply noted before its objects took the new tree (<see cref="_servedBefore"/>).
    /// </summary>
    private void TellServedLists(Dictionary<ElementId, AtSpiServedItems>? was)
    {
        _servedTold.Clear();
        if (was is not null)
            foreach (var (listId, items) in was)
            {
                int before = _servedBefore[listId];
                if (!_objects.TryGetValue(listId, out var now))
                {
                    // The list is gone: so are its items.
                    TellServedCount(null, items, count: 0, before, retire: true);
                    continue;
                }
                if (now.Served == items) continue;   // served now too: below
                // It has item nodes again, whose cache-adds went out above.
                TellServedCount(now, items, now.ChildCount, before, retire: true);
            }
        if (_served is { } served)
            foreach (var (listId, items) in served)
            {
                int count = items.Count;
                int before = _servedBefore.TryGetValue(listId, out int had) ? had : count;
                if (before == count) continue;
                TellServedCount(items.List, items, count, before, retire: false);
                _servedTold.Add(listId);
            }
    }

    // The lists TellServedLists told of in this apply. UI thread.
    private readonly HashSet<ElementId> _servedTold = [];

    /// <summary>How many children an object has as the client was told: a list served on demand's
    /// items as its node carries them. Read before an apply points the object at its new node.</summary>
    private static int ChildrenOf(AtSpiAccessible acc) =>
        acc.Node is { IsVirtualItemContainer: true } node ? node.Served.Count : acc.ChildPaths.Count;

    /// <summary>
    /// A list's children went from <paramref name="before"/> to <paramref name="count"/>, and some or all
    /// of them are items it serves on demand (<paramref name="items"/>), which have no nodes for a diff to
    /// add or remove. What a caching client (libatspi, Orca's) must hear for its list of the list's
    /// children to be right: each item it may hold past the new end disposed (cache-remove); one
    /// children-changed for the first item that went or came, as a diff's run of items removed from or
    /// added to a list's end is told; and the list's object published again (cache-add), which sizes the
    /// client's list of its children to the number now, keeping what it holds below it (plan 17, round 3,
    /// step 15, seen live in WSL). With <paramref name="retire"/>, the list serves its items no more.
    /// </summary>
    /// <param name="list">The list's object now; null when the list is gone.</param>
    private void TellServedCount(AtSpiAccessible? list, AtSpiServedItems items, int count, int before, bool retire)
    {
        var gone = _gone;
        items.TakeGone(retire && list is null ? 0 : count, before, gone);
        if (retire && list is not null)
        {
            // Items below the end have nodes now: their objects are the tree's, at the same paths.
            for (int i = gone.Count - 1; i >= 0; i--)
                if (Live(gone[i]) is not null) gone.RemoveAt(i);
        }
        foreach (var path in gone)
        {
            _signals!.EmitCacheRemove(path);
            DebugSignalsEmitted++;
        }
        gone.Clear();
        if (list is null || count == before) return;
        if (count < before)
            _signals!.EmitChildrenChanged(list.Path, items.PathOf(count), count, isAdd: false);
        else
            _signals!.EmitChildrenChanged(list.Path, items.PathOf(before), before, isAdd: true);
        _signals.EmitCacheAdd(this, list);
        DebugSignalsEmitted += 2;
    }

    private readonly List<string> _gone = [];

    // One children-changed:add per added child, in the order of its parent's children: each puts
    // the child at its index in a caching client's list, before its cache-add (which would put it
    // there in place of a sibling) comes. Except the run of added children that ends the parent's
    // children: one signal, for its first, and the cache-adds of the rest each land one past the
    // end, where the client grows the list. A bulk append stays one signal; a run inserted at the
    // front or in the middle is one signal per child. The gone children have left the client's
    // list already (above), so each index is the child's place among those there before it.
    // A reordered parent's added children are left to EmitReorderNudges, which puts them with the rest.
    private void EmitAddedChildNudges(List<AddedNode> boundary, HashSet<ElementId>? reordered)
    {
        if (boundary.Count == 0) return;
        var added = new HashSet<ElementId>(boundary.Count);
        foreach (var entry in boundary) added.Add(entry.Node.ElementId);
        // Per parent: the index where the run of added children that ends its children starts.
        Dictionary<ElementId, int>? runStarts = null;
        foreach (var entry in boundary)
        {
            if (entry.Parent is not { } parent || reordered?.Contains(parent.ElementId) == true) continue;
            if (ObjectOf(entry.Node) is not { } acc) continue;
            runStarts ??= [];
            if (!runStarts.TryGetValue(parent.ElementId, out int runStart))
            {
                var siblings = parent.Children;
                runStart = siblings.Count;
                while (runStart > 0 && added.Contains(siblings[runStart - 1].ElementId)) runStart--;
                runStarts[parent.ElementId] = runStart;
            }
            if (acc.IndexInParent > runStart) continue;
            _signals!.EmitChildrenChanged(acc.ParentPath, acc.Path, acc.IndexInParent, isAdd: true);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>
    /// A parent whose children changed order (added and gone ones besides, maybe): one
    /// children-changed:add per child that is not where a caching client's list has it, in the
    /// order of the parent's children, each naming its index, so the list ends in the new order. A
    /// reorder sent nothing, and libatspi kept the old order until something else changed the list
    /// (seen live in WSL: all seven reorder shapes read the old order). What the client holds is the
    /// previous snapshot's children less those that left this parent (their cache-remove or
    /// children-changed:remove went first); each signal moves its child to its index, so the
    /// children before it are in place and the rest keep their old order: a child is in place when
    /// it is the first of the old order not yet put. At most one signal per child but the last;
    /// [A, B, C] reversed is two. Added children are put the same way, except the run that ends the
    /// parent's children: one signal for its first, as in <see cref="EmitAddedChildNudges"/>, and
    /// the cache-adds of the rest land past the end.
    /// </summary>
    /// <param name="old">The parent's children as the client was told before this apply; null when
    /// the parent had no object then.</param>
    private void EmitReorderNudges(AccessibilityNode parent, IReadOnlyList<string>? old)
    {
        if (old is null || ObjectOf(parent) is not { } now) return;
        string parentPath = now.Path;
        var kids = now.ChildPaths;

        // The client's list is the old order less the children that left this parent. Those still
        // waiting to be put, as each is put the set loses it: one set, no list.
        var waiting = new HashSet<string>(old.Count);
        foreach (var path in old)
            if (Live(path) is { } child && child.ParentPath == parentPath)
                waiting.Add(path);
        // Where the run of children new to this parent that ends its children starts.
        int runStart = kids.Count;
        while (runStart > 0 && !waiting.Contains(kids[runStart - 1])) runStart--;

        int next = 0;   // the first child of the client's list not yet put
        for (int i = 0; i < kids.Count; i++)
        {
            string path = kids[i];
            if (i >= runStart)
            {
                if (i == runStart) Emit(path, i);
                break;
            }
            while (next < old.Count && !waiting.Contains(old[next])) next++;
            if (next < old.Count && old[next] == path)
            {
                next++;   // already there
                continue;
            }
            waiting.Remove(path);
            Emit(path, i);
        }

        void Emit(string path, int index)
        {
            _signals!.EmitChildrenChanged(parentPath, path, index, isAdd: true);
            DebugSignalsEmitted++;
        }
    }

    // One children-changed:remove per surviving parent. Removed nodes are gone from
    // the tree, so parent/index come from the previous tree the diff carries.
    // Except an object that moved to another parent: it gets no cache-remove, which is what
    // takes a gone object out of its parent's children in libatspi's cache, so its old parent
    // says it lost that one, each time, or the client would list it under both parents.
    private void EmitRemovedChildNudges(List<RemovedNode> boundary)
    {
        if (boundary.Count == 0) return;
        var seenParents = new HashSet<string>();
        foreach (var removed in boundary)
        {
            // Still its list's item, at its place, served on demand now: the list's own signals
            // tell its children changed (TellServedLists).
            if (removed.Parent is null || Serves(removed.Node.ElementId)) continue;
            string parentPath = PathOfNode(removed.Parent);
            bool moved = IsLive(removed.Node);
            if (!moved && !seenParents.Add(parentPath)) continue;
            int index = IndexOf(removed.Parent, removed.Node);
            _signals!.EmitChildrenChanged(parentPath, PathOfNode(removed.Node), index, isAdd: false);
            DebugSignalsEmitted++;
        }
    }

    /// <summary>Focus moved; the object that had it is the one this bridge was last told of.</summary>
    public void NotifyFocusChanged(AccessibilityNode? focused) => MoveFocus(focused, previousPath: null);

    /// <summary>Focus moved, and the window marked it on its tree: <paramref name="previous"/>
    /// had it.</summary>
    public void NotifyFocusChanged(AccessibilityNode? focused, AccessibilityNode? previous)
        => MoveFocus(focused, previous is null ? null : PathOfNode(previous));

    /// <summary>The frame's changes are told: the reader's focus is read again, once, after them. A
    /// key that moved a list's or a menu's selection moved its current item with it, and the items'
    /// state-changed:selected went out first.</summary>
    public void NotifyChangesApplied(AccessibilityNode root)
    {
        if (!_registered || _signals is null) return;
        bool moved = _holderMoved, again = _activated || (_focusUntold && moved);
        string? previousPath = _previousHint;
        _holderMoved = false;
        _activated = false;
        _focusUntold = false;
        _previousHint = null;
        if (!moved && _holderId == default && !_holderIsRoot) return;
        string? newPath = _holderId == default && !_holderIsRoot ? null : TargetPath();
        KeepHolderUnfocused(newPath);

        // The focused state a client reads (GetState, the cache), as of now. A focus move
        // rebuilds no tree, so both objects kept the state of the last apply, and the
        // next apply's diff sent state-changed:focused for both again, late.
        bool previousLost = previousPath is not null && previousPath != newPath && SetFocused(previousPath, false);
        string? was = _focusedPath;
        if (was is not null && was != newPath) SetFocused(was, false);
        if (newPath is not null) SetFocused(newPath, true);

        if (was is not null && was != newPath)
            _signals.EmitStateChanged(was, "focused", active: false);
        // The object the tree had focused, when this bridge was not told of it (a client
        // attached after the focus last moved).
        if (previousLost && previousPath != was)
            _signals.EmitStateChanged(previousPath!, "focused", active: false);
        // The window came to the front: the focus is told again, as on a move, where it is. So is a
        // move the window told as the tree was built from nothing, onto the node the tree marked.
        if (newPath is not null && (newPath != was || again))
            _signals.EmitStateChanged(newPath, "focused", active: true);
        _focusedPath = newPath;
    }

    /// <summary>The window came to the front: state-changed:focused goes out again, on the reader's
    /// focus, once the frame's changes are told.</summary>
    public void NotifyWindowActivated()
    {
        TellActive(true);
        _activated = true;
        _holderMoved = true;
    }

    /// <summary>The window left the front: it is not the active one, and window:deactivate goes out.</summary>
    public void NotifyWindowDeactivated() => TellActive(false);

    /// <summary>The window's title changed: its object's name.</summary>
    public void NotifyWindowTitleChanged()
    {
        if (!_registered || _signals is null || _window is not { } window) return;
        string name = WindowName();
        if (window.Name == name) return;
        window.Name = name;
        _signals.EmitPropertyChange(window.Path, AtSpiConstants.PropAccessibleName, name);
        DebugSignalsEmitted++;
    }

    /// <summary>The window's name: its title, or the application's name for a window with none.</summary>
    private string WindowName() =>
        _geometryHost?.WindowTitle is { Length: > 0 } title ? title : AtSpiAccessible.ApplicationName;

    /// <summary>Tells the window came to the front or left it, its state first and then the event, as GTK
    /// does. Before the first build there is no window to tell of: the build tells it.</summary>
    private void TellActive(bool active)
    {
        if (!_registered || _signals is null || _window is not { } window) return;
        window.Active = active;
        _signals.EmitStateChanged(window.Path, "active", active);
        _signals.EmitWindowEvent(active ? "Activate" : "Deactivate", window.Path, window.Name);
        DebugSignalsEmitted += 2;
    }

    // The window came to the front since the client was last told the focus. UI thread.
    private bool _activated;

    // The path of the object the client was told has the focus, while the changes being sent take the
    // focus off it (the frame's end tells the move); null otherwise. UI thread.
    private string? _leavingPath;

    /// <summary>The path the client was told has the focus when the tree as applied now moves the
    /// reader's focus elsewhere: a list's items relabelled in place by a new listing (an item's id is its
    /// place), whose name change at the cursor's old place a reader read before the move. Null
    /// otherwise.</summary>
    private string? LeavingPath()
    {
        if (_focusedPath is not { } told || (_holderId == default && !_holderIsRoot)) return null;
        return TargetPath() != told ? told : null;
    }

    // The holder changed since the client was last told the focus; and the path of the node the tree
    // marked focused before the first of those moves, which the client may not have been told of. UI thread.
    private bool _holderMoved;
    private string? _previousHint;

    /// <summary>The node a tree built from nothing marks focused, the first in its order; null for
    /// none. The diff adds every node of such a tree.</summary>
    private static AccessibilityNode? FocusedNode(TreeDiff diff)
    {
        var added = diff.Added;
        for (int i = 0; i < added.Count; i++)
            if (added[i].Node.IsFocused) return added[i].Node;
        return null;
    }

    /// <summary>The node that holds the focus, in the applied tree: its object's node.</summary>
    private AccessibilityNode? HolderNode() =>
        _holderIsRoot ? _window?.Node : _objects.TryGetValue(_holderId, out var acc) ? acc.Node : null;

    /// <summary>The path of the reader's focus (<see cref="AccessibilityFocus.TargetOf"/>): the
    /// holder's current item's, or the holder's own; null for none. An item served on demand gets its
    /// object, as a client asking for its path would make it, so its focused state is there to read.</summary>
    private string? TargetPath()
    {
        if (HolderNode() is not { } holder)
            return _holderIsRoot ? AtSpiConstants.WindowPath : _holderId == default ? null : AtSpiAccessible.PathFor(_holderId);
        var follower = _focusTakers.TryGetValue(holder.ElementId, out var listId) && _objects.TryGetValue(listId, out var list)
            ? list.Node : null;
        var target = AccessibilityFocus.TargetOf(holder, follower);
        if (target == holder.ElementId) return PathOfNode(holder);
        ServedItem(_served, target);
        return AtSpiAccessible.PathFor(target);
    }

    /// <summary>The holder's object does not say it is focused while its current item has the
    /// focus: the tree marks the holder's node focused, and each apply's objects take that.</summary>
    private void KeepHolderUnfocused(string? target)
    {
        if (target is null) return;
        var holder = _holderIsRoot ? _window : _objects.TryGetValue(_holderId, out var acc) ? acc : null;
        if (holder is not null && holder.Path != target && holder.Focused) holder.Focused = false;
    }

    private void MoveFocus(AccessibilityNode? focused, string? previousPath)
    {
        if (!_registered || _signals is null) return;

        _holderId = focused?.ElementId ?? default;
        _holderIsRoot = focused is { Parent: null };
        // Told once the frame's changes are (NotifyChangesApplied): one state-changed:focused a move, on
        // the node it ends on, after what the frame changed (a selected state the rebuild marks).
        _previousHint ??= previousPath;
        _holderMoved = true;
    }

    /// <summary>
    /// Properties the window marked on the applied tree in place — a list's selection move: the
    /// item that had the selection and the one that has it; a keystroke, or a caret or selection move,
    /// in text made on request (a rich text editor's, a text area's); a leaf's change of its own name, description, value,
    /// range, toggle or expanded state, whose node the window made again and put in its place; and
    /// a layout refresh made in place: boxes moved, nodes gone out of view or come into it, scroll
    /// views scrolled, with such leaves among them. Their objects take the new state and the new node
    /// (a text's object reads its text through its source, so it has none to take; every object reads
    /// its box and offscreen state from its node) and the bridge sends what a diff would have
    /// (state-changed:selected; text-changed, text-caret-moved and text-selection-changed;
    /// accessible-name, accessible-description, accessible-value, state-changed:checked or expanded;
    /// nothing for a move or a scroll), with no walk of the tree. A list whose items are served on demand
    /// tells a move of its selection on its items (state-changed:selected, <see cref="EmitServedSelection"/>)
    /// and another number of items as its children's (<see cref="TellServedCount"/>). Anything else is
    /// applied as a diff.
    /// </summary>
    public void ApplyPatchedProperties(TreeDiff patch, AccessibilityNode root)
    {
        if (!_registered || _signals is null) return;
        var served = _served;
        bool inPlace = _hasBuilt && patch.Added.Count == 0 && patch.Removed.Count == 0 && patch.Reordered.Count == 0;
        foreach (var change in patch.PropertyChanged)
        {
            inPlace &= ObjectOf(change.Node) is not null
                && change.PropertyName switch
                {
                    AccessibilityProperties.IsSelected => true,
                    AccessibilityProperties.Text or AccessibilityProperties.TextSelection or AccessibilityProperties.TextAttributes
                        => change.Node.TextSource is not null,
                    // Not the application's own object, which is named as the application. A node that offers
                    // text too (a text input named by its placeholder): its name is its own, as any leaf's.
                    AccessibilityProperties.Name or AccessibilityProperties.Description
                        or AccessibilityProperties.RangeValue or AccessibilityProperties.IsToggled
                        or AccessibilityProperties.IsExpanded or AccessibilityProperties.IsRequired
                        or AccessibilityProperties.IsReadOnly
                        or AccessibilityProperties.Error or AccessibilityProperties.Label => change.Node.Parent is not null,
                    // Not the value of a node that offers text, which is its text (a document's, made when asked).
                    AccessibilityProperties.Value => change.Node.Parent is not null && change.Node.TextSource is null,
                    // Read from the node: nothing to set, and nothing a diff sends.
                    AccessibilityProperties.BoundingRect or AccessibilityProperties.ScrollPosition => true,
                    // A list served on demand: its items read their number and selection from its node.
                    AccessibilityProperties.ItemCount or AccessibilityProperties.ItemSelection
                        => served?.ContainsKey(change.Node.ElementId) == true,
                    _ => false,
                };
        }
        if (!inPlace)
        {
            ApplyChanges(patch, root);
            return;
        }
        _leavingPath = LeavingPath();
        bool rowsWent = false;
        foreach (var change in patch.PropertyChanged)
        {
            var acc = ObjectOf(change.Node)!;
            string path = acc.Path;
            var node = change.Node;
            // A leaf's node made again is the change's: the object reads its box from it now.
            acc.Node = node;
            if (change.PropertyName == AccessibilityProperties.ItemCount)
            {
                TellServedCount(acc, acc.Served!, node.Served.Count, change.Previous?.Served.Count ?? 0, retire: false);
                rowsWent = true;
                continue;
            }
            (bool, bool?) expandedBefore = (true, acc.Expanded);
            switch (change.PropertyName)
            {
                case AccessibilityProperties.IsSelected:
                    acc.Selected = AtSpiAccessible.SelectedOf(node);
                    acc.Toggled = AtSpiAccessible.ToggledOf(node);
                    break;
                // Not the window's, which has its title (WindowName).
                case AccessibilityProperties.Name: if (!acc.IsWindow) acc.Name = node.Name ?? ""; break;
                case AccessibilityProperties.Description or AccessibilityProperties.Error:
                    acc.Description = node.ErrorAndDescription ?? "";
                    break;
                // As the snapshot takes them (AtSpiAccessible.From): a password's bullets, never its text.
                case AccessibilityProperties.Value:
                    acc.Value = node.Value;
                    acc.Text = AtSpiAccessible.TextOf(node, acc.Text);
                    break;
                case AccessibilityProperties.RangeValue: acc.Range = node.Range; break;
                case AccessibilityProperties.IsToggled: acc.Toggled = node.IsToggled; break;
                case AccessibilityProperties.IsExpanded: acc.Expanded = node.Expanded; break;
            }
            if (EmitPropertyChange(change, path, expandedBefore)) DebugSignalsEmitted++;
        }
        // Of what is patched in place, only a list's number of items takes cells away.
        if (rowsWent) LetGoOfCells();
    }

    /// <summary>Sets a published object's focused state, or a served item's; true when it changed.</summary>
    private bool SetFocused(string path, bool focused)
    {
        if ((Live(path) ?? (TryParseId(path, out var id) ? ServedItem(_served, id) : null)) is not { } acc
            || acc.Focused == focused) return false;
        acc.Focused = focused;
        return true;
    }

    // ───────────────────────────────────────────────────────────── helpers

    /// <param name="expandedBefore">For an expanded state's change: the object's expanded state as
    /// it was published, when known.</param>
    private bool EmitPropertyChange(PropertyChange change, string path, (bool Known, bool? Value) expandedBefore = default)
    {
        switch (change.PropertyName)
        {
            case AccessibilityProperties.Name:
                if (change.Node.Role == AccessibilityRole.Row && ObjectOf(change.Node) is { } row) TellCellNames(row);
                // Not the focus's while this frame takes the focus off it (LeavingPath), and not the
                // window's, which has its title.
                if (path == _leavingPath || path == AtSpiConstants.WindowPath) return false;
                _signals!.EmitPropertyChange(path, AtSpiConstants.PropAccessibleName, change.Node.Name ?? "");
                return true;
            case AccessibilityProperties.Description:
                _signals!.EmitPropertyChange(path, AtSpiConstants.PropAccessibleDescription, change.Node.ErrorAndDescription ?? "");
                return true;
            case AccessibilityProperties.IsRequired:
                _signals!.EmitStateChanged(path, "required", change.Node.IsRequired);
                return true;
            case AccessibilityProperties.IsReadOnly:
                _signals!.EmitStateChanged(path, "read-only", change.Node.IsReadOnly);
                if (change.Node.Role == AccessibilityRole.TextInput)
                    _signals.EmitStateChanged(path, "editable", !change.Node.IsReadOnly);
                return true;
            case AccessibilityProperties.Error:
                if ((change.Previous?.Error is null) != (change.Node.Error is null))
                    _signals!.EmitStateChanged(path, "invalid-entry", change.Node.Error is not null);
                // What is wrong is in the description, whose own change, when there was one, told both.
                if (change.Previous?.Description == change.Node.Description)
                    _signals!.EmitPropertyChange(path, AtSpiConstants.PropAccessibleDescription, change.Node.ErrorAndDescription ?? "");
                return true;
            case AccessibilityProperties.HeadingLevel:
                _signals!.EmitAttributeChange(path, AtSpiConstants.AttributeLevel, AtSpiAccessible.LevelOf(change.Node) ?? "0");
                return true;
            case AccessibilityProperties.Value:
                // AT-SPI's value is a number, which a range tells (RangeValue), and a field's text tells its
                // own changes (Text). Told as a value here as well, Orca said the field and its text again
                // at the first letter typed.
                // A time field's or a combo box's is its text: whole, so a reader says "09:31" and not the
                // "1" that differs.
                if (AtSpiAccessible.ValueIsText(change.Node))
                {
                    if (change.Previous?.Value is { Length: > 0 } old) _signals!.EmitTextChanged(path, insert: false, 0, old);
                    if (change.Node.Value is { Length: > 0 } set) _signals!.EmitTextChanged(path, insert: true, 0, set);
                    if (AtSpiAccessible.ValueTextOf(change.Node) is { } choice)
                        _signals!.EmitAttributeChange(path, AtSpiConstants.AttributeValueText, choice);
                    return true;
                }
                return false;
            case AccessibilityProperties.RangeValue:
                // The value; a change of the bounds or steps alone is read from the Value interface.
                if (change.Node.Range is not { } range || change.Previous?.Range?.Value == range.Value) return false;
                _signals!.EmitValueChanged(path, range.Value);
                return true;
            case AccessibilityProperties.Role:
                // A client caches the role from the cache-add: a group that became a dialog went on
                // reading "panel" in Orca's cache (seen live in WSL). The window's object keeps its
                // role, whatever its element's.
                if (path == AtSpiConstants.WindowPath) return false;
                _signals!.EmitRoleChange(path, AtSpiAccessible.RoleOf(change.Node));
                return true;
            case AccessibilityProperties.IsPassword:
                // A client caches the role from the cache-add, so a field masked or revealed
                // after it was first seen has to say its role changed.
                _signals!.EmitRoleChange(path, AtSpiAccessible.RoleOf(change.Node));
                return true;
            case AccessibilityProperties.IsToggled:
                _signals!.EmitStateChanged(path, "checked", change.Node.IsToggled == true);
                return true;
            case AccessibilityProperties.IsFocused:
                _signals!.EmitStateChanged(path, "focused", change.Node.IsFocused);
                return true;
            case AccessibilityProperties.IsExpanded:
            {
                // Expandable (there is something to open) is a state of its own beside expanded. A
                // node that stops being expandable, or starts, says so: a caching client (Orca's
                // libatspi) went on reading "collapsed" for one that had nothing to open any more
                // (seen live in WSL), as only expanded was ever sent.
                bool? now = change.Node.Expanded;
                if (expandedBefore.Known && (expandedBefore.Value is null) != (now is null))
                {
                    if (now is not null) _signals!.EmitStateChanged(path, "expandable", true);
                    if ((expandedBefore.Value == true) != (now == true))
                        _signals!.EmitStateChanged(path, "expanded", now == true);
                    if (now is null) _signals!.EmitStateChanged(path, "expandable", false);
                    return true;
                }
                _signals!.EmitStateChanged(path, "expanded", now == true);
                return true;
            }
            case AccessibilityProperties.IsEnabled:
                _signals!.EmitStateChanged(path, "enabled", change.Node.IsEnabled);
                _signals!.EmitStateChanged(path, "sensitive", change.Node.IsEnabled);
                return true;
            case AccessibilityProperties.IsSelected:
                // A menu's entry has no selected state (AtSpiAccessible.SelectableOf): its highlight is
                // told as the focus moving to it.
                if (change.Node.Role == AccessibilityRole.MenuItem) return false;
                _signals!.EmitStateChanged(path, change.Node.Role == AccessibilityRole.RadioButton ? "checked" : "selected",
                    change.Node.IsSelected == true);
                return true;
            case AccessibilityProperties.ItemSelection:
                return EmitServedSelection(change.Previous, change.Node);
            case AccessibilityProperties.Text:
            {
                // From the versions' characters where the text is made on request: a text area's
                // version hands over its string, where making the text made the tables of its lines
                // and paragraphs on every keystroke (the rich text editor's makes its text still).
                var (deleted, inserted) = AtSpiText.Difference(CharactersOf(change.Previous) ?? "", CharactersOf(change.Node) ?? "",
                    SurrogatePairsOf(change.Node));
                if (deleted is { } d) _signals!.EmitTextChanged(path, insert: false, d.Offset, d.Text);
                if (inserted is { } i) _signals!.EmitTextChanged(path, insert: true, i.Offset, i.Text);
                // ":)" made an emoji: the caret is at 2 before and after, so no move of it is told, and a
                // client that counts characters had it at 2 and has it at 1.
                if (SelectionOf(change.Previous) == SelectionOf(change.Node)) EmitCaretMove(change, path);
                return deleted is not null || inserted is not null;
            }
            case AccessibilityProperties.TextSelection:
            {
                var (before, after) = (SelectionOf(change.Previous), SelectionOf(change.Node));
                EmitCaretMove(change, path);
                if (before?.Start != after?.Start || before?.End != after?.End)
                    _signals!.EmitTextSelectionChanged(path);
                return true;
            }
            // After the caret's move, about which Orca asks: a word just finished is told as misspelled then.
            case AccessibilityProperties.TextAttributes:
                _signals!.EmitTextAttributesChanged(path);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// A move of the selection of a list served on demand: state-changed:selected on each item whose
    /// state changed — the one that had the selection, the one that has it — in item order, with its
    /// state now, as a list of item nodes sends for the same move. On the item's path, whether or not a
    /// client has asked for its object (it is made when one does); a client may hold it from now on.
    /// O(1) for a move of one selection. An item that went with the list's end sends nothing, as an
    /// item node removed does not. False when nothing was sent.
    /// </summary>
    private bool EmitServedSelection(AccessibilityNode? previous, AccessibilityNode node)
    {
        if (_served?.GetValueOrDefault(node.ElementId) is not { } items || node.Role == AccessibilityRole.Menu) return false;
        var now = node.Served;
        int sent = 0;
        foreach (var (index, selected) in ServedItems.Changes(previous?.Served ?? default, now))
        {
            if (index >= now.Count) continue;
            _signals!.EmitStateChanged(items.PathOf(index), "selected", selected);
            items.Named(index);
            sent++;
        }
        DebugSignalsEmitted += Math.Max(0, sent - 1);   // the caller counts one
        return sent > 0;
    }

    /// <summary>
    /// A node's caret and selection as its text has them. From the version of a text made on
    /// request (the rich text editor's), which holds the offsets: making the text to read them made
    /// the whole document's text, its lines and its boxes on every caret move (475 KB at 5,000
    /// blocks), for two numbers. Null for a node with no text.
    /// </summary>
    private static (int Caret, int Start, int End)? SelectionOf(AccessibilityNode? node) =>
        node?.TextVersion is { } version ? (version.Caret, version.SelectionStart, version.SelectionEnd)
        : node?.Text is { } text ? (text.Caret, text.SelectionStart, text.SelectionEnd)
        : null;

    /// <summary>Says where the caret is when its character is another than before.</summary>
    private void EmitCaretMove(PropertyChange change, string path)
    {
        if (CaretOf(change.Node) is >= 0 and var now && now != CaretOf(change.Previous))
            _signals!.EmitTextCaretMoved(path, now);
    }

    private static int? CaretOf(AccessibilityNode? node) =>
        SelectionOf(node) is { } selection ? AtSpiText.ToCharacter(SurrogatePairsOf(node), selection.Caret) : null;

    private static int[] SurrogatePairsOf(AccessibilityNode? node) =>
        node?.TextVersion is { } version ? version.SurrogatePairs : node?.Text?.SurrogatePairs ?? [];

    private static string? CharactersOf(AccessibilityNode? node) =>
        node?.TextVersion is { } version ? version.Characters : node?.Text?.Text;

    /// <summary>An AT-SPI announcement from the element's object, or the application's.</summary>
    public void Announce(AccessibilityNode? source, string text, AnnouncementPoliteness politeness)
    {
        if (!_registered || _signals is null) return;
        _signals.EmitAnnouncement(source is null ? AtSpiConstants.RootPath : PathOfNode(source), text,
            politeness == AnnouncementPoliteness.Assertive ? AtSpiConstants.LiveAssertive : AtSpiConstants.LivePolite);
        DebugSignalsEmitted++;
    }

    /// <summary>For tests: publishes the objects of <paramref name="root"/>'s tree, as an apply would.</summary>
    internal void Publish(AccessibilityNode root, float scale = 1f)
    {
        _servedBefore.Clear();
        Update(root, scale, diff: null);
        _retired.Clear();
    }

    /// <summary>
    /// Points every object at its node in <paramref name="root"/>'s tree and takes what changed
    /// (<see cref="AtSpiAccessible.Refresh"/>), makes an object for each node that has none, keeps
    /// each parent's list of children while its children's ids stay the same, and lets go of the
    /// objects of nodes the tree no longer has (<see cref="Retire"/>). A walk of the tree, one lookup
    /// per node, that allocates nothing where nothing changed: each apply made every object again,
    /// with its path and its parent's list of children, about 265 bytes a node. A list whose items are
    /// served on demand keeps its items (<see cref="AtSpiServedItems"/>) while it serves them, so the
    /// item objects a client holds stay.
    /// </summary>
    /// <param name="diff">The nodes it removed are the first looked at for objects to let go; null to
    /// look at every object.</param>
    private void Update(AccessibilityNode root, float scale, TreeDiff? diff)
    {
        int generation = ++_generation;
        _lists.Clear();

        // The window's object: kept while the tree's root is the same element.
        var window = _window;
        bool newRoot = window is null || window.ElementId != root.ElementId;
        if (newRoot)
        {
            window = AtSpiAccessible.From(root, AtSpiConstants.WindowPath, isWindow: true, AtSpiConstants.RootPath,
                indexInParent: 0, scale, childPaths: []);
            window.Name = WindowName();
            window.Active = _geometryHost?.IsWindowActive ?? false;
        }
        else
            window!.Refresh(root, AtSpiConstants.RootPath, indexInParent: 0, scale);
        int found = Visit(window!, root, scale, generation);
        if (newRoot)
        {
            var old = _window;
            _window = window;
            if (old is null) _application.ChildPaths = [AtSpiConstants.WindowPath];
            else old.Node = null;
        }

        // The objects the walk did not reach: their nodes are gone. Those of the nodes the diff
        // removed first, then, if any are left (a tree from nothing removes nothing), every object.
        if (found != _objects.Count && diff is not null)
            foreach (var removed in diff.Removed)
                Retire(removed.Node.ElementId, generation);
        if (found != _objects.Count)
            foreach (var (id, acc) in _objects)
                if (acc.Generation != generation) Retire(id, generation);

        // The lists that serve their items on demand, in the tree's order, each keeping its items while
        // it serves them. The same lists in the same order keep their table.
        var was = _served;
        bool same = (was?.Count ?? 0) == _lists.Count;
        if (same && was is not null)
        {
            int i = 0;
            foreach (var (listId, items) in was)
            {
                var acc = _lists[i++];
                if (acc.ElementId != listId || !ReferenceEquals(acc.Served, items)) { same = false; break; }
            }
        }
        if (!same)
        {
            Dictionary<ElementId, AtSpiServedItems>? served = null;
            foreach (var acc in _lists)
            {
                var id = acc.ElementId;
                var items = was?.GetValueOrDefault(id) ?? new AtSpiServedItems(id, AccessibleOwnerSlots.SlotOf(id));
                items.List = acc;
                acc.Served = items;
                (served ??= new(_lists.Count))[id] = items;
            }
            _served = served;
        }
        _lists.Clear();
    }

    /// <summary>
    /// Points the objects of <paramref name="node"/>'s children, and of theirs, at their nodes, making
    /// one for each that has none, and replaces <paramref name="acc"/>'s list of children if they are
    /// other elements now. Each object is in place before its parent lists it. Returns how many objects
    /// it reached. Index loops: a foreach over Children would box an enumerator per node.
    /// </summary>
    private int Visit(AtSpiAccessible acc, AccessibilityNode node, float scale, int generation)
    {
        int found = 0;
        var children = node.Children;
        var kept = acc.ChildPaths;
        bool same = kept.Count == children.Count;
        string path = acc.Path;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var id = child.ElementId;
            bool list = child.IsVirtualItemContainer;
            if (_objects.TryGetValue(id, out var obj))
            {
                // How many children the client was told it has, before it takes its new node.
                if (list) _servedBefore.TryAdd(id, ChildrenOf(obj));
                else if (obj.Served is not null) obj.Served = null;
                obj.Refresh(child, path, i, scale);
            }
            else
            {
                obj = AtSpiAccessible.From(child, AtSpiAccessible.PathFor(id), isWindow: false, path, i, scale, childPaths: []);
                _objects[id] = obj;
            }
            obj.Generation = generation;
            if (list) _lists.Add(obj);
            // A list whose current item stands for the focus of an element above it: one bit for the rest.
            if (child.FocusHolder is var holder && holder != default) _focusTakers[holder] = id;
            found += 1 + Visit(obj, child, scale, generation);
            if (same && !ReferenceEquals(kept[i], obj.Path)) same = false;
        }
        if (!same)
        {
            var paths = new string[children.Count];
            for (int i = 0; i < paths.Length; i++)
                paths[i] = _objects.TryGetValue(children[i].ElementId, out var obj) ? obj.Path : AtSpiAccessible.PathFor(children[i].ElementId);
            acc.ChildPaths = paths;
        }
        return found;
    }

    /// <summary>
    /// Lets go of the object of a node the tree no longer has: it stops answering (a client that asks
    /// for its path is told there is no such object), and it lets go of its node, which reaches the
    /// node's whole tree. Kept until the apply ends, for the signals that name it.
    /// </summary>
    private void Retire(ElementId id, int generation)
    {
        if (!_objects.TryGetValue(id, out var acc) || acc.Generation == generation) return;
        _objects.TryRemove(id, out _);
        _retired[id] = acc;
        acc.Node = null;
    }

    /// <summary>Every published object, in the tree's order, as the client was told of them.</summary>
    private List<AtSpiAccessible> Published()
    {
        var order = new List<AtSpiAccessible>();
        // Once each: on the bus thread an apply may be moving objects meanwhile.
        var seen = new HashSet<AtSpiAccessible>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<AtSpiAccessible>();
        stack.Push(_application);
        while (stack.TryPop(out var acc))
        {
            if (!seen.Add(acc)) continue;
            order.Add(acc);
            var kids = acc.ChildPaths;
            for (int i = kids.Count - 1; i >= 0; i--)
                if (Live(kids[i]) is { } child) stack.Push(child);
        }
        return order;
    }

    /// <summary>The published object at <paramref name="path"/>, not an item served on demand.</summary>
    private AtSpiAccessible? Live(string path)
    {
        if (path == AtSpiConstants.WindowPath) return _window;
        return TryParseId(path, out var id) && _objects.TryGetValue(id, out var acc) && acc.Path.Length == path.Length
            ? acc : null;
    }

    /// <summary>The published object of <paramref name="node"/>: the window's for a node with no
    /// parent.</summary>
    private AtSpiAccessible? ObjectOf(AccessibilityNode node) =>
        node.Parent is null ? _window : _objects.TryGetValue(node.ElementId, out var acc) ? acc : null;

    /// <summary>Whether <paramref name="node"/>'s path is published: always the window's.</summary>
    private bool IsLive(AccessibilityNode node) => node.Parent is null || _objects.ContainsKey(node.ElementId);

    /// <summary>A node's path: its object's, published or let go in this apply, or made.</summary>
    private string PathOfNode(AccessibilityNode node)
    {
        if (node.Parent is null) return AtSpiConstants.WindowPath;
        var id = node.ElementId;
        return _objects.TryGetValue(id, out var acc) || _retired.TryGetValue(id, out acc) ? acc.Path : AtSpiAccessible.PathFor(id);
    }

    private static string PathOf(AccessibilityNode node) =>
        node.Parent is null ? AtSpiConstants.WindowPath : AtSpiAccessible.PathFor(node.ElementId);

    private static int IndexOf(AccessibilityNode parent, AccessibilityNode child)
    {
        for (int i = 0; i < parent.Children.Count; i++)
            if (parent.Children[i].ElementId == child.ElementId)
                return i;
        return -1;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _bus?.Dispose();
    }
}
