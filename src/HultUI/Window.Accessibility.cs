using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;

namespace HultUI;

// What assistive technology is told of the window (docs/ACCESSIBILITY-PLAN.md): the bridge, the applied tree
// and what waits to be told of it, the reader's focus, and the observer that hears of each element's changes.
// How a frame brings the applied tree up to date without building it again is in Window.AccessibilityPatch.cs.
public sealed partial class Window
{
    // ──── Accessibility state ────
    private IAccessibilityBridge _accessibilityBridge = NullAccessibilityBridge.Instance;
    // The most items a list has as item nodes in this window's trees, past which they are served on
    // demand: the bridge's number (IEagerItemsLimit; UIA 200, AT-SPI 2,000), read as it is put in.
    private int _a11yMaxEager = AccessibilityTreeBuilder.MaxEagerVirtualItems;
    private AccessibilityNode? _previousA11yTree;
    // The element whose node _previousA11yTree marks focused: the focused one when the tree
    // was built, then each focus move's (see MoveA11yFocus). Null for none. The element, not its
    // id, so the next move finds its node down its ancestors (FindA11yNode).
    private Element? _a11yFocusElement;
    // The element the focus moved onto while it had no node in the applied tree — mounted in the
    // same handler, as Ctrl+F mounts a find bar and focuses its field. The bridge was told the
    // focus went nowhere; it is told where once the next rebuild has the node.
    private ElementId? _a11yPendingFocusId;
    private bool _a11yWasActive;

    /// <summary>Whether the last frame found the bridge active and built (or kept) a tree for it.
    /// UI thread.</summary>
    internal bool AccessibilityTreeBuilt => _a11yWasActive;

    /// <summary>How many accessibility trees this window's frames have built for a listening
    /// bridge (a patch — a selection or caret move, a leaf's own property — builds none). UI thread.</summary>
    internal int AccessibilityTreesBuilt { get; private set; }

    /// <summary>How many times a frame built an open overlay's part of the tree on its own, for a
    /// change in it, in place of a tree (<see cref="TryRebuildOverlays"/>). UI thread.</summary>
    internal int AccessibilityOverlayPartsBuilt { get; private set; }

    /// <summary>How many refreshes — coalesced layout refreshes, and frames whose elements' children
    /// changed — brought the applied tree up to date in place, building none
    /// (<see cref="TryRefreshA11yInPlace"/>). UI thread.</summary>
    internal int AccessibilityLayoutRefreshesInPlace { get; private set; }

    /// <summary>How many of those found nodes added, gone or in another order, and built only the
    /// new ones. UI thread.</summary>
    internal int AccessibilityStructureRefreshesInPlace { get; private set; }

    /// <summary>For tests: every refresh builds the tree, none is made in place, as before plan 17's
    /// round 5: what a build tells, to hold a refresh made in place to. UI thread.</summary>
    internal bool AccessibilityBuildsEveryRefresh { get; set; }

    /// <summary>Why the last layout refresh that could not be made in place built a tree (what a
    /// build makes otherwise there), or null. For tests. UI thread.</summary>
    internal string? AccessibilityLayoutRefreshMismatch { get; private set; }

    /// <summary>How many layout refreshes built a tree without a walk, after others in a row could
    /// not be made in place (<see cref="_a11yRefreshSkips"/>). For tests. UI thread.</summary>
    internal int AccessibilityLayoutRefreshesSkipped { get; private set; }

    /// <summary>How many nodes of the applied tree the focus's lookups looked at (<see cref="FindA11yNode"/>):
    /// the children compared on the way down an element's ancestors, and each node a walk of the whole
    /// tree went past where that found none. For a focus move's two nodes, a focus that waited for its
    /// node, and an announcement's. For tests. UI thread.</summary>
    internal long AccessibilityFocusNodesVisited { get; private set; }
    // The children FindNodeDown compared, for the count above.
    private int _a11yNodesScanned;
    // Set when an element reports an a11y-visible property change that cannot be patched in
    // (a role, an enabled state, a radio's selection, anything of an element with children, …).
    // Such changes aren't structural, so they force the next frame to rebuild+diff the tree —
    // that regenerates the node snapshots (Name, bounds, …) and emits precise property-changed
    // events. A leaf's own properties are patched instead (_a11yLeafChanged).
    private bool _a11yPropertyDirty;
    // Lists whose selection moved since the last frame, while a client listened. A move changes
    // the selected state of two item nodes, which the frame marks on the applied tree in place
    // and tells the bridge, as a focus move does (TryPatchA11y), unless the frame
    // rebuilds the tree anyway; it no longer forces a rebuild of the whole tree on its own.
    private readonly List<Element> _a11ySelectionMoved = [];
    // Elements whose text is made on request (a rich text editor's, a text area's) and whose text,
    // caret or selection changed since the last frame, while a client listened. The frame takes each
    // one's version of its text, puts it on the applied tree's node in place and tells the change
    // from it, as it tells a list's selection move (TryPatchA11y), unless the frame rebuilds the
    // tree anyway.
    private readonly List<Element> _a11yTextChanged = [];
    // Leaves (elements with no children) that told a change of a property their node takes on its
    // own — a name, a description, an expanded state, a value, a toggle — since the last frame, while
    // a client listened. The frame makes each one's node again, compares it with the applied one and
    // puts it in the applied tree in its place (TryPatchA11y), unless the frame rebuilds the tree
    // anyway; whatever cannot be told that way rebuilds it, as every such change did: a keystroke in a
    // text input beside 200 rows built and diffed 603 nodes for one value.
    private readonly List<Element> _a11yLeafChanged = [];
    // An element with children told a change of its own name or description since the last frame,
    // while a client listened (Vesper's pane, named after its folder). The frame walks the elements
    // against the applied tree in place (TryRefreshA11yInPlace), as for a change of their children: the
    // walk makes the node again with its children carried over, and tells the change. Every such
    // change built the whole tree. A box's click handlers coming or going, a button to a reader or no
    // longer one (AccessibilityProperties.ClickHandlers), is walked the same way.
    private bool _a11yWalkDue;

    // One of a set in the main tree changed its selected state: a menu's entry under the pointer. The
    // frame marks it on the applied tree and tells it (TryPatchA11y), unless the frame rebuilds the
    // tree anyway; a rebuild for it built the whole tree each time the pointer reached another entry.
    private readonly List<Element> _a11yOwnSelection = [];
    // Lists whose rows a reader reads as they are (RowsAreComposite) whose cursor moved, or their
    // selection where the selection is the cursor: the reader's focus is on the cursor's row while the
    // list holds the keyboard focus (AccessibilityNode.CurrentRow). The frame marks the row on the list's
    // node in place once its changes are in the tree (PatchA11yCurrentRows); no tree is built for it.
    private readonly List<Element> _a11yCurrentRows = [];
    // Lists whose items stand for their rows that a focus move went into a row of, or out of one
    // (MoveA11yFocus): the row that holds the focus is read through its elements under its item's node,
    // and the others are their items. The frame patches the rows the move opened and closed in the applied
    // tree (TryPatchA11yOpenRows), unless it walks or builds the tree anyway; every such move built the whole
    // tree. With the rows' nodes the patch adds and removes, as a diff lists them, and each item's new children.
    private readonly List<Element> _a11yRowLists = [];
    private readonly List<AddedNode> _a11yRowsAdded = [];
    private readonly List<RemovedNode> _a11yRowsRemoved = [];
    private readonly List<(AccessibilityNode Item, AccessibilityNode[] Children)> _a11yRowsMade = [];
    // Elements whose range moved since the range refresh last told them (A11yRangeCoalesceMs): when
    // it comes due, or a leaf's patch comes first, they are patched the same way. A playing video's
    // scrubber built the whole tree two or three times a second.
    private readonly List<Element> _a11yRangeChanged = [];
    // More leaves than this in a frame (a bulk edit of labels) rebuild the tree: finding each node
    // costs a walk down its ancestors, a rebuild one walk of everything.
    private const int MaxPatchedLeaves = 32;
    // Kept for the patch: the nodes of the moved lists and texts and the changed leaves in the applied
    // tree, sorted into tree order, each with its element, its kind and its place in the tree (the
    // child indices from the root, in _a11yPaths); the changes found; each text's new version, each
    // leaf's new node and each list's items served on demand (their number and selection), put in place
    // once every change of the frame is found; the element's ancestors, bottom up, while its node is
    // looked for (FindNodeDown).
    private readonly List<A11yPatchTarget> _a11yPatchTargets = [];
    private readonly List<int> _a11yPaths = [];
    private readonly List<PropertyChange> _a11ySelectionChanges = [];
    private readonly List<(AccessibilityNode Node, AccessibleTextVersion Version)> _a11yTextVersions = [];
    private readonly List<(A11yPatchTarget Target, AccessibilityNode Node)> _a11yRemade = [];
    private readonly List<(AccessibilityNode Node, int Count, int[] Selected)> _a11yServed = [];
    // The containers whose current item (AccessibilityNode.CurrentItem) a patch moves, with the one now;
    // and whether any frame's patch or walk moved one in place, which the bridge is told at the phase's
    // end (NotifyChangesApplied): no diff carries it.
    private readonly List<(AccessibilityNode Node, int Current)> _a11yCurrents = [];
    private bool _a11yCurrentMoved;
    // The bridge was told the node that holds the reader's focus since the last accessibility phase
    // (TellA11yFocus): the next phase runs, and ends with NotifyChangesApplied, where it is told.
    private bool _a11yFocusTold;
    // When the window came to the front while no client had asked for its tree (A11yClockMs), or -1
    // (TellActivationBeforeFirstAsk).
    private long _a11yActivatedMs = -1;
    /// <summary>How long after an activation a client's first ask still has it told: a reader that was
    /// listening asks within a fraction of this, and one that starts later reads where the focus is itself.</summary>
    internal const int A11yFirstAskMaxMs = 3000;
    // When a client first asked for the window's root and last did (A11yClockMs), or -1: Windows only
    // (A11yRootAsked). And whether the window, activated since with nothing focused, is still to be told
    // (TellA11yActivation).
    private long _a11yFirstAskMs = -1, _a11yLastAskMs = -1;
    private bool _a11yActivationHeld;
    /// <summary>How long after a client's last ask, in the run of asks it first meets a window with, the window
    /// itself is told as the focus; and the longest it waits from the first. A run was 40 to 160 ms long.</summary>
    internal const int A11yAskQuietMs = 200, A11yAskHoldMaxMs = 1000;
    // The menu the bridge was told holds the reader's focus (UpdateA11yMenuFocus): an open context menu
    // or menu bar's menu, which takes the keys while the focus stays on the element that had it. Null
    // while the focused element holds it, as everywhere else.
    private Element? _a11yMenuFocus;
    // A pointer press that moved the focus holds what the bridge is told of the reader's focus until
    // the press ends (EndA11yPressHold): the button, or -1; whether a tell waits, with what it tells (the
    // latest node, and the node the bridge last heard of, from the first held tell); and when the hold
    // gives the move up to a release that never came (A11yPressHoldMaxMs).
    private int _a11yPressHold = -1;
    private bool _a11yHeldTell;
    private AccessibilityNode? _a11yHeldFocused, _a11yHeldPrevious;
    private long _a11yPressHoldUntilMs;
    /// <summary>How long a press holds the reader's focus move at most (<see cref="BeginA11yPressHold"/>):
    /// a click is 80–150 ms, a slow one 300; past this a release that never arrives (a native drag that
    /// took it, a window that lost it) has the move told without it.</summary>
    internal const int A11yPressHoldMaxMs = 1000;
    private readonly List<Element> _a11yChain = [];
    // Kept for the layout refresh made in place (TryRefreshA11yInPlace): what it finds to change, and
    // the open overlays whose parts follow the root's children in the tree.
    private readonly AccessibilityTreeBuilder.LayoutRefresh _a11yRefresh = new();
    private readonly List<(Element Content, float X, float Y)> _a11yOverlayParts = [];
    // An overlay a reader sees opened (OverlayEntry.A11yOpened) or closed since the last frame: its part
    // of the tree is added under the root node or taken out (TryRebuildOverlays), unless the frame walks
    // or builds the tree anyway. Each opening and each closing built the whole window's tree: 101.7 KB
    // for a context menu's 14 nodes over Junction's History, 106.5 KB for the palette's 55.
    private bool _a11yOverlaysCameOrWent;
    // The contents of the overlays a reader saw that closed since the last frame, whose parts the applied
    // tree may still have; and what the frame's patches would have told, kept for the parts' diff when
    // an overlay came or went, so a reader hears it all in a build's order (TryPatchA11y).
    private readonly List<Element> _a11yOverlaysClosed = [];
    private readonly List<PropertyChange> _a11yPatchedFirst = [];
    // The diff a patch or a layout refresh made in place hands a bridge that is done with it when the
    // call returns (A11yPatchDiff), emptied after each call. Null until the first.
    private TreeDiff? _a11yLentDiff;
    // Layout refreshes in a row that a build made other nodes for, and how many of the next ones go
    // straight to a build. A list its owner filters as one types, a grid of composite rows that
    // scrolls, makes other nodes on every refresh, and a walk that finds that at its end costs
    // nearly a build of its own (a whole walk is 88 % of a build and a diff over 3,203 nodes). After
    // 1, 2, 3, 4 or more such refreshes in a row the next 1, 3, 7 or 15 build at once; one made in
    // place starts the count again.
    private int _a11yRefreshFailures, _a11yRefreshSkips;

    private enum A11yPatchKind : byte { List, Text, Leaf, Selected }

    /// <summary>What a frame patches on the applied tree: a list whose selection moved, a text whose
    /// caret did, a leaf whose own properties changed, or a menu's entry whose selected state did;
    /// with its node and its place in the tree,
    /// <see cref="PathLength"/> child indices from the root in <see cref="_a11yPaths"/>.</summary>
    private readonly record struct A11yPatchTarget(AccessibilityNode Node, Element Element, A11yPatchKind Kind,
        int PathStart, int PathLength);
    /// <summary>Announcements made since the last frame, handed to the bridge once the tree
    /// holding their elements is applied (<see cref="Element.Announce"/>).</summary>
    private readonly List<(Element Source, string Text, AnnouncementPoliteness Politeness)> _announcements = [];
    // Layout-only changes (resize, scroll) refresh the a11y tree's bounds, but
    // rebuilding the whole snapshot every frame of a drag floods assistive tech
    // and is O(total items) for a virtualized list. These changes are coalesced:
    // rebuild on the leading edge, then at most every A11yCoalesceMs, then once on
    // the trailing edge — the batching browsers apply to a11y location updates. A
    // change of the window's size has no leading edge: the refresh waits until the
    // size has rested (_lastA11ySizeMs).
    // Timed on the platform's clock, so a headless session's virtual time drives it.
    private bool _a11yLayoutRefreshPending;
    // The same for the open overlays alone (a layout of their own, a move, a scroll inside): only
    // the parts of the stale ones (OverlayEntry.A11yStale) are built again when it comes due.
    private bool _a11yOverlayRefreshPending;
    private long _lastA11yRebuildMs;
    // When the overlays' parts were last built (a whole tree builds them too). Their refresh keeps
    // its own clock: on the window's, a stream of changes in an open overlay (a part built every
    // frame) put off the window's own refresh for as long as it lasted.
    private long _lastA11yOverlayRebuildMs;
    private const long A11yCoalesceMs = 100;
    // When the window's size last changed (OnWindowResized), on the same clock. While the size keeps
    // changing — a live resize, a frame every step of the drag — both refreshes wait until it has
    // rested A11yCoalesceMs, and then tell the bounds once: a refresh every 100 ms of the drag raised
    // a BoundingRectangle change for every element that moved, each answered by 13 provider calls and
    // 13 QueryInterface calls on the UI thread (Vesper: 1,596 raises, 20,930 calls a resize of ten
    // steps). A reader is told the bounds the size came to rest at, not those it passed through.
    private long _lastA11ySizeMs = long.MinValue / 2;
    // A walk made while the size moved left the moves of the nodes it kept to the layout refresh made at
    // rest (LayoutRefresh.HoldMoves): the refresh that walk would have stood for is still due.
    private bool _a11yMovesHeld;

    /// <summary>Whether the coalesced layout refresh, last made at <paramref name="lastMs"/>, may come
    /// at <paramref name="nowMs"/>: 100 ms after the last one, and 100 ms after the size last
    /// changed.</summary>
    private bool A11yLayoutRested(long nowMs, long lastMs) =>
        nowMs - lastMs >= A11yCoalesceMs && nowMs - _lastA11ySizeMs >= A11yCoalesceMs;

    /// <summary>When, on the platform's clock in ms, a layout refresh last made at
    /// <paramref name="lastMs"/> comes due (<see cref="A11yLayoutRested"/>).</summary>
    private long A11yLayoutDueMs(long lastMs) => Math.Max(lastMs, _lastA11ySizeMs) + A11yCoalesceMs;
    // A value in a range (a slider's, a progress bar's) can move on every frame: a drag, a
    // download, a playing video's scrubber, a key held down. Each refresh rebuilds the whole tree,
    // so such changes are told on the leading edge, then at most every A11yRangeCoalesceMs, then
    // once on the trailing edge with the value the range came to rest at. 250 ms is how often
    // Chromium moves a playing video's scrubber (HTMLMediaElement's timeupdate,
    // kMaxTimeupdateEventFrequency), whose aria-valuetext it leaves alone while playing.
    private bool _a11yRangeRefreshPending;
    private long _lastA11yRangeMs = long.MinValue / 2;
    private const long A11yRangeCoalesceMs = 250;

    private long A11yClockMs
    {
        get
        {
            var clock = Application.Platform.TimeProvider;
            return clock.GetTimestamp() * 1000 / clock.TimestampFrequency;
        }
    }
    private readonly AccessibilityObserverAdapter _a11yObserver;
    private UiaHostBridge? _uiaHost;
    private AccessibilityActionRouter? _actionRouter;

    /// <summary>
    /// The window came to the front: the next frame tells where the focus is. With nothing focused that is the
    /// window itself, and a new window's waits until the client that first met it has stopped asking for it:
    /// NVDA and Narrator ask as the window is shown, and a focus event raised on the window in the 10 to 40 ms
    /// after that reached neither, at every launch, where one raised 100 ms after the ask did
    /// (docs/plans/24-reader-vm.md, "A window with nothing focused"). An element's is not held: both say it.
    /// </summary>
    private void TellA11yActivation()
    {
        if (_a11yFirstAskMs >= 0 && A11yClockMs < A11yAskSettledMs && NoA11yFocus)
        {
            _a11yActivationHeld = true;
            return;
        }
        _accessibilityBridge.NotifyWindowActivated();
        _a11yFocusTold = true;
    }

    /// <summary>When the client that first met the window has stopped asking for its root.</summary>
    private long A11yAskSettledMs => Math.Min(_a11yLastAskMs + A11yAskQuietMs, _a11yFirstAskMs + A11yAskHoldMaxMs);

    /// <summary>No element has the focus, or one the tree has no node for, which no reader sees.</summary>
    private bool NoA11yFocus => _focusManager.FocusedElement is not { } focused
        || (_previousA11yTree is { } tree && FindA11yNode(tree, focused) is null);

    /// <summary>
    /// A client asked for the window's root (Windows; the other bridges tell the focus with the first tree).
    /// The first time (<paramref name="first"/>) it is told that the window came to the front just before, if
    /// it did: a reader hears of a window from the system as it comes to the front, and asks for it then, so
    /// a new window's activation may have found no client. Nothing when the window has left the front since.
    /// </summary>
    internal void A11yRootAsked(bool first)
    {
        _a11yLastAskMs = A11yClockMs;
        if (!first) return;
        _a11yFirstAskMs = _a11yLastAskMs;
        long at = _a11yActivatedMs;
        _a11yActivatedMs = -1;
        if (at >= 0 && _a11yLastAskMs - at <= A11yFirstAskMaxMs && _accessibilityBridge.IsActive) TellA11yActivation();
    }

    internal void SetUiaHostBridge(UiaHostBridge host) => _uiaHost = host;

    /// <summary>
    /// Registers the platform-neutral action router whose queued invoke/toggle/
    /// select/set-value actions are drained on the UI thread each frame. Set by
    /// the accessibility factory on every platform that has an active bridge.
    /// </summary>
    internal void SetActionRouter(AccessibilityActionRouter router) => _actionRouter = router;

    /// <summary>
    /// Builds a fresh accessibility-tree snapshot of the current content, or
    /// null when no root is set. This is the same tree assistive technologies
    /// see; the headless query API reads it on demand, independent of the
    /// per-frame build that only runs while a bridge is active.
    /// </summary>
    internal AccessibilityNode? BuildAccessibilityTree()
        => _root is null ? null : BuildAccessibilityTreeWithOverlays(_root);

    /// <summary>
    /// The window's content, plus whatever is open over it.
    ///
    /// <para>Overlays live outside the root element tree, so a snapshot of the root alone
    /// leaves out every context menu, dropdown list and dialog — the parts of a window a
    /// screen reader most needs when one is open, because they are also the parts that
    /// have just taken the keyboard. Tooltips stay out: they are not hit-testable, they
    /// belong to the element they describe, and announcing one as a sibling of the window
    /// would read it twice.</para>
    /// </summary>
    private AccessibilityNode BuildAccessibilityTreeWithOverlays(Element root)
    {
        var tree = AccessibilityTreeBuilder.Build(root, _focusManager, 0f, 0f, default, _a11yMaxEager);
        for (int i = 0; i < _overlays.Count; i++)
        {
            var overlay = _overlays[i];
            if (!overlay.IsHitTestable) continue;
            // Under the root's node, whose scroll (a root that is a scroll view) it does not take.
            tree.AddChild(AccessibilityTreeBuilder.Build(overlay.Content, _focusManager, overlay.X, overlay.Y, tree.ScrollOffset,
                _a11yMaxEager));
        }
        return tree;
    }

    /// <summary>
    /// Replaces the platform accessibility bridge. Used by headless sessions to
    /// install a capturing bridge that exercises the per-frame build/diff path.
    /// The trees are built by the bridge's number of items past which a list's are
    /// served on demand (<see cref="AccessibilityTreeBuilder.MaxEagerVirtualItemsOf"/>).
    /// </summary>
    internal void SetAccessibilityBridge(IAccessibilityBridge bridge)
    {
        _accessibilityBridge = bridge;
        _a11yMaxEager = AccessibilityTreeBuilder.MaxEagerVirtualItemsOf(bridge);
    }

    /// <summary>Drops the applied tree: the next frame in which a client listens builds it anew and tells all of it. For
    /// a bridge that let go of everything it was told while its client may be there still, too: a control taken out of a
    /// game's scene and put back in one frame.</summary>
    internal void ForgetAccessibilityTree()
    {
        _previousA11yTree = null;
        _a11yWasActive = false;
        _a11yFocusElement = null;   // and the element, which may leave the tree while no one listens
        _a11yPendingFocusId = null;
        _a11yLayoutRefreshPending = false;
        _a11yOverlayRefreshPending = false;
        _a11yRangeRefreshPending = false;
        _a11yRangeChanged.Clear();
        _a11yMenuFocus = null;
        _a11yPressHold = -1;
        _a11yHeldTell = false;
        _a11yHeldFocused = _a11yHeldPrevious = null;
    }

    /// <summary>For tests: the most items a list has as item nodes in this window's trees, past which
    /// they are served on demand (the bridge's number).</summary>
    internal int AccessibilityMaxEagerItems => _a11yMaxEager;

    /// <summary>
    /// Walks the element tree looking for an element with the given
    /// <see cref="ElementId"/>. Used by the accessibility host bridge to
    /// route UIA actions back to the originating element. Returns null if
    /// the element has been removed.
    /// </summary>
    /// <summary>
    /// The element with this id, anywhere in the window — including inside an open
    /// overlay. Accessibility actions arrive as an id and nothing else, and what assistive
    /// tech acts on is usually whatever just opened over the window: a menu item, a field
    /// in a dialog. Searching the root alone made every one of those a silent no-op.
    /// </summary>
    internal Element? FindElement(ElementId id)
    {
        if (_root is not null && FindInTree(_root, id) is { } found) return found;
        for (int i = 0; i < _overlays.Count; i++)
            if (FindInTree(_overlays[i].Content, id) is { } inOverlay) return inOverlay;
        return null;
    }

    private static Element? FindInTree(Element e, ElementId id)
    {
        if (e.Id == id) return e;
        var children = e.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
        {
            var found = FindInTree(children[i], id);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>
    /// A focus move rebuilds no accessibility tree, so the applied one still marks the element
    /// that had the focus when it was built. Marks the move on it in place instead: the node
    /// that had the focus and the one that has it now, each found down its element's ancestors,
    /// and by one walk of the whole tree where that finds none (<see cref="FindA11yNode"/>). A
    /// reader asking either is then answered as of now, and the next rebuild's diff, which
    /// compares against this tree, does not report the move again, late. Returns both nodes; null
    /// where the element has none, or the tree marked no node. An element with no node yet is
    /// remembered (<see cref="NotifyPendingA11yFocus"/>).
    /// </summary>
    private (AccessibilityNode? Previous, AccessibilityNode? Focused) MoveA11yFocus(Element? element)
    {
        var tree = _previousA11yTree;
        var had = _a11yFocusElement;
        _a11yFocusElement = element;
        _a11yPendingFocusId = null;
        if (tree is null)
        {
            _a11yPendingFocusId = element?.Id;
            return (null, null);
        }

        // A walk of the whole tree was all there was: with the focused controls after a long list in
        // the tree's order (Meridian's request pane after its map of 2,000 endpoints) it went past
        // 6,072 of 6,073 nodes, where the way down looks at 55.
        var previous = FindA11yNodeDown(tree, had);
        var focused = FindA11yNodeDown(tree, element);
        // Not for an element of an overlay opened since, which no part of the tree has yet: a palette's
        // field taking the focus as the palette opens walked every node of the window for nothing.
        bool findHad = previous is null && had is not null && !InOverlayOpenedSince(had);
        bool findFocused = focused is null && element is not null && !InOverlayOpenedSince(element);
        if (findHad || findFocused)
            FindNodes(tree, findHad ? had!.Id : null, findFocused ? element!.Id : null, ref previous, ref focused);
        // A row of a list whose items stand for its rows is read through its elements while it holds
        // the focus (AccessibilityTreeBuilder.OpenRow), so a move into one needs the element's node
        // under its item's, and a move out of one the item's without the row's: the frame patches the
        // rows of the lists it notes here (TryPatchA11yOpenRows), and builds the tree when it cannot.
        if (focused is null && element is not null && AccessibilityTreeBuilder.ItemRowListOf(element) is { } entered)
            NoteA11yRowList(entered);
        if (ItemHolding(previous) is { } left && !ReferenceEquals(left, ItemHolding(focused)))
        {
            if (left.Parent?.ItemSource is Element list) NoteA11yRowList(list);
            else _a11yPropertyDirty = true;
        }
        if (previous is not null && (ReferenceEquals(previous, focused) || !previous.IsFocused))
            previous = null;
        if (previous is not null) previous.IsFocused = false;
        if (focused is not null)
        {
            focused.IsFocused = true;
            // The focus is on one of a text's links as it arrives. The node says so before a bridge hears of
            // the move, or TalkBack, told at once, reads the whole text and then the link.
            if (focused.TracksCurrentItem && LinkNodes.Of(element) is { KeyboardStops: true } links)
                focused.SetCurrentItem(links.Current);
        }
        else if (element is not null) _a11yPendingFocusId = element.Id;
        return (previous, focused);
    }

    /// <summary>Notes <paramref name="list"/>, a list whose items stand for its rows, as one whose open row
    /// a focus move changed (<see cref="_a11yRowLists"/>): the move went into one of its rows, or out.</summary>
    private void NoteA11yRowList(Element list)
    {
        if (!_a11yRowLists.Contains(list)) _a11yRowLists.Add(list);
    }

    /// <summary>The item's node above <paramref name="node"/> in a list's node, or null.</summary>
    private static AccessibilityNode? ItemHolding(AccessibilityNode? node)
    {
        for (; node?.Parent is { } parent; node = parent)
            if (parent.ItemSource is not null) return node;
        return null;
    }

    /// <summary>
    /// After a rebuild: tells the bridge of a focus move onto an element that had no node when it
    /// moved, now that the tree has one and marks it focused. The move itself told the bridge the
    /// focus went nowhere (and the element that lost it), so a reader got no focus event and
    /// UIA's GetFocus answered nothing until the next move. Nothing when the focus has moved on,
    /// or the element still has no node (it is not one a reader sees).
    /// </summary>
    private void NotifyPendingA11yFocus(AccessibilityNode tree)
    {
        if (_a11yPendingFocusId is not { } id) return;
        _a11yPendingFocusId = null;
        if (_a11yFocusElement is not { } element || id != element.Id) return;
        // While a menu holds the reader's focus, its closing tells the element's.
        if (FindA11yNode(tree, element) is { IsFocused: true } node && _a11yMenuFocus is null)
            TellA11yFocus(node, previous: null);
    }

    /// <summary>Tells the bridge the node that holds the reader's focus now, and asks for the
    /// accessibility phase in which it tells assistive technology, once that frame's changes are
    /// told (<see cref="IAccessibilityBridge.NotifyChangesApplied"/>): one focus event a move. While a
    /// press holds the move (<see cref="BeginA11yPressHold"/>) it is kept for the press's end instead:
    /// the latest node, and the node the bridge last heard of.</summary>
    private void TellA11yFocus(AccessibilityNode? focused, AccessibilityNode? previous)
    {
        if (_a11yPressHold >= 0)
        {
            if (!_a11yHeldTell) _a11yHeldPrevious = previous;
            _a11yHeldTell = true;
            _a11yHeldFocused = focused;
            return;
        }
        _accessibilityBridge.NotifyFocusChanged(focused, previous);
        _a11yFocusTold = true;
    }

    /// <summary>
    /// A pointer press is about to move the focus: what a reader is told of the move waits for the press
    /// to end (<see cref="EndA11yPressHold"/>), and is told at the end of the frame the release is handled
    /// in, after the click's changes. The focus moves on the press and an app acts on the click: a
    /// navigation item selected by its click was read "not selected" from the press's frame, and its
    /// selected state, told on the release, read by neither Narrator nor NVDA (2026-11-16). Explorer
    /// selects on the press, so its reader reads the item selected; here the move is told with what the
    /// click made of it. Until then UI Automation's GetFocus and HasKeyboardFocus answer the element the
    /// focus left, as the bridge has heard nothing (the applied tree marks the move at once, as for any
    /// move). Only when a reader listens and the focus moves; a field and a time a press.
    /// </summary>
    private void BeginA11yPressHold(int button)
    {
        // Another press while one holds (its release lost): that one's move is told first.
        EndA11yPressHold();
        _a11yPressHold = button;
        _a11yPressHoldUntilMs = A11yClockMs + A11yPressHoldMaxMs;
    }

    /// <summary>
    /// The press that held the reader's focus move ended: its release was handled (and the click it
    /// made), it became a drag, a key was pressed, the window came to the front again, or
    /// <see cref="A11yPressHoldMaxMs"/> went by. The move is told now, once, as the press's tells left it:
    /// a press that focused an item, then a click handler that focused another, tells the other.
    /// </summary>
    private void EndA11yPressHold()
    {
        if (_a11yPressHold < 0) return;
        _a11yPressHold = -1;
        if (!_a11yHeldTell) return;
        var (focused, previous) = (_a11yHeldFocused, _a11yHeldPrevious);
        _a11yHeldTell = false;
        _a11yHeldFocused = _a11yHeldPrevious = null;
        TellA11yFocus(focused, previous);
    }

    /// <summary>
    /// Tells the bridge which open menu holds the reader's focus, when that changed: a context menu or a
    /// menu bar's menu takes the keys (↑ ↓ ← → Enter Escape, above) while the keyboard focus stays on the
    /// element that had it, and a reader speaks focus moves only, so for a reader the menu holds the
    /// focus, and its highlighted entry has it (<see cref="AccessibilityFocus"/>): Narrator and NVDA said
    /// nothing as the arrows walked a menu. A submenu holds it once an entry of its own is highlighted (→,
    /// or the pointer inside it): a flyout the pointer opened over its parent leaves the focus on the
    /// parent. When the menus close the focused element holds it again, and the bridge is told so.
    /// A menu's node is in the tree from the frame its part is put in (the one after it opened): until
    /// then the bridge hears nothing of it. A reference compare a frame otherwise.
    /// </summary>
    private void UpdateA11yMenuFocus(AccessibilityNode tree)
    {
        // The innermost menu with an entry highlighted holds it; a flyout the pointer opened over
        // its parent, nothing in it highlighted yet, leaves it on the parent.
        Element? menu = _contextMenuElement;
        for (int i = _contextSubmenus.Count - 1; i >= 0; i--)
            if (_contextSubmenus[i].Menu.HoveredIndex >= 0) { menu = _contextSubmenus[i].Menu; break; }
        // A focused dropdown's open list, or a date field's calendar, which take the keys the same way
        // (the W3C combobox pattern: the focus stays on the control).
        menu ??= _a11yFocusElement switch
        {
            DropdownFieldElement dropdown => dropdown.OpenList,
            DatePickerElement date => date.Calendar,
            _ => null,
        };
        if (ReferenceEquals(menu, _a11yMenuFocus)) return;
        if (menu is not null)
        {
            if (FindA11yNodeDown(tree, menu) is not { } node) return;
            var was = _a11yMenuFocus is { } open ? FindA11yNodeDown(tree, open) : FindA11yNodeDown(tree, _a11yFocusElement);
            _a11yMenuFocus = menu;
            TellA11yFocus(node, was);
            return;
        }
        // The menus closed: their parts left the tree with this frame.
        _a11yMenuFocus = null;
        TellA11yFocus(FindA11yNode(tree, _a11yFocusElement), previous: null);
    }

    /// <summary>
    /// An overlay a reader sees (any but a tooltip, <see cref="BuildAccessibilityTreeWithOverlays"/>)
    /// opened or closed: the accessibility tree's root has a child more or less, which no element's
    /// flag says, so the next frame adds the overlay's part or takes it out
    /// (<see cref="TryRebuildOverlays"/>), or builds the tree when it builds one anyway. Opening one
    /// changed nothing the frame looked at: the tree took it in when something else had it rebuilt,
    /// which was usually the control's own expanded state (a dropdown's, a date picker's) — patched in
    /// place since plan 17's round 4, so a dropdown's list never reached a reader; a plain overlay never
    /// did until then. Until plan 17's round 14 each opening and each closing built the whole tree.
    /// </summary>
    private void A11yOverlaysChanged(OverlayEntry entry, bool opened)
    {
        if (!entry.IsHitTestable) return;
        _a11yOverlaysCameOrWent = true;
        if (opened) entry.A11yOpened = true;
        // One that opened and closed between two frames never had a part.
        else if (!entry.A11yOpened) _a11yOverlaysClosed.Add(entry.Content);
    }

    /// <summary>
    /// Bridges per-element accessibility notifications into the Window. Elements
    /// fire these when an a11y-visible property changes (a checkbox toggled, a
    /// label's text replaced) without any structural change. We flag the tree for
    /// a rebuild+diff next frame rather than patching a single node: the rebuild
    /// regenerates every snapshot from current state (so derived values like a
    /// button's name-from-content stay correct) and the diff emits exactly the
    /// property-changed events that platforms forward to assistive tech. A list's selection move,
    /// a caret move in text made on request and a change of a leaf's own properties (its name, its
    /// description, its expanded state, its value, its toggle, its range) are the exceptions: the
    /// list's two items' selected state, the text's new version and the leaf's node made again are
    /// marked on the applied tree in place (<see cref="TryPatchA11y"/>), as a focus move's is. So is
    /// a change of text made on request, a keystroke in a rich text editor or a text area. A change of
    /// the name or the description of an element with children is walked in place
    /// (<see cref="TryRefreshA11yInPlace"/>), as a change of the elements' children is.
    /// </summary>
    void IAccessibilityAnnouncer.Announce(Element source, string text, AnnouncementPoliteness politeness)
    {
        // Nobody to hear it: nothing is kept for a reader that starts later.
        if (!_accessibilityBridge.IsActive) return;
        _announcements.Add((source, text, politeness));
        // The frame tells it from the element's node in the applied tree (NeedsAccessibilityFrame asks for
        // one). An element with no node there yet (one that announces as it mounts) has the elements walked
        // in place first, as a change of their children has them walked, so the node is there to tell it
        // from. Every announcement built and diffed the whole window's tree: a toast beside 500 labels
        // 434 KB, a tab moved in its strip 42 KB.
        if (_previousA11yTree is not { } tree || FindA11yNodeDown(tree, source) is null) _a11yWalkDue = true;
    }

    private sealed class AccessibilityObserverAdapter(Window window) : IElementPropertyObserver
    {
        public void OnElementPropertyChanged(Element element, string propertyName)
        {
            if (!window._accessibilityBridge.IsActive) return;
            // Bounds alone are a layout-only change: a scroll moves everything under the view
            // and changes nothing else. They go on the coalesced schedule a resize gets — a
            // property change rebuilt the whole tree on every frame of a wheel turn, 0.7 ms a
            // frame of a 1.9 ms frame in a scrolling History list, and up to 9 ms.
            // Inside an open overlay (a palette's list scrolled to its choice), only that overlay's
            // part of the tree is built again for it.
            if (propertyName == AccessibilityProperties.BoundingRect)
            {
                if (window.OverlayHolding(element) is { } overlay)
                {
                    overlay.A11yStale = true;
                    window._a11yOverlayRefreshPending = true;
                }
                else window._a11yLayoutRefreshPending = true;
            }
            // In a row of a list whose items stand for its rows, an element has no node, in this
            // tree or the next, unless the row holds the focus: a rebuild for it makes the tree there
            // is. A change on a screen of rows a reader passes over built the whole tree.
            else if (AccessibilityTreeBuilder.InClosedRow(element, window._focusManager.FocusedElement)) return;
            // A box's click handlers came or went (Element.ClickHandlersChanged): it is a button to a
            // reader or no longer is, a node added or gone, or made again with its new role. The frame
            // walks the elements against the applied tree in place, as for a change of their children,
            // and is asked for (NeedsAccessibilityFrame): it draws nothing. A click handler added to a
            // mounted box was told only when something else walked or built the tree, a scroll's
            // refresh five frames on in MiddleClickAutoScrollTests, and never if nothing did (plan 17
            // round 13). A button's, a scroll view's or a list's role stays, and walks nothing.
            else if (propertyName == AccessibilityProperties.ClickHandlers)
            {
                if (AccessibilityTreeBuilder.ClickDecidesRole(element)) window._a11yWalkDue = true;
            }
            // A range's value can move every frame (a drag, a playback): on its own schedule, when
            // the range's node is made again and patched in (TryPatchA11y), as a leaf's is.
            else if (propertyName == AccessibilityProperties.RangeValue)
            {
                window._a11yRangeRefreshPending = true;
                var ranges = window._a11yRangeChanged;
                if (ranges.Count >= MaxPatchedLeaves) window._a11yPropertyDirty = true;
                else if (!ranges.Contains(element)) ranges.Add(element);
            }
            // A table shows other columns: its own node is made again, with its rows carried over, and so
            // are the cells of the row that holds the focus, the only ones with nodes.
            else if (propertyName == AccessibilityProperties.Columns) window._a11yWalkDue = true;
            // A label and its field, or the words of a label, which are its field's name: two nodes, and
            // the field is found when the frame's rebuilds are done (Element.Relabel). The frame walks the
            // elements in place, which looks at both.
            // An element's language is that of everything inside it, which the same walk compares.
            else if (propertyName is AccessibilityProperties.Label or AccessibilityProperties.Language
                || propertyName == AccessibilityProperties.Name && element.Semantics?.LabelFor is not null)
                window._a11yWalkDue = true;
            // A text's links, and the words of one that has any: its node has nodes under it, which the
            // walk of the elements against the applied tree makes again with it.
            else if (propertyName is AccessibilityProperties.Content or AccessibilityProperties.Name
                    or AccessibilityProperties.Description
                && LinkNodes.Of(element) is not null)
                window._a11yWalkDue = true;
            // A leaf's own property: its node is made again and patched into the applied tree
            // (TryPatchA11y), unless it cannot be, and then the tree is rebuilt. A rebuild for it
            // built and diffed the whole tree for one node: a keystroke in a text input beside 200
            // rows 53 KB, a check box's click among 500 rows 87 KB, with UIA. Not the value of an
            // element that offers text (a text area's, a rich text editor's value is its text, and its
            // keystroke changes the text): that is below when the text is made on request, and a
            // rebuild otherwise. Its name is its own: a text input named by its placeholder, whose
            // change built the whole tree, is made again with its text as a build takes it.
            // So are its error, whether it is required and whether it is read-only. Not a label's
            // name, which is above.
            else if ((propertyName is AccessibilityProperties.Name or AccessibilityProperties.Description
                        or AccessibilityProperties.IsExpanded or AccessibilityProperties.IsToggled
                        or AccessibilityProperties.Error or AccessibilityProperties.IsRequired
                        or AccessibilityProperties.IsReadOnly
                    || propertyName == AccessibilityProperties.Value && element.AccessibleTextSource is null)
                && element.Children.Count == 0)
            {
                var leaves = window._a11yLeafChanged;
                if (leaves.Count >= MaxPatchedLeaves) window._a11yPropertyDirty = true;
                else if (!leaves.Contains(element)) leaves.Add(element);
            }
            // An element with children, its own name or description (Vesper's pane, a group named
            // after its folder): the frame walks the elements against the applied tree in place, as
            // for a change of their children, and the walk makes the node again with its children
            // carried over (AccessibilityTreeBuilder.TryRefreshInPlace). What else the frame changes
            // (the pane's new rows) the same walk takes. A rebuild for it built the whole tree on every
            // navigation with a reader: 1,000 files in Detail, 453 → 322 KB a navigation with the tree.
            // And its expanded state: a popover's anchor, a button with its label, says it is open as the
            // popover opens, in the frame its part comes in, which a rebuild for it built whole.
            else if (propertyName is AccessibilityProperties.Name or AccessibilityProperties.Description
                    or AccessibilityProperties.IsExpanded or AccessibilityProperties.Error
                    or AccessibilityProperties.IsRequired
                && element.Children.Count != 0 && element.AccessibleTextSource is null)
                window._a11yWalkDue = true;
            // A list's selection moved, or its current item (VirtualListElement.CurrentIndex): two
            // items' selected state or the reader's focus, which the frame marks on the applied tree
            // and tells without a rebuild (TryPatchA11y). A rebuild for it
            // built and diffed the whole tree on every key of a walk: Junction's History list, a
            // key every 60 ms, 25 rebuilds per 40 keys became 41, its a11y share 7 % became 30 %.
            else if ((propertyName == AccessibilityProperties.IsSelected || propertyName == AccessibilityProperties.CurrentItem)
                && element is IAccessibleItemSource { PublishesItemNodes: true })
            {
                if (!window._a11ySelectionMoved.Contains(element)) window._a11ySelectionMoved.Add(element);
            }
            // One of a set was selected inside an open overlay (a palette's chosen row): only that
            // overlay's part of the tree is built again for it, as for a change of its children. A
            // rebuild for it built the whole window's tree on every arrow key.
            else if (propertyName == AccessibilityProperties.IsSelected && window.OverlayHolding(element) is { } selecting)
            {
                selecting.A11ySelected = true;
                element.MarkPaintDirty();   // a frame to tell it in
            }
            // One of a set in the main tree: a menu's entry the pointer reached or left. Its node's
            // selected state is marked and told as a list's item's is (TryPatchA11y). Its name is
            // not the row's text changing, so an entry with children patches as well as a leaf.
            // A row of a list whose rows a reader reads as they are (RowsAreComposite), told its
            // selected state by a list that draws the selection: marked and told the same way. A
            // rebuild for it built the whole tree on every caret key of Junction's Changes list.
            // And an item a view lays out and walks itself (the ListItem role, set by the app), told
            // selected as its cursor reaches it with no build: a cell of a grid made of boxes
            // (Vesper's Brief), a tile in a composite list's row (its Thumbnails). The layout says
            // nothing of a grid, so the role is what tells one of a set: an item's selected state
            // goes on its own node, and nothing else in a tree is made from it. A rebuild for it
            // built the whole tree on every cursor key: 60 files, 2.2 → 36 KB a key with UIA. And a
            // button that is one of a set (the Button role, set by the app), the same way: a row of a
            // set the user picks from, which a click moves the selection between on the same elements
            // (Meridian's endpoints). What else the click changes (the pane that follows) is told on
            // its own path, in tree order with the mark when it comes in the same frame. A rebuild
            // for it built the whole tree on every click: 2,000 endpoints, 121 → 974 KB a click with
            // UIA. Any other element's selected state (a tab, whose panel follows; a role the app did
            // not set) still builds a tree, which tells what came with it.
            else if (propertyName == AccessibilityProperties.IsSelected
                && (element.IsMenuEntry || element.AccessibleSelected is not null
                    && (element.Parent is IAccessibleItemSource { PublishesItemNodes: false }
                        || element.Role is AccessibilityRole.ListItem or AccessibilityRole.Row or AccessibilityRole.Button)))
            {
                if (!window._a11yOwnSelection.Contains(element)) window._a11yOwnSelection.Add(element);
            }
            // Such a list has no selected state of its own and no item nodes: what a move of its
            // selection changes, its rows tell, made again (its children change, and the change is
            // walked in place) or told their selected state (above). A rebuild for it built the
            // whole tree on every key of a walk through such a list. Its cursor (CurrentIndex), or its
            // selection where it keeps no cursor, is the row a reader's focus is on while it holds the
            // keyboard focus: the frame marks the row on the list's node in place once the frame's rows
            // are in the tree (PatchA11yCurrentRows), with no tree built. A reader was told nothing of
            // it: Junction's Files, Commit and Changes lists raised no focus event on a key.
            else if ((propertyName == AccessibilityProperties.CurrentItem || propertyName == AccessibilityProperties.IsSelected)
                && element is IAccessibleItemSource { PublishesItemNodes: false } rows && element.AccessibleSelected is null)
            {
                // A selection move moves the cursor's row only where the selection is the cursor.
                if (propertyName == AccessibilityProperties.IsSelected && rows.CurrentIndex != rows.SelectedIndex) return;
                if (!window._a11yCurrentRows.Contains(element)) window._a11yCurrentRows.Add(element);
            }
            // A menu bar's highlighted title moved (← →): its node's current item, which is the reader's
            // focus while the bar holds the keyboard focus. Marked on the bar's node in place and told as
            // a menu's entry's selected state is (TryPatchA11y), with no tree built.
            // So is the link the keyboard is on in a text (Tab, Shift+Tab).
            else if (propertyName == AccessibilityProperties.CurrentItem
                && (element is MenuBarElement || LinkNodes.Of(element) is not null))
            {
                if (!window._a11yOwnSelection.Contains(element)) window._a11yOwnSelection.Add(element);
            }
            // A keystroke, a caret or a selection moved in text made on request (a rich text
            // editor's, a text area's), or what its version holds besides the text changed
            // (read-only, its layout): its new version goes on the applied tree's node and the
            // change is told from it, as a list's selection move is. A rebuild for it built and
            // diffed the whole tree on every key: 79 KB a caret key beside 300 rows, 86 KB a
            // character, and on AT-SPI the whole document's text besides (475 KB at 5,000 blocks).
            else if (propertyName is AccessibilityProperties.TextSelection or AccessibilityProperties.Value
                    or AccessibilityProperties.Text or AccessibilityProperties.TextAttributes
                && element.AccessibleTextSource is IVersionedAccessibleTextSource)
            {
                if (!window._a11yTextChanged.Contains(element)) window._a11yTextChanged.Add(element);
            }
            else
                window._a11yPropertyDirty = true;
        }
    }
}
