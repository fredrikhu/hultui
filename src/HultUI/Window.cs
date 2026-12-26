using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;

namespace HultUI;

public sealed partial class Window : IOverlayHost, IDisposable, IAccessibilityAnnouncer, IPreFrameHost, IDisplayScaleHost, IWindowClaimHost
{
    private readonly LayoutEngine _layoutEngine;
    private readonly FocusManager _focusManager = new();
    private readonly PointerState _pointerState;
    private readonly PerformanceCounters _perf = new();
    private readonly FrameTracer _tracer = new();
    private readonly DevToolsOverlay _devTools;
    private Element? _root;
    private Element? _lastHoveredElement;
    // Where the pointer last was in the window, its modifiers and the buttons held down: where a
    // hover settled without a move is hit-tested, and whether it may be yet (SettleHover).
    private Point _pointerAt;
    private KeyModifiers _pointerModifiers;
    private int _buttonsDown;
    // Whether the hovered element may have left the window since hover was last settled: a frame
    // changed some tree's children, a hit-testable overlay closed, or the root was replaced.
    private bool _hoverMayBeStale;
    // How far hover has followed content that scrolled under the pointer: ScrollViewElement.ContentMoves
    // when this window last hit-tested hover again for it (FollowScrollWithHover).
    private int _contentMovesFollowed;
    // The cursor the pointer move last took from the hovered element's style, and whether
    // the cursor on screen is still that one (not a scrollbar's, a drag's, an autoscroll's).
    // Lets a style change show without waiting for the next move.
    private CursorType _hoverCursor;
    private CursorImage? _hoverCursorImage;
    private bool _cursorFollowsHover;
    // The element that captured the pointer on its press (PointerDownEvent.CapturePointer),
    // and the overlay offset its coordinates carry; moves and the release go to it directly.
    private Element? _pointerCaptureTarget;
    private Point _pointerCaptureOffset;
    // Set while the captured element holds the pointer past its release (PointerUpEvent.HoldPointer):
    // an edge that a click picked up. Asked whether it still does.
    private Func<bool>? _pointerHold;
    private IScrollbarDraggable? _scrollbarDragTarget;
    private IScrollbarDraggable? _scrollbarHoverTarget;

    // Whether the keyboard is in use: set by Tab and any other key press, cleared by a pointer
    // press. The focus visual is gated on it: clicking a control focuses it too, and a ring
    // that lights up on every click reads as something being stuck rather than as an aid.
    private bool _focusFromKeyboard;
    // The last frame drew the focus ring: a focus that leaves its element takes it away.
    private bool _focusRingDrawn;
    // D-pad focus (ArrowKeysMoveFocus): on, and where the focused element was in the window as the
    // last frame left it, for the focus to stay there when the element leaves (KeepFocus).
    private bool _arrowKeysMoveFocus;
    private Rect _lastFocusBox;
    private bool _hasLastFocusBox;
    // The focus is to be scrolled into view after the next layout (RevealMovedFocus): on a D-pad
    // whatever took it (_revealFocus), on any window what a keyboard move gave it to (MoveFocus).
    private bool _revealFocus;
    private Element? _revealFocusOf;
    // Middle-button autoscroll, the way Windows does it: the press anchors an origin and
    // the pointer's distance from it becomes a speed, so the view keeps moving while the
    // button is held and nothing else has to happen. The view is captured on press rather
    // than re-hit-tested per frame, so a pointer dragged out over another list (or off the
    // window entirely) keeps scrolling the one the gesture started in.
    private IAutoScrollable? _autoScrollTarget;
    // The tree the press was in (the root, or an open overlay's content), and whether it was an
    // overlay's: a view a rebuild replaced is found again in it, and one whose overlay closed
    // ends the gesture rather than handing it to the page underneath.
    private Element? _autoScrollTree;
    private bool _autoScrollInOverlay;
    private Point _autoScrollOrigin;
    private Point _autoScrollPointer;
    private long _autoScrollLastMs;

    // Which scroller the current run of wheel events belongs to (see WheelGesture).
    private readonly WheelGesture _wheelGesture = new();

    /// <summary>How far the pointer must leave the origin before anything moves. Also the
    /// radius the anchor marker is drawn at, so the zone you have to come back into to stop
    /// is the circle you can see.</summary>
    private const float AutoScrollDeadZone = 14f;

    /// <summary>Layout units per second of scroll, per unit of pointer displacement past the
    /// dead zone. Linear rather than one of the accelerating curves: it is the one shape
    /// where the distance you are holding the pointer at predicts the speed you get.</summary>
    private const float AutoScrollGain = 9f;
    private TextInputElement? _textInputDragTarget;
    private TextAreaElement? _textAreaDragTarget;
    private TextElement? _textElementDragTarget;
    // The tree a scrollbar or text drag started in: the root, or an open overlay's content. The
    // window's point goes into its space on every move (ToDragTree), as a capture's does: an
    // overlay's elements are laid out from its own corner, so a popover's would otherwise take
    // the pointer as far off as the popover is from the window's corner.
    private Element? _dragTree;
    // Cross-label (group) text selection: a drag that spans several selectable labels
    // sharing a SelectionGroup token (e.g. a diff's per-line code labels).
    // The anchor lives in the group, in model coordinates, not as a reference to the label
    // the press landed in — a virtualized list recycles that label the moment it scrolls out
    // of view, and an element-anchored drag stops extending when it does.
    private TextSelectionGroup? _groupDragToken;   // non-null while a group drag is in progress
    private TextSelectionGroup? _activeTextGroup;  // group holding a live selection (cleared on outside press)
    private float _groupDragX;                     // X the drag started at, for the gutter re-probe
    private SelectionUnit _groupDragUnit;          // character / word / line, set by the press that started the drag
    private int _groupDragAnchorIndex = -1;        // line the drag started on
    private (int Start, int End) _groupDragAnchorRange; // the unit it started on, within that line

    // A label or group selection dragged past the edge of the view it is in scrolls that view
    // and carries the selection on to what comes into sight, as a text editor does
    // (TickSelectionEdgeScroll).
    private ScrollViewElement? _selectionScroll;   // the view around the label the drag started in
    private Point _selectionPointer;               // where the pointer last was, in the drag's tree (ToDragTree)
    private long _selectionScrollLastMs;
    private bool _selectionScrollStalled;          // the view is at its end: idle until the pointer moves

    /// <summary>Layout units per second of scroll, per unit the pointer is past the edge of a
    /// selection's view. Autoscroll's gain: 20 units past the edge scrolls 180 a second.</summary>
    private const float SelectionEdgeScrollGain = AutoScrollGain;
    private bool _disposed;

    // ──── Post-frame callbacks ────
    // One-shot actions run immediately after the next frame is presented. Used to
    // measure end-to-end update latency (mutation → painted) and to react once a
    // frame is on screen. Registering one guarantees a frame renders.
    private readonly List<Action> _postFrameCallbacks = [];
    // Work run at the start of the next frame, before style and layout (IPreFrameHost): the
    // drags and hovers that follow the pointer once a frame. Two lists, swapped for the run, so
    // a frame allocates nothing for them and one asked for during the run waits for the next.
    private List<Action> _preFrameCallbacks = [], _preFrameRunning = [];
    /// <summary>The button whose release is dropped: its press only closed an anchored overlay
    /// from that overlay's own anchor. -1 for none.</summary>
    private int _swallowedRelease = -1;

    // ──── Overlay state ────
    private readonly List<OverlayEntry> _overlays = [];
    private int _nextOverlayId = 1;

    // ──── Tooltip state ────
    private Element? _tooltipOwner;
    private TweenHandle? _tooltipDelayTween;
    private OverlayHandle _tooltipOverlay;
    private Element? _tooltipContent;
    // The keyboard put the tooltip's owner in focus: the focus holds the tooltip, not the pointer.
    private bool _tooltipByFocus;
    // The pointer moved onto the open tooltip, which stays while it is there.
    private bool _pointerOnTooltip;
    // The last input was a key that may move the focus: a focus that moves now opens a tooltip.
    private bool _keyMovesFocus;

    // ──── Context menu state ────
    private OverlayHandle _contextMenuOverlay;
    private ContextMenuElement? _contextMenuElement;
    private Action<MenuCloseReason>? _contextMenuClosed;
    // ← and → for the menu's owner when the menu has no use for them (OpenMenu).
    private Action<int>? _contextMenuNavigate;
    // The flyouts open under the menu, outermost first: [0] is the flyout of a root item with
    // Children, [1] the flyout of an item in that, and so on. One level was all there was: a
    // third level never opened, by hover, click or →, and its parent item did nothing.
    private readonly List<(OverlayHandle Overlay, ContextMenuElement Menu)> _contextSubmenus = [];

    /// <summary>The menu the keyboard is in: the innermost flyout open, else the menu.</summary>
    private ContextMenuElement? DeepestContextMenu =>
        _contextSubmenus.Count > 0 ? _contextSubmenus[^1].Menu : _contextMenuElement;

    /// <summary>Whether a context menu is open: a video player's bar stays under one rather than
    /// fading from under the menu it opened.</summary>
    internal bool ContextMenuOpen => _contextMenuElement is not null;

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

    // ──── Drag & Drop state ────
    private const float DragThreshold = 5f;
    private Element? _potentialDragSource;
    private Element? _dragSource;
    private Point _dragStartPos;
    private bool _isDragging;
    private DragData? _dragData;
    private Element? _dragHoveredElement;
    private Element? _dragVisual;
    private bool _dragVisualLayoutDone;
    private Point _lastDragPos;
    private bool _dragAccepted;
    private bool _isExternalDrag;
    // Modifiers as of the last drag input. Sampled per event rather than captured at
    // the start, because Shift/Ctrl are routinely pressed *during* a drag to change
    // what dropping means — and an OS drag delivers no key events at all, so its
    // modifiers only ever arrive attached to the drop-position updates.
    private KeyModifiers _dragModifiers;
    // Set while DragFilesOut is running its modal loop. The internal drag that was starting
    // when the handler called it is abandoned on the way back out: the OS owned the mouse for
    // the whole gesture, so there is no release left for EndInternalDrag to see.
    private bool _nativeDragRan;

    internal IPlatformWindow PlatformWindow { get; }

    // Custom-chrome capability of the platform window (resize borders, drag
    // regions, native-frame caption). Null when the platform has no chrome
    // (headless) — all chrome wiring is skipped in that case.
    private readonly IWindowChrome? _chrome;
    public long ResizeThrottleMs { get; set; } = 16;
    internal Application Application { get; }

    /// <summary>
    /// The native window title, live: assigning re-titles the window the OS already
    /// shows. A borderless window has one too — the task bar and Alt+Tab read it even
    /// though no caption paints it, so an app with custom chrome should still keep it
    /// current (and draw its own caption text from the same string).
    /// </summary>
    public string Title
    {
        get => PlatformWindow.Title;
        set
        {
            PlatformWindow.Title = value;
            if (_accessibilityBridge.IsActive) _accessibilityBridge.NotifyWindowTitleChanged();
        }
    }

    public IClipboard Clipboard { get; }

    /// <summary>The OS file and folder dialogs, parented to this window.</summary>
    public IFileDialogs FileDialogs { get; }
    public ITextInputHost TextInputHost { get; }
    /// <summary>The element with keyboard focus, or null. Keyboard events route here.</summary>
    public Element? FocusedElement => _focusManager.FocusedElement;

    /// <summary>Open overlay content roots (tooltips, context menus, dialogs), in z-order. For test harnesses and
    /// <see cref="Application.RebuildAll"/>.</summary>
    internal IEnumerable<Element> OverlayContents
    {
        get
        {
            foreach (var overlay in _overlays)
                yield return overlay.Content;
        }
    }

    public PerformanceCounters Performance => _perf;
    public FrameTracer Tracer => _tracer;
    public DevToolsOverlay DevTools => _devTools;
    public bool IsOpen => PlatformWindow.IsOpen && !_disposed;
    public WindowStyle Style => PlatformWindow.Style;

    /// <summary>
    /// True for the DevTools inspector's own window. Such a window is not
    /// inspectable (the panel would change as a result of being looked at) and does
    /// not keep <see cref="Application.Run"/> alive on its own.
    /// </summary>
    public bool IsDevToolsWindow { get; internal set; }

    /// <summary>
    /// Raised after this window presents a frame. Used by the DevTools inspector to
    /// re-read the tree it is describing; it fires on the UI thread and must stay
    /// cheap, since it runs once per rendered frame.
    /// </summary>
    internal event Action? FrameRendered;

    // ──── Window management (custom chrome) ────
    public bool IsMaximized => PlatformWindow.IsMaximized;

    /// <summary>The refresh rate of the display this window is on, in Hz; 0 when the platform
    /// does not know. The frame loop renders at most this often.</summary>
    public float RefreshRate => PlatformWindow.RefreshRate;
    public void Minimize() => PlatformWindow.Minimize();
    public void Maximize() => PlatformWindow.Maximize();
    public void Restore() => PlatformWindow.Restore();

    /// <summary>
    /// A token that lets a program this window starts come to the front. Desktops that refuse focus
    /// to windows the person did not ask for (every Wayland compositor, and X11 window managers with
    /// focus-stealing prevention) give it to the first window that presents a token made from the
    /// person's latest key or click in this window. Ask on the UI thread, in the handler of the key or
    /// click that starts the program, and give the token to the program with
    /// <see cref="ActivationTokens.ApplyTo"/> (or, for a program started over D-Bus, in its platform
    /// data). A token is good for one window and is not kept.
    /// <para>Null where there is none to give: Windows and macOS, a window system without
    /// xdg-activation, an X11 window that has had no key or click yet, and Wayland unless
    /// <see cref="Application.ActivationTokensEnabled"/> was on before the key or click (with it on
    /// but no key or click since, there is no serial, and the answer is null too). A headless
    /// window makes up tokens (<c>headless-activation-1</c>, …) so that tests can follow them.</para>
    /// </summary>
    /// <param name="appId">The desktop file id of the program being started, without
    /// <c>.desktop</c> (<c>org.gnome.TextEditor</c>), when known: a compositor uses it for launch
    /// feedback. Null when not known, as for <c>xdg-open</c>.</param>
    public string? RequestActivationToken(string? appId = null)
    {
        UIThread.VerifyAccess("Window.RequestActivationToken");
        return PlatformWindow.RequestActivationToken(appId);
    }
    public void ToggleMaximize() { if (IsMaximized) Restore(); else Maximize(); }

    // ──── Owned windows ────

    private Window? _owner;
    private readonly List<Window> _owned = [];

    /// <summary>
    /// The window this one belongs to — a tool or detail window beside a main one — or null
    /// for none, the default. An owned window stays above its owner, is hidden while its owner
    /// is minimized, and closes when its owner closes, before it, raising its own
    /// <see cref="Closed"/>. Set before or after the window first shows; null makes it a window
    /// of its own again. See docs/MULTI-WINDOW.md.
    /// </summary>
    /// <exception cref="ArgumentException">The window would own itself, through any number of
    /// windows, or belongs to another application.</exception>
    public Window? Owner
    {
        get => _owner;
        set
        {
            if (ReferenceEquals(value, _owner)) return;
            if (value is not null)
            {
                if (!ReferenceEquals(value.Application, Application))
                    throw new ArgumentException("An owner must belong to the same application.", nameof(value));
                for (var w = value; w is not null; w = w._owner)
                    if (ReferenceEquals(w, this))
                        throw new ArgumentException("A window cannot own itself, or a window that owns it.", nameof(value));
            }
            _owner?._owned.Remove(this);
            _owner = value;
            value?._owned.Add(this);
            if (_disposed) return;
            bool hidden = IsHidden;
            PlatformWindow.SetOwner(value?.PlatformWindow);
            if (hidden && !IsHidden) _root?.MarkPaintDirty();   // it was hidden with the owner it had
        }
    }

    /// <summary>The windows this one owns (<see cref="Owner"/>), in the order they were given it.</summary>
    public IReadOnlyList<Window> OwnedWindows => _owned;

    /// <summary>
    /// Whether showing the window leaves the keyboard with the window that has it: a
    /// window that follows another's selection opens beside it without taking the keys away
    /// from it. Read when the window first shows, which is after its first frame, and at each
    /// <see cref="Show()"/> after a <see cref="Hide"/>; set it before then. It can be activated as
    /// any other window afterwards — a click does.
    /// </summary>
    public bool ShowWithoutActivation
    {
        get => PlatformWindow.ShowWithoutActivation;
        set => PlatformWindow.ShowWithoutActivation = value;
    }

    private Color? _frameBorderColor;

    /// <summary>
    /// The thin border the system draws around the window, for chrome that should match an
    /// app's own title bar; null, the default, for the system's colour. Windows 11 draws it
    /// (<c>DWMWA_BORDER_COLOR</c>); elsewhere it is ignored. Full screen takes it away and
    /// gives this back.
    /// </summary>
    public Color? FrameBorderColor
    {
        get => _frameBorderColor;
        set
        {
            if (_frameBorderColor == value) return;
            _frameBorderColor = value;
            PlatformWindow.SetFrameBorderColor(value);
        }
    }

    /// <summary>
    /// True while the window covers its whole display with no chrome — the borderless
    /// kind games call windowed fullscreen. Not the same as <see cref="IsMaximized"/>,
    /// which fills the work area and leaves the task bar showing.
    /// </summary>
    public bool IsFullscreen => PlatformWindow.IsFullscreen;

    /// <summary>
    /// Takes the window fullscreen or brings it back. The display mode is never changed,
    /// so there is no black flash on the way in and alt-tab stays instant.
    ///
    /// <para>The chrome is the window's, not the app's: an app that draws its own title
    /// bar has to stop drawing it while this is true.</para>
    /// </summary>
    public void SetFullscreen(bool fullscreen) => PlatformWindow.SetFullscreen(fullscreen);

    /// <summary>
    /// Where the window is and whether it is maximized — what to save as the app closes and
    /// give back as it starts, so the window opens where the person left it.
    /// </summary>
    /// <remarks>
    /// <para>Set it before <see cref="Application.Run"/>: the window is hidden until its first
    /// frame, so it opens in place, already maximized if it was, rather than appearing at its
    /// default size and jumping. Read it in a <see cref="Closed"/> handler, where the native
    /// window still exists. Null on set does nothing, so a first run with nothing saved needs
    /// no special case:</para>
    /// <code>
    /// window.Placement = settings.Placement;
    /// window.Closed += () => { settings.Placement = window.Placement; settings.Save(); };
    /// </code>
    /// <para>The values belong to this platform and this machine — see
    /// <see cref="WindowPlacement"/>. Bounds left off screen by a monitor that has gone are
    /// brought back within reach.</para>
    /// </remarks>
    public WindowPlacement? Placement
    {
        get => PlatformWindow.Placement;
        set => PlatformWindow.Placement = value;
    }

    /// <summary>
    /// The window's placement by what the person sees of it: its rectangle without the invisible
    /// resize borders Windows keeps outside a window's left, right and bottom edges (8 px at 100 %,
    /// 11 at 150 %). For placing windows by their edges, which <see cref="Placement"/> (the outer
    /// rectangle, a value to save and give back) is not for: two windows given the halves of a
    /// work area this way meet edge to edge, where by <see cref="Placement"/> a gap of two borders
    /// was left between them, and one could not reach the work area's edges, since the bounds are
    /// fitted to it and the borders reach past it.
    /// </summary>
    /// <remarks>
    /// <para>Setting it fits the visible rectangle to the monitors' work areas and grows it by the
    /// borders at the scale of the monitor it lands on. Maximized, it is the bounds the window
    /// restores to. Off Windows it is <see cref="Placement"/>, which there is the client area: a
    /// title bar the window system draws (X11) is outside both.</para>
    /// </remarks>
    public WindowPlacement? VisiblePlacement
    {
        get => PlatformWindow.VisiblePlacement;
        set => PlatformWindow.VisiblePlacement = value;
    }

    public void ToggleFullscreen() => SetFullscreen(!IsFullscreen);

    /// <summary>
    /// The monitor the window is on: the one its <see cref="Placement"/> overlaps most (for a
    /// maximized or full-screen window, the one it fills). Null when the platform lists no
    /// monitors (<see cref="Application.Monitors"/>) or cannot say where the window is.
    /// </summary>
    public MonitorInfo? Monitor
    {
        get
        {
            var monitors = Application.Monitors;
            if (monitors.Count == 0 || Placement is not { IsUsable: true } p) return null;
            return MonitorInfo.For(new Rect(p.X, p.Y, p.Width, p.Height), monitors);
        }
    }

    /// <summary>
    /// Puts the window on <paramref name="monitor"/>: maximized over its work area (the
    /// default), full screen over all of it, or at its current size centred on it.
    /// </summary>
    /// <remarks>
    /// <para>The window leaves full screen first, since a full-screen window belongs to the
    /// monitor it covers, and its restored bounds land on the new monitor too, so
    /// un-maximizing it later keeps it there. Called before <see cref="Application.Run"/>, the
    /// window opens in place, like a <see cref="Placement"/> set then.</para>
    /// <para>Built on <see cref="Placement"/>, so it inherits that property's platform rules:
    /// Wayland takes the size and state but never a position, and a headless session moves the
    /// window only when it was given monitors (<c>HeadlessOptions.Monitors</c>).</para>
    /// </remarks>
    public void MoveToMonitor(MonitorInfo monitor, MonitorFit fit = MonitorFit.Maximized)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        if (IsFullscreen) SetFullscreen(false);
        var current = Placement;
        int width = current is { IsUsable: true } c ? c.Width : (int)(LayoutWidth * DisplayScale);
        int height = current is { IsUsable: true } d ? d.Height : (int)(LayoutHeight * DisplayScale);
        Placement = monitor.Center(width, height, maximized: fit != MonitorFit.Centered);
        if (fit == MonitorFit.Fullscreen) SetFullscreen(true);
    }

    /// <summary>Current viewport width in density-independent (layout) units.</summary>
    public float LayoutWidth => PlatformWindow.LayoutWidth;

    /// <summary>Current viewport height in density-independent (layout) units.</summary>
    public float LayoutHeight => PlatformWindow.LayoutHeight;

    /// <summary>
    /// Device pixels per layout unit (1.0 at 100%, 1.5 at 150%). Apps that rasterize
    /// their own artwork need this: a bitmap produced at layout size is resampled on the
    /// way to the screen, and the visible result is a soft or aliased icon.
    /// </summary>
    public float DisplayScale => PlatformWindow.DisplayScale;

    /// <summary>
    /// The operating system's window behind this one: the HWND on Windows, zero on other
    /// platforms and in a headless session. For an element that parents something native
    /// to the window — a browser engine needs a window to create its view under and to
    /// place its own popups against.
    /// </summary>
    public nint NativeHandle => PlatformWindow is IWin32WindowHandle win32 ? win32.Hwnd : 0;

    /// <summary>
    /// The window system this window is on: "wayland", "x11", "windows", "cocoa"; null in a
    /// headless session. A browser engine on Linux needs it before it starts, to draw for the
    /// same display server and, on Wayland, to share GPU buffers with this window.
    /// </summary>
    public string? WindowSystem => PlatformWindow.WindowSystem;

    /// <summary>
    /// Where <paramref name="element"/>'s content box is in this window, in layout units:
    /// <see cref="Element.ScreenContentBox"/> — every ancestor scroll applied — plus the
    /// position of the overlay the element is in, if it is in one: its
    /// <see cref="Element.WindowContentBox"/>. Multiply by <see cref="DisplayScale"/> for
    /// device pixels.
    /// </summary>
    public Rect ContentBoxInWindow(Element element) => element.WindowContentBox;

    /// <summary>
    /// The user's zoom on top of the OS scaling: 1.0 is "as the system says", 1.25 draws
    /// everything a quarter larger and fits correspondingly less in the window. This is the
    /// honest form of "bigger text" for an app laid out in fixed units — growing only the
    /// font leaves every row height, gutter and icon behind, and the result is cramped text
    /// in the same-sized furniture. Clamped by the platform to a usable range; the window
    /// relayouts on the next frame, on the same path a resize takes. The desktop's text size
    /// (<see cref="Application.FollowsDesktopTextScale"/>) is multiplied onto it and does not
    /// change this value; the two together stay within the same range.
    /// </summary>
    public float UserScale
    {
        get => PlatformWindow.UserScale;
        set => PlatformWindow.UserScale = value;
    }

    /// <summary>
    /// Raised after the window's size changes (during and after an interactive
    /// resize). Fires on the UI thread; handlers see the updated
    /// <see cref="LayoutWidth"/>/<see cref="LayoutHeight"/>. Used by apps whose
    /// layout depends on the viewport size (e.g. responsive chrome) — the reactive
    /// build doesn't re-run on resize on its own.
    /// </summary>
    public event Action? Resized;

    // ──── Safe area (docs/design/ANDROID-PLATFORM.md §3) ────

    private Thickness _safeArea;
    private bool _laysOutInSafeArea = true;

    /// <summary>
    /// The window's edges the system covers (the status bar, the gesture bar, a display cutout),
    /// in layout units. Zero on the desktop. On Android, which draws apps edge to edge, it is
    /// what keeps content clear of the bars: see <see cref="LaysOutInSafeArea"/>.
    /// </summary>
    public Thickness SafeArea => _safeArea;

    /// <summary>Raised on the UI thread when <see cref="SafeArea"/> changes: a rotation, the bars
    /// shown or hidden. The new layout follows in the next frame.</summary>
    public event Action? SafeAreaChanged;

    /// <summary>
    /// Whether the root is laid out inside <see cref="SafeArea"/> (true, the default), with the
    /// window's background behind the system's bars, or across the whole window, for an app that
    /// draws behind the bars itself (a full-bleed video, a hero image) and pads its own controls by
    /// <see cref="SafeArea"/>. Overlays (menus, dialogs, toasts) stay inside the safe area either
    /// way. Makes no difference where the safe area is zero.
    /// </summary>
    public bool LaysOutInSafeArea
    {
        get => _laysOutInSafeArea;
        set
        {
            if (value == _laysOutInSafeArea) return;
            _laysOutInSafeArea = value;
            _root?.MarkLayoutDirty();
            _root?.MarkPaintDirty();
        }
    }

    // ──── Soft keyboard (docs/design/SOFT-KEYBOARD.md §3) ────

    private float _keyboardInset;
    private bool _laysOutAboveKeyboard = true;
    /// <summary>The focused field is to be scrolled above the keyboard after the next layout: the
    /// keyboard grew, or the focus moved while it was up.</summary>
    private bool _revealAboveKeyboard;

    /// <summary>
    /// How far up from the window's bottom edge the soft keyboard reaches, in layout units: 0 while
    /// it is hidden, and always on the desktop. Measured from the window's edge, not the safe area's,
    /// so it includes a navigation bar under the keyboard. See <see cref="LaysOutAboveKeyboard"/>.
    /// </summary>
    public float KeyboardInset => _keyboardInset;

    /// <summary>Raised on the UI thread when <see cref="KeyboardInset"/> changes: the keyboard shown,
    /// hidden, or resized. Android reports the end of its slide, not each step. The new layout
    /// follows in the next frame.</summary>
    public event Action? KeyboardInsetChanged;

    /// <summary>
    /// Whether the root is laid out above the soft keyboard (true, the default), so whatever
    /// scrolls can still be scrolled to above it and the focused field is kept in view, or across
    /// the space under it, for an app that moves its own bottom bar by <see cref="KeyboardInset"/>.
    /// The window scrolls the focused field above the keyboard either way, and overlays (menus,
    /// dialogs) always stay above it.
    /// </summary>
    public bool LaysOutAboveKeyboard
    {
        get => _laysOutAboveKeyboard;
        set
        {
            if (value == _laysOutAboveKeyboard) return;
            _laysOutAboveKeyboard = value;
            _root?.MarkLayoutDirty();
            _root?.MarkPaintDirty();
        }
    }

    /// <summary>The height overlays are laid out and kept in: the window's, less the keyboard.</summary>
    private float OverlayAreaHeight => Math.Max(0, PlatformWindow.LayoutHeight - _keyboardInset);

    /// <summary>Where the root is laid out, in window space: the safe area, or the whole window;
    /// above the keyboard while one is up.</summary>
    internal Rect RootArea
    {
        get
        {
            float w = PlatformWindow.LayoutWidth, h = PlatformWindow.LayoutHeight;
            var s = _laysOutInSafeArea ? _safeArea : default;
            float bottom = _laysOutAboveKeyboard ? Math.Max(s.Bottom, _keyboardInset) : s.Bottom;
            if (s == default && bottom == 0) return new Rect(0, 0, w, h);
            return new Rect(s.Left, s.Top, Math.Max(0, w - s.Horizontal), Math.Max(0, h - s.Top - bottom));
        }
    }

    private void LayOutRoot()
    {
        var area = RootArea;
        _layoutEngine.PerformLayout(_root!, area.X, area.Y, area.Width, area.Height);
    }

    private void OnPlatformSafeAreaChanged()
    {
        var source = (ISafeAreaSource)PlatformWindow;
        var now = source.SafeArea;
        float keyboard = source.KeyboardInset;
        bool safeAreaChanged = now != _safeArea, keyboardChanged = keyboard != _keyboardInset;
        if (!safeAreaChanged && !keyboardChanged) return;
        if (keyboardChanged && keyboard > _keyboardInset) _revealAboveKeyboard = true;
        // The keyboard went away with text input still armed: the system put it away
        // (ResolveTextInput).
        if (keyboardChanged && keyboard <= 0 && _keyboardInset > 0 && _armedTextInput is not null)
        {
            _keyboardPutAway = true;
            _textInputOpenFor = null;   // on a D-pad, OK opens it again
        }
        _safeArea = now;
        _keyboardInset = keyboard;
        if (_root is not null)
        {
            _root.MarkLayoutDirty();
            _root.MarkPaintDirty();
        }
        // The overlays are kept inside the safe area and above the keyboard: laid out and placed
        // again, as at a new size of the window.
        for (int i = 0; i < _overlays.Count; i++)
        {
            _overlays[i].Content.MarkLayoutDirty();
            _overlays[i].WindowResized = true;
            _overlays[i].RevealFocus = true;
        }
        if (safeAreaChanged) UnhandledExceptions.Call(SafeAreaChanged);
        if (keyboardChanged) UnhandledExceptions.Call(KeyboardInsetChanged);
    }

    /// <summary>
    /// Scrolls the focused element above the keyboard in each scroll view it is in, innermost
    /// first, with the part of each view the keyboard covers taken out of its viewport. Where the
    /// root is laid out above the keyboard (the default) no view reaches under it, and this is a
    /// plain scroll into view. A field taller than what is left shows its top.
    /// </summary>
    private void RevealFocusAboveKeyboard()
    {
        if (_keyboardInset <= 0 || FocusedElement is not { Layout: var layout } focused) return;
        float keyboardTop = PlatformWindow.LayoutHeight - _keyboardInset;
        var box = layout.AbsoluteBorderBox;
        // Layout is unscrolled: the inner views' offsets, as the walk passes them, are where the
        // field sits in each outer view's content.
        float innerOffset = 0;
        for (var parent = focused.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is not ScrollViewElement view) continue;
            var content = view.Layout.AbsoluteContentBox;
            float hidden = Math.Max(0, view.WindowContentBox.Bottom - keyboardTop);
            float shown = content.Height - hidden;
            if (shown > 0 && !view.InHeader(focused))
                view.ScrollRangeIntoView(box.Y - innerOffset - content.Y, Math.Min(box.Height, shown) + hidden);
            innerOffset += view.ScrollOffsetY;
        }
    }

    /// <summary>An overlay's place moved inside the safe area and above the keyboard, when there is
    /// either and the overlay fits; otherwise as given, so nothing changes on the desktop.</summary>
    private (float X, float Y) InsideSafeArea(float x, float y, float width, float height)
    {
        if (_safeArea == default && _keyboardInset == 0) return (x, y);
        var s = _safeArea;
        float right = PlatformWindow.LayoutWidth - s.Right, bottom = PlatformWindow.LayoutHeight - Math.Max(s.Bottom, _keyboardInset);
        if (width <= right - s.Left) x = Math.Clamp(x, s.Left, right - width);
        if (height <= bottom - s.Top) y = Math.Clamp(y, s.Top, bottom - height);
        return (x, y);
    }

    /// <summary>
    /// Sets the smallest size the user may resize the window to, in
    /// density-independent (layout) units. Pass 0 for a dimension to leave it
    /// unconstrained. It grows with the desktop's text size, and is never larger than
    /// the screen the window is on.
    /// </summary>
    public void SetMinimumSize(int width, int height) => PlatformWindow.SetMinimumSize(width, height);

    /// <summary>
    /// Sets the window/taskbar icon from an image file (PNG etc.). On Windows
    /// the exe's embedded .ico usually already covers the taskbar; on Linux this
    /// is how the window manager gets an icon. No-op when the file is missing or
    /// can't be decoded — a broken icon shouldn't stop the app from starting.
    /// </summary>
    public void SetIcon(string path)
    {
        if (!File.Exists(path)) return;
        using var bitmap = SkiaSharp.SKBitmap.Decode(path);
        if (bitmap is null) return;

        // SKColor is unpremultiplied; repack to the byte-order RGBA SDL expects.
        var colors = bitmap.Pixels;
        var rgba = new byte[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            var c = colors[i];
            rgba[i * 4 + 0] = c.Red;
            rgba[i * 4 + 1] = c.Green;
            rgba[i * 4 + 2] = c.Blue;
            rgba[i * 4 + 3] = c.Alpha;
        }
        PlatformWindow.SetIcon(bitmap.Width, bitmap.Height, rgba);
    }

    /// <summary>Thickness (in density-independent units) of the invisible resize border for borderless windows.</summary>
    public int ResizeBorderWidth
    {
        get => _resizeBorderWidth;
        set { _resizeBorderWidth = value; if (_chrome is not null) _chrome.ResizeBorderDip = value; }
    }
    private int _resizeBorderWidth = 6;

    /// <summary>
    /// Which edges a borderless window can be resized from. Corners are enabled
    /// whenever both adjacent edges are. Defaults to all four edges; set it to
    /// <see cref="ResizeEdges.SidesAndBottom"/> to drop top-edge resize when a
    /// custom title bar sits flush against the top. On Windows this drives the
    /// native frame's resize hit-testing; elsewhere the SDL hit-test path.
    /// </summary>
    public ResizeEdges ResizableEdges
    {
        get => _resizableEdges;
        set { _resizableEdges = value; if (_chrome is not null) _chrome.ResizableEdges = value; }
    }
    private ResizeEdges _resizableEdges = ResizeEdges.All;

    public Theme? ActiveTheme => Application.Theme;

    public event Action? Closed;

    /// <summary>
    /// Raised for every key pressed in the window, before it goes anywhere: before a dialog, a
    /// menu or the focused element has it, and before Tab moves the focus. For keys that belong to
    /// the whole window whatever holds the keyboard, as a "lock now" shortcut: a key handler on
    /// the root never sees a key typed in a dialog, whose content is not under the root
    /// (docs/FOCUS.md). Only DevTools' F11 and F12 come first.
    /// <para><see cref="ElementEvent.StopPropagation"/> ends the key here: nothing else sees it,
    /// the text it would type is not typed, and a Tab does not move the focus. Its release still
    /// comes, as a <see cref="KeyUpEvent"/> to the focused element. The event's target is null.</para>
    /// </summary>
    public event Action<KeyDownEvent>? PreviewKeyDown;

    /// <summary>
    /// Raised for every input the user gives the window, before it is routed and whatever it
    /// reaches: a key, typed text, a pointer moving, pressing or releasing, a wheel turned, a drop.
    /// Nothing stops it, and it stops nothing. For an idle timeout: a handler on the root misses
    /// what goes into a dialog or a popover, whose content is not under the root. A pointer move
    /// raises it, so keep the handler to noting the time.
    /// </summary>
    public event Action? InputActivity;

    /// <summary>True from the first non-empty composition until it is committed or cancelled,
    /// text input is stopped, the keys leave a framework typing element (which ends its own
    /// composition), or the window becomes active again. Each key down says it too
    /// (<see cref="KeyDownEvent.IsComposing"/>).</summary>
    public bool IsComposing => _composing;

    // The text of a key PreviewKeyDown ended or a handler suppressed (KeyDownEvent.SuppressText),
    // which arrives next as text input and is not typed.
    private string? _previewStoppedText;

    /// <summary>
    /// Raised when the OS makes this window the foreground one — the user clicked it, or
    /// alt-tabbed back to it. Fires on the UI thread, once per activation.
    ///
    /// <para>This is the <em>window</em> becoming active, not an element taking keyboard
    /// focus (<see cref="Element.Focus"/>). Apps use it to re-check the world they left
    /// behind: a file another program may have changed while they were in the background,
    /// a folder that may have been written to, a clipboard that may have new contents.</para>
    /// </summary>
    public event Action? Activated;

    /// <summary>
    /// Raised when the window stops being the foreground one: the user clicked another window or
    /// application, or Alt+Tabbed away. On the UI thread, after the window's light-dismiss popups
    /// (a menu, a dropdown's list, a popover) have closed, as a native menu closes when its window
    /// loses the foreground. Not raised by a WinForms host, which cannot tell; a headless test
    /// raises it with <c>HeadlessWindow.Deactivate()</c>.
    /// </summary>
    public event Action? Deactivated;

    /// <summary>
    /// Raised after the window moved on the desktop: dragged by its title bar, snapped, maximized
    /// or restored, or placed by code (<see cref="Placement"/>, <see cref="MoveToMonitor"/>). On the
    /// UI thread, once a frame however many moves the platform reported, so a drag raises it about
    /// once a frame; read <see cref="Placement"/> for where the window is. A move onto a monitor at
    /// another scale raises <see cref="Resized"/> as well, and one onto another monitor
    /// <see cref="DisplayChanged"/>.
    /// <para>Not raised on Wayland, which tells a window nothing of its position, nor by a
    /// WinForms host. On Windows, while the person drags the title bar, the system runs the drag
    /// and the moves may arrive together when it ends.</para>
    /// </summary>
    public event Action? Moved;

    /// <summary>
    /// Raised when the window went to another display: dragged or snapped across, placed there by
    /// code, or left on another when its display was removed. On the UI thread, after
    /// <see cref="Moved"/> when both happened since the last frame. <see cref="Monitor"/> says which
    /// display it is on. Raised on Wayland too, where <see cref="Moved"/> is not; there
    /// <see cref="Monitor"/>, which reads the window's place, cannot follow it.
    /// </summary>
    public event Action? DisplayChanged;

    internal void RaiseMoved() => UnhandledExceptions.Call(Moved);

    internal void RaiseDisplayChanged() => UnhandledExceptions.Call(DisplayChanged);

    /// <summary>The window lost the foreground: its popups close, unless the DevTools inspector
    /// took it (<paramref name="keepPopups"/>), so a menu can be inspected while it is open.</summary>
    internal void RaiseDeactivated(bool keepPopups)
    {
        IsForeground = false;
        if (_accessibilityBridge.IsActive) _accessibilityBridge.NotifyWindowDeactivated();
        // An Alt held as the window lost the foreground (Alt+Tab) is let go elsewhere.
        SetMnemonicCues(false);
        // The click that would place it goes to another window now.
        CancelPointerHold();
        ForgetSentPresses();
        if (!keepPopups) DismissPopups();
        _a11yActivatedMs = -1;
        _a11yActivationHeld = false;
        UnhandledExceptions.Call(Deactivated);
    }

    /// <summary>Shows or hides the keyboard's cues, the mnemonics' underlines
    /// (<see cref="FocusManager.MnemonicCues"/>), redrawing the window when they change and it shows
    /// a mnemonic. A window that shows none draws nothing for a bare Alt, as for a bare Shift or
    /// Ctrl: every press and release of Alt drew a frame of the same pixels in every app (plan 17
    /// round 19). A label with a mnemonic that comes later draws its cue as it is drawn.</summary>
    private void SetMnemonicCues(bool show)
    {
        if (_focusManager.MnemonicCues == show) return;
        _focusManager.MnemonicCues = show;
        if (_focusManager.MnemonicsDrawn) _root?.MarkPaintDirty();
    }

    /// <summary>Whether the window is the foreground one, by the activations the platform reported.</summary>
    internal bool IsForeground { get; private set; }

    internal void RaiseActivated()
    {
        IsForeground = true;
        // A reader is told where the focus is as the window comes to the front, as a WPF or a WinForms
        // window tells it: a click on the window, or Alt+Tab to it, said nothing, or only the window. In
        // the accessibility phase this asks for, after whatever the activation changes.
        if (_accessibilityBridge.IsActive)
        {
            // A press whose release went to another window holds the move no longer.
            EndA11yPressHold();
            TellA11yActivation();
        }
        else _a11yActivatedMs = A11yClockMs;
        // An input method ends a composition when the window loses the keyboard, and no key reaches
        // an inactive window: whatever it was composing then is gone.
        _composing = false;
        UnhandledExceptions.Call(Activated);
    }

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

    // ──── Env-driven tracing (HULTUI_TRACE=<path>) ────
    // When set, recording starts at window creation and the trace is written to
    // the given path when the window is disposed. Lets benchmarks and automation
    // capture a full-session trace without needing the F11 hotkey (which requires
    // keyboard focus). F11 still works and takes precedence: pressing it stops
    // the env-driven recording and saves to the default path.
    private readonly string? _envTracePath = Environment.GetEnvironmentVariable("HULTUI_TRACE");

    internal Window(Application application, IPlatformWindow platformWindow)
    {
        Application = application;
        PlatformWindow = platformWindow;
        _chrome = platformWindow as IWindowChrome;
        _displayScale = platformWindow.DisplayScale;
        _pointerState = new PointerState(application.Platform.TimeProvider);
        if (!string.IsNullOrEmpty(_envTracePath))
            _tracer.StartRecording();
        _layoutEngine = new LayoutEngine(platformWindow.Surface.MeasureContext, _tracer);
        // Expose the surface's measure context as ambient state so Build()-time code
        // can measure text (sizing, budgeting, path collapse) without a layout pass.
        TextMeasure.Context = platformWindow.Surface.MeasureContext;
        Clipboard = platformWindow.Clipboard;
        FileDialogs = platformWindow.FileDialogs;
        TextInputHost = platformWindow.TextInputHost;
        _devTools = new DevToolsOverlay(_perf);
        _a11yObserver = new AccessibilityObserverAdapter(this);
        _inputHandler = InputHandler();
        PlatformWindow.InputReceived += _inputHandler;
        if (platformWindow is ISafeAreaSource safeArea)
        {
            _safeArea = safeArea.SafeArea;
            _keyboardInset = safeArea.KeyboardInset;
            safeArea.SafeAreaChanged += OnPlatformSafeAreaChanged;
        }

        if (platformWindow.Style == WindowStyle.Borderless && _chrome is { } chrome)
        {
            chrome.ResizeBorderDip = _resizeBorderWidth;
            chrome.ResizableEdges = _resizableEdges;

            if (chrome.UsesWindowsNativeFrame)
            {
                // Native Windows frame: Windows resizes/moves the window itself
                // via WM_NCHITTEST; it only needs to know the drag regions and the
                // maximize button (so it can show the Snap Layouts flyout).
                chrome.IsWindowDragPoint = IsWindowDragRegion;
                chrome.IsWindowMaximizePoint = IsWindowMaximizeRegion;
                chrome.GetWindowMaximizeButtonBounds = () => FindMaximizeButton()?.Layout.AbsoluteBorderBox;
                chrome.OnMaximizeButtonHover = SetMaximizeButtonHover;
            }
            else
                chrome.HitTestHandler = HandleWindowHitTest;
        }

        _focusManager.FocusChanged += OnFocusChanged;
        ArrowKeysMoveFocus = DefaultArrowKeysMoveFocus;
        _focusManager.TextInputChanged = () => ResolveTextInput();
        _focusManager.EnabledChanged = () => _enabledChanged = true;

        // Platform accessibility bridge: inactive until an AT probes. On
        // Windows this wires an SDL message hook for WM_GETOBJECT; on Linux
        // it attempts a connection to the AT-SPI bus. Either way it falls
        // back to NullAccessibilityBridge if the platform can't be reached.
        SetAccessibilityBridge(AccessibilityBridgeFactory.Create(this));

        // One-line graphics diagnostic: the renderer/driver/vsync config the
        // platform *actually* gave us. Cross-OS perf comparisons are meaningless
        // without it — a llvmpipe fallback, an unrequested MSAA framebuffer, or
        // a silently vsync'd swap all read as "slow rendering" in a trace.
        // Stamped into env-driven traces for the same reason (null headless).
        if (platformWindow.DescribeGraphics() is { } gfx)
        {
            string osDesc = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
            Console.WriteLine($"[HultUI] gfx: {gfx} os=\"{osDesc}\"");
            if (_tracer.IsRecording)
                _tracer.Annotate("Graphics", $"{gfx} os=\"{osDesc}\"");
        }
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

    /// <summary>Moves keyboard focus programmatically (same path as click/Tab focus).</summary>
    internal void SetFocus(Element? element) => _focusManager.SetFocus(element);

    /// <summary>
    /// Moves keyboard focus one step through the tree, exactly as Tab and Shift+Tab do
    /// — the focus ring is shown, a newly focused text element is given the clipboard, and
    /// after the next layout the element is scrolled into view in each scroll view it is in,
    /// by the least scroll. Returns false when focus did not move.
    /// </summary>
    /// <param name="forward">Tab order direction; false is Shift+Tab.</param>
    /// <param name="wrap">
    /// Whether the end of the tree returns to the other end. True is a window's
    /// behaviour, and the default, because Tab has nowhere else to go. A host embedding
    /// this tree in its own tab order passes false and reads the return value: false
    /// means the tree is exhausted and focus should leave for whatever the host has
    /// next.
    /// </param>
    public bool MoveFocus(bool forward, bool wrap = true)
    {
        if (FocusScope() is not { } scope) return false;
        // An overlay is a closed loop: there is no host tab order to hand over to from inside
        // a dialog, so its end always returns to its start.
        if (scope != _root) wrap = true;

        bool moved = forward
            ? _focusManager.MoveFocusNext(scope, wrap)
            : _focusManager.MoveFocusPrevious(scope, wrap);
        if (!moved) return false;

        // The element that took the focus has the clipboard: the move went through
        // OnFocusChanged, which hands it to text elements as they gain focus.
        _focusFromKeyboard = true;
        // Scrolled into view after the next layout, on every window, as a browser scrolls what Tab
        // focuses: Tab walked into a scroll view's hidden part and the typing went where nothing
        // showed it (Organizer's own-food editor). Read after the move, so a focus handler that
        // handed the focus on is followed to where it went.
        _revealFocusOf = _focusManager.FocusedElement;
        return true;
    }

    /// <summary>
    /// Whether the arrow keys move the focus, as a TV remote's D-pad does: an Up, Down, Left or Right
    /// with no modifier that nothing used (neither <see cref="ElementEvent.Handled"/> nor
    /// <see cref="ElementEvent.StopPropagation"/>) moves the focus to the nearest focusable element
    /// that way, and scrolls it into view. A window that does this also keeps the focus: something
    /// has it as soon as anything can take it, a focused element a rebuild replaces hands it to what
    /// is nearest where it was, and the focus ring shows without a key first.
    /// <para>On by default where a D-pad is how the device is navigated (an Android TV), off
    /// elsewhere. Controls keep the arrows they use; on a D-pad a slider leaves Up and Down, and a
    /// closed dropdown or date picker leaves them too, opening on Enter. docs/design/DPAD-FOCUS.md.</para>
    /// </summary>
    public bool ArrowKeysMoveFocus
    {
        get => _arrowKeysMoveFocus;
        set
        {
            if (_arrowKeysMoveFocus == value) return;
            _arrowKeysMoveFocus = value;
            _focusManager.ArrowKeysMoveFocus = value;
            _hasLastFocusBox = false;
            if (value) _focusFromKeyboard = true;
            _root?.MarkPaintDirty();
        }
    }

    /// <summary>The platform's default for <see cref="ArrowKeysMoveFocus"/>, read as each window is
    /// made: true on Android where the device is navigated by a D-pad and has no touch screen (a TV,
    /// a set-top box). <c>HultUIActivity</c> sets it before the app runs.</summary>
    internal static bool DefaultArrowKeysMoveFocus { get; set; }

    /// <summary>
    /// The platform's hook for <see cref="SetContentFrameRate"/>: the frame rate of the video a window
    /// shows over most of itself, null when none does. On Android <c>HultUIActivity</c> sets it and
    /// matches the display to the rate (a TV's mode, a phone's seamless rate); elsewhere nothing
    /// listens. docs/design/TV-VIDEO.md §5.
    /// </summary>
    internal static Action<double?>? ContentFrameRateChanged { get; set; }

    private Element? _contentRateOwner;
    private double? _contentRate;

    /// <summary>The frame rate this window last asked the platform to match, for the tests.</summary>
    internal double? ContentFrameRate => _contentRate;

    /// <summary>
    /// A video this window shows over most of itself plays at <paramref name="framesPerSecond"/>, or no
    /// longer (null). The last video to say a rate is the one matched; a null from any other is
    /// ignored, so a second, small player going away leaves the film's rate alone. A video that leaves
    /// by an exit that unmounts nothing is told (<see cref="ReleaseClaimsOfElementsNotShown"/>).
    /// </summary>
    internal void SetContentFrameRate(Element owner, double? framesPerSecond)
    {
        if (framesPerSecond is null)
        {
            if (!ReferenceEquals(owner, _contentRateOwner)) return;
            _contentRateOwner = null;
        }
        else _contentRateOwner = owner;
        if (_contentRate == framesPerSecond) return;
        _contentRate = framesPerSecond;
        ContentFrameRateChanged?.Invoke(framesPerSecond);
        (PlatformWindow as IFilmWindow)?.FilmFrameRateChanged(framesPerSecond);
    }

    private readonly HashSet<Element> _awakeOwners = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether a video asked this window to keep the display awake, for the tests.</summary>
    internal bool KeepsDisplayAwake => _awakeOwners.Count > 0;

    /// <summary>
    /// A film plays over most of this window (<paramref name="awake"/> true), or <paramref name="owner"/>
    /// no longer plays one. While any does, the platform keeps the display awake; once none does, the
    /// system's idle rules apply again, so a TV sleeps over a paused film and an editor lets the monitor
    /// sleep. docs/design/TV-VIDEO.md §7.
    /// </summary>
    internal void SetKeepsDisplayAwake(Element owner, bool awake)
    {
        bool before = _awakeOwners.Count > 0;
        if (awake) _awakeOwners.Add(owner);
        else _awakeOwners.Remove(owner);
        bool after = _awakeOwners.Count > 0;
        if (after != before) (PlatformWindow as IFilmWindow)?.KeepDisplayAwake(after);
    }

    /// <summary>The elements to tell when they leave the window by an exit that unmounts nothing
    /// (<see cref="IWindowClaimHost.TellWhenGone"/>): a combo box with a completion pending, a spinner
    /// or an indeterminate progress bar while it turns.</summary>
    private readonly HashSet<Element> _goneWatchers = new(ReferenceEqualityComparer.Instance);

    void IWindowClaimHost.TellWhenGone(Element owner, bool tell)
    {
        if (tell) _goneWatchers.Add(owner);
        else _goneWatchers.Remove(owner);
    }

    /// <summary>
    /// The elements that asked for a film's frame rate or the display kept awake, or to hear of their
    /// going, and are no longer shown, after an exit that unmounts nothing (<see cref="SetRoot"/>, an
    /// overlay's close): each is told (<see cref="IWindowClaimant.LeftWindow"/>), and what it did not
    /// take back goes. Held, such a video kept its whole tree, its player and the player's GPU renderer
    /// for the window's life, a TV at the film's rate and its display awake. Nothing when nothing asked.
    /// </summary>
    private void ReleaseClaimsOfElementsNotShown()
    {
        if (_goneWatchers.Count > 0)
        {
            List<Element>? left = null;
            foreach (var owner in _goneWatchers)
                if (!IsShownInWindow(owner)) (left ??= new()).Add(owner);
            if (left is not null)
                foreach (var owner in left)
                    if (_goneWatchers.Remove(owner)) (owner as IWindowClaimant)?.LeftWindow();
        }
        if (_contentRateOwner is { } rateOwner && !IsShownInWindow(rateOwner))
        {
            (rateOwner as IWindowClaimant)?.LeftWindow();
            SetContentFrameRate(rateOwner, null);
        }
        if (_awakeOwners.Count == 0) return;
        List<Element>? gone = null;
        foreach (var owner in _awakeOwners)
            if (!IsShownInWindow(owner)) (gone ??= new()).Add(owner);
        if (gone is null) return;
        foreach (var owner in gone)
        {
            (owner as IWindowClaimant)?.LeftWindow();
            SetKeepsDisplayAwake(owner, false);
        }
    }

    /// <summary>A bare arrow nothing used, with <see cref="ArrowKeysMoveFocus"/> on: the focus to the
    /// nearest element that way in the scope Tab walks, or to its first stop when nothing has it. False
    /// when nothing is that way.</summary>
    private bool MoveFocusInDirection(FocusDirection direction)
    {
        if (FocusScope() is not { } scope) return false;
        var focused = _focusManager.FocusedElement;
        // Through a text's links in the order they are read, as Android's own text does, then out of it.
        if (LinkNodes.MoveWithin(scope, focused, forward: direction is FocusDirection.Down or FocusDirection.Right))
        {
            _focusFromKeyboard = true;
            RevealInScrollViews(focused!);
            return true;
        }
        var next = focused is not null && OverlayIndexOf(focused) != -2 && Encloses(scope, focused)
            ? FocusTraversal.FindInDirection(scope, focused, direction)
            : FocusTraversal.FindFirstReachable(scope);
        return FocusByArrow(next, direction);
    }

    private bool FocusByArrow(Element? next, FocusDirection direction)
    {
        if (next is null) return false;
        _focusManager.SetFocus(next, direction is FocusDirection.Down or FocusDirection.Right
            ? FocusReason.Next : FocusReason.Previous);
        _focusFromKeyboard = true;
        RevealInScrollViews(next);
        return true;
    }

    /// <summary>An arrow key or a D-pad brings the focus in from a control of the host's at
    /// <paramref name="from"/>, in this window's coordinates: to the nearest element that way, or to the
    /// nearest of all when none is. False when nothing here takes the focus. <see cref="FocusEdge"/> is
    /// for Tab, which comes in at an end.</summary>
    internal bool FocusFrom(Rect from, KeyCode arrow) =>
        DirectionOf(arrow) is { } direction && FocusScope() is { } scope && FocusByArrow(
            FocusTraversal.FindInDirection(scope, from, direction) ?? FocusTraversal.FindNearest(scope, from), direction);

    /// <summary>
    /// A scroll key nothing used scrolls the view the focus is in, as in a browser: a page whose one link
    /// or button is at the top is read on with the keys, though Tab has nowhere further to go. In a field
    /// only the page keys do: the others are its caret's, also where the caret cannot move. False when
    /// nothing scrolled.
    /// </summary>
    private bool ScrollByUnusedKey(KeyDownEvent down, Element? target)
    {
        if (down.StopPropagation || down.Handled || down.IsComposing || _contextMenuElement is not null
            || target is null || !ReferenceEquals(target, _focusManager.FocusedElement) || !ScrollViewElement.IsScrollKey(down)
            || (down.TargetTakesText && down.Key is not (KeyCode.PageUp or KeyCode.PageDown)))
            return false;
        return ScrollViewElement.ScrollFrom(target, down.Key);
    }

    private static bool Encloses(Element outer, Element inner)
    {
        for (Element? e = inner; e is not null; e = e.Parent)
            if (ReferenceEquals(e, outer)) return true;
        return false;
    }

    /// <summary>The direction of a key down that is a bare arrow (CapsLock and NumLock aside), else null.</summary>
    private static FocusDirection? ArrowDirection(InputEvent.KeyInput key)
    {
        if ((key.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return null;
        return DirectionOf(key.KeyCode);
    }

    private static FocusDirection? DirectionOf(KeyCode key) => key switch
    {
        KeyCode.Up => FocusDirection.Up,
        KeyCode.Down => FocusDirection.Down,
        KeyCode.Left => FocusDirection.Left,
        KeyCode.Right => FocusDirection.Right,
        _ => null,
    };

    /// <summary>
    /// Scrolls <paramref name="element"/> into view in each scroll view it is in, innermost first, by
    /// the least scroll: down and, where the content is wider than the view, across. Layout is
    /// unscrolled, so the inner views' offsets, as the walk passes them, are taken off its place in
    /// each outer view's content (as <see cref="RevealFocusAboveKeyboard"/> does), and the sticky
    /// shifts and transforms of it and its ancestors are put on, as the renderer does: in a zoomed
    /// view the box is the one drawn. An element in a sticky one that is stuck is held in that view on
    /// that axis, and the view does not scroll for it: Tab to a button in a toolbar stuck at the top
    /// would otherwise take a long form back to its start. An <see cref="IRevealHost"/> on the way (a
    /// diagram that pans its camera) brings it into view its own way, and the walk goes on for the host.
    /// </summary>
    private static void RevealInScrollViews(Element element)
    {
        // Where the element is drawn, in the layout space of the element the walk is at: of a text with
        // links, the one the keyboard is on.
        var box = LinkNodes.Of(element) is { } links && links.BoxOf(links.Current) is { } link
            ? link : element.Layout.AbsoluteBorderBox;
        bool heldX = false, heldY = false;
        for (Element? e = element; e is not null; e = e.Parent)
        {
            if (!ReferenceEquals(e, element))
            {
                if (e is IRevealHost host && host.Reveal(element, box))
                {
                    RevealInScrollViews(e);
                    return;
                }
                if (e is ScrollViewElement view)
                {
                    var content = view.Layout.AbsoluteContentBox;
                    // A list's header is at the top of its viewport already: across only.
                    if (!heldY && !view.InHeader(element))
                        view.ScrollRangeIntoView(box.Y - content.Y, Math.Min(box.Height, content.Height));
                    if (!heldX && view.ContentWidth > content.Width)
                        view.ScrollRangeIntoViewHorizontal(box.X - content.X, Math.Min(box.Width, content.Width));
                    box = box.Translate(-view.ScrollOffsetX, -view.ScrollOffsetY);
                    heldX = heldY = false;
                }
            }
            // Out into its parent's space: its transform, then its sticky shift (which moves it against
            // the view outside it), as drawing applies them.
            if (e.HasTransform) box = Element.MapRect(box, e.TransformMatrix);
            if (e.PositionRead.Type == PositionType.Sticky)
            {
                var shift = e.StickyShift;
                box = box.Translate(shift.X, shift.Y);
                heldX |= shift.X != 0;
                heldY |= shift.Y != 0;
            }
        }
    }

    /// <summary>
    /// After the layout, the focus scrolled into view (<see cref="RevealInScrollViews"/>): on a
    /// D-pad whatever took it, however it did; on any window what a keyboard move gave it to
    /// (<see cref="MoveFocus"/>: Tab, Shift+Tab, <see cref="FocusEdge"/>), while it still has it. A
    /// press, <see cref="Element.Focus"/> and an overlay giving the focus back scroll nothing on
    /// their own: what was pressed is in view, and an app's choice or a return to where the user
    /// was keeps the scroll they left. docs/FOCUS.md, "Scrolled into view".
    /// </summary>
    private void RevealMovedFocus()
    {
        bool any = _revealFocus;
        var movedTo = _revealFocusOf;
        _revealFocus = false;
        _revealFocusOf = null;
        if (!any && movedTo is null) return;
        if (FocusedElement is not { } focused || OverlayIndexOf(focused) == -2) return;
        // A key's move is followed only while the focus is where it went: a press since then put it
        // on what the user pressed, which they can see.
        if (any || ReferenceEquals(focused, movedTo)) RevealInScrollViews(focused);
    }

    /// <summary>
    /// With <see cref="ArrowKeysMoveFocus"/> on, once a frame has laid out: notes where the focused
    /// element is, or, with nothing focused in the window, gives the focus to what is nearest where the
    /// last focused element was (a rebuild replaced it: a banner inserted above a button, a form
    /// swapped for a code), or to the scope's first stop when nothing had it. Nothing is chosen while
    /// nothing can take it (a page still loading): the next frame asks again.
    /// </summary>
    private void KeepFocus()
    {
        var focused = _focusManager.FocusedElement;
        if (FocusScope() is not { } scope) return;
        bool live = focused is not null && OverlayIndexOf(focused) != -2;
        if (live && Encloses(scope, focused!))
        {
            _lastFocusBox = focused!.WindowBorderBox;
            _hasLastFocusBox = true;
            return;
        }
        // Behind a modal overlay that opened without taking the focus: into it, at its first stop.
        // Otherwise the element that had it left: what is nearest where it was.
        var next = !live && _hasLastFocusBox
            ? FocusTraversal.FindNearest(scope, _lastFocusBox)
            : FocusTraversal.FindFirstReachable(scope);
        if (next is null) return;
        _focusManager.SetFocus(next);
        _lastFocusBox = next.WindowBorderBox;
        _hasLastFocusBox = true;
        RevealInScrollViews(next);
    }

    /// <summary>
    /// Gives focus to the first (or last) focusable element, for a host handing keyboard
    /// focus into an embedded tree. Returns false when nothing in the tree is focusable.
    /// </summary>
    public bool FocusEdge(bool first)
    {
        if (_root is null) return false;
        _focusManager.SetFocus(null);
        return MoveFocus(forward: first, wrap: true);
    }

    /// <summary>Drops keyboard focus, so no element keeps a caret or focus ring — what a
    /// host calls when its control loses focus to something else in the form.</summary>
    public void ClearFocus() => _focusManager.ClearFocus();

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
    /// What a framework typing element asks of the platform's text input for itself, read before
    /// any <see cref="Element.AcceptsTextInput"/>: a text box its kind (a masked one a password),
    /// a text area and the rich text editor several lines, a control that
    /// <see cref="Element.WantsTextInput"/> its <see cref="Element.WantedInputKind"/>. Null for
    /// anything else.
    /// </summary>
    private static (TextInputKind Kind, bool Multiline)? OwnTextInput(Element? element) => element switch
    {
        TextInputElement textInput => (textInput.RequestedInputKind, false),
        TextAreaElement or ITextServicesClient => (TextInputKind.Text, true),
        { WantsTextInput: true } => (element.WantedInputKind, false),
        _ => null,
    };

    /// <summary>
    /// Arms the platform's text input, and so a phone's keyboard, for the element the keys go to
    /// (<see cref="KeyTarget"/>): what a framework typing element asks for itself
    /// (<see cref="OwnTextInput"/>), else its own <see cref="Element.AcceptsTextInput"/>, else
    /// the nearest ancestor's. Run as the focus moves, as a request or a field's kind changes, as
    /// a modal overlay opens or closes and as the root is replaced. A request other than what is
    /// armed starts input at once; no request stops it at the end of the pass
    /// (<see cref="ApplyPendingTextInputStop"/>), so a move away and back within one pass makes
    /// no call.
    /// <para><paramref name="again"/> starts input even when it is what is armed: a field that
    /// already has the focus, pressed or clicked from an assistive tool. Android's Back puts the
    /// keyboard away with the field still focused, and with no focus move nothing asked for it
    /// again (a Galaxy S25: a tap or TalkBack's double tap on the field just left brought no
    /// keyboard; another field and back did).</para>
    /// <para>Once the keyboard went away with input armed, input is stopped before it is started
    /// again. From Android 16 Back goes to the keyboard's own back callback, past the app, so SDL is
    /// never told the keyboard is gone (its onKeyPreIme sees no Back): it keeps input on, and a start
    /// for a field of the same kind showed nothing (Android 17 on the S25; the emulator's 15 tells
    /// SDL).</para>
    /// <para>On a D-pad (<see cref="ArrowKeysMoveFocus"/>) input is armed only for the key target
    /// that a press or OK opened (<see cref="_textInputOpenFor"/>): a field the arrows reach waits
    /// for OK (<see cref="OpensKeyboardOnEnter"/>), as an Android TV's fields do. Asked at once, the
    /// TV's keyboard came up over the page and took the D-pad.</para>
    /// </summary>
    private void ResolveTextInput(bool again = false)
    {
        var target = KeyTarget();
        bool moved = !ReferenceEquals(target, _textInputTarget);
        // Leaving a framework typing element ends its composition. The text boxes and the editor
        // cancel theirs on blur, which may never come back as an event; the terminal and the web
        // view do not cancel, so the window does.
        if (_composing && moved && OwnTextInput(_textInputTarget) is not null)
        {
            if (_textInputTarget is not (TextInputElement or TextAreaElement or ITextServicesClient))
                TextInputHost.ClearComposition();
            _composing = false;
        }
        _textInputTarget = target;
        // A password manager follows the focus through the fields (Window.Autofill.cs).
        if (moved) AutofillFocusMoved(target);

        // A framework typing element's own kind wins: a password field is never armed as text. A
        // read-only text area or editor copies, and takes no typing: no input, so no keyboard (a
        // phone showed its keyboard for the Fluent sample's read-only Markdown box, a Galaxy S25).
        var wanted = OwnTextInput(target);
        bool readOnly = wanted is not null && !target!.TakesTypedText;
        // Nor does a disabled element, while one above it that asks still hears what is typed.
        var from = target?.NearestEnabled;
        if (readOnly || !ReferenceEquals(from, target)) wanted = null;
        Element? owner = null;
        for (var e = from; !readOnly && wanted is null && e is not null; e = e.Parent)
        {
            if (e.AcceptsTextInput is { } asked)
            {
                wanted = (asked, false);
                owner = e;
            }
        }
        if (_arrowKeysMoveFocus && !ReferenceEquals(target, _textInputOpenFor))
        {
            wanted = null;
            owner = null;
        }
        // Null whenever a framework typing element is the target: it places the candidate window
        // at its own caret.
        _textInputOwner = owner;

        if (wanted is not { } request)
        {
            _keyboardPutAway = false;
            if (_armedTextInput is not null) _textInputStopPending = true;
            return;
        }
        _textInputStopPending = false;
        // Only a press or a move of the keys brings a put-away keyboard back: an overlay closing,
        // a new root or a request changed elsewhere does not.
        if (_keyboardPutAway && (again || moved))
        {
            _keyboardPutAway = false;
            _composing = false;
            TextInputHost.StopTextInput();
            again = true;
        }
        bool started = false;
        if (again || _armedTextInput != request)
        {
            // A switch restarts the input method, which drops a composition.
            if (_armedTextInput != request) _composing = false;
            TextInputHost.StartTextInput(request.Kind, request.Multiline);
            _armedTextInput = request;
            started = true;
        }
        // The keyboard's copy of the field (Window.TextInputSync.cs), after the start: a start for another
        // kind of field may make a new input connection, which reads what it was told.
        SyncTextInputOnStart(target, started);
        PushTextInputArea();
    }

    /// <summary>A stop <see cref="ResolveTextInput"/> left for the end of the pass, made now:
    /// <see cref="Application"/> calls it once per pass, after rendering.</summary>
    internal void ApplyPendingTextInputStop()
    {
        if (!_textInputStopPending) return;
        _textInputStopPending = false;
        if (_composing)
        {
            TextInputHost.ClearComposition();
            _composing = false;
        }
        TextInputHost.StopTextInput();
        _armedTextInput = null;
        _textInputOwner = null;
        ForgetTextInputSync();
    }

    /// <summary>Places the input method's candidate window at the <see cref="Element.TextInputArea"/>
    /// of the element whose request armed text input, or its content box: as it arms, and after
    /// each layout, so it follows scrolling and an overlay's place.</summary>
    private void PushTextInputArea()
    {
        if (_textInputOwner is not { IsDetached: false } owner || _textInputStopPending) return;
        var box = owner.WindowContentBox;
        var area = owner.TextInputArea is { } inBox
            ? new Rect(box.X + inBox.X, box.Y + inBox.Y, inBox.Width, inBox.Height)
            : box;
        TextInputHost.SetInputArea(area, 0);
    }

    // What the window armed (ResolveTextInput): the kind and lines of the last start; null while stopped.
    private (TextInputKind Kind, bool Multiline)? _armedTextInput;
    // No request: input stops at the end of the pass (ApplyPendingTextInputStop), unless one comes back.
    private bool _textInputStopPending;
    // The element whose AcceptsTextInput armed input; its TextInputArea places the candidate window.
    private Element? _textInputOwner;
    // The key target of the last resolution, to tell when the keys leave a framework typing element.
    private Element? _textInputTarget;
    // True while the input method shows a composition (a non-empty TextEditingInput).
    private bool _composing;

    // The keyboard went away while a field had the focus (OnPlatformSafeAreaChanged): the next start
    // stops input first.
    private bool _keyboardPutAway;

    // What a press, OK or a focus move other than a D-pad's opened text input for, until the focus moves
    // on or its keyboard is put away: on a D-pad input is armed only for this (ResolveTextInput), and
    // OK on a focused field opens its keyboard while this is not that field, and is the field's own
    // Enter (a submit) while it is.
    private Element? _textInputOpenFor;

    /// <summary>OK (Enter) on a D-pad, on a focused field whose keyboard is not open: it opens the
    /// keyboard, and the field does not take it as its own Enter. docs/design/DPAD-FOCUS.md §3.</summary>
    private bool OpensKeyboardOnEnter(InputEvent.KeyInput key)
    {
        if (!_arrowKeysMoveFocus || key.KeyCode is not (KeyCode.Enter or KeyCode.NumpadEnter)
            || (key.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0)
            return false;
        if (_focusManager.FocusedElement is not { TakesTypedText: true, IsEffectivelyEnabled: true } field
            || ReferenceEquals(field, _textInputOpenFor) || !ReferenceEquals(KeyTarget(), field))
            return false;
        _textInputOpenFor = field;
        ResolveTextInput(again: true);
        return true;
    }

    /// <summary>A field that already has the focus, pressed or clicked from an assistive tool: its
    /// keyboard is asked for again (<see cref="ResolveTextInput"/>).</summary>
    internal void TextInputAgain(Element element)
    {
        if (!ReferenceEquals(_focusManager.FocusedElement, element)) return;
        _textInputOpenFor = element;
        ResolveTextInput(again: true);
    }

    private void OnFocusChanged(Element? element)
    {
        // The ring is the window's own drawing, so no element of the tree asks for the frame that
        // moves it. Input brings one anyway; a focus moved from a callback or a timer does not.
        if (_focusRingDrawn || element is { ShowsFocusVisual: true } || LinkNodes.Of(element) is not null)
            _root?.MarkPaintDirty();

        // Where the focus is now, for KeepFocus should a rebuild take the element before the frame
        // ends: a key moved it since the last frame noted it.
        if (_arrowKeysMoveFocus && element is not null)
        {
            _lastFocusBox = element.WindowBorderBox;
            _hasLastFocusBox = true;
            // Scrolled into view after the next layout, however it took the focus: an app's own choice
            // (a series page's first season) sat half under the screen's edge on a TV.
            _revealFocus = true;
        }

        UpdateTooltipFocus(element);

        // A selectable label copies through the window's clipboard too, however it took the focus:
        // Tab and a press handed it over, but Element.Focus() and a reader's focus request did not,
        // and Ctrl+C and the menu's Copy copied nothing. It takes no text input (the chain below).
        if (element is TextElement { Selectable: true } label)
            label.Clipboard = Clipboard;

        switch (element)
        {
            case TextInputElement textInput:
                textInput.Clipboard = Clipboard;
                textInput.TextInputHost = TextInputHost;
                break;
            case TextAreaElement textArea:
                textArea.Clipboard = Clipboard;
                textArea.TextInputHost = TextInputHost;
                break;
            case ITextServicesClient client:
                client.Clipboard = Clipboard;
                client.TextInputHost = TextInputHost;
                break;
        }
        // On a D-pad a field the keyboard's arrows reach waits for OK before its keyboard comes up; a
        // press (a mouse on a TV, a finger) still asks at once.
        _textInputOpenFor = !_arrowKeysMoveFocus || !_focusFromKeyboard ? element : null;
        ResolveTextInput();

        // Focus moved to another field while the keyboard is up (Next, a tap on a field under it):
        // the new one is scrolled above it after the next layout.
        if (_keyboardInset > 0 && element is not null && element.TakesTypedText)
        {
            _revealAboveKeyboard = true;
            element.MarkPaintDirty();
        }

        if (_accessibilityBridge.IsActive)
        {
            var (previous, focused) = MoveA11yFocus(element);
            // While an open menu holds the reader's focus, the bridge hears where the element focus is
            // when the menu closes (UpdateA11yMenuFocus): a command chosen from a menu bar's menu gives
            // the focus back to what had it before the bar, and the bar in between is no stop to tell.
            if (_a11yMenuFocus is null) TellA11yFocus(focused, previous);
        }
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
            DropdownElement dropdown => dropdown.OpenList,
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
    /// Changes of a few nodes' own properties, told without a rebuild: a move of a list's selection
    /// (the selected state of the item nodes it changed is marked; a list whose items are served on
    /// demand has none, and its node takes the selection, and its items' number), of a text, its caret or its selection (its
    /// new version goes on its node), and a change of a leaf's own properties — a name, a description,
    /// an expanded state, a value, a toggle, a range — for which the leaf's node is made again and put
    /// in its place, all on the applied tree in place; then the bridge is handed those changes, which
    /// are what the next rebuild's diff would have reported, in its order (fd1655e made every list move
    /// force that rebuild; the rich text editor asked for one on every caret move; a keystroke in a
    /// text input, a check box's click and a range's refresh each built and diffed the whole tree for
    /// one node). The next diff compares against the patched tree, so it does not report them again.
    /// Whatever else changed is told on its own schedule: a scroll, or a label that moved others, by
    /// the coalesced layout refresh, as it always was. With <paramref name="withRanges"/>, the ranges
    /// waiting for their refresh are patched too. With <paramref name="deferred"/>, an overlay came or
    /// went in the frame: the changes are kept for its part's diff (<see cref="_a11yPatchedFirst"/>),
    /// which tells them first, as a build's diff would, instead of being handed over now.
    /// <para>False when something cannot be patched, and the tree must be rebuilt: no applied tree, an
    /// element with no node in it (mounted since, or a node only a rebuild would make), a list whose
    /// items are not its node's (<see cref="AccessibilityTreeBuilder.ItemSelectionChanges"/>), a node
    /// with no version of the text (<see cref="AccessibilityTreeBuilder.TextChanges"/>), an
    /// element that is not a leaf or changed in another way (<see cref="AccessibilityTreeBuilder.RemakeLeaf"/>),
    /// or a leaf's change while a focus move waits for its node. Nothing is marked then.</para>
    /// </summary>
    private bool TryPatchA11y(bool withRanges, bool deferred = false)
    {
        if (_previousA11yTree is not { } tree) return false;
        var targets = _a11yPatchTargets;
        var changes = _a11ySelectionChanges;
        var versions = _a11yTextVersions;
        var remade = _a11yRemade;
        var served = _a11yServed;
        var currents = _a11yCurrents;
        try
        {
            if (!AddPatchTargets(tree, _a11ySelectionMoved, A11yPatchKind.List)
                || !AddPatchTargets(tree, _a11yTextChanged, A11yPatchKind.Text)
                || !AddPatchTargets(tree, _a11yLeafChanged, A11yPatchKind.Leaf)
                || !AddPatchTargets(tree, _a11yOwnSelection, A11yPatchKind.Selected)
                || (withRanges && !AddPatchTargets(tree, _a11yRangeChanged, A11yPatchKind.Leaf)))
                return false;
            // A leaf's node would be the rebuild's to mark focused, and to tell the bridge of.
            if (_a11yPendingFocusId is not null && (_a11yLeafChanged.Count > 0 || withRanges)) return false;
            // In tree order, as a diff lists them.
            if (targets.Count > 1) SortByTreeOrder(targets);
            foreach (var target in targets)
            {
                var (node, element) = (target.Node, target.Element);
                switch (target.Kind)
                {
                    case A11yPatchKind.List:
                        if (!AccessibilityTreeBuilder.ItemSelectionChanges(node, (IAccessibleItemSource)element, changes, served, currents,
                                _a11yMaxEager))
                            return false;
                        break;
                    case A11yPatchKind.Selected when element is MenuBarElement || LinkNodes.Of(element) is not null:
                        // The title the keyboard is on (← →, no menu open): the bar's current item. Or the
                        // link it is on in a text.
                        if (!node.TracksCurrentItem) return false;
                        if (AccessibilityTreeBuilder.CurrentItemOf(element) is var title && title != node.CurrentItem)
                            currents.Add((node, title));
                        break;
                    case A11yPatchKind.Text:
                        if (element.AccessibleTextSource is not IVersionedAccessibleTextSource source
                            || !AccessibilityTreeBuilder.TextChanges(node, source, changes, out var next))
                            return false;
                        if (next is not null) versions.Add((node, next));
                        break;
                    case A11yPatchKind.Selected:
                        if (AccessibilityTreeBuilder.ResolveIsSelected(element) is not { } selected || node.IsSelected is null)
                            return false;
                        if (selected != node.IsSelected) changes.Add(new PropertyChange(node, AccessibilityProperties.IsSelected));
                        break;
                    default:
                        if (!AccessibilityTreeBuilder.RemakeLeaf(element, node, _focusManager, changes, out var made, out var version))
                            return false;
                        if (made is not null) remade.Add((target, made));
                        else if (version is not null) versions.Add((node, version));
                        break;
                }
            }
            foreach (var (node, version) in versions) node.ReplaceTextVersion(version);
            foreach (var (target, node) in remade)
                target.Node.Parent!.ReplaceChild(_a11yPaths[target.PathStart + target.PathLength - 1], node);
            foreach (var (node, count, selected) in served) node.ReplaceServedItems(count, selected);
            // No diff tells a current item: the bridge reads it again at the phase's end
            // (NotifyChangesApplied), after the patch below.
            foreach (var (node, current) in currents) node.ReplaceCurrentItem(current);
            if (currents.Count > 0) _a11yCurrentMoved = true;
            if (changes.Count == 0) return true;   // moved back: nothing to tell
            // With an overlay come or gone, told first in the diff of its part (TryRebuildOverlays).
            var patch = deferred ? null : A11yPatchDiff();
            foreach (var change in changes)
            {
                if (change.PropertyName == AccessibilityProperties.IsSelected)
                    change.Node.IsSelected = change.Node.IsSelected != true;
                if (patch is null) _a11yPatchedFirst.Add(change);
                else patch.PropertyChanged.Add(change);
            }
            if (patch is not null) _accessibilityBridge.ApplyPatchedProperties(patch, tree);
            return true;
        }
        finally
        {
            targets.Clear();
            _a11yPaths.Clear();
            changes.Clear();
            versions.Clear();
            remade.Clear();
            served.Clear();
            currents.Clear();
            _a11yLentDiff?.Clear();
        }
    }

    /// <summary>
    /// The cursor of each list of composite rows that moved (<see cref="_a11yCurrentRows"/>), on the applied
    /// tree's node of the list: the node of the row it is on, among the list node's children, written in
    /// place (<see cref="AccessibilityNode.ReplaceCurrentRow"/>), as a plain list's cursor move is, and read
    /// by the bridge once the frame's changes are told. Run last in the accessibility phase, so a row made
    /// again or scrolled in that the frame's walk or build put in the tree is found there. A row that is
    /// realized but not in the tree yet, or not realized yet (a move that scrolled to it, whose rows come
    /// with the layout refresh), leaves the reader's focus where it is: the refresh that brings the row in
    /// moves it (<see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>), so the focus event goes out on
    /// a node the reader can read. A list with no node in the tree is left to the tree that has one. A
    /// lookup down the list's ancestors and a scan of its rows a list moved; no tree is built.
    /// </summary>
    private void PatchA11yCurrentRows(AccessibilityNode tree)
    {
        try
        {
            foreach (var element in _a11yCurrentRows)
            {
                if (element is not IAccessibleItemSource rows || FindNodeDown(tree, element) is not { TracksCurrentRow: true } node)
                    continue;
                int row = AccessibilityTreeBuilder.CurrentRowOf(rows, node.Children);
                if (row == node.CurrentRow) continue;
                // Not found: the cursor's row is on its way into the tree (made again, or scrolled in and not
                // realized yet), unless the cursor is on nothing or its row has no node of its own.
                if (row < 0 && (uint)rows.CurrentIndex < (uint)rows.ItemCount
                    && (rows.RowOfItem(rows.CurrentIndex) is not { } realized || AccessibilityTreeBuilder.IsSemantic(realized)))
                    continue;
                node.ReplaceCurrentRow(row);
                _a11yCurrentMoved = true;
            }
        }
        finally
        {
            _a11yPaths.Clear();
        }
    }

    /// <summary>
    /// The rows a focus move opened and closed (<see cref="_a11yRowLists"/>), patched in the applied tree: in
    /// each list's node, found down its ancestors, the item whose row holds the focus now gets the row's nodes,
    /// built as a build builds them (<see cref="AccessibilityTreeBuilder.BuildOpenRow"/>), and every other item
    /// that had a row's nodes has none; the bridge is handed the nodes added and removed, as a build's diff
    /// lists them, and is told the focus on the node it waited for (<see cref="NotifyPendingA11yFocus"/>). A
    /// lookup down the list's ancestors, a scan of its items' nodes and the row's own nodes; no tree is built.
    /// Every such move built and diffed the whole window's tree with a reader: a click on a line of Vesper's
    /// reader, on a code line of Junction's Commit diff, a focus move from such a line back to the list.
    /// <para>False, writing nothing, when the tree must be built: a list that is the window's root or in an
    /// overlay (whose part is built on its own), has no node in the tree, or whose node's items are not its
    /// items now (in number, or served on demand: a row opening or closing crosses that, items made or
    /// taken away).</para>
    /// </summary>
    private bool TryPatchA11yOpenRows(AccessibilityNode tree)
    {
        var (added, removed, made) = (_a11yRowsAdded, _a11yRowsRemoved, _a11yRowsMade);
        try
        {
            foreach (var list in _a11yRowLists)
            {
                if (list is not IAccessibleItemSource { PublishesItemNodes: true } source || !IsUnderRoot(list)
                    || FindNodeDown(tree, list) is not { } node || !ReferenceEquals(node.ItemSource, source)
                    || node.IsVirtualItemContainer)
                    return false;
                var items = node.Children;
                int count = source.ItemCount;
                if (items.Count != count || count > _a11yMaxEager) return false;
                int open = AccessibilityTreeBuilder.OpenItemOf(list, source, _focusManager);
                for (int i = 0; i < count; i++)
                {
                    var item = items[i];
                    if (i == open || item.Children.Count == 0) continue;
                    // As a diff lists them: each subtree deepest first, its parent the item as it was.
                    var was = item.ChildrenStandIn();
                    var rows = item.Children;
                    for (int c = 0; c < rows.Count; c++) AccessibilityTreeBuilder.RemoveRecursive(removed, rows[c], was);
                    made.Add((item, []));
                }
                if (open < 0 || items[open].Children.Count != 0) continue;
                if (AccessibilityTreeBuilder.BuildOpenRow(_root!, list, source, _focusManager, _a11yMaxEager) is not { } nodes)
                    return false;
                if (nodes.Length == 0) continue;
                foreach (var row in nodes) AccessibilityTreeBuilder.AddRecursive(added, row, items[open]);
                made.Add((items[open], nodes));
            }
            foreach (var (item, children) in made) item.ReplaceChildren(children);
            if (added.Count > 0 || removed.Count > 0)
            {
                var diff = A11yPatchDiff();
                diff.Added.AddRange(added);
                diff.Removed.AddRange(removed);
                _accessibilityBridge.ApplyChanges(diff, tree);
            }
            NotifyPendingA11yFocus(tree);
            return true;
        }
        finally
        {
            added.Clear();
            removed.Clear();
            made.Clear();
            _a11yPaths.Clear();
            _a11yLentDiff?.Clear();
        }

        bool IsUnderRoot(Element element)
        {
            var top = element;
            while (top.Parent is { } parent) top = parent;
            return !ReferenceEquals(element, _root) && ReferenceEquals(top, _root);
        }
    }

    /// <summary>
    /// The diff a patch or a layout refresh made in place hands the bridge. For a bridge that is done
    /// with it when the call returns (<see cref="ITreeDiffBorrower"/>: the UIA and AT-SPI bridges),
    /// the window's own, empty, which the caller empties again after the call: a new one was four
    /// lists and the changes' array, about 280 bytes a keystroke, a check box's click or a list
    /// cursor's key. For any other bridge, a new one, which it may keep (the headless bridge records
    /// every diff it is handed).
    /// </summary>
    private TreeDiff A11yPatchDiff() =>
        _accessibilityBridge is ITreeDiffBorrower ? _a11yLentDiff ??= new TreeDiff() : new TreeDiff();

    /// <summary>Adds each element's node in the applied tree to <see cref="_a11yPatchTargets"/>, with
    /// its place in the tree. A leaf told twice (a number field's value and its range) is added once.
    /// A text whose leaf is made again in the frame (a field's placeholder changed with a keystroke) is
    /// left to the leaf, which tells its text with the rest, in a diff's order
    /// (<see cref="AccessibilityTreeBuilder.RemakeLeaf"/>). False when an element has no node there.</summary>
    private bool AddPatchTargets(AccessibilityNode tree, List<Element> elements, A11yPatchKind kind)
    {
        var targets = _a11yPatchTargets;
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (kind == A11yPatchKind.Leaf && IsLeafTarget(element)) continue;
            if (kind == A11yPatchKind.Text && _a11yLeafChanged.Contains(element)) continue;
            int start = _a11yPaths.Count;
            if (FindNodeDown(tree, element) is not { } node) return false;
            targets.Add(new A11yPatchTarget(node, element, kind, start, _a11yPaths.Count - start));
        }
        return true;

        bool IsLeafTarget(Element element)
        {
            foreach (var target in targets)
                if (target.Kind == A11yPatchKind.Leaf && ReferenceEquals(target.Element, element)) return true;
            return false;
        }
    }

    /// <summary>
    /// The node of <paramref name="element"/> in the applied tree, found down the element's ancestors
    /// from the root, and its place there, the child index at each step, added to
    /// <see cref="_a11yPaths"/>: each ancestor that has a node of its own (a semantic one) has it among
    /// the children of the node above, and the rest pass theirs up. So it looks only at the children of
    /// the nodes on the way, not at the whole tree. An element in an open overlay is found down from the
    /// overlay's node, a child of the root node after the root's own children (the overlay's content
    /// always has a node), and so is one in an overlay closed since the last frame, whose part that frame
    /// takes out (the focus leaving a closing palette's field). Null when the element has no node there:
    /// it is in neither tree (an overlay's closed before), or the tree was built otherwise than its
    /// ancestors say now (one that became semantic
    /// since, a row of a list whose items stand for its rows that does not hold the focus any more, a
    /// button whose name is the text inside, an overlay opened since), and a rebuild makes what it makes.
    /// A row's elements have their nodes under their item's, a child of the list's node at the item's
    /// index.
    /// </summary>
    private AccessibilityNode? FindNodeDown(AccessibilityNode tree, Element element)
    {
        var chain = _a11yChain;
        try
        {
            var top = element;
            while (top.Parent is { } parent)
            {
                chain.Add(top);
                top = parent;
            }
            var node = tree;
            if (!ReferenceEquals(top, _root))
            {
                int at = OverlayNodeIndex(tree, top);
                if (at < 0) at = ClosedOverlayNodeIndex(tree, top);
                if (at < 0) return null;
                _a11yNodesScanned += tree.Children.Count - at;
                _a11yPaths.Add(at);
                node = tree.Children[at];
            }
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var step = chain[i];
                if (step.Parent is IAccessibleItemSource { PublishesItemNodes: true } list)
                {
                    int item = list.ItemOfRow(step);
                    if ((uint)item >= (uint)node.Children.Count) return null;
                    _a11yNodesScanned++;
                    _a11yPaths.Add(item);
                    node = node.Children[item];
                }
                if (i > 0 && !AccessibilityTreeBuilder.IsSemantic(step)) continue;
                // By index: foreach over the interface boxes an enumerator.
                var children = node.Children;
                int found = -1;
                for (int c = 0; c < children.Count; c++)
                {
                    if (children[c].ElementId != step.Id) continue;
                    found = c;
                    break;
                }
                _a11yNodesScanned += found < 0 ? children.Count : found + 1;
                if (found < 0) return null;
                _a11yPaths.Add(found);
                node = children[found];
            }
            return node;
        }
        finally
        {
            chain.Clear();
        }
    }

    /// <summary>The open overlay a reader sees whose tree holds <paramref name="element"/>; null for
    /// the main tree, or an element in neither.</summary>
    private OverlayEntry? OverlayHolding(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (ReferenceEquals(top, _root)) return null;
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].IsHitTestable && ReferenceEquals(_overlays[i].Content, top)) return _overlays[i];
        return null;
    }

    /// <summary>Whether <paramref name="element"/> is in an open overlay a reader sees that opened
    /// since the applied tree was built, so no node of that tree is its.</summary>
    private bool InOverlayOpenedSince(Element element) => OverlayHolding(element) is { A11yOpened: true };

    /// <summary>Where, among the root node's children, the part of an overlay closed since the last
    /// frame whose content is <paramref name="content"/> still is in <paramref name="tree"/>; -1 when
    /// there is none.</summary>
    private int ClosedOverlayNodeIndex(AccessibilityNode tree, Element content)
    {
        if (!_a11yOverlaysClosed.Contains(content)) return -1;
        var children = tree.Children;   // by index: foreach over the interface boxes an enumerator
        for (int c = children.Count - 1; c >= 0; c--)
            if (children[c].ElementId == content.Id) return c;
        return -1;
    }

    /// <summary>Takes out of the frame's patch lists the elements in an open overlay whose part of the
    /// tree is built in this frame (<see cref="TryRebuildOverlays"/>), again or for the first time as it
    /// opened: its diff tells their changes, and a node mounted since has nothing to patch. And the
    /// elements in neither tree: one
    /// that told a change and was then taken out (a palette's "no matches" line as the list came
    /// back) has no node, and whatever took it out marked the tree it left for structure.</summary>
    private void DropPatchTargetsInStaleOverlays()
    {
        Drop(_a11ySelectionMoved);
        Drop(_a11yTextChanged);
        Drop(_a11yLeafChanged);
        Drop(_a11yOwnSelection);
        Drop(_a11yRangeChanged);

        void Drop(List<Element> elements)
        {
            for (int i = elements.Count - 1; i >= 0; i--)
            {
                int at = OverlayIndexOf(elements[i]);
                if (at == -2 || (at >= 0 && _overlays[at] is { IsHitTestable: true } overlay
                        && (overlay.A11yStale || overlay.A11yOpened)))
                    elements.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Builds again the part of the applied tree of each open overlay that changed since it was built
    /// (<see cref="OverlayEntry.A11yStale"/>: its children, its layout, its place, a scroll inside), puts
    /// it in place of the old part among the root node's children (one reference write each, as a
    /// leaf's patch), and hands the bridge the parts' diffs as one, in the overlays' order. A command
    /// palette's keystroke, which changes the list under the field, built the whole window's tree, in
    /// an app of a few thousand nodes for the palette's few hundred. An overlay opened since
    /// (<see cref="OverlayEntry.A11yOpened"/>) has its part built and put after the others, and one
    /// closed since has its part taken out (<see cref="SwapOverlayParts"/>), as a build makes the root
    /// node's children; the diff lists them as a build's diff would: what the frame's patches found
    /// first (<see cref="_a11yPatchedFirst"/>), the open parts' changes in their order, the new parts'
    /// nodes added, the closed parts' nodes removed last. Each opening and each closing built the whole
    /// window's tree: over Junction's History (1,114 nodes) a context menu's 14 nodes 101.7 KB to open
    /// and 99.0 to close, the palette's 55 106.5 and 99.0. The rest of the tree is the one applied, with
    /// whatever was patched into it; a change of it waits for its own refresh, as it would between
    /// rebuilds. False, building nothing, when the tree must be built whole
    /// (<see cref="CanRebuildOverlays"/>).
    /// </summary>
    private bool TryRebuildOverlays()
    {
        if (_previousA11yTree is not { } tree || !CanRebuildOverlays(tree)) return false;
        TreeDiff? diff = null;
        var (come, gone) = (_a11yPartsCome, _a11yPartsGone);
        try
        {
            if (_a11yPatchedFirst.Count > 0) Merged().PropertyChanged.AddRange(_a11yPatchedFirst);
            SwapOverlayParts(tree, come, gone);
            for (int i = 0; i < _overlays.Count; i++)
            {
                var overlay = _overlays[i];
                if (!overlay.IsHitTestable) continue;
                if (overlay.A11yOpened)
                {
                    // Built and put in place by the swap: all of it is new.
                    overlay.A11yOpened = false;
                    overlay.A11yStale = false;
                    continue;
                }
                if (!overlay.A11yStale) continue;
                overlay.A11yStale = false;
                int at = OverlayNodeIndex(tree, overlay.Content);
                var part = AccessibilityTreeBuilder.Build(overlay.Content, _focusManager, overlay.X, overlay.Y, tree.ScrollOffset, _a11yMaxEager);
                AccessibilityOverlayPartsBuilt++;
                var partDiff = AccessibilityTreeDiffer.Diff(tree.Children[at], part);
                tree.ReplaceChild(at, part);
                if (partDiff.IsEmpty) continue;
                if (diff is null) diff = partDiff;
                else
                {
                    diff.Added.AddRange(partDiff.Added);
                    diff.Removed.AddRange(partDiff.Removed);
                    diff.Reordered.AddRange(partDiff.Reordered);
                    diff.PropertyChanged.AddRange(partDiff.PropertyChanged);
                }
            }
            // A build's diff lists the new parts after what changed in the parts there were, and the
            // parts gone after all of that.
            if (come.Count > 0) Merged().Added.AddRange(come);
            if (gone.Count > 0) Merged().Removed.AddRange(gone);
            if (diff is { IsEmpty: false }) _accessibilityBridge.ApplyChanges(diff, tree);
        }
        finally
        {
            _a11yPatchedFirst.Clear();
            come.Clear();
            gone.Clear();
            _a11yLentDiff?.Clear();
        }
        _a11yFocusElement = _focusManager.FocusedElement;
        NotifyPendingA11yFocus(tree);
        return true;

        TreeDiff Merged() => diff ??= A11yPatchDiff();
    }

    // The nodes of the parts put in the tree for the overlays opened since the last frame, and of those
    // taken out for the ones closed (SwapOverlayParts), kept for the diff and emptied after it.
    private readonly List<AddedNode> _a11yPartsCome = [];
    private readonly List<RemovedNode> _a11yPartsGone = [];

    /// <summary>
    /// Whether the open overlays' parts can be built on their own (<see cref="TryRebuildOverlays"/>):
    /// as <see cref="CanSwapOverlayParts"/> says, and a focus move onto an element with no node waits
    /// for the tree that has one, which a part built here has only when the element is in it.
    /// </summary>
    private bool CanRebuildOverlays(AccessibilityNode tree) =>
        CanSwapOverlayParts(tree) && (_a11yPendingFocusId is not { } pending || (_focusManager.FocusedElement is { } focused
            && focused.Id == pending && OverlayHolding(focused) is { A11yStale: true } or { A11yOpened: true }));

    /// <summary>
    /// Whether the parts of the overlays opened or closed since the last frame can be put in the applied
    /// tree or taken out of it on their own (<see cref="SwapOverlayParts"/>): each overlay a reader sees
    /// has a part there but one opened since, which has none, and no overlay closed since is open again
    /// (with the content it closed with: a build diffs its old part against its new).
    /// </summary>
    private bool CanSwapOverlayParts(AccessibilityNode tree)
    {
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsHitTestable: true } overlay && (OverlayNodeIndex(tree, overlay.Content) < 0) != overlay.A11yOpened)
                return false;
        foreach (var content in _a11yOverlaysClosed)
            if (OverlayHolding(content) is not null) return false;
        return true;
    }

    /// <summary>
    /// Takes the parts of the overlays closed since the last frame out of the root node's children and
    /// puts the parts of those opened since, built now, after the rest, in their order: one new array,
    /// written once (a reader on another thread walks the old children or the new, each whole). As a
    /// diff lists them: each new part's nodes go to <paramref name="come"/>, the part's own first; the
    /// nodes taken out to <paramref name="gone"/> in the tree's order, each subtree deepest first, with a
    /// stand-in for the root node as it was as their parent. Returns the children the root node had, or
    /// null when nothing came or went.
    /// </summary>
    private AccessibilityNode[]? SwapOverlayParts(AccessibilityNode tree, List<AddedNode> come, List<RemovedNode> gone)
    {
        var children = tree.Children;
        int kept = 0, opened = 0;
        for (int c = 0; c < children.Count; c++)
            if (!IsClosedPart(children[c])) kept++;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsHitTestable: true, A11yOpened: true }) opened++;
        if (kept == children.Count && opened == 0) return null;
        var was = tree.ChildrenStandIn();
        var next = new AccessibilityNode[kept + opened];
        int n = 0;
        for (int c = 0; c < children.Count; c++)
        {
            var child = children[c];
            if (!IsClosedPart(child)) next[n++] = child;
            else AccessibilityTreeBuilder.RemoveRecursive(gone, child, was);
        }
        for (int i = 0; i < _overlays.Count; i++)
        {
            if (_overlays[i] is not { IsHitTestable: true, A11yOpened: true } overlay) continue;
            var part = AccessibilityTreeBuilder.Build(overlay.Content, _focusManager, overlay.X, overlay.Y, tree.ScrollOffset, _a11yMaxEager);
            AccessibilityOverlayPartsBuilt++;
            next[n++] = part;
            AccessibilityTreeBuilder.AddRecursive(come, part, tree);
        }
        tree.ReplaceChildren(next);
        return was.ChildArray;

        bool IsClosedPart(AccessibilityNode node)
        {
            foreach (var content in _a11yOverlaysClosed)
                if (node.ElementId == content.Id) return true;
            return false;
        }
    }

    /// <summary>
    /// A coalesced layout refresh, or a frame whose elements' children changed, without a tree: the
    /// elements are walked against the applied tree by the builder's rules
    /// (<see cref="AccessibilityTreeBuilder.TryRefreshInPlace"/>), and what a build would make otherwise
    /// is written in place — a box moved in its scroll views' content, a node gone out of view or come
    /// into it, a scroll view's offset and geometry, a node whose own properties changed (made again, as
    /// a leaf's patch makes it, with its children carried over when it has them), a node's children
    /// added, gone or in another order (only the new ones built) — and the bridge is handed the changes
    /// the build's diff would have reported, in its order: as patched properties, or, with nodes added
    /// or removed, as that diff. A pure scroll writes one offset and the offscreen states: each wheel
    /// turn over a 1,000-row list built and diffed 3,001 nodes, and a reader walking a list at its own
    /// pace one tree per key; a row a key made again in a composite list built and diffed the whole
    /// window's tree, and so did a pane renamed after its folder. Whatever a list's selection, a caret
    /// or a leaf told since is in that, as it is in a build's diff. False, writing nothing, when a build
    /// would make another tree than that (a described node or a list's item with children whose own
    /// properties changed, a list whose items cross the number served on demand, a change no diff
    /// tells), and the tree is built then, as it always was. An overlay opened or closed since the last
    /// frame has its part put in or taken out first (<see cref="SwapOverlayParts"/>), and the walk takes
    /// the tree with the parts there are now; its nodes go in the walk's diff after the walk's own, as in
    /// a build's. When the walk then cannot be made in place, the root node gets its children back.
    /// </summary>
    private bool TryRefreshA11yInPlace()
    {
        if (_previousA11yTree is not { } tree || AccessibilityBuildsEveryRefresh) return false;
        if (_a11yRefreshSkips > 0)
        {
            _a11yRefreshSkips--;
            AccessibilityLayoutRefreshesSkipped++;
            return false;
        }
        if (_a11yOverlaysCameOrWent && !CanSwapOverlayParts(tree)) return false;
        var refresh = _a11yRefresh;
        var parts = _a11yOverlayParts;
        var (come, gone) = (_a11yPartsCome, _a11yPartsGone);
        try
        {
            var before = _a11yOverlaysCameOrWent ? SwapOverlayParts(tree, come, gone) : null;
            for (int i = 0; i < _overlays.Count; i++)
                if (_overlays[i] is { IsHitTestable: true } overlay) parts.Add((overlay.Content, overlay.X, overlay.Y));
            // While the window's size moves (a structure walk during a live resize: rows coming into view, a
            // path trail dropping a segment), the kept nodes' moves wait for the layout refresh made once the
            // size rests (A11yLayoutRested), which tells each of them once (_a11yMovesHeld). Each walk of a
            // Vesper drag told every node it moved, 106–139 BoundingRectangle raises a walk in a real window.
            refresh.HoldMoves = A11yClockMs - _lastA11ySizeMs < A11yCoalesceMs;
            if (!AccessibilityTreeBuilder.TryRefreshInPlace(tree, _root!, parts, _focusManager, refresh, _a11yMaxEager))
            {
                if (before is not null) tree.ReplaceChildren(before);
                AccessibilityLayoutRefreshMismatch = refresh.Mismatch;
                _a11yRefreshSkips = (1 << Math.Min(++_a11yRefreshFailures, 4)) - 1;
                return false;
            }
            _a11yRefreshFailures = 0;
            refresh.Apply();
            if (refresh.MovesHeld) _a11yMovesHeld = true;
            if (refresh.Currents.Count > 0 || refresh.CurrentRows.Count > 0) _a11yCurrentMoved = true;
            AccessibilityLayoutRefreshesInPlace++;
            if (refresh.Structural || come.Count > 0 || gone.Count > 0)
            {
                // What a build's diff would be, of the tree that is that build now: the bridge takes
                // the nodes added and lets go of those removed, as it does for a build.
                AccessibilityStructureRefreshesInPlace++;
                var diff = A11yPatchDiff();
                diff.Added.AddRange(refresh.Added);
                diff.Added.AddRange(come);
                diff.Removed.AddRange(refresh.Removed);
                diff.Removed.AddRange(gone);
                diff.Reordered.AddRange(refresh.Reordered);
                diff.PropertyChanged.AddRange(refresh.Changes);
                _accessibilityBridge.ApplyChanges(diff, tree);
            }
            else if (refresh.Changes.Count > 0)
            {
                var patch = A11yPatchDiff();
                patch.PropertyChanged.AddRange(refresh.Changes);
                _accessibilityBridge.ApplyPatchedProperties(patch, tree);
            }
            _a11yFocusElement = _focusManager.FocusedElement; // what the walk compared against
            NotifyPendingA11yFocus(tree);
            return true;
        }
        finally
        {
            refresh.Clear();
            parts.Clear();
            come.Clear();
            gone.Clear();
            _a11yLentDiff?.Clear();
        }
    }

    /// <summary>A layout refresh came due and told everything, as of <paramref name="nowMs"/>: built
    /// a tree, or brought the applied one up to date in place. It tells a range's value as it is now,
    /// and the open overlays' parts, too.</summary>
    private void A11yRefreshed(long nowMs)
    {
        if (_a11yRangeRefreshPending)
        {
            _a11yRangeRefreshPending = false;
            _lastA11yRangeMs = nowMs;
        }
        _a11yRangeChanged.Clear();
        _a11yLayoutRefreshPending = false;
        _a11yOverlayRefreshPending = false;
        for (int i = 0; i < _overlays.Count; i++) _overlays[i].A11yStale = _overlays[i].A11yOpened = false;
        _lastA11yRebuildMs = nowMs;
        _lastA11yOverlayRebuildMs = nowMs;
    }

    /// <summary>Where, among the root node's children, the node of an open overlay a reader sees whose
    /// content is <paramref name="content"/> is in <paramref name="tree"/>; -1 when there is none.
    /// The overlays' nodes come last, in the order they opened, so the search starts at the end.</summary>
    private int OverlayNodeIndex(AccessibilityNode tree, Element content)
    {
        bool open = false;
        for (int i = _overlays.Count - 1; i >= 0 && !open; i--)
            open = _overlays[i].IsHitTestable && ReferenceEquals(_overlays[i].Content, content);
        if (!open) return -1;
        var children = tree.Children;   // by index: foreach over the interface boxes an enumerator
        for (int c = children.Count - 1; c >= 0; c--)
            if (children[c].ElementId == content.Id) return c;
        return -1;
    }

    /// <summary>Sorts the targets into the order of their nodes in the tree (an insertion sort: a
    /// frame has a few).</summary>
    private void SortByTreeOrder(List<A11yPatchTarget> targets)
    {
        for (int i = 1; i < targets.Count; i++)
        {
            var target = targets[i];
            int j = i - 1;
            for (; j >= 0 && ComparePlaces(targets[j], target) > 0; j--)
                targets[j + 1] = targets[j];
            targets[j + 1] = target;
        }
    }

    /// <summary>Which of two nodes comes first in the tree, from their child indices from the root: an
    /// ancestor before its descendants.</summary>
    private int ComparePlaces(in A11yPatchTarget a, in A11yPatchTarget b)
    {
        int common = Math.Min(a.PathLength, b.PathLength);
        for (int k = 0; k < common; k++)
        {
            int d = _a11yPaths[a.PathStart + k] - _a11yPaths[b.PathStart + k];
            if (d != 0) return d;
        }
        return a.PathLength - b.PathLength;
    }

    /// <summary>Finds the nodes of two elements in one walk of the whole tree, which stops once it
    /// has both. For what <see cref="FindA11yNodeDown"/> does not find.</summary>
    private bool FindNodes(AccessibilityNode node, ElementId? a, ElementId? b,
        ref AccessibilityNode? foundA, ref AccessibilityNode? foundB)
    {
        AccessibilityFocusNodesVisited++;
        if (a is { } ia && node.ElementId == ia) foundA = node;
        if (b is { } ib && node.ElementId == ib) foundB = node;
        if ((a is null || foundA is not null) && (b is null || foundB is not null)) return true;
        // By index: foreach over the interface boxes an enumerator per node.
        var children = node.Children;
        for (int i = 0; i < children.Count; i++)
            if (FindNodes(children[i], a, b, ref foundA, ref foundB)) return true;
        return false;
    }

    /// <summary>
    /// The node of <paramref name="element"/> in <paramref name="tree"/> (the applied tree, or the
    /// one just built): found down its ancestors, or, where that finds none, by a walk of the whole
    /// tree. Null when the element has none there (flattened out as a decorative container, not in
    /// the tree yet) or there is no tree.
    /// </summary>
    private AccessibilityNode? FindA11yNode(AccessibilityNode? tree, Element? element)
    {
        if (tree is null || element is null) return null;
        AccessibilityNode? node = FindA11yNodeDown(tree, element), none = null;
        if (node is null) FindNodes(tree, element.Id, null, ref node, ref none);
        return node;
    }

    /// <summary>
    /// The node of <paramref name="element"/> in <paramref name="tree"/>, found down its ancestors
    /// from the root as a patch finds its nodes (<see cref="FindNodeDown"/>): only the children of
    /// the nodes on the way are looked at, not the whole tree. Null when the element is null, or that
    /// way finds no node of it: it has none, or the tree was built otherwise than its ancestors say
    /// now (one taken out, moved, or semantic since, an overlay closed or opened since), which a walk
    /// of the whole tree is left to find. Leaves <see cref="_a11yPaths"/> as it found it.
    /// </summary>
    private AccessibilityNode? FindA11yNodeDown(AccessibilityNode tree, Element? element)
    {
        if (element is null) return null;
        int paths = _a11yPaths.Count;
        _a11yNodesScanned = 0;
        var node = FindNodeDown(tree, element);
        AccessibilityFocusNodesVisited += _a11yNodesScanned;
        _a11yPaths.RemoveRange(paths, _a11yPaths.Count - paths);
        // The root's own node is found without a look at it.
        return node is not null && node.ElementId == element.Id ? node : null;
    }

    public void SetRoot(Element root)
    {
        // The old tree is gone; anything held from it is a reference to a discarded element.
        // Releasing its host is what lets an element still animating in it (a looping
        // progress sweep) notice on its next tick — see Element.IsHosted.
        bool replaced = !ReferenceEquals(_root, root);
        if (_root is not null && replaced)
        {
            _root.OverlayHost = null;
            _rootsLeft.AddOrUpdate(_root, new RootLeft(_displayScale, _fontsChanges, _stringsChanges));
        }
        _root = root;
        if (replaced) MarkRootTaken(root);
        _maxButtonCache = null;
        _hoverMayBeStale = true;   // hover may be on the old tree: settled after the next frame
        // A wheel gesture latched to a scroller of the old tree lets go of it, and so of the tree.
        if (_wheelGesture.Latched is { } latched && !IsShownInWindow(latched)) _wheelGesture.Release();
        // A film of the old tree hears of no unmount: told here, it takes back its frame rate and the
        // display it kept awake, and the window lets go of it. So does a pending completion.
        ReleaseClaimsOfElementsNotShown();
        EndPicturesNotShown();
        SetScrollbarHover(null, default);
        root.OverlayHost = this;
        root.FocusManager = _focusManager;
        root.AccessibilityObserver = _a11yObserver;
        _previousA11yTree = null;
        _a11yFocusElement = null;   // of the old tree: the next one's build marks what it marks
        // With nothing focused the new root has the keys, and its request.
        ResolveTextInput();
    }

    internal Element? Root => _root;

    /// <summary>
    /// The roots <see cref="SetRoot"/> replaced, each with the display scale and the counts of font
    /// registrations (<see cref="FontsChanged()"/>) and of changes of language
    /// (<see cref="StringsChanged()"/>) at the time: a root set again is told what it
    /// missed. Weak, so a root the app drops goes as it would without this.
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Element, RootLeft> _rootsLeft = new();
    private sealed record RootLeft(float DisplayScale, int FontsChanges, int StringsChanges);
    private int _fontsChanges, _stringsChanges;

    /// <summary>
    /// <paramref name="root"/> is the root from now on. A tree drawn before comes back with its flags
    /// clear, so it is marked as a new tree comes from its builder: for style (the theme may have
    /// changed while it was out), layout (the window's size may have) and paint. Unmarked, nothing
    /// asked for a frame, and the window went on showing the tree it replaced until an input or a
    /// reader's frame happened to draw one. In a real GL window with accessibility off, the old tree
    /// was still on screen ten passes after the swap. A root this window let go of is also told of a
    /// display scale change it missed, as a resize tells the tree (a list's kept rows hold rasters cut
    /// for the old scale), of a font registration, as <see cref="FontsChanged()"/> tells it, and of another
    /// language (its components build again anyway, as they mount). A new tree is dirty throughout already, and these marks stop at its root.
    /// </summary>
    private void MarkRootTaken(Element root)
    {
        if (_rootsLeft.TryGetValue(root, out var left))
        {
            _rootsLeft.Remove(root);
            if (left.DisplayScale != _displayScale) TellDisplayScaleChanged(root);
            if (left.FontsChanges != _fontsChanges) FontsChanged(root);
            if (left.StringsChanges != _stringsChanges) StringsChanged(root);
        }
        root.MarkStyleDirty();
        root.MarkLayoutDirty();
        root.MarkPaintDirty();
    }

    /// <summary>
    /// True when the element is currently part of this window's live tree — reachable
    /// from the root by walking <see cref="Element.Parent"/>. A <see cref="Core.Reactivity.Ref{T}"/>
    /// keeps pointing at an element after a rebuild unmounts it, so a non-null ref is
    /// not proof the element is on screen; anything holding work for an element across
    /// frames (a deferred scroll, a focus) should check this before spending it.
    /// </summary>
    public bool IsInTree(Element element) => IsAttachedToRoot(element);

    /// <summary>
    /// The fonts changed under the tree (<see cref="Application.RegisterFont"/>): every element of
    /// the root's tree and the open overlays' is told (<see cref="Element.OnFontsChanged"/>) and
    /// measured and laid out again, since its kept measurements were made in the face its family
    /// name found before. Once per registration; nothing per frame.
    /// </summary>
    internal void FontsChanged()
    {
        _fontsChanges++;   // a root SetRoot took away is told when it comes back (MarkRootTaken)
        if (_root is not null) FontsChanged(_root);
        foreach (var overlay in _overlays)
            FontsChanged(overlay.Content);
    }

    private static void FontsChanged(Element element)
    {
        element.OnFontsChanged();
        element.MarkLayoutDirty();
        element.MarkPaintDirty();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) FontsChanged(children[i]);
    }

    /// <summary>
    /// The text HultUI shows by itself is in another language (<see cref="Strings.Use"/>): after the
    /// components built again (<see cref="Application.RebuildAll"/>), every element of the root's tree and
    /// the open overlays' is told (<see cref="Element.OnStringsChanged"/>), measured and laid out again,
    /// and the accessibility tree is built again, since any name in it may be another.
    /// </summary>
    internal void StringsChanged()
    {
        _stringsChanges++;   // a root SetRoot took away is told when it comes back (MarkRootTaken)
        if (_root is not null) StringsChanged(_root);
        foreach (var overlay in _overlays)
            StringsChanged(overlay.Content);
        if (_accessibilityBridge.IsActive) _a11yPropertyDirty = true;
    }

    private static void StringsChanged(Element element)
    {
        element.OnStringsChanged();
        element.MarkLayoutDirty();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) StringsChanged(children[i]);
    }

    /// <summary>The root's tree, and every open overlay's, which is outside it, resolves its style again.</summary>
    internal void MarkStyleDirty()
    {
        _root?.MarkStyleDirty();
        foreach (var overlay in _overlays)
            overlay.Content.MarkStyleDirty();
    }

    /// <summary>
    /// Registers an action to run exactly once, immediately after the next frame
    /// is presented (after present + buffer swap). Runs on the UI thread. This
    /// forces a frame to render even if nothing else is dirty, so the callback is
    /// guaranteed to fire on the following loop iteration — or, for a minimized window,
    /// which is not drawn, on the first frame after it is restored. Useful for measuring
    /// how long a state change takes to reach the screen, or for reacting once
    /// content is actually painted.
    /// </summary>
    public void RequestPostFrameCallback(Action callback)
    {
        _postFrameCallbacks.Add(callback ?? throw new ArgumentNullException(nameof(callback)));
        // From a callback the loop's wait dispatched, nothing else would end the wait for it.
        UIThread.WakeIfParked();
    }

    void IPreFrameHost.FocusAndReveal(Element element)
    {
        // A form that was sent: a reader says the field the focus goes to with its error, and the others' as
        // the user gets to them. Announced too, the first was said twice and the rest in one go.
        _announcements.RemoveAll(a => a.Source is FieldElement);
        element.Focus();
        // Shown as Tab's is, wherever the user pressed last: they did not choose this one.
        _focusFromKeyboard = true;
        _revealFocusOf = _focusManager.FocusedElement;
    }

    /// <summary>
    /// Runs <paramref name="callback"/> at the start of the next frame, before style and layout,
    /// and asks for that frame. A callback already waiting is not added twice: a drag asks on every
    /// pointer move and is applied once per frame (<see cref="PointerFollow"/>).
    /// </summary>
    void IPreFrameHost.RunBeforeNextFrame(Action callback)
    {
        foreach (var waiting in _preFrameCallbacks)
            if (ReferenceEquals(waiting, callback)) return;
        _preFrameCallbacks.Add(callback);
        // From a callback the loop's wait dispatched, nothing else would end the wait for it.
        UIThread.WakeIfParked();
    }

    /// <summary>The <see cref="IPreFrameHost.RunBeforeNextFrame"/> work, in one batch, as an
    /// event's handlers run: what it writes rebuilds once when it is done.</summary>
    private void RunPreFrameCallbacks()
    {
        if (_preFrameCallbacks.Count == 0) return;
        (_preFrameCallbacks, _preFrameRunning) = (_preFrameRunning, _preFrameCallbacks);
        bool batch = ReactiveRuntime.AutoBatch;
        if (batch) ReactiveRuntime.BeginBatch();
        try
        {
            for (int i = 0; i < _preFrameRunning.Count; i++)
                UnhandledExceptions.Call(_preFrameRunning[i]);
        }
        finally
        {
            _preFrameRunning.Clear();
            if (batch) ReactiveRuntime.EndBatch();
        }
    }

    /// <summary>DevTools' continuous-redraw mode (F12 twice): render every iteration, unpaced.</summary>
    internal bool ContinuousRedraw => _devTools.ContinuousRedraw;

    internal bool NeedsRender => NeedsDraw || NeedsAccessibilityFrame;

    /// <summary>
    /// Whether the window has something to draw: what <see cref="NeedsRender"/> asks a frame for,
    /// less what only accessibility asks one for (<see cref="NeedsAccessibilityFrame"/>), which
    /// needs the frame's accessibility phase and nothing it draws.
    /// </summary>
    internal bool NeedsDraw => (_root is not null && _root.DirtyFlags != DirtyFlags.None)
        // DevTools continuous-redraw mode (F12 second press): render every
        // iteration so the HUD shows raw render throughput.
        || _devTools.ContinuousRedraw
        // Overlay trees are separate roots, so their dirty flags don't propagate
        // to _root. Show/close/move already mark _root dirty; this catches
        // mutations inside an open overlay (hover highlights in a context menu).
        // A static overlay (a tooltip) costs nothing once painted.
        || AnyOverlayContentDirty()
        || _postFrameCallbacks.Count > 0
        // Boxes a frame's layout-changed handlers left untold after their last round. Only those:
        // a pass later in a frame (a drag image's) would otherwise ask for every frame after it.
        || _layoutChangesLeft
        // A drag or a hover that follows the pointer once a frame has a position to apply.
        || _preFrameCallbacks.Count > 0
        // An autoscroll moves the view with no input arriving at all, so it has to ask for
        // the frames itself — otherwise holding the pointer still would stop the scroll.
        || _autoScrollTarget is not null
        // So does a finger's fling (Window.Gestures.cs).
        || _fling is not null
        // So does a selection held past the edge of its view.
        || SelectionEdgeScrolling
        // An accessibility action (invoke/toggle/set-value/focus) queued from an
        // AT thread must run even when the app is idle; draining happens in the
        // render pass, so a pending action forces a frame. Platform-neutral: the
        // router is set on any platform with an active bridge. What it changes is drawn.
        || (_actionRouter?.HasPendingActions ?? false);

    /// <summary>
    /// A frame that only accessibility asks for: a tree to build when a client attaches, a change
    /// a reader must hear that draws nothing, a coalesced refresh coming due. Such a frame runs
    /// the accessibility phase and draws nothing (<see cref="RenderFrame"/>).
    /// </summary>
    private bool NeedsAccessibilityFrame => (
        // Build once when an assistive tech attaches, so the accessibility tree
        // gets built even if the app is otherwise idle (the build runs in the
        // frame). After that frame _a11yWasActive is set and this clears.
        !_a11yWasActive
        // An a11y-visible property changed (e.g. a label's text) with no visual
        // change of its own; the tree refresh happens in the frame.
        || _a11yPropertyDirty
        // A list's selection moved, or a text's caret: the frame tells it (the element has paint
        // dirt of its own anyway).
        || _a11ySelectionMoved.Count > 0
        || _a11yTextChanged.Count > 0
        || _a11yLeafChanged.Count > 0
        || _a11yOwnSelection.Count > 0
        || _a11yCurrentRows.Count > 0
        // A focus move opened or closed a row of a list whose items stand for its rows: the frame patches it.
        || _a11yRowLists.Count > 0
        // A focus move told the bridge: the phase that tells assistive technology of it.
        || _a11yFocusTold
        // A new window's activation, held until the client stopped asking for it.
        || (_a11yActivationHeld && A11yClockMs >= A11yAskSettledMs)
        // A press held a move longer than a click (A11yPressHoldMaxMs): the phase that tells it.
        || (_a11yHeldTell && A11yClockMs >= _a11yPressHoldUntilMs)
        || _a11yWalkDue
        // An announcement, told from the element's node in the applied tree.
        || _announcements.Count > 0
        // An overlay a reader sees opened or closed: its part comes or goes.
        || _a11yOverlaysCameOrWent
        // A coalesced layout-driven a11y refresh is due — force the trailing frame
        // so the last resize/scroll position reaches the tree once the drag stops
        // (during the drag, layout dirty already keeps frames coming).
        || (_a11yLayoutRefreshPending && A11yLayoutRested(A11yClockMs, _lastA11yRebuildMs))
        || (_a11yOverlayRefreshPending && A11yLayoutRested(A11yClockMs, _lastA11yOverlayRebuildMs))
        // The same for a range value's trailing edge: the value it came to rest at.
        || (_a11yRangeRefreshPending && A11yClockMs - _lastA11yRangeMs >= A11yRangeCoalesceMs))
        // Asked last: on Windows it asks UI Automation whether a client listens.
        && _accessibilityBridge.IsActive;

    /// <summary>
    /// Folds into <paramref name="at"/> the earliest moment, on the platform's clock, this window
    /// owes a frame while it needs none now: the trailing edge of a coalesced accessibility
    /// refresh (layout bounds, a range's value), and a resize the throttle held back. The frame
    /// loop waits until then (<c>Application.RunUntil</c>), so each must be named here; it no
    /// longer comes round every 16 ms to find them due.
    /// </summary>
    internal void NextDeadline(ref long at, ref IdleDeadline deadline)
    {
        var clock = Application.Platform.TimeProvider;
        long frequency = clock.TimestampFrequency;
        // Only while a client listens: otherwise the frame that clears them never comes, and
        // the loop would wake for nothing.
        if ((_a11yLayoutRefreshPending || _a11yOverlayRefreshPending || _a11yRangeRefreshPending || _a11yHeldTell
             || _a11yActivationHeld)
            && _accessibilityBridge.IsActive)
        {
            if (_a11yActivationHeld)
                Application.Earliest(ref at, ref deadline, A11yAskSettledMs * frequency / 1000, IdleDeadline.A11yLayout);
            // A move a press holds is told when the hold runs out, if the release has not come by then.
            if (_a11yHeldTell)
                Application.Earliest(ref at, ref deadline, _a11yPressHoldUntilMs * frequency / 1000, IdleDeadline.A11yLayout);
            if (_a11yLayoutRefreshPending)
                Application.Earliest(ref at, ref deadline, A11yLayoutDueMs(_lastA11yRebuildMs) * frequency / 1000,
                    IdleDeadline.A11yLayout);
            if (_a11yOverlayRefreshPending)
                Application.Earliest(ref at, ref deadline, A11yLayoutDueMs(_lastA11yOverlayRebuildMs) * frequency / 1000,
                    IdleDeadline.A11yLayout);
            if (_a11yRangeRefreshPending)
                Application.Earliest(ref at, ref deadline, (_lastA11yRangeMs + A11yRangeCoalesceMs) * frequency / 1000,
                    IdleDeadline.A11yRange);
        }
        // Throttled on Environment.TickCount64 (ProcessPendingResizes): how long is left, from now.
        // Only reaches here for a minimized window; a shown one is dirty until the resize runs.
        if (PlatformWindow.ResizePending)
        {
            long leftMs = Math.Max(0, PlatformWindow.LastResizeRenderTick + ResizeThrottleMs - Environment.TickCount64);
            Application.Earliest(ref at, ref deadline, clock.GetTimestamp() + leftMs * frequency / 1000,
                IdleDeadline.Resize);
        }
    }

    private bool AnyOverlayContentDirty()
    {
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i].Content.DirtyFlags != DirtyFlags.None) return true;
        return false;
    }

    /// <summary>Frames a settle still owes, the one being drawn included (SettleRedraw).</summary>
    private int _settleFrames;

    /// <summary>
    /// Whether the platform's surface loses the first frame drawn after it changes, so a resize
    /// settles (<see cref="SettleRedraw"/>). Android does: after a rotation the first frame showed
    /// at the old size and the next was right (spikes/AndroidHello). iOS is assumed to until
    /// measured. Settable for tests.
    /// </summary>
    internal static bool SurfaceLosesFirstFrame { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>
    /// Draws the whole window in the next frame and once more in the frame interval after it.
    /// After the app returns from the background, or a surface change on a platform that loses
    /// the first frame drawn into a new surface (Android: measured on the emulator, the first
    /// frame after a return never showed, on GL and on the software renderer alike, and one drawn
    /// 16 ms later did). Costs one frame per return or rotation; never runs on the desktop.
    /// </summary>
    internal void SettleRedraw()
    {
        _settleFrames = 2;
        _root?.MarkPaintDirty();
        for (int i = 0; i < _overlays.Count; i++)
            _overlays[i].Content.MarkPaintDirty();
    }

    internal void OnWindowResized()
    {
        if (SurfaceLosesFirstFrame) SettleRedraw();
        // A move to a monitor at another scale arrives as a resize. Told before Resized, so what
        // an app's handler builds is made at the new scale either way.
        float scale = PlatformWindow.DisplayScale;
        bool scaleChanged = scale != _displayScale;
        _displayScale = scale;
        // The bounds a reader is told wait until the size rests (A11yLayoutRested).
        _lastA11ySizeMs = A11yClockMs;
        if (_root is null) return;
        if (scaleChanged)
        {
            TellDisplayScaleChanged(_root);
            for (int i = 0; i < _overlays.Count; i++) TellDisplayScaleChanged(_overlays[i].Content);
        }
        _root.MarkLayoutDirty();
        _root.MarkPaintDirty();
        EndOverlayPictures();
        // An overlay is a root of its own, laid out against the window's size, and no flag of the
        // root's reaches it: a dialog's scrim stayed the old window's size, its panel centred in
        // that, and a command palette took the new size at its next key. Every resize comes through
        // here, the frame drawn from inside the platform's modal size loop too.
        for (int i = 0; i < _overlays.Count; i++)
        {
            _overlays[i].Content.MarkLayoutDirty();
            _overlays[i].WindowResized = true;
            _overlays[i].RevealFocus = true;
        }
        UnhandledExceptions.Call(Resized);
    }

    /// <summary>The display scale the tree was last told of (<see cref="Element.OnDisplayScaleChanged"/>).</summary>
    private float _displayScale;

    private static void TellDisplayScaleChanged(Element element)
    {
        element.OnDisplayScaleChanged();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) TellDisplayScaleChanged(children[i]);
    }

    private readonly List<IGpuImageSource> _undrawnSources = [];

    /// <summary>How many times this window has looked through its tree for GPU sources to serve
    /// while it was not drawn. Tests read it: the walk is what a window with none is spared.</summary>
    internal int UndrawnSourceWalks { get; private set; }

    /// <summary>
    /// Serves the GPU image sources of a window that is not being drawn (minimized), through
    /// <see cref="IGpuImageSource.ServiceUndrawn"/>. Such a source can be a producer that
    /// stops without its draws: mpv's render thread is this one, and its decoder waits up to
    /// 200 ms for every frame to be taken. Measured in Reel minimized: every frame dropped after
    /// that wait, and the next file in the folder never started (no render context until a
    /// draw), so the sound stopped at the end of the file until the window was restored.
    /// </summary>
    private void ServiceUndrawnSources()
    {
        // The walk visits every element, on every pass a minimized window is dirty, and most
        // windows have no GPU source for it to find: a looping tween over 2,015 elements was
        // 123,000 visits a second. Only a live sink, or an image holding a source of another
        // kind, can be found.
        if (!GpuFrameSink.MayNeedUndrawnService) return;
        UndrawnSourceWalks++;
        CollectGpuSources(_root!, _undrawnSources);
        for (int i = 0; i < _overlays.Count; i++)
            CollectGpuSources(_overlays[i].Content, _undrawnSources);
        if (_undrawnSources.Count == 0) return;

        // Where foreign GL cannot run, the source settles on its other path, as a draw would.
        var surface = PlatformWindow.Surface as IExternalGLSurface;
        if (surface is not null && !surface.SupportsExternalGL) surface = null;
        if (surface is not null) PlatformWindow.MakeCurrent();
        try
        {
            foreach (var source in _undrawnSources) source.ServiceUndrawn(surface);
        }
        finally
        {
            _undrawnSources.Clear();
        }
    }

    /// <summary>What a drawn frame does for a GPU source that left the screen
    /// (<see cref="GpuFrameSink.ReleaseWhileHidden"/>), for a window that is not drawn: its context
    /// is made current for it, as <see cref="ServiceUndrawnSources"/> does.</summary>
    private void ReleaseHiddenSourcesUndrawn()
    {
        if (!GpuFrameSink.AnyToRelease) return;
        if (PlatformWindow.Surface is not IExternalGLSurface surface || !surface.SupportsExternalGL) return;
        PlatformWindow.MakeCurrent();
        GpuFrameSink.ReleaseHidden(surface);
    }

    private static void CollectGpuSources(Element element, List<IGpuImageSource> into)
    {
        if (element is ImageElement { Source: IGpuImageSource source } && !into.Contains(source))
            into.Add(source);
        var children = element.Children;
        for (int i = 0; i < children.Count; i++) CollectGpuSources(children[i], into);
    }

    /// <summary>Whether <see cref="RenderFrame"/> is running for this window (UI thread).</summary>
    internal bool IsDrawingFrame { get; private set; }

    /// <summary>Sets <see cref="IsDrawingFrame"/> for a frame, cleared however the frame ends.</summary>
    private readonly struct DrawingFrame : IDisposable
    {
        private readonly Window _window;
        private readonly bool _outer = UnhandledExceptions.InFrame;
        public DrawingFrame(Window window) { _window = window; Set(window, true); }

        public void Dispose()
        {
            UnhandledExceptions.InFrame = _outer;
            Set(_window, false);
        }

        // The SDL window too: its event watcher must not resize the surface under the frame.
        private static void Set(Window window, bool drawing)
        {
            window.IsDrawingFrame = drawing;
            if (window.PlatformWindow is HultUI.Platform.SDL3.SDL3Window sdl) sdl.DrawingFrame = drawing;
        }
    }

    /// <param name="evenIfMinimized">Draw a minimized window too, as a forced frame does.</param>
    /// <param name="drawClean">Draw even with nothing dirty: a live resize holds the loop, and a
    /// video's next frame, posted and not yet run, is taken from its decoder by the draw.</param>
    /// <returns>Whether a frame was drawn and presented.</returns>
    internal bool RenderFrame(bool evenIfMinimized = false, bool drawClean = false)
    {
        if (_root is null) return false;
        // Not inside a frame of this window: a wait in a draw (Parallel.For, Task.Wait, a
        // contended lock) on the UI thread can pump messages, and on Windows a live-resize
        // event then asked for a whole frame inside this one, drawing the same elements again
        // mid-draw. The asker keeps what it wants (ResizePending, the dirt) for the next one.
        if (IsDrawingFrame) return false;
        using var _drawing = new DrawingFrame(this);

        // Drain queued UI-thread actions from the accessibility action router.
        // AT callbacks (UIA worker threads, the AT-SPI D-Bus receive thread) run
        // off-thread and enqueue here; this is where they run against the tree.
        _actionRouter?.DrainPendingActions();

        _tracer.MarkFrame();
        using var _frameTrace = _tracer.Begin("Frame", "Frame");

        // Before style and layout, so this frame paints where the autoscroll has reached
        // rather than a frame behind it.
        TickAutoScroll();
        TickSelectionEdgeScroll();
        TickFling();
        CheckTouchText();

        // The same for a splitter, a pan or a slider following the pointer: the moves since the
        // last frame recorded where it is, and this applies the latest, once (PointerFollow).
        RunPreFrameCallbacks();

        // Safety net: run any rebuild that was deferred because it was requested during
        // a reconcile (e.g. MarkDirty from a BlurEvent when a focused element was
        // removed). A rebuild triggered via ForceRebuild drains itself, but one whose
        // outer reconcile was signal-driven has no such caller — this catches it before
        // style/layout so its effect is visible this frame.
        TreeDiffer.DrainDeferred();
        if (_enabledChanged) SettleEnabled();

        // A tooltip whose owner has left the window since the last frame (removed by posted work,
        // a key handler, a rebuild drained above, or its overlay closing) is not drawn over what
        // replaced it: showing, or coming due this pass. SettleHover would close it only after
        // this frame's present, and a lock screen that replaced the content would show the name.
        if (_tooltipOwner is { } tipOwner && !IsShownInWindow(tipOwner)) HideTooltip();

        // Whether this frame has anything to draw. A frame only accessibility asked for (a
        // coalesced refresh coming due between keys of a walk, a client attaching) runs the
        // accessibility phase and stops there, as a minimized window's does: drawing it painted
        // the whole window again for nothing.
        bool draws = evenIfMinimized || drawClean || NeedsDraw;

        var theme = Application.Theme;

        // From here on what is marked is laid out and drawn, and its mark cleared, by this frame: an
        // exception from inside it is told when it is over (Application.UnhandledException).
        UnhandledExceptions.InFrame = true;
        ElementRenderer.RetryChanged();

        // Capture the layout-dirty state now: the layout pass below clears
        // DirtyFlags.Layout per element, so by the accessibility phase it's gone.
        // A layout change (window/pane resize) moves elements without adding or
        // removing any, and their bounding rects must be re-snapshotted for UIA.
        // The flag tests in this method are written out rather than HasFlag: optimized code
        // treats HasFlag as an intrinsic, but unoptimized code (tier 0, which the first frames
        // of a window run) boxes both operands, 192 bytes a frame here.
        bool layoutWasDirty = (_root.DirtyFlags & DirtyFlags.Layout) != 0;
        bool styleWasDirty = (_root.DirtyFlags & DirtyFlags.Style) != 0;

        // Style resolution (only if any element has style changes)
        _perf.BeginStyle();
        using (_tracer.Begin("Phase", "Style"))
        {
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
            }
        }
        _perf.EndStyle();

        // Layout (only if any element has layout changes)
        _perf.BeginLayout();
        using (_tracer.Begin("Phase", "Layout"))
        {
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
                LayOutRoot();
        }
        _perf.EndLayout();

        // The maximize button's laid-out position is now known; keep the Windows
        // caption region tall enough to contain it (for Snap Layouts when restored).
        UpdateCaptionHeight();

        // The overlays next, before the accessibility phase, which reads what changed in them.
        // Outside the style and layout timers, as when the overlays were done with their drawing.
        var overlayChanges = _overlays.Count > 0 ? PrepareOverlays(theme) : OverlayChanges.None;

        // A D-pad window keeps the focus somewhere (docs/design/DPAD-FOCUS.md §3), now that the boxes
        // are this frame's and the builds' own focus choices have been made.
        if (_arrowKeysMoveFocus) KeepFocus();

        // The focus a key moved, or on a D-pad any focus that moved, scrolled into view, now that the
        // root and the overlays have their boxes: no frame shows it hidden. Then the focused field
        // above a keyboard that just came up, or after a focus move under it, last, so its viewport
        // less the keyboard's cover is the one that holds. Scrolls, which the hover step follows.
        RevealMovedFocus();
        if (_revealAboveKeyboard)
        {
            _revealAboveKeyboard = false;
            RevealFocusAboveKeyboard();
        }

        // Content that scrolled under a resting pointer takes the hover in this frame, before the
        // accessibility phase and the drawing: one hit test a frame that some scroll view moved in.
        if (draws && _contentMovesFollowed != ScrollViewElement.ContentMoves && FollowScrollWithHover())
        {
            // An enter or leave handler ran for it and may have marked style or layout: both are done
            // again for what it marked (nothing else is marked by now), so this frame draws it.
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
                styleWasDirty = true;
            }
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutRoot();
                layoutWasDirty = true;
            }
            if (_overlays.Count > 0) overlayChanges |= PrepareOverlays(theme);
        }

        // What was laid out at a new box hears of it, and what its handlers change is laid out in
        // this frame, before the accessibility phase reads the boxes and before anything is drawn.
        if (_layoutEngine.HasLayoutChanges)
            DeliverLayoutChanges(theme, ref styleWasDirty, ref layoutWasDirty, ref overlayChanges);

        // The candidate window follows the element whose request armed text input, now laid out.
        PushTextInputArea();

        // Accessibility: rebuild + diff when the tree changed and something is
        // actually listening. The Null bridge's IsActive is false, so this is a
        // single boolean read for apps with no AT attached. The first frame after
        // an assistive tech attaches also forces a full build (nothing is dirty
        // by then, but the client has nothing yet). A layout change is included
        // as well as a structural (Children) one: resizing the window or a pane
        // moves elements without adding/removing any, and their bounding rects
        // must be re-snapshotted so UIA reports current positions (the differ
        // already emits BoundingRect changes). This rebuild only runs while an AT
        // is attached, so idle apps pay nothing.
        bool a11yActive = _accessibilityBridge.IsActive;
        // Structural (Children), property/focus, and first-attach changes refresh
        // immediately. Layout-only changes are coalesced (see A11yCoalesceMs): a
        // continuous resize/scroll otherwise rebuilds the whole tree every frame.
        bool a11yChildren = (_root.DirtyFlags & DirtyFlags.Children) != 0;
        // The elements' children changed, or a node with children its own name: walked in place below.
        bool a11yWalk = a11yChildren || _a11yWalkDue;
        bool a11yImmediate = a11yActive && (!_a11yWasActive || _a11yPropertyDirty || a11yWalk);
        if (a11yActive && layoutWasDirty)
            _a11yLayoutRefreshPending = true;
        // An open overlay's part of the tree, a child of the root node, is built again on its own:
        // at once for a change of its children, on the coalesced schedule for its layout or place.
        if (a11yActive && (overlayChanges & OverlayChanges.Bounds) != 0)
            _a11yOverlayRefreshPending = true;
        long nowMs = A11yClockMs;
        if (_a11yActivationHeld && nowMs >= A11yAskSettledMs)
        {
            _a11yActivationHeld = false;
            // An element focused meanwhile was told as it took the focus.
            if (a11yActive && NoA11yFocus) TellA11yActivation();
        }
        bool a11yLayoutDue = a11yActive && _a11yLayoutRefreshPending && A11yLayoutRested(nowMs, _lastA11yRebuildMs);
        bool a11yRangeDue = a11yActive && _a11yRangeRefreshPending
            && nowMs - _lastA11yRangeMs >= A11yRangeCoalesceMs;
        bool a11yRebuild = a11yImmediate;
        // A layout refresh came due and nothing else asks for a tree, or the elements' children changed
        // (rows made again, a row scrolled in) or a node with children was renamed, and nothing but that
        // asks for one: the applied tree is brought up to date in place, with nodes built only for what
        // is new, where the walk finds what a build would make, and built where it does not. Either tells
        // what the patches below would, so they do not run then. A row a key made again in a composite
        // list built the whole window's tree, and so did a pane renamed after the folder it went into.
        bool a11yRefreshed = false, a11yPatched = false;
        // An overlay a reader sees opened or closed: its part is put in or taken out on its own, by the
        // walk when the frame walks the elements (TryRefreshA11yInPlace), else with the open overlays'
        // parts below (TryRebuildOverlays), unless the frame builds the tree anyway.
        bool a11yCameOrWent = a11yActive && _a11yOverlaysCameOrWent;
        bool a11yStructure = a11yImmediate && a11yWalk && _a11yWasActive && !_a11yPropertyDirty;
        if ((a11yLayoutDue && !a11yImmediate) || a11yStructure)
        {
            using (_tracer.Begin("Phase", "A11y"))
                a11yRefreshed = TryRefreshA11yInPlace();
            if (a11yRefreshed)
            {
                A11yRefreshed(nowMs);
                // Moves it held while the size moves: told by the layout refresh once the size rests.
                if (_a11yMovesHeld) _a11yLayoutRefreshPending = true;
                a11yRebuild = false;
            }
            else a11yRebuild = true;
            _a11yMovesHeld = false;
        }
        bool a11yOverlays = a11yActive && !a11yRebuild && !a11yRefreshed && (a11yCameOrWent
            || (overlayChanges & OverlayChanges.Structure) != 0
            || (_a11yOverlayRefreshPending && A11yLayoutRested(nowMs, _lastA11yOverlayRebuildMs)));
        // What changed in an overlay whose part is built again is told by that part's diff.
        if (a11yOverlays) DropPatchTargetsInStaleOverlays();
        // With an overlay come or gone, the patches below are told in the parts' diff, as a build's diff
        // tells them (a dropdown's expanded state before its list), so nothing they mark may be left for a
        // build to find already marked: whatever would have the parts built whole is asked first.
        if (a11yOverlays && a11yCameOrWent && (_previousA11yTree is not { } applied || !CanRebuildOverlays(applied)))
            a11yRebuild = true;
        // A focus move went into a row of a list whose items stand for its rows, or out of one, and the
        // frame neither walks nor builds the tree: the rows it opened and closed are patched in, first, so
        // the patches below find the nodes of the row that holds the focus. With an overlay come or gone,
        // whose part's diff tells the frame's changes first, the tree is built, as it always was.
        bool a11yRowsPatched = false;
        if (a11yActive && !a11yRebuild && !a11yRefreshed && _a11yRowLists.Count > 0)
        {
            if ((a11yOverlays && a11yCameOrWent) || _previousA11yTree is not { } rowsTree) a11yRebuild = true;
            else
            {
                using (_tracer.Begin("Phase", "A11y"))
                    a11yRebuild = !TryPatchA11yOpenRows(rowsTree);
                a11yRowsPatched = !a11yRebuild;
            }
        }
        // A list's selection moved, a text's caret, a leaf's own property, or a range's refresh came
        // due, and nothing else asks for a rebuild: the changes are marked on the applied tree and told
        // from it. A leaf's patch tells the ranges waiting for their refresh too, as the rebuild it
        // stands for would have. A rebuild in this frame tells all of them in its diff.
        if (a11yActive && !a11yRebuild && !a11yRefreshed && (_a11ySelectionMoved.Count > 0 || _a11yTextChanged.Count > 0
            || _a11yLeafChanged.Count > 0 || _a11yOwnSelection.Count > 0 || a11yRangeDue))
        {
            bool withRanges = _a11yRangeRefreshPending && (a11yRangeDue || _a11yLeafChanged.Count > 0);
            using (_tracer.Begin("Phase", "A11y"))
                a11yRebuild = !TryPatchA11y(withRanges, deferred: a11yOverlays && a11yCameOrWent);
            a11yPatched = !a11yRebuild;
            if (!a11yRebuild && withRanges)
            {
                _a11yRangeRefreshPending = false;
                _lastA11yRangeMs = nowMs;
                _a11yRangeChanged.Clear();
            }
        }

        if (a11yOverlays && !a11yRebuild)
        {
            using (_tracer.Begin("Phase", "A11y"))
                a11yRebuild = !TryRebuildOverlays();
            if (!a11yRebuild)
            {
                _a11yOverlayRefreshPending = false;
                _lastA11yOverlayRebuildMs = nowMs;
            }
        }

        if (a11yRebuild)
        {
            // Whatever the rebuild was for, it tells a range's value as it is now.
            A11yRefreshed(nowMs);
            using (_tracer.Begin("Phase", "A11y"))
            {
                var newTree = BuildAccessibilityTreeWithOverlays(_root);
                AccessibilityTreesBuilt++;
                var diff = AccessibilityTreeDiffer.Diff(_previousA11yTree, newTree);
                if (!diff.IsEmpty)
                    _accessibilityBridge.ApplyChanges(diff, newTree);
                _previousA11yTree = newTree;
                _a11yFocusElement = _focusManager.FocusedElement; // what the builder marked
                NotifyPendingA11yFocus(newTree);
            }
        }
        else if (!a11yActive && _a11yWasActive)
        {
            // Client detached — drop the snapshot so the next attach rebuilds fresh.
            ForgetAccessibilityTree();
        }
        if (a11yActive && _previousA11yTree is { } told)
        {
            // A cursor moved in a list of composite rows: its row on the list's node, now that the frame's
            // rows are in the tree (a build or a walk this frame found it already, and this finds it there).
            if (_a11yCurrentRows.Count > 0) PatchA11yCurrentRows(told);
            // A press held the reader's focus move longer than a click: told without its release.
            if (_a11yPressHold >= 0 && nowMs >= _a11yPressHoldUntilMs) EndA11yPressHold();
            // Where the reader's focus is, once the frame's changes are told: an open menu's, or the
            // focused element's again when it closed (a reference compare a frame otherwise); then the
            // bridge reads the current items again, which no diff carries, once, after all of it.
            UpdateA11yMenuFocus(told);
            if (_a11yCurrentMoved || _a11yFocusTold || a11yRebuild || a11yRefreshed || a11yOverlays || a11yPatched
                || a11yRowsPatched)
                _accessibilityBridge.NotifyChangesApplied(told);
        }
        _a11yCurrentMoved = false;
        _a11yFocusTold = false;
        if (_announcements.Count > 0)
        {
            // After the walk or the rebuild, so an element that announces as it appears has its node.
            if (a11yActive)
                foreach (var (source, text, politeness) in _announcements)
                    _accessibilityBridge.Announce(FindA11yNode(_previousA11yTree, source), text, politeness);
            _announcements.Clear();
        }
        _a11yPropertyDirty = false;
        _a11yWalkDue = false;
        _a11yOverlaysCameOrWent = false;
        _a11yOverlaysClosed.Clear();
        _a11yPatchedFirst.Clear();
        _a11ySelectionMoved.Clear();
        _a11yTextChanged.Clear();
        _a11yLeafChanged.Clear();
        _a11yOwnSelection.Clear();
        _a11yCurrentRows.Clear();
        _a11yRowLists.Clear();
        _a11yWasActive = a11yActive;
        // Note: the Children flag is cleared with everything else by ClearAllFlags at the end
        // of the frame, below, or where a minimized window stops.

        // Nothing to draw: the tree is built and told, and the window shows what it showed.
        // Junction's History walked a key every 60 ms: a refresh came due between keys on every
        // other key, and each drew the window again, 0.5 frames a key on top of the keys' own.
        if (!draws) return false;

        // Keep the maximize button's non-client hover highlight alive across rebuilds.
        ReassertMaximizeButtonHover();

        // Damage instrumentation: measured here, after layout (bounds are current)
        // and before the paint flags are consumed. One null-check when nothing is
        // attached and no trace is recording.
        CollectDamage(layoutWasDirty, styleWasDirty);

        // Render (user content only — DevTools excluded from timing). The Render
        // span includes BeginFrame's full-surface clear: that clear is part of
        // producing this frame's pixels, not a separate phase, so folding it in
        // keeps the ledger honest without inventing a row for it.
        // A backend that has to acquire a target before it can be drawn on says so here.
        // Skipping is normal — a resize in flight, or a window with no area — and the next
        // frame will find one.
        //
        // A minimized window stops here too. Nothing would show its frame; on Windows a Vulkan
        // surface has no area to draw into anyway; and GL drew every frame of an animation or
        // a video nobody could see. Everything above has run — assistive technology's actions,
        // style, layout, the accessibility tree — and the paint dirt is kept, so the first frame
        // after the restore draws it. A video still has to be served (ServiceUndrawnSources).
        // An app in the background stops here too, forced or not (docs/design/APP-LIFECYCLE.md):
        // on Android the surface is gone, and iOS ends an app that does GPU work off screen.
        // So does a hidden one (Window.Hide), which draws again when it is shown.
        if ((!evenIfMinimized && IsOutOfSight) || Application.InBackground)
        {
            // A change that was only structure, style or layout has no paint dirt of its own,
            // and none of it is on screen: the root takes some for the restore. The structural
            // flag goes, as at the end of a drawn frame. Its one reader, the accessibility check
            // above, has had its answer; left set, it rebuilt the whole tree on every pass of the
            // loop until the restore — one element added to 2,016 while minimized, a UIA client
            // listening: a rebuild on each of 61 passes a second, 10.8 MB/s.
            if (layoutWasDirty || styleWasDirty || (_root.DirtyFlags & DirtyFlags.Children) != 0
                || (overlayChanges & OverlayChanges.Work) != 0)
                _root.MarkPaintDirty();
            NoteStructureChange();
            ClearFlags(_root, DirtyFlags.Children);
            // The overlays' too: they are styled and laid out in such a frame now, and left set,
            // an overlay's structural flag would rebuild the tree on every pass.
            for (int i = 0; i < _overlays.Count; i++)
                ClearFlags(_overlays[i].Content, DirtyFlags.Children);
            ServiceUndrawnSources();
            ReleaseHiddenSourcesUndrawn();
            if (_hoverMayBeStale) SettleHover();
            return false;
        }
        if (!PlatformWindow.Surface.BeginFrame()) return false;

        var ctx = PlatformWindow.Surface.RenderContext;
        ElementRenderer.RetryChanged();
        for (bool drawn = false; !drawn;)
        {
            try
            {
                DrawContent(_root, ctx, theme);
                drawn = true;
            }
            catch (Exception e) when (ElementRenderer.DropFailedPicture(e))
            {
                // What has left, and cannot be drawn any more: from the start without it, as below.
            }
            catch (Exception e) when (ElementRenderer.IsDrawFailure(e)
                && UnhandledExceptions.Catches(e, ElementRenderer.Failed, UnhandledExceptionSource.Draw))
            {
                // From the start, without the element that threw: half of it is on the surface, with
                // its clips and transforms still pushed.
                if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.Draw, ElementRenderer.LeaveOutFailed()))
                    throw;
            }
        }

        // Flush the recorded draw commands to the GPU. Under GPU contention
        // (another 3D app, compositor pressure) this call can stall for tens of
        // milliseconds — time it as its own phase so frame-time analysis can
        // attribute (and exclude) GPU-bound waits instead of leaving them as
        // unaccounted time inside the Frame scope. This is where the display list
        // recorded during Render actually rasterizes, so it is usually the bulk
        // of the gap between Render and the total frame time.
        _perf.BeginFlush();
        using (_tracer.Begin("Phase", "Flush"))
            ctx.EndFrame();
        _perf.EndFlush();

        // Clear remaining dirty flags after full render. Read first whether some tree's children
        // changed in this frame: a build before it, or a list that realized rows as it was drawn.
        NoteStructureChange();
        ClearAllFlags(_root);
        foreach (var overlay in _overlays)
            ClearAllFlags(overlay.Content);

        // Present + swap
        _perf.BeginPresent();
        using (_tracer.Begin("Phase", "Present"))
        {
            // A frame SaveFrame asked for is read back as it is presented; otherwise a count.
            if (_frameSaves.Count > 0) PresentSavingFrame();
            else PlatformWindow.Surface.Present();
            PlatformWindow.SwapBuffers();
        }
        _perf.EndPresent();

        // A Vulkan surface whose swapchain is rebuilt for what this frame showed (an HDR video came
        // on screen or left it) draws the next frame on the new one, though nothing else changed.
        if (PlatformWindow.Surface is IPictureRangeSurface pictures && pictures.TakeOwedFrame())
            _root.MarkPaintDirty();

        // A settle (SettleRedraw) draws everything once more, in the next frame interval.
        if (_settleFrames > 0 && --_settleFrames > 0)
            _root.MarkPaintDirty();

        // After the present, against the tree this frame drew: what it marks shows in the next.
        if (_hoverMayBeStale) SettleHover();

        // Fire one-shot post-frame callbacks now that this frame is on screen.
        // Swap to a local list first so a callback that registers another one
        // schedules it for the *next* frame rather than reentering this loop.
        if (_postFrameCallbacks.Count > 0)
        {
            var due = _postFrameCallbacks.ToArray();
            _postFrameCallbacks.Clear();
            foreach (var cb in due)
                UnhandledExceptions.Call(cb, UnhandledExceptionSource.PostedWork);
        }

        UnhandledExceptions.Call(FrameRendered);
        return true;
    }

    /// <summary>Records everything the window shows, <paramref name="root"/> and what lies over it,
    /// into <paramref name="ctx"/>.</summary>
    private void DrawContent(Element root, IRenderContext ctx, Theme theme)
    {
        // Set again by each label with a mnemonic this frame draws, the overlays' too (SetMnemonicCues).
        _focusManager.MnemonicsDrawn = false;
        _perf.BeginRender();
        using (_tracer.Begin("Phase", "Render"))
        {
            ctx.BeginFrame(PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight, PlatformWindow.DisplayScale,
                IsSeeThrough ? Color.Transparent : theme.Background);
            ElementRenderer.RenderTree(root, ctx, _tracer);
        }
        _perf.EndRender();

        // Over the tree that has the focus and under what is open above it: a list's ring ran across the
        // menu opened from it.
        _focusRingDrawn = false;
        var focused = _focusManager.FocusedElement;
        int focusLayer = focused is null ? -2 : OverlayIndexOf(focused);
        if (focusLayer == -1) RenderFocusVisual(ctx, focused!);

        if (_autoScrollTarget is not null)
            RenderAutoScrollAnchor(ctx);

        // Overlay layer (tooltips, context menus, popups)
        RenderOverlays(ctx, focused, focusLayer);

        // A field's touch selection handles, above everything they could fall under.
        RenderTouchHandles(ctx);

        // The drag ghost follows the pointer above everything, a dialog's own drag included.
        if (_isDragging && !_isExternalDrag)
            RenderDragGhost(ctx);

        // A GPU source that left the screen gives its GL objects back here, inside a frame of the
        // window it was drawn in, with that window's context current; one drawn in this frame has
        // kept them (GpuFrameSink.ReleaseWhileHidden). One read when none waits.
        if (GpuFrameSink.AnyToRelease && PlatformWindow.Surface is IExternalGLSurface external)
            GpuFrameSink.ReleaseHidden(external);

        // DevTools overlay (second pass). This is pure observer tax — the element
        // count is a full tree walk and the HUD records its own draw commands —
        // so time it as "Overlay" to quantify how much the measurement perturbs
        // the frame. Non-zero only while the HUD is up (see PerformanceCounters).
        _perf.BeginOverlay();
        if (_devTools.IsEnabled)
            _perf.ElementCount = PerformanceCounters.CountElements(root);
        _devTools.Render(ctx, root, PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight);
        _perf.EndOverlay();
    }

    /// <summary>
    /// Gives the DevTools inspector first refusal on an input event. Returns true
    /// when the event was consumed and must not reach the app.
    ///
    /// Two distinct jobs live here. In the inspector's own window, navigation keys
    /// drive the panel. In an inspected window with the picker armed, pointer input
    /// selects elements instead of operating them — that is the whole point of a
    /// picker, and it is why the interception has to happen before dispatch rather
    /// than as a handler somewhere in the tree.
    /// </summary>
    private bool TryHandleDevToolsInput(InputEvent evt)
    {
        var host = Application.InspectorHost;

        if (IsDevToolsWindow)
        {
            return host is not null
                   && evt is InputEvent.KeyInput { IsDown: true } panelKey
                   && host.HandleKey(panelKey.KeyCode, panelKey.Modifiers);
        }

        if (Application.DevToolsHotkeysEnabled
            && evt is InputEvent.KeyInput { IsDown: true } key
            && key.Modifiers.HasFlag(KeyModifiers.Ctrl) && key.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            // Ctrl+Shift+I only. Browsers also bind Ctrl+Shift+C to "inspect", but a
            // browser is the devtools host — a general UI framework claiming that
            // chord takes it from the app underneath, silently and before dispatch.
            // The first real app this shipped against already owned it ("copy as
            // path"), so the picker is armed from the panel's Pick button or from
            // OpenInspector(startPicking: true) instead.
            if (key.KeyCode == KeyCode.I)
            {
                Application.ToggleInspector(this, startPicking: false);
                return true;
            }
        }

        if (_devTools.Inspector is not { IsPicking: true } inspector) return false;

        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
                inspector.SetHovered(PickTargetAt(new Point(move.X, move.Y)));
                // The preview moved, so the highlight has to be repainted even
                // though nothing in the app tree changed.
                _root!.MarkPaintDirty();
                return true;

            case InputEvent.MouseButtonInput { IsDown: true } press:
                inspector.Pick(PickTargetAt(new Point(press.X, press.Y)));
                _root!.MarkPaintDirty();
                return true;

            // Swallow the matching release so the app never sees a lone button-up
            // (which reads as the end of a drag it never started).
            case InputEvent.MouseButtonInput:
                return true;

            case InputEvent.KeyInput { IsDown: true, KeyCode: KeyCode.Escape }:
                inspector.SetPicking(false);
                _root!.MarkPaintDirty();
                return true;

            // Wheel events fall through on purpose: scrolling the app to reach an
            // element that is off-screen is part of picking it.
            default:
                return false;
        }
    }

    /// <summary>The element the picker would select at <paramref name="pos"/> (overlays first, then the main tree).</summary>
    private Element? PickTargetAt(Point pos)
    {
        var (overlayTarget, _) = HitTestOverlays(pos);
        return overlayTarget ?? (_root is null ? null : HitTester.HitTest(_root, pos));
    }

    /// <summary>A modifier on its own is not keyboard use, nor a chord with Ctrl, Alt or Super:
    /// Ctrl+C after a click is the mouse user's shortcut, not navigation.</summary>
    private static bool IsKeyboardUse(InputEvent.KeyInput key) =>
        !IsModifierKey(key.KeyCode)
        && (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0;

    /// <summary>A modifier or a lock key: nothing on its own.</summary>
    private static bool IsModifierKey(KeyCode code) =>
        code is KeyCode.ShiftLeft or KeyCode.ShiftRight or KeyCode.CtrlLeft or KeyCode.CtrlRight
            or KeyCode.AltLeft or KeyCode.AltRight or KeyCode.SuperLeft or KeyCode.SuperRight
            or KeyCode.CapsLock or KeyCode.NumLock or KeyCode.ScrollLock;

    // TargetTakesText from the element the key goes to (KeyChord.Matches: a letter typed there is no
    // shortcut); IsComposing from the window's input method.
    private KeyDownEvent NewKeyDown(InputEvent.KeyInput key, Element? target) => new()
    {
        Key = key.KeyCode,
        Modifiers = key.Modifiers,
        IsRepeat = key.IsRepeat,
        ScanCode = key.ScanCode,
        LayoutKey = key.LayoutKey,
        ModifierKeys = key.ModifierKeys,
        Text = key.Text,
        TargetTakesText = target is { TakesTypedText: true },
        IsComposing = _composing,
    };

    /// <summary>The handler the platform's input goes to: <see cref="HandleInputEvent"/>, or with
    /// <see cref="FrameLog"/> or the frame-times log on, the one that counts it.</summary>
    private Action<InputEvent> _inputHandler;

    private Action<InputEvent> InputHandler() =>
        FrameLog.On || Application.FrameTimes is not null ? HandleInputEventLogged : HandleInputEvent;

    /// <summary>Takes the input handler again, for a log started after the window was made
    /// (<see cref="Application.StartFrameTimes"/>).</summary>
    internal void ChooseInputHandler()
    {
        PlatformWindow.InputReceived -= _inputHandler;
        _inputHandler = InputHandler();
        PlatformWindow.InputReceived += _inputHandler;
    }

    /// <summary>Handles <paramref name="evt"/> as if the platform had delivered it, counted as the
    /// platform's is: an input script's step (<see cref="InputScript"/>). UI thread.</summary>
    internal void InjectInput(InputEvent evt) => _inputHandler(evt);

    /// <summary>Which of the application's windows this is: 1 for the first it made. Rows of the
    /// frame-times log name their window by it.</summary>
    internal int Number { get; init; }

    /// <summary><see cref="HandleInputEvent"/>, counted with its bytes for <see cref="FrameLog"/>
    /// and timed for the frame-times log.</summary>
    private void HandleInputEventLogged(InputEvent evt)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        HandleInputEvent(evt);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (FrameLog.On) FrameLog.Input(bytes);
        Application.FrameTimes?.Input(this, evt, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, bytes);
    }

    /// <summary>Routes one input. What an element's handler throws is told where the event is
    /// dispatched; this is for the callbacks that are no element's, a context menu item's action.</summary>
    private void HandleInputEvent(InputEvent evt)
    {
        try
        {
            RouteInputEvent(evt);
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            // What it wrote before it threw shows, as it does after a handler.
            _root?.MarkPaintDirty();
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler)) throw;
        }
    }

    private void RouteInputEvent(InputEvent evt)
    {
        if (_root is null) return;

        UnhandledExceptions.Call(InputActivity);
        NotePointer(evt);
        if (TryHandleDevToolsInput(evt)) return;
        if (_touchText is not null) HideTouchTextFor(evt);
        if (_enabledChanged) SettleEnabled();

        // Snapshot the state that decides whether the input needs a frame (see the tail of
        // this method). Everything the framework changes on an input marks itself dirty
        // (interaction styles, controls' own state, scrolling, overlays, capture drags) —
        // these are the remaining signals.
        long handlersBefore = EventDispatcher.HandlerInvocationCount;
        var hoveredBefore = _lastHoveredElement;
        int drawnHoverBefore = _pointerState.DrawnHoverChanges;
        bool draggingBefore = _isDragging;
        var focusedBefore = _focusManager.FocusedElement;
        bool keyboardBefore = _focusFromKeyboard;
        // Until the next input that is no key, its release included: an app that answers a key with a
        // page made anew focuses it a frame later, when a quick press may be over.
        // Not Escape: the popup it closes gives the focus back to a button whose tooltip the user
        // did not ask for, and the next Escape would only close that.
        _keyMovesFocus = evt is InputEvent.KeyInput { KeyCode: not (KeyCode.Escape or KeyCode.Back) };

        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
            {
                var pos = new Point(move.X, move.Y);

                // Autoscroll owns the pointer while the middle button is down. A move only
                // moves the aiming point — the scrolling itself is per frame, in
                // TickAutoScroll, because the view has to keep moving while the pointer is
                // held still. Ahead of a capture: the press that anchored the autoscroll still
                // reaches its element, which may capture the pointer with it (a web view
                // captures every press, to keep a drag that leaves the page), and the moves
                // going there instead left the view standing still under the ring.
                if (_autoScrollTarget is not null)
                {
                    _autoScrollPointer = pos;
                    break;
                }

                // An element that captured the pointer on its press gets every move,
                // wherever the pointer is, and nothing else hears about the pointer
                // (no hover changes, no drag start) until the release, or, for one that
                // holds it past that, until it lets go.
                if (_pointerHold is not null) HoldsPointer();
                if (_pointerCaptureTarget is { } captured)
                {
                    if (captured.Parent is null && !ReferenceEquals(captured, _root))
                    {
                        _pointerCaptureTarget = null;   // rebuilt away mid-drag: the capture ends with it
                    }
                    else
                    {
                        EventDispatcher.DispatchPointerMove(captured,
                            new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y),
                            new Point(move.DeltaX, move.DeltaY), move.Modifiers);
                        break;
                    }
                }

                // A scrollbar or text drag gets every move, wherever the pointer is, in the
                // space of the tree it started in.
                if (HoldsElementDrag())
                {
                    var inTree = ToDragTree(pos);
                    if (_scrollbarDragTarget is not null)
                        _scrollbarDragTarget.UpdateScrollbarDrag(inTree);
                    else if (_textInputDragTarget is not null)
                        _textInputDragTarget.UpdateDragPosition(inTree);
                    else if (_textAreaDragTarget is not null)
                        _textAreaDragTarget.UpdateDragPosition(inTree);
                    else if (_groupDragToken is not null)
                    {
                        TrackSelectionPointer(inTree);
                        UpdateGroupDrag(WithinSelectionView(inTree));
                    }
                    else
                    {
                        TrackSelectionPointer(inTree);
                        _textElementDragTarget!.UpdateDragPosition(WithinSelectionView(inTree));
                    }
                    break;
                }

                // If actively dragging (internal), update drag hover
                if (_isDragging && !_isExternalDrag)
                {
                    UpdateDragHover(pos, move.Modifiers);
                    break;
                }

                // Check if a potential drag should activate
                if (_potentialDragSource is not null)
                {
                    float dx = pos.X - _dragStartPos.X;
                    float dy = pos.Y - _dragStartPos.Y;
                    if (dx * dx + dy * dy >= DragThreshold * DragThreshold)
                    {
                        StartInternalDrag(pos, move.Modifiers);
                        break;
                    }
                }

                // On a tooltip of the hovered control's own (a chart's): the pointer has not left the control.
                if (!PointerContext.IsTouch && _lastHoveredElement?.HoldsHover(pos) == true) break;

                _pointerOnTooltip = PointerIsOnTooltip();
                var (target, effectivePos) = HoverAt(pos, move.Modifiers);

                // The event is made only when something on the path listens for moves.
                if (target is not null)
                    EventDispatcher.DispatchPointerMove(target, effectivePos, new Point(move.DeltaX, move.DeltaY), move.Modifiers);
                break;
            }

            case InputEvent.MouseButtonInput button:
            {
                var pos = new Point(button.X, button.Y);

                // Hide tooltip on any mouse button press, and the keyboard's cues: an Alt held
                // through a click (Alt+drag) is not a keyboard user's.
                if (button.IsDown)
                {
                    HideTooltip();
                    SetMnemonicCues(false);
                }

                // Held past its release, the pointer's next press is the holder's too, wherever it
                // lands, and so is that press's release (the capture's own path below). It focuses,
                // closes and opens nothing.
                if (button.IsDown && HoldsPointer())
                {
                    _focusFromKeyboard = false;
                    var heldPos = new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y);
                    EventDispatcher.Dispatch(
                        _pointerState.HandlePointerDown(_pointerCaptureTarget!, heldPos, button.Button, button.Modifiers),
                        _pointerCaptureTarget!);
                    break;
                }

                // The release of a press that only closed an anchored overlay goes nowhere.
                if (!button.IsDown && button.Button == _swallowedRelease)
                {
                    _swallowedRelease = -1;
                    break;
                }

                // End the autoscroll. Nothing has to be suppressed: a click is the primary
                // button's alone (see PointerState), so the middle button never synthesizes
                // one however far it travelled. The release is still dispatched, so nothing
                // is left holding a pressed :active style — and ahead of the capture's own
                // release below, which ends in a break: an element that captured the middle
                // press (a web view) left the gesture running after the button came up.
                if (!button.IsDown && button.Button == 1 && _autoScrollTarget is not null)
                    EndAutoScroll();

                // The release ends a pointer capture: it goes to the captured element
                // (with the click, if that element was also pressed), then hover catches
                // up with wherever the pointer is now.
                if (!button.IsDown && _pointerCaptureTarget is { } captured)
                {
                    _pointerCaptureTarget = null;
                    var capturedPos = new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y);
                    var (overlayHover, overlayHoverOffset) = HitTestOverlays(pos, pointer: true);
                    var nowUnder = overlayHover ?? HitTester.PointerTarget(_root, pos);
                    var (capUp, capClick, capDbl) = _pointerState.HandlePointerUp(captured, capturedPos, button.Button, button.Modifiers);
                    DispatchRelease(capUp, captured);
                    TakePointerHold(capUp, captured, _pointerCaptureOffset);
                    // A click needs the release over the element (or inside it), as it
                    // would without capture; letting go elsewhere is how a press is abandoned.
                    bool releasedOver = false;
                    for (var el = nowUnder; el is not null; el = el.Parent)
                        if (ReferenceEquals(el, captured)) { releasedOver = true; break; }
                    if (releasedOver && capClick is not null) EventDispatcher.Dispatch(capClick, captured);
                    if (releasedOver && capDbl is not null) EventDispatcher.Dispatch(capDbl, captured);
                    // Held on past the release: hover stands still until it is let go.
                    if (_pointerCaptureTarget is not null) break;

                    var hoverPos = overlayHover is not null
                        ? new Point(pos.X - overlayHoverOffset.X, pos.Y - overlayHoverOffset.Y) : pos;
                    MoveHoverTo(nowUnder, hoverPos, button.Modifiers);
                    break;
                }

                // End internal drag on button up
                if (!button.IsDown && _isDragging && !_isExternalDrag)
                {
                    EndInternalDrag(pos, button.Modifiers);
                    break;
                }

                // Cancel potential drag on button up (didn't reach threshold)
                if (!button.IsDown && _potentialDragSource is not null)
                    _potentialDragSource = null;

                // End scrollbar drag on button up
                if (!button.IsDown && _scrollbarDragTarget is not null)
                {
                    _scrollbarDragTarget.EndScrollbarDrag();
                    _scrollbarDragTarget = null;
                    _dragTree = null;
                    break;
                }

                // End text input drag on button up
                if (!button.IsDown && _textInputDragTarget is not null)
                {
                    _textInputDragTarget.EndDrag();
                    _textInputDragTarget = null;
                    // Don't break — still dispatch PointerUp/Click to the target
                }

                if (!button.IsDown && _textAreaDragTarget is not null)
                {
                    _textAreaDragTarget.EndDrag();
                    _textAreaDragTarget = null;
                }

                if (!button.IsDown && _textElementDragTarget is not null)
                {
                    _textElementDragTarget.EndDrag();
                    _textElementDragTarget = null;
                }

                // End a group drag but keep the selection so Ctrl+C / Copy can use it.
                // Clear the anchor label's own drag flag — group mode never routed through
                // _textElementDragTarget, so without this its OnPointerMove would keep
                // extending the selection on a plain hover after the button is released.
                if (!button.IsDown && _groupDragToken is not null)
                {
                    ForEachShownGroupLabel(_groupDragToken, static label => label.EndDrag());
                    _groupDragToken = null;
                }

                if (!button.IsDown)
                {
                    _selectionScroll = null;
                    _dragTree = null;   // held past the release, a closed dialog's tree could not be collected
                }

                // Check overlays first, then main tree
                var (overlayTarget, overlayOffset) = HitTestOverlays(pos, pointer: true);
                var target = overlayTarget ?? HitTester.PointerTarget(_root, pos);
                // A cancelled press goes to the element that took it, wherever the finger is now,
                // and so does the release of a finger that stayed within the touch slop
                // (_releaseOnPressed): its tap is the pressed element's.
                if (!button.IsDown && (PointerContext.Cancelling || _releaseOnPressed)
                    && _pointerState.PressedElement is { } pressed && IsShownInWindow(pressed))
                    target = pressed;
                if (target is null) break;

                bool isOverlayHit = overlayTarget is not null;
                var effectiveBtnPos = isOverlayHit
                    ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
                    : pos;

                if (button.IsDown)
                {
                    // A press is the pointer taking over, whatever it lands on: the focus that
                    // follows is not keyboard focus, and the ring stays down until the keyboard is used.
                    _focusFromKeyboard = false;

                    // Dismiss overlays when clicking outside them. A press in an overlay is
                    // outside the anchored overlays above it (a popover opened from a dialog
                    // closes on a press elsewhere in the dialog); the others keep the old rule
                    // and close only on a press in the main tree.
                    if (_overlays.Count > 0)
                    {
                        int hitLevel = isOverlayHit ? OverlayIndexOf(overlayTarget!) : -1;
                        bool onAnchor = PressIsOnAnchorAbove(pos, target, hitLevel);
                        DismissOverlaysOnOutsideClick(hitLevel);
                        // A press on the anchor of the overlay it closed does nothing else: the
                        // button that opened the overlay would open it again on the click.
                        if (onAnchor)
                        {
                            _swallowedRelease = button.Button;
                            break;
                        }
                    }

                    // Check if click is on a scrollbar — walk up from target to find a ScrollViewElement
                    // Not for a finger: a finger anywhere in the view scrolls it, and the thin desktop
                    // bar is no target for one (touch scrollbars are later, GESTURES.md §7). In an
                    // overlay too, in its space: a dialog's bars took no press at all, and a text
                    // area's put the caret under the bar instead.
                    if (button.Button == 0 && !PointerContext.IsTouch && TryStartScrollbarDrag(target, effectiveBtnPos))
                    {
                        if (_scrollbarDragTarget is not null) _dragTree = TopOf(target);
                        break;
                    }

                    // Middle button in anything that can scroll: anchor an autoscroll here.
                    // Claimed before the press is dispatched, but the press still goes out —
                    // a middle click that never leaves the dead zone has to keep meaning
                    // whatever the app made it mean.
                    if (button.Button == 1 && FindAutoScrollAncestor(target) is { } scroller)
                    {
                        _autoScrollTarget = scroller;
                        _autoScrollTree = TopOf(target);
                        _autoScrollInOverlay = isOverlayHit;
                        _autoScrollOrigin = pos;
                        _autoScrollPointer = pos;
                        _autoScrollLastMs = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                        PlatformWindow.SetCursor(CursorType.Move);
                    }

                    // Move focus to a focusable element under the pointer. For the
                    // main tree this always runs (clicking empty space clears focus).
                    // For overlays we only take focus when the hit is itself focusable
                    // — a dialog's text input should focus, but a transient popup like
                    // a context menu opened on a TextInput must keep the underlying
                    // element's focus and selection.
                    var focusTarget = FindFocusableAncestor(target, effectiveBtnPos);
                    // A finger's press may be a scroll starting, which keeps the focus and a phone's
                    // keyboard: its move waits for the release (Window.TouchText.cs).
                    _touchPressFocus = null;
                    if (!isOverlayHit || focusTarget is not null)
                    {
                        if (PointerContext.IsTouch) HoldTouchPressFocus(focusTarget);
                        else FocusForPress(focusTarget, button.Button);
                    }

                    var downEvt = _pointerState.HandlePointerDown(target, effectiveBtnPos, button.Button, button.Modifiers);
                    EventDispatcher.Dispatch(downEvt, target);

                    // A handler that captured the pointer owns the gesture from here: no
                    // text drag, no drag source, no context menu comes of this press.
                    if (downEvt.CaptureTarget is { } capture)
                    {
                        // Nor a scroll: a finger's press moves the focus now, as the mouse's did.
                        TakeTouchPressFocusToElement(target);
                        _pointerCaptureTarget = capture;
                        _pointerCaptureOffset = isOverlayHit ? overlayOffset : default;
                        break;
                    }

                    // A press outside the labels of a group that holds a live selection
                    // clears it (so a stale multi-line highlight doesn't linger).
                    if (_activeTextGroup is not null &&
                        !(target is TextElement at && ReferenceEquals(at.SelectionGroup, _activeTextGroup)))
                    {
                        _activeTextGroup.Clear();
                        RepaintGroup(_activeTextGroup);
                        _activeTextGroup = null;
                    }

                    // Start pointer capture for text input drag selection. Not for a finger, which
                    // would then never scroll the page it landed on: touch selection starts from a
                    // long press (phase 4, GESTURES.md §2). In an overlay too: a field in a dialog
                    // left alone heard neither the moves outside it nor the release, and took the
                    // button for still down when the pointer came back, moving the caret to it.
                    bool textDrag = button.Button == 0 && !PointerContext.IsTouch
                        && target is TextInputElement { IsDragging: true } or TextAreaElement { IsDragging: true }
                            or TextElement { IsDragging: true };
                    if (textDrag && target is TextInputElement dragInput)
                        _textInputDragTarget = dragInput;
                    else if (textDrag && target is TextAreaElement dragArea)
                        _textAreaDragTarget = dragArea;
                    else if (textDrag && target is TextElement dragLabel)
                    {
                        if (dragLabel.SelectionGroup is { } grp && dragLabel.SelectionIndex >= 0)
                        {
                            // Group drag: the window drives selection across every label
                            // sharing this token, so the highlight and copy span lines.
                            _groupDragToken = grp;
                            _activeTextGroup = grp;
                            _groupDragX = dragLabel.Layout.AbsoluteContentBox.X + 2f;
                            _groupDragUnit = dragLabel.DragUnit;
                            _groupDragAnchorIndex = dragLabel.SelectionIndex;
                            _groupDragAnchorRange = dragLabel.DragAnchorRange;
                            // Shift keeps the existing anchor and moves only the loose end,
                            // so a click then a shift-click covers the span between them —
                            // and a drag from there carries on extending from the same anchor.
                            if (button.Modifiers.HasFlag(KeyModifiers.Shift) && grp.FocusIndex >= 0
                                && _groupDragUnit == SelectionUnit.Character)
                            {
                                grp.ExtendTo(dragLabel.SelectionIndex, dragLabel.CaretOffset);
                            }
                            else
                            {
                                // A double or triple press starts with its whole word or line
                                // already selected, which is the range the label worked out.
                                grp.Anchor(dragLabel.SelectionIndex, _groupDragAnchorRange.Start);
                                if (_groupDragUnit != SelectionUnit.Character)
                                    grp.ExtendTo(dragLabel.SelectionIndex, _groupDragAnchorRange.End);
                            }
                            RepaintGroup(grp);
                        }
                        else
                        {
                            _textElementDragTarget = dragLabel;
                        }
                        _selectionScroll = NearestScrollView(dragLabel);
                        TrackSelectionPointer(effectiveBtnPos);
                    }
                    if (textDrag) _dragTree = TopOf(target);

                    // Record potential drag source if the element (or ancestor) is draggable
                    // In an overlay too (a dialog's own drag and drop: its rows, chips, tiles).
                    // Not for a finger: a finger that moves scrolls, and drags only from a long press
                    // (docs/design/GESTURES.md §4).
                    if (button.Button == 0 && !PointerContext.IsTouch
                        && _textInputDragTarget is null && _textAreaDragTarget is null && _textElementDragTarget is null && _groupDragToken is null)
                    {
                        var draggable = FindDraggableAncestor(target);
                        if (draggable is not null)
                        {
                            _potentialDragSource = draggable;
                            _dragStartPos = pos;
                        }
                    }

                    // Right-click: show context menu. Allowed on overlay hits too so a
                    // text input inside a dialog gets its Cut/Copy/Paste menu; the menu
                    // is itself an overlay and stacks above the dialog.
                    if (button.Button == 2)
                        TryShowContextMenu(target, pos);
                }
                else
                {
                    // A finger's tap moves the focus its press would have moved, before the click, as a
                    // mouse's press does; a cancel, a slide or a gesture's claim drops the move.
                    if (_releaseOnPressed && !PointerContext.Cancelling) TakeTouchPressFocus(target);
                    else _touchPressFocus = null;
                    var (upEvt, clickEvt, dblClickEvt) = _pointerState.HandlePointerUp(target, effectiveBtnPos, button.Button, button.Modifiers);
                    DispatchRelease(upEvt, target);
                    TakePointerHold(upEvt, null, isOverlayHit ? overlayOffset : default);
                    if (clickEvt is not null)
                    {
                        EventDispatcher.Dispatch(clickEvt, target);
                        // A label's click is its check box's, as in a web page. The press focused it. One that followed a
                        // link in the label stopped there.
                        if (target.Labelled is CheckboxElement or RadioButtonElement or ToggleSwitchElement
                            && clickEvt is { Handled: false, StopPropagation: false })
                            EventDispatcher.Dispatch(new ClickEvent { Position = clickEvt.Position, Button = clickEvt.Button, Modifiers = clickEvt.Modifiers },
                                target.Labelled!);
                    }
                    if (dblClickEvt is not null)
                        EventDispatcher.Dispatch(dblClickEvt, target);
                }
                break;
            }

            case InputEvent.TouchInput touch:
                HandleTouch(touch);
                break;

            case InputEvent.PointerLeftWindowInput:
            {
                // Out of the window, the pointer is over nothing of ours: leave the hover
                // chain as a move onto empty space would, or a button at the edge (or a web
                // page) keeps its hover state until the pointer comes back. Not while a press
                // holds the pointer — the platform keeps sending that element moves outside.
                if (_pointerCaptureTarget is not null || _isDragging || _autoScrollTarget is not null) break;
                MoveHoverTo(null, default, KeyModifiers.None);
                _cursorFollowsHover = false;
                SetScrollbarHover(null, default);
                _pointerOnTooltip = false;
                UpdateTooltipHover(null);
                break;
            }

            case InputEvent.MouseWheelInput wheel:
            {
                _fling = null;   // the wheel takes over from a finger's throw
                var pos = new Point(wheel.MouseX, wheel.MouseY);
                // Overlays first, as a press does: a wheel over a dialog or a popup list is
                // that overlay's, not the page's underneath it.
                var (overlayTarget, overlayOffset) = HitTestOverlays(pos);
                var target = overlayTarget ?? HitTester.HitTest(_root, pos);
                if (target is not null)
                {
                    var at = overlayTarget is not null
                        ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
                        : pos;
                    long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                    var scroll = new ScrollEvent
                    {
                        Position = at, DeltaX = wheel.DeltaX, DeltaY = wheel.DeltaY, Modifiers = wheel.Modifiers,
                        Latched = _wheelGesture.LatchFor(target, now),
                    };
                    EventDispatcher.Dispatch(scroll, target);
                    _wheelGesture.Dispatched(scroll, now);
                }
                break;
            }

            case InputEvent.KeyInput key:
            {
                // Any key that means something on its own is the keyboard taking over, as a
                // browser's :focus-visible has it: the focus shows its ring from now on, wherever
                // a handler moves it — an arrow through a tab strip, not only Tab.
                if (key.IsDown && IsKeyboardUse(key))
                    _focusFromKeyboard = true;
                // A key while a press holds the reader's focus move: the move is told first, so the
                // key's own focus move, if it makes one, is told as any key's is.
                if (key.IsDown && _a11yPressHold >= 0 && !IsModifierKey(key.KeyCode))
                    EndA11yPressHold();

                // F12 cycles DevTools: enabled → enabled + continuous redraw → disabled
                if (key.IsDown && key.KeyCode == KeyCode.F12 && Application.DevToolsHotkeysEnabled)
                {
                    if (!_devTools.IsEnabled)
                    {
                        _devTools.IsEnabled = true;
                    }
                    else if (!_devTools.ContinuousRedraw)
                    {
                        _devTools.ContinuousRedraw = true;
                    }
                    else
                    {
                        _devTools.IsEnabled = false;
                        _devTools.ContinuousRedraw = false;
                        _devTools.HoveredElement = null;
                    }
                    _devTools.ShowBoundingBoxes = _devTools.IsEnabled;
                    // The HUD and the boxes come or go: the window's own drawing, which no
                    // element marks.
                    _root.MarkPaintDirty();
                    break;
                }

                // Trace recording is a developer surface like the HUD, so the same
                // switch governs it. The HULTUI_TRACE environment variable still
                // works either way, which is what benchmark automation uses.
                if (key.IsDown && key.KeyCode == KeyCode.F11 && Application.DevToolsHotkeysEnabled)
                {
                    if (!Tracer.IsRecording)
                    {
                        Tracer.StartRecording();
                        // Same graphics stamp the env-driven path gets at startup.
                        if (PlatformWindow.DescribeGraphics() is { } gfx)
                            Tracer.Annotate("Graphics", gfx);
                    }
                    else
                        Tracer.StopRecording(FrameTracer.DefaultPath);
                }

                // Alt held shows the mnemonics of buttons and check boxes, as a menu bar's titles; AltGr,
                // which types, does not (the test MenuBar.HandleKey makes).
                if (key.KeyCode is KeyCode.AltLeft or KeyCode.AltRight)
                {
                    if (!key.IsDown) SetMnemonicCues(false);
                    else if ((key.KeyCode == KeyCode.AltLeft || key.ModifierKeys == ModifierKeys.None)
                        && (key.ModifierKeys & ModifierKeys.AltGr) == 0)
                        SetMnemonicCues(true);
                }

                // Escape (or Back) puts back what a click picked up, and does nothing else.
                if (key.IsDown && key.KeyCode is KeyCode.Escape or KeyCode.Back && CancelPointerHold()) break;

                // Escape closes an open tooltip and nothing else: a dialog or a menu under it takes
                // the next one (WCAG 1.4.13, dismissible).
                if (key.IsDown && key.KeyCode == KeyCode.Escape && DismissTooltip()) break;

                // The window's own keys first, whatever holds the keyboard (PreviewKeyDown). A key
                // it ends goes nowhere else, and the text it would type is held back from the text
                // input that follows it.
                if (key.IsDown)
                {
                    _previewStoppedText = null;
                    if (PreviewKeyDown is { } preview)
                    {
                        var previewEvent = NewKeyDown(key, KeyTarget());
                        preview(previewEvent);
                        if (previewEvent.StopPropagation)
                        {
                            _previewStoppedText = key.Text;
                            break;
                        }
                    }
                }

                // Back with a context menu open closes the menu, as Escape does, before an app's
                // handler (a page's history) could take it under the menu.
                if (key.IsDown && key.KeyCode == KeyCode.Back && _contextMenuElement is not null)
                {
                    HandleMenuKey(key with { KeyCode = KeyCode.Escape, Text = null });
                    break;
                }

                // An open context menu takes its keys (HandleMenuKey) without taking the focus.
                if (key.IsDown && _contextMenuElement is not null && HandleMenuKey(key)) break;

                // Back (docs/design/ANDROID-PLATFORM.md §4): the app's handlers first, as any key;
                // then what Escape would do where the keyboard is (close a dialog, a popover, a
                // dropdown, leave full screen); and when Escape found nothing to do either, the
                // system's own back, which on Android moves the app to the background.
                if (key.IsDown && key.KeyCode == KeyCode.Back)
                {
                    var backTarget = KeyTarget();
                    var back = NewKeyDown(key, backTarget);
                    EventDispatcher.Dispatch(back, backTarget);
                    if (back.StopPropagation || back.Handled) break;

                    int overlaysBefore = _overlays.Count;
                    var escape = NewKeyDown(key with { KeyCode = KeyCode.Escape, ScanCode = 0, Text = null }, backTarget);
                    EventDispatcher.Dispatch(escape, backTarget);
                    if (escape.StopPropagation || escape.Handled || _overlays.Count < overlaysBefore) break;

                    _keyUnused = true;
                    Application.SystemBack?.Invoke();
                    break;
                }

                // Tab / Shift+Tab focus traversal. Dispatch the key to the focused
                // element first so an app can observe or intercept Tab; a handler
                // that sets StopPropagation cancels the default traversal (mirrors a
                // browser's preventDefault on a Tab keydown). Without this the key
                // never reached KeyDown handlers at all, so app-level Tab bindings
                // were silently dead. Only a plain Tab or Shift+Tab traverses, as in a
                // browser: Ctrl+Tab, Alt+Tab and Super+Tab are the app's or the desktop's,
                // and one that nothing took does nothing.
                if (key.IsDown && key.KeyCode == KeyCode.Tab)
                {
                    var tabTarget = KeyTarget();
                    var tabEvent = NewKeyDown(key, tabTarget);
                    EventDispatcher.Dispatch(tabEvent, tabTarget);
                    if (tabEvent.StopPropagation)
                        break;

                    // A host's own controls come after the last element (SendInput): no wrap there.
                    bool moved = (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0
                        && MoveFocus(forward: !key.Modifiers.HasFlag(KeyModifiers.Shift), wrap: !_fromHost);
                    _keyUnused = !moved && !tabEvent.Handled;
                    break;
                }

                // OK on a D-pad, on a field whose keyboard is not open: the keyboard comes up, and the
                // field does not take it as its Enter (which would submit the form).
                if (key.IsDown && OpensKeyboardOnEnter(key)) break;

                var target = KeyTarget();
                bool copied = false;
                // Ctrl/Cmd+C over a grouped label copies the whole cross-label selection
                // (the label's own handler skips grouped copy, so there's no double).
                // Keyed off the group holding the selection rather than off the focused
                // element: in a virtualized list the label the user pressed in may have been
                // recycled by the time they hit Ctrl+C, and the copy has to work anyway.
                // The text comes from the group's model, so it spans lines that were never
                // realized — copying 900 lines does not need 900 live labels.
                if (key.IsDown && key.KeyCode == KeyCode.C
                    && KeyChord.IsPrimaryHeld(key.Modifiers)
                    && _activeTextGroup is { HasSelection: true } copyGroup)
                {
                    var text = copyGroup.SelectedText;
                    if (text.Length > 0) Clipboard?.SetText(text);
                    copied = text.Length > 0;
                }
                if (key.IsDown)
                {
                    // Shift+navigation moves the loose end of a group selection, which
                    // changes the highlight on labels other than the focused one — so the
                    // whole realized group repaints, exactly as it does after a drag.
                    int before = _activeTextGroup?.Version ?? 0;
                    var down = NewKeyDown(key, target);
                    EventDispatcher.Dispatch(down, target);
                    // A handler used the key and dropped what it types (KeyDownEvent.SuppressText).
                    if (down.TextSuppressed) _previewStoppedText = key.Text;
                    if (_activeTextGroup is { } keyed && keyed.Version != before)
                        RepaintGroup(keyed);
                    // The Menu key and Shift+F10, when nothing took them: the context menu of the
                    // key's target, or of its nearest ancestor that has one; in a list, of the row
                    // the keyboard is on first.
                    bool acted;
                    if (!down.StopPropagation && !down.Handled && _contextMenuElement is null
                        && IsContextMenuKey(down) && target is not null)
                        acted = OpenContextMenu(target);
                    // A D-pad's arrow that nothing used moves the focus (docs/design/DPAD-FOCUS.md).
                    else if (_arrowKeysMoveFocus && !down.StopPropagation && !down.Handled
                        && _contextMenuElement is null && ArrowDirection(key) is { } direction)
                        acted = MoveFocusInDirection(direction);
                    else acted = ScrollByUnusedKey(down, target);
                    _keyUnused = !acted && !copied && !down.Handled && !down.StopPropagation
                        && !down.UsedUnmarked && !down.TextSuppressed;
                }
                else
                {
                    EventDispatcher.Dispatch(
                        new KeyUpEvent { Key = key.KeyCode, Modifiers = key.Modifiers, ScanCode = key.ScanCode },
                        target);
                }
                break;
            }

            case InputEvent.TextInputInput textInput:
            {
                // Text committed: whatever the input method composed is done.
                _composing = false;
                // The text of a key PreviewKeyDown ended: not typed. Only the input right behind
                // the key, and only the same text (an IME's commit is not the key's).
                if (_previewStoppedText is { } stopped)
                {
                    _previewStoppedText = null;
                    if (stopped == textInput.Text) break;
                }
                // Text no key brought (the WinForms host's AltGr keys, text that came late) is the
                // open menu's, as a typed character; it never reaches the element under the menu.
                if (_contextMenuElement is not null)
                {
                    char typed = ContextMenuElement.TypedChar(textInput.Text);
                    if (typed != '\0')
                        DeepestContextMenu!.HandleTypedKey(typed, alt: false, Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                    ShowMenuMnemonics();
                    break;
                }
                var target = KeyTarget();
                EventDispatcher.Dispatch(new TextInputEvent { Text = textInput.Text }, target);
                NoteTypedIntoSyncTarget(target);
                break;
            }

            case InputEvent.InputMethodEditInput edit:
                HandleInputMethodEdit(edit);
                break;

            case InputEvent.TextEditingInput editInput:
            {
                // An empty edit is a commit or a cancel.
                _composing = editInput.Text.Length > 0;
                // A composition under an open menu: the menu has the keys, so the field does not.
                if (_contextMenuElement is not null) break;
                var target = KeyTarget();
                EventDispatcher.Dispatch(new TextEditingEvent
                {
                    Text = editInput.Text,
                    SegmentStart = editInput.SegmentStart,
                    SegmentLength = editInput.SegmentLength,
                }, target);
                break;
            }

            // ──── OS-level drag & drop ────
            case InputEvent.DropBeginInput begin:
            {
                _isExternalDrag = true;
                _isDragging = true;
                _dragData = new DragData { NativeData = begin.NativeData };
                _dragHoveredElement = null;
                _dragAccepted = false;
                _dragModifiers = KeyModifiers.None;
                break;
            }

            case InputEvent.DropPositionInput dropPos:
            {
                if (!_isExternalDrag) break;
                var pos = new Point(dropPos.X, dropPos.Y);
                UpdateDragHover(pos, dropPos.Modifiers);
                if (dropPos.Feedback is { } feedback) feedback.Accepted = _dragAccepted;
                break;
            }

            case InputEvent.DropFileInput dropFile:
            {
                if (_dragData is not null)
                    _dragData.Files.Add(dropFile.Path);
                break;
            }

            case InputEvent.DropTextInput dropText:
            {
                if (_dragData is not null)
                    _dragData.Text = dropText.Text;
                break;
            }

            case InputEvent.DropCompleteInput complete:
            {
                bool dropped = EndExternalDrag(complete.Modifiers);
                if (complete.Feedback is { } feedback) feedback.Accepted = dropped;
                break;
            }

            case InputEvent.DropCancelInput:
            {
                if (_isExternalDrag) CancelExternalDrag();
                break;
            }
        }

        // The press that holds the reader's focus move let go, its release and its click handled (by
        // whichever path above took them): the move is told now, at the end of this input's frame, after
        // what the click changed.
        if (_a11yPressHold >= 0 && evt is InputEvent.MouseButtonInput { IsDown: false } released
            && released.Button == _a11yPressHold)
            EndA11yPressHold();

        // The input safety net. An app handler may change what is drawn without marking
        // anything dirty (the imperative-mutation convention; HULTUI002 catches the common
        // miss), so an input that ran one gets a frame. Every input follows the same rule: a
        // key-up, a wheel notch that scrolls nothing or a press on static content used to
        // force a frame as well, whatever it changed — the up frame was 42–46 % of a key
        // press's frame time in Junction and Vesper Commander. Nothing else needs the net:
        // the framework's own handlers (owned, OnOwn) and passive ones (OnPassive) mark what
        // they change, as do interaction styles, scrolling, overlays and capture drags. What
        // counts as "a handler ran" is an ordinary handler for an event this input
        // dispatched (the key, the press and its focus and blur, the click, the drag's
        // enter, over and leave) on that event's path. The rest of the conditions are the
        // window's own drawing: a hover change that is drawn with no mark of its own, the drag
        // ghost (while a drag runs and on the input that ends it) and the focus ring, which
        // moves with the focus and shows or hides as the keyboard takes over or the pointer does.
        // A hover change mostly asks for its frame itself, as after the settle (SettleHover): a
        // hover or pressed look marks its element (InteractionStyles), a scrollbar its bar, a
        // tooltip opens an overlay, an owned enter or leave handler marks what it changes, and an
        // app's runs as a handler above. Only two things draw from the hover with nothing marked:
        // a list's tint under the row the pointer is on (VirtualListElement.HoverHighlight,
        // counted by DrawnHoverChanges) and the DevTools inspector, which draws the hovered
        // element's box — on a change only: a render per move while it is open just spins the
        // FPS counter. Every hover change drew a frame: a sweep of the pointer down Junction's
        // diff drew 42 for 52 moves, the same pixels each time (plan 17 round 13).
        if (EventDispatcher.HandlerInvocationCount != handlersBefore     // a handler ran — may have mutated silently
            || (!ReferenceEquals(_lastHoveredElement, hoveredBefore)     // the hover moved, onto or off something
                && (_pointerState.DrawnHoverChanges != drawnHoverBefore  //   drawn from it: a list's row tint
                    || _devTools.IsEnabled))                             //   or the inspector's box
            || _isDragging || draggingBefore                             // drag ghost follows the cursor, or goes
            || !ReferenceEquals(_focusManager.FocusedElement, focusedBefore)
            || (_focusFromKeyboard != keyboardBefore && _focusManager.FocusedElement is not null))
        {
            _root.MarkPaintDirty();
        }

        // The hovered element may have gone (a build while a press held the pointer that this input
        // let go of, an overlay this input closed). With nothing marked the window shows the tree as
        // it is laid out, so hover is settled now (SettleHover), and that asks for a frame only for
        // what it draws: a list's tint, an app's enter or leave handler, the inspector. Otherwise the
        // end of the frame this input has marked settles it, against the tree that frame draws. The
        // release asked for a frame every time: a right click in Vesper Commander, whose mark rebuilt
        // the rows under the held button, drew its release as the same pixels 6 times of 6 (plan 17
        // round 15).
        if (_hoverMayBeStale && !PointerHeld)
        {
            if (_lastHoveredElement is { } hovered && !IsShownInWindow(hovered))
            {
                if (ShowsTreeAsLaidOut()) SettleHover();
                else _root.MarkPaintDirty();
            }
            else _hoverMayBeStale = false;
        }

        // Content scrolled under the pointer while a press held it (a drag, a selection's edge scroll, the
        // autoscroll, a press that scrolled what it selected into view): hover follows it at the release
        // (FollowScrollWithHover). With nothing marked, now, asking for a frame only when that changes
        // something drawn (the tint, a handler, the inspector, as SettleHover); otherwise in the frame
        // this input has marked, before it draws. It asked for a frame every time: a click on a request
        // in Meridian's map, which scrolls the row into view under the held button, drew its release
        // as the same pixels 9 times of 10 (plan 17 round 15).
        if (evt is InputEvent.MouseButtonInput { IsDown: false } && !PointerHeld && _lastHoveredElement is not null
            && _contentMovesFollowed != ScrollViewElement.ContentMoves)
        {
            if (!ShowsTreeAsLaidOut()) _root.MarkPaintDirty();
            else
            {
                int drawn = _pointerState.DrawnHoverChanges;
                if (FollowScrollWithHover() || _pointerState.DrawnHoverChanges != drawn || _devTools.IsEnabled)
                    _root.MarkPaintDirty();
            }
        }
    }

    /// <summary>Whether nothing is marked in the main tree or any open overlay: the window shows the
    /// trees as they are styled and laid out, so hover can be hit-tested against them at once, as a
    /// move is, rather than at the end of a frame.</summary>
    private bool ShowsTreeAsLaidOut()
    {
        if (_root is null || _root.DirtyFlags != DirtyFlags.None) return false;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i].Content.DirtyFlags != DirtyFlags.None) return false;
        return true;
    }

    // ── Cross-label (group) text selection ──

    /// <summary>Extends the active group selection to the pointer position.</summary>
    private void UpdateGroupDrag(Point pos)
    {
        if (_groupDragToken is null) return;
        var focus = FindGroupLabelAt(pos, _groupDragToken);
        if (focus is null || focus.SelectionIndex < 0) return;
        int offset = focus.OffsetAt(pos);
        if (_groupDragUnit == SelectionUnit.Character)
        {
            _groupDragToken.ExtendTo(focus.SelectionIndex, offset);
        }
        else
        {
            // Word- or line-granular drag: the pointer's unit is taken whole, and which end
            // of the anchor unit stays put depends on which side of it the pointer is on —
            // compared by (line, offset), since the drag runs across labels.
            var hit = focus.UnitRangeAt(offset, _groupDragUnit);
            bool before = focus.SelectionIndex < _groupDragAnchorIndex
                || (focus.SelectionIndex == _groupDragAnchorIndex && hit.Start < _groupDragAnchorRange.Start);
            _groupDragToken.Anchor(_groupDragAnchorIndex,
                before ? _groupDragAnchorRange.End : _groupDragAnchorRange.Start);
            _groupDragToken.ExtendTo(focus.SelectionIndex, before ? hit.Start : hit.End);
        }
        RepaintGroup(_groupDragToken);
    }

    // ── A selection dragged past the edge of its view ──

    private static ScrollViewElement? NearestScrollView(Element element)
    {
        for (var e = element.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement view) return view;
        return null;
    }

    private void TrackSelectionPointer(Point pos)
    {
        _selectionPointer = pos;
        _selectionScrollStalled = false;
    }

    /// <summary>
    /// Whether a scrollbar or text drag holds the pointer, after letting go of any whose element
    /// has left the window — its dialog closed, or a rebuild replaced it — as a capture ends with
    /// its element. Held on, every move went to an element nobody could see, and nothing on
    /// screen heard the pointer until the release.
    /// </summary>
    private bool HoldsElementDrag()
    {
        if (_scrollbarDragTarget is null && _textInputDragTarget is null && _textAreaDragTarget is null
            && _textElementDragTarget is null && _groupDragToken is null)
            return false;

        if (_scrollbarDragTarget is Element bar && !IsShownInWindow(bar))
        {
            _scrollbarDragTarget.EndScrollbarDrag();
            _scrollbarDragTarget = null;
        }
        if (_textInputDragTarget is { } input && !(input.IsEffectivelyEnabled && IsShownInWindow(input)))
        {
            input.EndDrag();
            _textInputDragTarget = null;
        }
        if (_textAreaDragTarget is { } area && !(area.IsEffectivelyEnabled && IsShownInWindow(area)))
        {
            area.EndDrag();
            _textAreaDragTarget = null;
        }
        if (_textElementDragTarget is { } label && !(label.IsEffectivelyEnabled && IsShownInWindow(label)))
        {
            label.EndDrag();
            _textElementDragTarget = null;
        }
        // A group's labels come and go as a list recycles them; only its whole tree going ends it.
        if (_groupDragToken is not null && (_dragTree is null || !IsShownInWindow(_dragTree)))
            _groupDragToken = null;

        if (_scrollbarDragTarget is null && _textInputDragTarget is null && _textAreaDragTarget is null
            && _textElementDragTarget is null && _groupDragToken is null)
        {
            _dragTree = null;
            _selectionScroll = null;
            return false;
        }
        return true;
    }

    /// <summary>A window point in the space of the tree the drag started in (<see cref="_dragTree"/>):
    /// less the overlay's place, read live, so a popover placed again mid-drag stays right.</summary>
    private Point ToDragTree(Point pos)
    {
        var origin = _dragTree?.OverlayOrigin ?? default;
        return new Point(pos.X - origin.X, pos.Y - origin.Y);
    }

    private static Element TopOf(Element element)
    {
        while (element.Parent is { } parent) element = parent;
        return element;
    }

    /// <summary>
    /// <paramref name="pos"/> held inside the selection's view. Past its edge the selection
    /// stops at the text on the edge, and the scroll brings the rest to it: extending to text the
    /// reader cannot see would select lines they never saw go by, and a group finds no label out
    /// there to extend to at all.
    /// </summary>
    private Point WithinSelectionView(Point pos)
    {
        if (_selectionScroll is not { IsDetached: false } view) return pos;
        var box = view.ScreenContentBox;
        return box.Height < 2f ? pos : new Point(pos.X, Math.Clamp(pos.Y, box.Y + 1f, box.Bottom - 1f));
    }

    /// <summary>How far the pointer is above (negative) or below (positive) the selection's view,
    /// or 0 while it is beside or within it.</summary>
    private float SelectionEdgeDistance(ScrollViewElement view)
    {
        var box = view.ScreenContentBox;
        if (_selectionPointer.Y < box.Y) return _selectionPointer.Y - box.Y;
        if (_selectionPointer.Y > box.Bottom) return _selectionPointer.Y - box.Bottom;
        return 0f;
    }

    private bool SelectionEdgeScrolling =>
        _selectionScroll is { IsDetached: false } view && !_selectionScrollStalled
        && (_groupDragToken is not null || _textElementDragTarget is not null)
        && SelectionEdgeDistance(view) != 0f;

    /// <summary>
    /// One frame of a selection held past the edge of its view: the view scrolls toward the
    /// pointer, faster the further past the edge it is, and the selection extends to the text now
    /// on the edge. Per frame rather than per move, because holding the pointer still is the
    /// gesture — no input arrives while the view goes on scrolling.
    /// </summary>
    private void TickSelectionEdgeScroll()
    {
        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        // At most a 30 fps frame's worth: the first tick past the edge can follow a long idle
        // stretch inside the view, and none of that was time spent scrolling.
        float dt = Math.Clamp((now - _selectionScrollLastMs) / 1000f, 0f, 1f / 30f);
        _selectionScrollLastMs = now;
        if (!SelectionEdgeScrolling) return;

        var view = _selectionScroll!;
        // Replaced by a rebuild rather than patched: scrolling it would move nothing on screen.
        // Shown rather than in the root: the view can be a dialog's.
        if (!IsShownInWindow(view)) { _selectionScroll = null; return; }

        if (!view.ScrollByUser(0f, SelectionEdgeDistance(view) * SelectionEdgeScrollGain * dt))
        {
            _selectionScrollStalled = true;   // at its end: nothing more until the pointer moves
            return;
        }
        var at = WithinSelectionView(_selectionPointer);
        if (_groupDragToken is not null) UpdateGroupDrag(at);
        else _textElementDragTarget?.UpdateDragPosition(at);
    }

    /// <summary>
    /// Marks every realized label of a group for repaint. The labels derive their highlight
    /// from the group, so this is all that is needed after the selection moves — and the
    /// labels that are not realized need nothing, which is the point.
    /// </summary>
    private void RepaintGroup(TextSelectionGroup group) =>
        ForEachShownGroupLabel(group, static label => label.MarkPaintDirty());

    /// <summary><see cref="ForEachGroupLabel"/> over the root and every open overlay: a group can
    /// be in a dialog, whose labels the root's walk never reaches. No overlays, no extra walk.</summary>
    private void ForEachShownGroupLabel(TextSelectionGroup token, Action<TextElement> visit)
    {
        ForEachGroupLabel(_root, token, visit);
        for (int i = 0; i < _overlays.Count; i++)
            ForEachGroupLabel(_overlays[i].Content, token, visit);
    }

    /// <summary>
    /// Calls <paramref name="visit"/> on every realized label of <paramref name="token"/> under
    /// <paramref name="el"/>. Order does not matter: each label knows its own model index, so the
    /// highlight no longer depends on tree order. Visited in place rather than collected: a drag
    /// walks the group on every move and, held past its view's edge, every frame, and a list of
    /// the labels was 1.1 KB a move over Vesper's viewer (plan 17, round 9). The callers pass
    /// static lambdas, which are made once.
    /// </summary>
    private static void ForEachGroupLabel(Element? el, TextSelectionGroup token, Action<TextElement> visit)
    {
        if (el is null) return;
        if (el is TextElement te && te.Selectable && ReferenceEquals(te.SelectionGroup, token))
            visit(te);
        var children = el.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) ForEachGroupLabel(children[i], token, visit);
    }

    /// <summary>The group label at <paramref name="pos"/>. Uses <see cref="HitTester"/> so it
    /// stays correct inside a scrolled list (row layout is unscrolled; the renderer applies the
    /// scroll offset, so raw layout coordinates can't be compared to the screen point). If the
    /// pointer is over the gutter/gap beside the code, it re-probes the code column (the anchor's
    /// X) at the pointer's Y so the drag still lands on the right line.</summary>
    private TextElement? FindGroupLabelAt(Point pos, TextSelectionGroup token)
    {
        // The tree the drag started in, whose space pos is in: a group in a dialog is not in the root.
        var tree = _dragTree ?? _root;
        if (tree is null) return null;
        if (GroupLabelFromHit(HitTester.HitTest(tree, pos), token) is { } direct)
            return direct;
        // Re-probe at the X the drag started from — remembered as a coordinate rather than as
        // the anchor label, which a virtualized list may already have recycled. The column
        // does not move, so the coordinate stays good for the life of the drag.
        return _groupDragX > 0
            ? GroupLabelFromHit(HitTester.HitTest(tree, new Point(_groupDragX, pos.Y)), token)
            : null;
    }

    private static TextElement? GroupLabelFromHit(Element? hit, TextSelectionGroup token)
    {
        for (var e = hit; e is not null; e = e.Parent)
            if (e is TextElement te && te.Selectable && ReferenceEquals(te.SelectionGroup, token))
                return te;
        return null;
    }

    /// <summary>A press's focus move: to <paramref name="focusTarget"/>, or off everything when it is
    /// null (a press on nothing focusable). The mouse's at its press; a finger's at its tap, or as a
    /// long press or a capture takes it (<see cref="TakeTouchPressFocus"/>).</summary>
    private void FocusForPress(Element? focusTarget, int button)
    {
        // What a reader hears of the move waits for the click (BeginA11yPressHold).
        bool focusedAlready = focusTarget is not null && ReferenceEquals(focusTarget, _focusManager.FocusedElement);
        if (!focusedAlready && _accessibilityBridge.IsActive)
            BeginA11yPressHold(button);
        _focusManager.SetFocus(focusTarget, FocusReason.Pointer);
        if (focusedAlready) TextInputAgain(focusTarget!);

        // Provide clipboard to text inputs when focused
        if (focusTarget is TextInputElement textInput)
            textInput.Clipboard = Clipboard;
        else if (focusTarget is TextAreaElement textArea)
            textArea.Clipboard = Clipboard;
        else if (focusTarget is ITextServicesClient client)
            client.Clipboard = Clipboard;
        else if (focusTarget is TextElement selectableLabel && selectableLabel.Selectable)
            selectableLabel.Clipboard = Clipboard;
    }

    /// <summary>
    /// Walks from the hit target up through ancestors to find the nearest focusable element, or the one
    /// a label is for (<see cref="TextElement.LabelFor{T}"/>).
    /// Returns null if no focusable ancestor exists (clicking on non-interactive area clears focus).
    /// <paramref name="at"/> is where the press is, in the target's tree: a text focusable for its links
    /// alone takes the focus on one of them, and leaves a press beside them to what it is in, a list's
    /// row say. Null when that is not known: not such a text, then.
    /// </summary>
    private static Element? FindFocusableAncestor(Element? target, Point? at)
    {
        var current = target;
        while (current is not null)
        {
            if (current.IsFocusable && (LinkNodes.Of(current) is not { OnlyStops: true } links || at is { } p && links.At(p) >= 0))
                return current;
            if (current.Labelled is { IsFocusable: true } field)
                return field;
            current = current.Parent;
        }
        return null;
    }

    /// <summary>The nearest scrollable surface above <paramref name="target"/> that opts into
    /// middle-click autoscroll and has somewhere left to scroll. Nested lists resolve
    /// inwards, which is what a pointer inside the inner one means.</summary>
    /// <remarks>Matched on <see cref="IAutoScrollable"/> rather than on a scroll view, because
    /// a text area scrolls its own wrapped rows without being one. Looking for the class meant
    /// the gesture worked on every list in an app and did nothing on the wall of text those
    /// lists were there to open — Meridian's response body, most visibly.</remarks>
    private static IAutoScrollable? FindAutoScrollAncestor(Element? target)
    {
        for (var current = target; current is not null; current = current.Parent)
            if (current is IAutoScrollable { MiddleClickAutoScroll: true, CanAutoScroll: true } sv)
                return sv;
        return null;
    }

    /// <summary>
    /// One frame of autoscroll. The pointer's offset from the anchor is a speed, not a
    /// distance, so the view keeps moving while the button is held even though no further
    /// input arrives — which is the whole difference between this and dragging the content
    /// around by hand.
    /// </summary>
    /// <remarks>The target was captured on press and a rebuild in between can reconcile it
    /// away; writing a scroll offset on that corpse lands on state nothing consumes (and
    /// throws under strict lifetime checks), so a detached one is re-resolved from the
    /// anchor and the gesture carries on.</remarks>
    private void TickAutoScroll()
    {
        if (_autoScrollTarget is null || _root is null) return;

        // Two ways the captured view stops being the live one, and IsDetached only covers the
        // first. A patch marks the *incoming* element detached and keeps the retained one, so
        // a target that was patched is still the right object. A rebuild that *replaces* the
        // element instead drops the old one from the tree without marking anything — it looks
        // perfectly alive, and scrolling it moves something nobody can see. Junction's diff
        // does exactly that, once, part way through a gesture: the scroll stopped dead and the
        // view sat at the top. Shown in the window, not in the root: a dialog's view is never
        // in the root, and taken for replaced on every frame it was found again under the
        // pointer — the scrim once the pointer left it, a second view, the page under a popover.
        var captured = (Element)_autoScrollTarget;
        if (captured.IsDetached || !IsShownInWindow(captured))
        {
            // Found again in the tree the press was in, under the anchor the press made rather
            // than the pointer, which is off the view by then: moving it away is the gesture. A
            // replaced root is the new root; an overlay that closed took its view with it, and
            // the gesture ends rather than going on in whatever is under the anchor now.
            Element tree;
            if (!_autoScrollInOverlay) tree = _root;
            else if (_autoScrollTree is { } overlayTree && IsShownInWindow(overlayTree)) tree = overlayTree;
            else
            {
                EndAutoScroll();
                return;
            }
            var origin = tree.OverlayOrigin;
            var anchor = new Point(_autoScrollOrigin.X - origin.X, _autoScrollOrigin.Y - origin.Y);
            var live = FindAutoScrollAncestor(HitTester.HitTest(tree, anchor));
            // Nothing yet: the replacement is built but this tick runs before layout, so on
            // its first frame it has no content size and cannot say whether it scrolls. Keep
            // the old reference and ask again next frame rather than giving up — dropping it
            // here ended the gesture for good, one frame after any rebuild.
            if (live is null) return;
            // Carry the position over, so a rebuild during the gesture does not throw the
            // reader back to the top. The same promise PatchFrom already keeps for a patched
            // scroll view; a replaced one had nobody keeping it.
            live.ScrollOffsetY = _autoScrollTarget.ScrollOffsetY;
            _autoScrollTarget = live;
        }

        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        float dt = Math.Clamp((now - _autoScrollLastMs) / 1000f, 0f, 0.25f);
        _autoScrollLastMs = now;

        float vx = Ramp(_autoScrollPointer.X - _autoScrollOrigin.X);
        float vy = Ramp(_autoScrollPointer.Y - _autoScrollOrigin.Y);
        if (vx == 0f && vy == 0f) return;   // back inside the dead zone: parked, not finished

        // A scroll view hears it as the user's (UserScrolled); a text area has no listener to tell.
        if (_autoScrollTarget is ScrollViewElement view) view.ScrollByUser(vx * dt, vy * dt);
        else _autoScrollTarget.ScrollBy(vx * dt, vy * dt);

        // Speed in layout units per second from the pointer's displacement on one axis,
        // measured past the dead zone so the first unit of movement outside it crawls
        // rather than jumping.
        static float Ramp(float displacement)
        {
            float magnitude = Math.Abs(displacement) - AutoScrollDeadZone;
            return magnitude <= 0f ? 0f : Math.Sign(displacement) * magnitude * AutoScrollGain;
        }
    }

    /// <summary>Ends a middle-button autoscroll: on the release, or when its overlay closes.</summary>
    private void EndAutoScroll()
    {
        _autoScrollTarget = null;
        _autoScrollTree = null;    // held past the gesture, a closed dialog's tree could not be collected
        _root?.MarkPaintDirty();   // take the anchor marker off the screen
        SetCursorOf(_lastHoveredElement);
    }

    /// <summary>The anchor an autoscroll is measured from: a ring at the dead zone's radius,
    /// so the circle you have to bring the pointer back into to stop is the one on screen.
    /// Drawn by the window rather than by the list, because it belongs to the gesture.</summary>
    private void RenderAutoScrollAnchor(IRenderContext ctx)
    {
        var theme = Application.Theme;
        float r = AutoScrollDeadZone;
        var box = new Rect(_autoScrollOrigin.X - r, _autoScrollOrigin.Y - r, r * 2, r * 2);
        ctx.DrawRoundedRect(box, new CornerRadius(r), theme.Surface, theme.Border, new Thickness(1f));
        ctx.DrawRoundedRect(
            new Rect(_autoScrollOrigin.X - 2f, _autoScrollOrigin.Y - 2f, 4f, 4f),
            new CornerRadius(2f), theme.TextColor, Color.Transparent, default);
    }

    // ──── Hover ────

    /// <summary>
    /// Points hover at what is under <paramref name="pos"/> (the overlays first, the topmost
    /// layer, then the main tree), and the cursor, the scrollbar's hover, the tooltip and the
    /// DevTools inspector with it. Returns the element and the point in its tree's coordinates.
    /// <paramref name="realize"/>: between a scroll and the drawing of its frame, the lists the
    /// point is over make the rows their offsets now show first (<see cref="HitTestRealizing"/>).
    /// </summary>
    private (Element? Target, Point At) HoverAt(Point pos, KeyModifiers modifiers, bool realize = false)
    {
        var (overlayTarget, overlayOffset) = HitTestOverlays(pos, pointer: true, realize);
        var target = overlayTarget ?? (realize ? HitTestRealizing(_root!, pos) : HitTester.PointerTarget(_root!, pos));
        // The Windows custom frame owns the maximize button as non-client
        // (HTMAXBUTTON); keep the client pipeline out of it.
        if (overlayTarget is null && IsNonClientMaximizeButton(target)) target = null;
        var at = overlayTarget is not null
            ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
            : pos;
        MoveHoverTo(target, at, modifiers);

        // Update cursor based on hovered element's resolved style. A scrollbar
        // track overrides to the default arrow, so a scrollable element's own
        // cursor (e.g. a TextArea's text caret) doesn't bleed onto its bar.
        // The bars are asked in their tree's space (at), as the press asks them.
        var cursor = CursorOf(target, at, modifiers);
        var cursorImage = CursorImageOf(target, cursor);
        _hoverCursorAt = (at, modifiers);
        IScrollbarDraggable? overScrollbar = null;
        for (var el = target; el is not null; el = el.Parent)
        {
            if (el is IScrollbarDraggable sb && sb.IsPointOverScrollbar(at))
            {
                cursor = CursorType.Default;
                cursorImage = null;
                overScrollbar = sb;
                break;
            }
        }
        var onBar = at;
        if (overScrollbar is null && !PointerContext.IsTouch && ScrollbarBeside(target, ref onBar) is { } beside)
        {
            cursor = CursorType.Default;
            cursorImage = null;
            overScrollbar = beside;
        }
        // A finger changes no cursor and widens no scrollbar: neither shows under a finger
        // (docs/design/POINTER-IDENTITY.md §3).
        if (PointerContext.IsTouch) return FinishHover(target, at);
        SetCursor(cursor, cursorImage);
        _hoverCursor = cursor;
        _hoverCursorImage = cursorImage;
        _cursorFollowsHover = overScrollbar is null;
        SetScrollbarHover(overScrollbar, onBar);
        return FinishHover(target, at);
    }

    /// <summary><see cref="HoverAt"/>'s tail, the mouse's and a finger's alike.</summary>
    private (Element? Target, Point At) FinishHover(Element? target, Point at)
    {
        // Tooltip tracking
        UpdateTooltipHover(target);

        // Update DevTools inspector
        if (_devTools.IsEnabled)
            _devTools.HoveredElement = target;
        return (target, at);
    }

    /// <summary>
    /// Moves hover to <paramref name="target"/>. When a build has removed the element hover was on
    /// since (or its overlay closed), the removed part of the chain leaves first and hover goes on
    /// from the deepest part still shown, which never lost the pointer: exactly one leave for each
    /// element that went and one enter for each that is new.
    /// </summary>
    private void MoveHoverTo(Element? target, Point at, KeyModifiers modifiers)
    {
        if (_lastHoveredElement is { } was && !ReferenceEquals(was, target) && !IsShownInWindow(was))
            _pointerState.LeaveRemoved(DeepestHoveredShown(), at, modifiers);
        _pointerState.UpdateHover(target, at, modifiers);
        _lastHoveredElement = target;
    }

    /// <summary>
    /// Hit-tests hover again where the pointer rests when the element it was over has left the
    /// window: a build removed it (a key switched the view, a list made its rows again) or its
    /// overlay closed. Left there, that element kept the whole old view alive through its Parent
    /// and Children links until the pointer next moved or left the window: Meridian with a
    /// 2,000-endpoint spec, 7.8 of 28 MB after a key switched the view. As a move there would,
    /// and as browsers do, the removed part of the chain gets its leave and the element now under
    /// the pointer its enter and its hover look, which the next frame draws. A tooltip owned by
    /// what went closes; one for the new element opens after the usual delay.
    ///
    /// <para>Not while a press holds the pointer (a capture, a drag, a selection, a slider, an
    /// autoscroll): hover stays as it is until the release, as on a move, and the release settles it,
    /// at once when nothing is marked, or else at the end of the frame it marked (HandleInputEvent's
    /// tail). Nothing when nothing is hovered (the pointer is outside the window or has
    /// never been in it), or when the hovered element is still shown, as after most builds: then this
    /// is one walk up from the hovered element, and only in a frame that changed some tree's children.</para>
    /// </summary>
    private void SettleHover()
    {
        if (PointerHeld) return;
        _hoverMayBeStale = false;
        if (_lastHoveredElement is not { } hovered || IsShownInWindow(hovered)) return;
        long handlers = EventDispatcher.HandlerInvocationCount;
        int drawn = _pointerState.DrawnHoverChanges;
        HoverAt(_pointerAt, _pointerModifiers);
        // What the new hover changes on screen mostly asks for its frame itself: a hover or pressed
        // look marks its element (InteractionStyles), a scrollbar its bar, a tooltip that closes the
        // window. Three things do not, and only they need a frame from here: a list's tint under the
        // row the pointer is on, drawn from the row's hover (VirtualListElement.HoverHighlight), an
        // app's enter or leave handler, which may change what is drawn without marking it (as after a
        // move, HandleInputEvent's tail), and the DevTools inspector, which draws the hovered element.
        // The frame was asked for every time: Junction's commit file walk, with the pointer resting on
        // the diff, drew each key twice, the second frame the same pixels (plan 17 round 12).
        if (EventDispatcher.HandlerInvocationCount != handlers || _pointerState.DrawnHoverChanges != drawn
            || _devTools.IsEnabled)
            _root?.MarkPaintDirty();
    }

    /// <summary>
    /// Hit-tests hover again where the pointer rests after some scroll view's content moved
    /// (<see cref="ScrollViewElement.ContentMoves"/>): the wheel, a key, a reveal, an offset set from
    /// code, a clamp, and with them a sticky header's shift. Called from a frame that draws, after its
    /// style, layout and overlays and before its accessibility phase and its drawing, so the frame
    /// that shows the scroll shows the hover where the pointer is, as browsers do: the row that
    /// scrolled away gets its leave, the row now under the pointer its enter, its hover look, a list's
    /// tint under it, the cursor it asks for, and a tooltip after the usual delay; a tooltip showing for
    /// what scrolled away closes, as on a move off it. Until plan 17's round 14 hover stayed on the row
    /// that scrolled away until the pointer moved (Junction's History after 4 of 4 wheel series). Also
    /// called from a release with nothing marked (below).
    ///
    /// <para>The lists under the pointer make the rows their offsets now show first, as drawing would
    /// next (<see cref="HitTestRealizing"/>). Nothing while a press holds the pointer (a drag keeps
    /// its target): the release follows, at once when nothing is marked and the window shows the
    /// trees as laid out, or else in the frame it marked (HandleInputEvent's tail). Nothing but a read when the
    /// pointer is outside the window or has never been in it. Touch arrives as SDL's mouse events and
    /// is followed as the mouse is.</para>
    /// </summary>
    /// <returns>Whether an enter or leave handler ran, which may have marked style or layout.</returns>
    private bool FollowScrollWithHover()
    {
        if (PointerHeld) return false;
        _contentMovesFollowed = ScrollViewElement.ContentMoves;
        if (_lastHoveredElement is null) return false;
        long handlers = EventDispatcher.HandlerInvocationCount;
        HoverAt(_pointerAt, _pointerModifiers, realize: true);
        return EventDispatcher.HandlerInvocationCount != handlers;
    }

    /// <summary>
    /// A hit test under <paramref name="top"/> (the root or an open overlay's content) that first
    /// makes the rows of the lists the point is over (<see cref="HitTester.PointerTarget"/>), as
    /// drawing would next, and drops what that marks on the way up, as the end of the frame drops what
    /// drawing marks: the style and layout the lists have done themselves for their new rows, and their
    /// change of children unless the tree had one already (a build). Left set, the layout marks would
    /// lay the window out again and the children's change would build the accessibility tree again
    /// in a scroll's frame, which drawing's rows never did.
    /// </summary>
    private static Element? HitTestRealizing(Element top, Point point)
    {
        var children = top.DirtyFlags & DirtyFlags.Children;
        var hit = HitTester.PointerTarget(top, point, realize: true);
        ClearFlags(top, DirtyFlags.Style | DirtyFlags.StyleSubtree | DirtyFlags.Layout | (DirtyFlags.Children & ~children));
        return hit;
    }

    /// <summary>Whether a press holds the pointer: a button is down (a press, a capture, a drag, a
    /// selection, a scrollbar thumb, an autoscroll), or an OS drag is over the window.</summary>
    private bool PointerHeld => _buttonsDown != 0 || _isDragging || _pointerHold is not null;

    /// <summary>After a release: the element that asks to hold the pointer past it
    /// (<see cref="PointerUpEvent.HoldPointer"/>) captures it, and one that held it already keeps it for
    /// as long as it says (the release of another button).</summary>
    private void TakePointerHold(PointerUpEvent up, Element? holder, Point offset)
    {
        if (up.Holder is { } asked) (_pointerCaptureTarget, _pointerHold, _pointerCaptureOffset) = (asked, up.Holding, offset);
        else if (_pointerHold is { } holding)
        {
            if (holder is not null && holding()) _pointerCaptureTarget = holder;
            else _pointerHold = null;
        }
    }

    /// <summary>Whether an element holds the pointer past its release. One that has let go by itself (a
    /// key moved its edge, or it left the window) loses the capture here.</summary>
    private bool HoldsPointer()
    {
        if (_pointerHold is not { } holding) return false;
        if (_pointerCaptureTarget is not null && holding()) return true;
        _pointerHold = null;
        _pointerCaptureTarget = null;
        return false;
    }

    /// <summary>Takes the pointer back from the element that holds it past its release, as the system
    /// taking a press does: a <see cref="PointerCancelEvent"/>, on which it undoes what it began. False
    /// when none held it.</summary>
    private bool CancelPointerHold()
    {
        if (!HoldsPointer()) return false;
        var holder = _pointerCaptureTarget!;
        _pointerHold = null;
        _pointerCaptureTarget = null;
        _pointerState.CancelPress();
        EventDispatcher.Dispatch(new PointerCancelEvent
        {
            Position = new Point(_pointerAt.X - _pointerCaptureOffset.X, _pointerAt.Y - _pointerCaptureOffset.Y),
            Modifiers = _pointerModifiers,
        }, holder);
        // Hover stood still meanwhile; it catches up with the pointer once what was put back is laid out.
        RequestPostFrameCallback(() =>
        {
            if (!PointerHeld && _pointerCaptureTarget is null && _lastHoveredElement is not null)
                HoverAt(_pointerAt, _pointerModifiers);
        });
        return true;
    }

    /// <summary>Where the pointer is, its modifiers and its buttons, from every pointer input, before
    /// anything (the DevTools picker) can swallow it.</summary>
    private void NotePointer(InputEvent evt)
    {
        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
                _pointerAt = new Point(move.X, move.Y);
                _pointerModifiers = move.Modifiers;
                break;
            case InputEvent.MouseButtonInput button:
                _pointerAt = new Point(button.X, button.Y);
                _pointerModifiers = button.Modifiers;
                int bit = 1 << (button.Button & 31);
                _buttonsDown = button.IsDown ? _buttonsDown | bit : _buttonsDown & ~bit;
                break;
            case InputEvent.MouseWheelInput wheel:
                _pointerAt = new Point(wheel.MouseX, wheel.MouseY);
                _pointerModifiers = wheel.Modifiers;
                break;
        }
    }

    /// <summary>Before a frame's flags are cleared: a change of some tree's children in it (a build
    /// before it, or a list that realized its rows as it was drawn) may have taken away the hovered
    /// element, or the scroller the last wheel gesture latched to. Nothing when neither is held;
    /// otherwise a flag read, one per open overlay, and the walk up from a latched scroller only
    /// in a frame that changed some tree.</summary>
    private void NoteStructureChange()
    {
        if (_lastHoveredElement is null && _wheelGesture.Latched is null) return;
        if (!SomeTreeChangedChildren()) return;
        if (_lastHoveredElement is not null) _hoverMayBeStale = true;
        // A latched scroller the build removed: held until the next wheel event — which may be
        // minutes away, or never — it kept the whole view it was in alive (Meridian's Discovery
        // map behind the Requests view, 8 MB at 2,000 endpoints). Checked whether or not anything
        // is hovered: the pointer may have left the window.
        if (_wheelGesture.Latched is { } latched && !IsShownInWindow(latched))
            _wheelGesture.Release();
    }

    /// <summary>Whether the children of the window's tree or an open overlay's changed in this
    /// frame (<see cref="DirtyFlags.Children"/> reaches the top of its tree).</summary>
    private bool SomeTreeChangedChildren()
    {
        if ((_root!.DirtyFlags & DirtyFlags.Children) != 0) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if ((_overlays[i].Content.DirtyFlags & DirtyFlags.Children) != 0) return true;
        return false;
    }

    /// <summary>How many times a frame tells changed boxes and lays out what their handlers changed
    /// before it leaves the rest to the next frame. A handler that grows what it measures would
    /// otherwise never let the frame finish; this way it costs a frame each time instead.</summary>
    internal const int LayoutChangeRounds = 4;

    private readonly List<Element> _layoutChanged = [];
    private bool _layoutChangesLeft, _layoutChangeLoopTold;

    /// <summary>
    /// Raises <see cref="LayoutChangedEvent"/> on each element a pass laid out at a box it was not
    /// told yet, then styles and lays out again what the handlers marked, so the frame drawn has
    /// it, and tells what that moved, up to <see cref="LayoutChangeRounds"/> times.
    /// </summary>
    private void DeliverLayoutChanges(Theme theme, ref bool styleWasDirty, ref bool layoutWasDirty,
        ref OverlayChanges overlayChanges)
    {
        _layoutChangesLeft = false;
        for (int round = 0; round < LayoutChangeRounds && _layoutEngine.HasLayoutChanges; round++)
        {
            _layoutChanged.Clear();
            _layoutEngine.TakeLayoutChanges(_layoutChanged);
            bool told = false;
            // By index: a handler can lay out nothing, but it can add to the engine's list only
            // through a pass, which runs after this loop.
            for (int i = 0; i < _layoutChanged.Count; i++)
            {
                var element = _layoutChanged[i];
                // One a build removed or whose overlay closed since the pass is not told; back in a
                // tree, it hears its box as new (Unmount forgets the one it was told).
                if (!IsShownInWindow(element) || !element.HasEventHandler<LayoutChangedEvent>()) continue;
                if (LayoutWatch.Tell(element) is not { } evt) continue;
                EventDispatcher.DispatchDirect(evt, element);
                told = true;
            }
            _layoutChanged.Clear();
            if (!told || _root is null) return;

            // A reconcile a handler's signal write deferred, then what the handlers marked.
            TreeDiffer.DrainDeferred();
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
                styleWasDirty = true;
            }
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutRoot();
                layoutWasDirty = true;
                UpdateCaptionHeight();
            }
            if (_overlays.Count > 0) overlayChanges |= PrepareOverlays(theme);
        }
        // The last round's layout may have moved something again: told in the next frame, which
        // NeedsDraw asks for. Only a box that is new is kept; one laid out where it was told is not.
        _layoutChanged.Clear();
        _layoutEngine.TakeLayoutChanges(_layoutChanged);
        for (int i = 0; i < _layoutChanged.Count; i++)
            if (IsShownInWindow(_layoutChanged[i]) && LayoutWatch.IsUntold(_layoutChanged[i]))
                _layoutEngine.NoteLayoutChange(_layoutChanged[i]);
        _layoutChanged.Clear();
        _layoutChangesLeft = _layoutEngine.HasLayoutChanges;
        if (_layoutChangesLeft && !_layoutChangeLoopTold)
        {
            _layoutChangeLoopTold = true;
            Console.Error.WriteLine($"[HultUI] Layout-changed handlers were still changing the layout after {LayoutChangeRounds} rounds in one frame; the rest waits for the next frame. A handler that grows what it measures never settles.");
        }
    }

    /// <summary>Whether <paramref name="element"/> is in this window's tree or an open overlay's: what
    /// the pointer can be over. Not one a build removed, nor one in an overlay that has closed (which
    /// keeps its host, so <see cref="Element.IsHosted"/> does not tell).</summary>
    private bool IsShownInWindow(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (ReferenceEquals(top, _root)) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if (ReferenceEquals(_overlays[i].Content, top)) return true;
        return false;
    }

    /// <summary>The deepest element still shown of a hover chain whose bottom has gone: down from the
    /// root, or the open overlay the chain is in, through the child that still has the hover. Null
    /// when nothing of it is shown (its overlay closed, or the root was replaced).</summary>
    private Element? DeepestHoveredShown()
    {
        Element? at = _root is { IsHovered: true } ? _root : null;
        for (int i = 0; at is null && i < _overlays.Count; i++)
            if (_overlays[i].Content.IsHovered) at = _overlays[i].Content;
        while (at is not null)
        {
            var children = at.Children;   // by index: foreach over the interface boxes an enumerator
            Element? next = null;
            for (int i = 0; i < children.Count && next is null; i++)
                if (children[i].IsHovered) next = children[i];
            if (next is null) return at;
            at = next;
        }
        return null;
    }

    /// <summary>
    /// After a style pass: the hovered element may want a different cursor now — a web page
    /// reports the one it wants just after the move that caused it — and the pointer need not
    /// move again for it to show. Only while the cursor on screen came from that element.
    /// </summary>
    private void ReapplyHoverCursor()
    {
        if (!_cursorFollowsHover || _lastHoveredElement is not { } hovered) return;
        if (_pointerCaptureTarget is not null || _isDragging || _autoScrollTarget is not null) return;
        var cursor = CursorOf(hovered, _hoverCursorAt.At, _hoverCursorAt.Modifiers);
        var cursorImage = CursorImageOf(hovered, cursor);
        if (cursor == _hoverCursor && ReferenceEquals(cursorImage, _hoverCursorImage)) return;
        _hoverCursor = cursor;
        _hoverCursorImage = cursorImage;
        SetCursor(cursor, cursorImage);
    }

    /// <summary>The cursor over <paramref name="element"/> at <paramref name="at"/>, in its tree's space: a
    /// hand on a link in its text, else what its resolved style asks for.</summary>
    private static CursorType CursorOf(Element? element, Point at, KeyModifiers modifiers) =>
        (element is { IsEffectivelyEnabled: true } ? LinkNodes.Of(element)?.CursorAt(at, modifiers) : null) ?? CursorOf(element);

    /// <summary>Where the pointer was in the hovered element's tree when <see cref="HoverAt"/> last chose
    /// a cursor, and the modifiers held.</summary>
    private (Point At, KeyModifiers Modifiers) _hoverCursorAt;

    /// <summary>The cursor an element's resolved style asks for, or the default arrow for none.</summary>
    private void SetCursorOf(Element? element)
    {
        var cursor = CursorOf(element);
        SetCursor(cursor, CursorImageOf(element, cursor));
    }

    /// <summary>The cursor type <paramref name="element"/>'s resolved style asks for. Over a disabled
    /// element the arrow, in place of one that invites a click, typing or a drag.</summary>
    private static CursorType CursorOf(Element? element)
    {
        var cursor = element?.ResolvedInherited.Cursor ?? CursorType.Default;
        return element is { IsEffectivelyEnabled: false }
            && cursor is not (CursorType.NotAllowed or CursorType.Wait or CursorType.Progress or CursorType.None)
            // Nor the hand over a read-only date; the text cursor stays over text that can be selected.
            || element is { TakesEdits: false } && cursor == CursorType.Pointer
            ? CursorType.Default : cursor;
    }

    /// <summary>The picture behind <see cref="CursorType.Image"/>, looked up only for that type.</summary>
    private static CursorImage? CursorImageOf(Element? element, CursorType cursor) =>
        cursor == CursorType.Image && element is not null ? StyleResolver.CursorImageOf(element) : null;

    /// <summary>A cursor type, or the app's picture when the type is <see cref="CursorType.Image"/>.
    /// The platform only ever gets <see cref="CursorType.Image"/> with its picture.</summary>
    private void SetCursor(CursorType cursor, CursorImage? image)
    {
        if (cursor == CursorType.Image && image is not null)
            PlatformWindow.SetCursor(image);
        else
            PlatformWindow.SetCursor(cursor == CursorType.Image ? CursorType.Default : cursor);
    }

    /// <summary>
    /// Walks from the hit target up through ancestors looking for a ScrollViewElement
    /// whose scrollbar was clicked. Returns true if a drag was started or track was clicked.
    /// </summary>
    /// <summary>
    /// Moves the "pointer is on the bar" flag from whichever scroll view had it to this one.
    ///
    /// <para>One at a time: the bars do not overlap, and the walk above stops at the innermost
    /// match. Tracking the flag here rather than letting each view work it out is what makes
    /// the *leaving* case reliable — a view whose bar the pointer has left is, by definition,
    /// no longer on the path being walked, so it will never hear about it on its own.</para>
    /// </summary>
    private void SetScrollbarHover(IScrollbarDraggable? next, Point pos)
    {
        if (!ReferenceEquals(_scrollbarHoverTarget, next))
        {
            _scrollbarHoverTarget?.SetScrollbarHover(null);
            _scrollbarHoverTarget = next;
        }
        // Told on every move, not only on the change: an element with more than one bar needs
        // the position to know which of them the pointer is on now.
        next?.SetScrollbarHover(pos);
    }

    private bool TryStartScrollbarDrag(Element target, Point pos)
    {
        Element? current = target;
        while (current is not null)
        {
            if (current is IScrollbarDraggable sb && sb.TryStartScrollbarDrag(pos))
            {
                if (sb.IsDraggingScrollbar)
                    _scrollbarDragTarget = sb;
                return true;
            }
            current = current.Parent;
        }
        if (ScrollbarBeside(target, ref pos) is not { } beside || !beside.TryStartScrollbarDrag(pos)) return false;
        if (beside.IsDraggingScrollbar) _scrollbarDragTarget = beside;
        return true;
    }

    /// <summary>
    /// The scroll view whose thumb the pointer is beside (<see cref="ScrollViewElement.BesideScrollbar"/>), over
    /// content that has no use for it: a bar is 12 wide and lies on the content, so what takes the pointer
    /// there keeps it. <paramref name="at"/> becomes the point on the bar.
    /// </summary>
    private static ScrollViewElement? ScrollbarBeside(Element? target, ref Point at)
    {
        for (var el = target; el is not null; el = el.Parent)
        {
            if (el is ScrollViewElement { TakesPointer: false } view && view.BesideScrollbar(at) is { } on)
            {
                at = on;
                return view;
            }
            if (HitTester.Claims(el, at)) break;
        }
        return null;
    }

    // ──── Drag ghost rendering ────

    private void RenderDragGhost(IRenderContext ctx)
    {
        if (_dragVisual is not null)
        {
            // Custom visual: resolve styles + layout once, then render at cursor
            if (!_dragVisualLayoutDone)
            {
                StyleResolver.Resolve(_dragVisual, Application.Theme);
                _layoutEngine.PerformLayout(_dragVisual, PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight, forceRootFill: false);
                _dragVisualLayoutDone = true;
                // No frame clears its marks, and one left out of it for failing to draw waits for a new one.
                ClearAllFlags(_dragVisual);
            }

            float offsetX = _lastDragPos.X - _dragVisual.Layout.Width / 2;
            float offsetY = _lastDragPos.Y - _dragVisual.Layout.Height / 2;
            ctx.PushTranslate(offsetX, offsetY);
            PushGhostOpacity(ctx, 0.8f, _dragVisual);
            ElementRenderer.RenderTree(_dragVisual, ctx);
            ctx.Pop();
            ctx.Pop();
        }
        else if (_dragSource is not null)
        {
            // Default: re-render the source element at cursor position
            float offsetX = _lastDragPos.X - _dragSource.Layout.AbsoluteX - _dragSource.Layout.Width / 2;
            float offsetY = _lastDragPos.Y - _dragSource.Layout.AbsoluteY - _dragSource.Layout.Height / 2;
            ctx.PushTranslate(offsetX, offsetY);
            PushGhostOpacity(ctx, 0.7f, _dragSource);
            ElementRenderer.RenderTree(_dragSource, ctx);
            ctx.Pop();
            ctx.Pop();
        }
    }

    // The ghost fades as one group the size of what it paints. Unbounded, the group was the
    // window's size on every frame of a drag, and Skia kept that texture for the window's life on
    // GL and Vulkan: Junction's first repository drag held 14 MB more video memory at 1440×900 on
    // GL, 18 MB at 2160×1350 (plan 17, round 18). An element in the ghost that cannot bound its
    // paint still makes the group window-sized.
    private static void PushGhostOpacity(IRenderContext ctx, float opacity, Element ghost)
    {
        if (ElementRenderer.TreePaintBounds(ghost, ctx) is Rect bounds)
            ctx.PushOpacity(opacity, bounds);
        else
            ctx.PushOpacity(opacity);
    }

    // ──── Drag & Drop helpers ────

    private static Element? FindDraggableAncestor(Element? target)
    {
        var current = target?.NearestEnabled;
        while (current is not null)
        {
            if (current.Draggable)
                return current;
            current = current.Parent;
        }
        return null;
    }

    private void StartInternalDrag(Point pos, KeyModifiers modifiers)
    {
        // The press is a drag now: no click comes of it to wait for, and a drag out of the window
        // takes its release (the modal loop below).
        EndA11yPressHold();
        _dragSource = _potentialDragSource!;
        _potentialDragSource = null;
        _isDragging = true;
        _isExternalDrag = false;
        _dragData = new DragData();
        _dragHoveredElement = null;
        _dragAccepted = false;
        _dragModifiers = modifiers;

        var startEvt = new DragStartEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
        EventDispatcher.DispatchDirect(startEvt, _dragSource);

        // A DragStart handler is allowed to escalate the gesture to an OS-wide drag (see
        // DragFilesOut). That runs modally and consumes the rest of it, so there is nothing
        // left here to ghost, hover or end.
        if (_nativeDragRan)
        {
            _nativeDragRan = false;
            ResetDragState();
            // The modal loop swallowed the button release, so the press is still armed and
            // its :active styling still on — drop it rather than leave the row lit.
            _pointerState.CancelPress();
            _buttonsDown = 0;
            PlatformWindow.SetCursor(CursorType.Default);
            return;
        }

        // Capture drag visual (custom or source element as default)
        _dragVisual = startEvt.DragVisual;
        _dragVisualLayoutDone = false;

        PlatformWindow.SetCursor(CursorType.Move);
        UpdateDragHover(pos, modifiers);
    }

    /// <summary>
    /// Hand <paramref name="files"/> to the rest of the desktop as a drag other applications
    /// can accept, and block until the drop resolves. Returns what the target did — or
    /// <see cref="DragEffect.None"/> when the drag was cancelled, or when the platform cannot
    /// start one (see <see cref="CanDragFilesOut"/>).
    /// </summary>
    /// <remarks>
    /// <para>Call it from a <c>DragStart</c> handler. That is the moment the framework has
    /// decided a drag is under way and the mouse button is still down, which is what the OS
    /// requires; calling it from anywhere else starts a drag with nothing holding it. Doing so
    /// replaces the in-window drag rather than running alongside it — no ghost is drawn, and no
    /// DragOver/Drop/DragEnd fires — because the OS owns the pointer for the whole gesture.</para>
    /// <para>Passing <see cref="DragEffect.Move"/> in <paramref name="allowed"/> promises to
    /// delete the source files if Move comes back: the target will not have done it. An app
    /// that does not want to make that promise should offer Copy (and Link) only.</para>
    /// </remarks>
    public DragEffect DragFilesOut(IReadOnlyList<string> files,
        DragEffect allowed = DragEffect.Copy | DragEffect.Link)
    {
        if (PlatformWindow is not INativeDragSource source || !source.CanDragFiles) return DragEffect.None;
        if (files.Count == 0) return DragEffect.None;

        _nativeDragRan = true;
        try { return source.DragFiles(files, allowed); }
        finally
        {
            // A drag started from anywhere but DragStart has no internal drag to hand back to,
            // so it tidies up here; StartInternalDrag clears the flag itself when it does.
            if (!_isDragging) _nativeDragRan = false;
        }
    }

    /// <summary>True when this platform can start a drag other applications can accept
    /// (Windows, and Wayland on Linux — not X11). An app can hide the affordance where it reports false.
    /// On Wayland the first answer also starts recording press serials, which a drag needs, so ask
    /// before the press that may start one: while building the first frame, say.</summary>
    public bool CanDragFilesOut => PlatformWindow is INativeDragSource { CanDragFiles: true };

    /// <summary>
    /// The element a drag is over at <paramref name="pos"/>: the topmost overlay's (a dialog
    /// takes drops on its own elements, and a modal one shields the tree beneath it), else
    /// the main tree's.
    /// </summary>
    private Element? DragTargetAt(Point pos)
    {
        var (overlayTarget, _) = HitTestOverlays(pos);
        return overlayTarget ?? (_root is null ? null : HitTester.HitTest(_root, pos));
    }

    private void UpdateDragHover(Point pos, KeyModifiers modifiers)
    {
        if (_root is null || _dragData is null) return;
        _lastDragPos = pos;
        _dragModifiers = modifiers;

        var target = DragTargetAt(pos);

        // Fire DragLeave / DragEnter when the hovered element changes
        if (target != _dragHoveredElement)
        {
            if (_dragHoveredElement is not null)
                EventDispatcher.Dispatch(new DragLeaveEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);

            _dragHoveredElement = target;
            _dragAccepted = false;

            if (target is not null)
                EventDispatcher.Dispatch(new DragEnterEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, target);
        }

        // Fire DragOver (bubbles) so ancestors can accept
        if (target is not null)
        {
            var overEvt = new DragOverEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
            EventDispatcher.Dispatch(overEvt, target);
            _dragAccepted = overEvt.Accepted;
        }
        else
        {
            _dragAccepted = false;
        }

        // A handler is allowed to rebuild — highlighting the row under the cursor is the
        // obvious thing to do with a DragEnter — and a rebuild detaches the element we just
        // hit. Re-resolve so the remembered hover stays a live node: everything that fires
        // later against it (the DragLeave pairing this enter, above all) reaches the tree
        // rather than an orphan whose parent chain leads nowhere.
        if (_dragHoveredElement is { Parent: null } && !ReferenceEquals(_dragHoveredElement, _root))
            _dragHoveredElement = DragTargetAt(pos);

        PlatformWindow.SetCursor(_dragAccepted ? CursorType.Move : CursorType.NotAllowed);
    }

    private void EndInternalDrag(Point pos, KeyModifiers modifiers)
    {
        if (_root is null || _dragData is null) { ResetDragState(); return; }
        _dragModifiers = modifiers;

        var target = DragTargetAt(pos);

        // Fire final DragOver to confirm acceptance
        bool accepted = false;
        if (target is not null)
        {
            var overEvt = new DragOverEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
            EventDispatcher.Dispatch(overEvt, target);
            accepted = overEvt.Accepted;

            if (accepted)
                EventDispatcher.Dispatch(new DropEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, target);
        }

        // Fire DragLeave on previously hovered element
        if (_dragHoveredElement is not null)
            EventDispatcher.Dispatch(new DragLeaveEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);

        // Fire DragEnd on the source
        if (_dragSource is not null)
            EventDispatcher.DispatchDirect(new DragEndEvent { Position = pos, DragData = _dragData, Modifiers = modifiers, WasAccepted = accepted }, _dragSource);

        // Restore cursor
        SetCursorOf(DragTargetAt(pos));

        ResetDragState();
    }

    /// <summary>
    /// Finish an OS drag. Deliberately the same shape as <see cref="EndInternalDrag"/>: the
    /// drop target is hit-tested afresh at the last position and re-asked whether it accepts,
    /// rather than trusting the element remembered from the last hover.
    ///
    /// <para>That element is not reliably still in the tree. A DragEnter/DragOver handler is
    /// allowed to rebuild — highlighting the folder under the cursor is the obvious thing to
    /// do with one — and a rebuild replaces the element the hover recorded. Dispatching the
    /// drop at that detached node used to deliver it to an orphan, where it bubbled through a
    /// parentless chain and reached none of the live ancestors that had accepted it: the drag
    /// visibly highlighted its target and then dropped into nothing.</para>
    /// </summary>
    /// <summary>The drag left the window, or was called off: the hovered element is told it
    /// left, and nobody gets a drop.</summary>
    private void CancelExternalDrag()
    {
        if (_dragHoveredElement is not null && _dragData is not null)
            EventDispatcher.Dispatch(new DragLeaveEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = _dragModifiers }, _dragHoveredElement);
        PlatformWindow.SetCursor(CursorType.Default);
        ResetDragState();
    }

    /// <summary>Delivers an OS drop; true when an element took it.</summary>
    private bool EndExternalDrag(KeyModifiers modifiers)
    {
        bool dropped = false;
        // The last drop-position update is what carried a modifier sample; a platform
        // that reports none on the release itself keeps whatever the drag was holding.
        if (modifiers == KeyModifiers.None) modifiers = _dragModifiers;

        if (_root is not null && _dragData is not null)
        {
            var target = DragTargetAt(_lastDragPos);
            if (target is not null)
            {
                var overEvt = new DragOverEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers };
                EventDispatcher.Dispatch(overEvt, target);
                if (overEvt.Accepted)
                {
                    EventDispatcher.Dispatch(new DropEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers }, target);
                    dropped = true;
                }
            }

            // Leave goes to whatever the hover last recorded — that is the element whose
            // enter it paired with, even if a rebuild has since detached it.
            if (_dragHoveredElement is not null)
                EventDispatcher.Dispatch(new DragLeaveEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);
        }

        PlatformWindow.SetCursor(CursorType.Default);
        ResetDragState();
        return dropped;
    }

    private void ResetDragState()
    {
        _potentialDragSource = null;
        _dragSource = null;
        _isDragging = false;
        _isExternalDrag = false;
        _dragData = null;
        _dragHoveredElement = null;
        _dragVisual = null;
        _dragVisualLayoutDone = false;
        _dragAccepted = false;
        _dragModifiers = KeyModifiers.None;
    }

    // Dirty flags always propagate upward (Mark*Dirty walks to the root, and
    // MarkStyleDirtyDown flags the node it starts from too), so a clean element
    // can never have a dirty descendant. Both clears prune on that invariant,
    // making the per-frame cost O(dirty subtree) instead of O(whole tree).
    private static void ClearFlags(Element element, DirtyFlags flags)
    {
        if ((element.DirtyFlags & flags) == 0) return;
        element.DirtyFlags &= ~flags;
        // By index: Children is an interface, and foreach over it boxes an enumerator,
        // 40 bytes per dirty container per frame (plan 17, runtime-frame-floor).
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            ClearFlags(children[i], flags);
    }

    /// <summary>
    /// Best-case damage for this frame: the union of the deepest paint-dirty elements
    /// (flags propagate to the root, so the deepest carriers are the ones actually
    /// marked — see <see cref="DamageProbe"/> for why this overstates what damage
    /// rects could save, never understates it). Runs only when a probe is attached
    /// or a trace is recording.
    /// </summary>
    private void CollectDamage(bool layoutWasDirty, bool styleWasDirty)
    {
        var probe = DamageProbe.OnFrame;
        if ((probe is null && !_tracer.IsRecording) || _root is null) return;

        float ux0 = float.MaxValue, uy0 = float.MaxValue, ux1 = float.MinValue, uy1 = float.MinValue;
        float rectArea = 0f;
        int count = 0;

        void Add(Rect r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            ux0 = Math.Min(ux0, r.X); uy0 = Math.Min(uy0, r.Y);
            ux1 = Math.Max(ux1, r.Right); uy1 = Math.Max(uy1, r.Bottom);
            rectArea += r.Width * r.Height;
            count++;
        }

        void Visit(Element e, float dx, float dy)
        {
            if ((e.DirtyFlags & DirtyFlags.Paint) == 0) return;
            bool descended = false;
            foreach (var child in e.Children)
                if ((child.DirtyFlags & DirtyFlags.Paint) != 0)
                {
                    Visit(child, dx, dy);
                    descended = true;
                }
            if (!descended)
            {
                var b = e.Layout.AbsoluteBorderBox;
                Add(new Rect(b.X + dx, b.Y + dy, b.Width, b.Height));
            }
        }

        Visit(_root, 0, 0);
        foreach (var overlay in _overlays)
            Visit(overlay.Content, overlay.X, overlay.Y);

        float unionArea = count == 0 ? 0 : (ux1 - ux0) * (uy1 - uy0);
        var frame = new DamageProbe.DamageFrame(
            PlatformWindow.LayoutWidth * PlatformWindow.LayoutHeight,
            unionArea, rectArea, count, layoutWasDirty, styleWasDirty);

        probe?.Invoke(frame);
        if (_tracer.IsRecording)
            _tracer.Annotate("Damage",
                $"union={frame.UnionFraction:P1} rects={count} rectArea={frame.RectFraction:P1}"
                + (layoutWasDirty ? " layout" : "") + (styleWasDirty ? " style" : ""));
    }

    private static void ClearAllFlags(Element element)
    {
        if (element.DirtyFlags == DirtyFlags.None) return;
        element.DirtyFlags = DirtyFlags.None;
        var children = element.Children;   // by index, as in ClearFlags
        for (int i = 0; i < children.Count; i++)
            ClearAllFlags(children[i]);
    }

    /// <summary>Closes the window at once: <see cref="CloseRequested"/> is not asked, as an app
    /// that calls this has decided. <see cref="Closed"/> is raised.</summary>
    public void Close()
    {
        // The windows it owns first, each with its own Closed while this one is still open:
        // the platform takes an owner's windows down with it, which would leave them closed
        // without a word.
        foreach (var owned in _owned.ToArray())
            if (owned.IsOpen) owned.Close();
        PlatformWindow.Close();
        UnhandledExceptions.Call(Closed);
        // Out of its owner's list; the native window is gone, so nothing to tell it.
        _owner?._owned.Remove(this);
        _owner = null;
    }

    /// <summary>
    /// Raised when the window is asked to close, before it does: Alt+F4, the title bar's or the
    /// taskbar's close, the window menu's, another program's WM_CLOSE, or
    /// <see cref="RequestClose"/>. Call <see cref="WindowCloseRequest.Cancel"/> to keep it open, to
    /// ask "Close? There is unsaved work", and call <see cref="Close"/> once the user has answered.
    /// <para>On the UI thread, after the platform's events are taken, as <see cref="Activated"/>
    /// is: a handler may open a dialog. Not raised by <see cref="Close"/>, nor when the
    /// application quits (Cmd+Q, a signal, the session ending), which no window can stop: each
    /// window still open then closes, with <see cref="Closed"/>.</para>
    /// </summary>
    public event Action<WindowCloseRequest>? CloseRequested;

    /// <summary>
    /// Asks the window to close as the system's close does: <see cref="CloseRequested"/> runs, and
    /// the window closes unless a handler cancels. A custom title bar's close button calls this
    /// rather than <see cref="Close"/>, so the app's question is asked there too. Asked again from
    /// inside a handler, it does nothing.
    /// </summary>
    public void RequestClose()
    {
        if (!IsOpen || _closeRequesting) return;
        var request = new WindowCloseRequest();
        _closeRequesting = true;
        try { CloseRequested?.Invoke(request); }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            // Not asked to the end, so not closed: what it was to ask about may be unsaved work.
            request.Cancel();
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler)) throw;
        }
        finally { _closeRequesting = false; }
        // A handler may have closed the window itself.
        if (!request.IsCancelled && IsOpen) Close();
    }
    private bool _closeRequesting;

    // ──── Overlay system (IOverlayHost) ────

    public OverlayHandle ShowOverlay(Element content, float x, float y, bool dismissOnOutsideClick = true, bool hitTestable = true, Action? onDismissed = null, bool modal = false) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            X = x,
            Y = y,
            DismissOnOutsideClick = dismissOnOutsideClick,
            IsHitTestable = hitTestable,
            IsModal = modal,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
        });

    OverlayHandle IOverlayHost.ShowTooltip(Element content, Func<Size, Size, Point> place, Action? onDismissed) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            DismissOnOutsideClick = false,
            IsHitTestable = false,
            IsTooltip = true,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
            Place = place,
        });

    public OverlayHandle ShowAnchoredOverlay(Element content, Element anchor, Func<Size, Size, Point> place,
        bool dismissOnOutsideClick = true, Action? onDismissed = null, bool modal = false) =>
        Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = content,
            DismissOnOutsideClick = dismissOnOutsideClick,
            IsModal = modal,
            OnDismissed = onDismissed,
            FocusBefore = _focusManager.FocusedElement,
            Anchor = anchor,
            Place = place,
        });

    private OverlayHandle Show(OverlayEntry entry)
    {
        // The tooltip of the button that opened a menu, open or still in its delay, would lie over the
        // menu and take the Escape meant for it. So would a control's own (a chart's).
        if (entry.IsPopup)
        {
            HideTooltip();
            for (int i = _overlays.Count - 1; i >= 0; i--) DismissTooltipAt(i);
        }

        var content = entry.Content;
        entry.WantedX = entry.X;
        entry.WantedY = entry.Y;

        OpensOverPictures(content);
        // Set overlay host so elements inside the overlay can show/close overlays
        content.OverlayHost = this;
        // And the window's focus, as the root has it, so Focus() works inside: a dialog's field
        // can take the keyboard. (Style resolution hands it down to the content's children.)
        content.FocusManager = _focusManager;
        // And the window's accessibility observer, as the root has it, when a reader sees the overlay
        // (a tooltip is not in the tree): a change inside — a check box, a field's value, a menu's
        // selection — is told as one in the main tree is. The content has no parent, so its elements
        // found no observer, and such a change waited for the next rebuild, often the close.
        if (entry.IsHitTestable) content.AccessibilityObserver = _a11yObserver;

        // Resolve style and layout immediately so we can clamp to viewport
        var theme = Application.Theme;
        StyleResolver.Resolve(content, theme);
        entry.StyleResolved = true;

        LayOutOverlay(entry);

        if (entry.Place is not null)
            PlaceOverlay(entry);
        else
            KeepOverlayOnScreen(entry);

        _overlays.Add(entry);
        content.MotionOwner.StartEnter();
        _root?.MarkPaintDirty();
        A11yOverlaysChanged(entry, opened: true);
        // A modal overlay takes the keys, and with them what text input is armed for.
        if (entry.IsModal) ResolveTextInput();
        return new OverlayHandle { Id = entry.Id };
    }

    /// <summary>Lays an overlay out, no larger than the window less a margin (<see cref="PopupFit"/>).
    /// Every layout of every overlay is this one.</summary>
    private void LayOutOverlay(OverlayEntry entry)
    {
        // Under a keyboard there is nothing left of the system's bar at the bottom.
        var safe = _keyboardInset > 0 ? _safeArea with { Bottom = 0f } : _safeArea;
        entry.Fit.LayOut(entry.Content, _layoutEngine, new Size(PlatformWindow.LayoutWidth, OverlayAreaHeight), safe);
        entry.LayoutDone = true;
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

    /// <summary>Puts an overlay at a point, and tells its tree where that is, so the window boxes
    /// of the elements in it (<see cref="Element.WindowBorderBox"/>) are where they are drawn.</summary>
    private static void MoveOverlay(OverlayEntry entry, float x, float y)
    {
        if (entry.X != x || entry.Y != y) entry.Moved = true;
        entry.X = x;
        entry.Y = y;
        entry.Content.OverlayOrigin = new Point(x, y);
    }

    /// <summary>Puts an overlay opened at a point where it was asked to be, as far as the window has
    /// room for it: on opening, and at each new size of the window.</summary>
    private void KeepOverlayOnScreen(OverlayEntry entry)
    {
        var content = entry.Content;
        float vw = PlatformWindow.LayoutWidth;
        float vh = OverlayAreaHeight;
        float width = content.Layout.Width;
        // No room where it was asked for: a flyout goes to its parent's other side when it fits
        // there (FlipRightEdge), anything else in from the window's edge.
        float x = entry.WantedX + width <= vw ? entry.WantedX
            : entry.FlipRightEdge is { } edge && edge - width >= 0 ? edge - width
            : Math.Max(0, vw - width);
        float y = entry.WantedY + content.Layout.Height > vh ? Math.Max(0, vh - content.Layout.Height) : entry.WantedY;
        (x, y) = entry.Fit.Inset(x, y, new Size(width, content.Layout.Height));
        (x, y) = InsideSafeArea(x, y, width, content.Layout.Height);
        MoveOverlay(entry, x, y);
    }

    /// <summary>Asks an anchored overlay where it goes now: its anchor may have scrolled, the
    /// window may have changed size, or its own content may have grown.</summary>
    private void PlaceOverlay(OverlayEntry entry)
    {
        var content = entry.Content;
        var at = entry.Place!(new Size(content.Layout.Width, content.Layout.Height),
            new Size(PlatformWindow.LayoutWidth, OverlayAreaHeight));
        var (x, y) = entry.Fit.Inset(at.X, at.Y, new Size(content.Layout.Width, content.Layout.Height));
        (x, y) = InsideSafeArea(x, y, content.Layout.Width, content.Layout.Height);
        MoveOverlay(entry, x, y);
    }

    public void CloseOverlay(OverlayHandle handle)
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            if (_overlays[i].Id == handle.Id)
            {
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                return;
            }
        }
    }

    /// <summary>
    /// Removes an overlay. If the focus was inside it, it goes back to what had it when the
    /// overlay opened, while that is still in the window; otherwise nowhere. Left on an element
    /// that has gone, the keys would go to it and reach nothing.
    /// </summary>
    private void RemoveOverlayAt(int index)
    {
        var entry = _overlays[index];
        _overlays.RemoveAt(index);
        // The pointer may have been over it (a menu closed by its own item): hover is settled
        // after the next frame. A tooltip is never hovered.
        if (entry.IsHitTestable) _hoverMayBeStale = true;
        // A wheel gesture latched to a scroller in it lets go: nothing can be over that now, and
        // the latch would keep the overlay's whole tree alive until the next wheel event.
        if (_wheelGesture.Latched is { } latched && TopOf(latched) == entry.Content) _wheelGesture.Release();
        // A film or a pending completion in it, as one of a tree SetRoot replaced, hears of no unmount.
        ReleaseClaimsOfElementsNotShown();
        // What changes in it from now on is nothing a reader sees.
        if (ReferenceEquals(entry.Content.AccessibilityObserver, _a11yObserver))
            entry.Content.AccessibilityObserver = null;
        // Before the focus leaves it, below: its elements' nodes are found in its part until the frame.
        A11yOverlaysChanged(entry, opened: false);
        // The slots its elements took for nodes of their own (a menu's items) go with it: the
        // content was never added to a parent, so no unmount gives them back.
        AccessibleOwnerSlots.ReleaseTree(entry.Content);
        var hadFocus = _focusManager.FocusedElement;
        if (hadFocus is not null && TopOf(hadFocus) == entry.Content)
            _focusManager.SetFocus(entry.FocusBefore is { } before && IsInWindow(before) ? before : null);
        // A modal overlay gone gives the keys back, and with them what text input is armed for.
        ResolveTextInput();
        EndPicturesNotShown();
        KeepOverlayPicture(entry, hadFocus);

        static Element TopOf(Element element)
        {
            while (element.Parent is { } parent) element = parent;
            return element;
        }

        bool IsInWindow(Element element)
        {
            var top = TopOf(element);
            return top == _root || _overlays.Exists(o => o.Content == top);
        }
    }

    // ──── Where the keyboard is ────
    //
    // A modal overlay holds the keyboard: keys go to it, and Tab walks only its controls. Any
    // other overlay is a scope for Tab once it holds the focus — Tab from a field in a popover
    // cycles in the popover rather than jumping to the first control of the page underneath —
    // and otherwise keys simply follow the focus, as they always have.

    /// <summary>Index of the overlay whose tree holds <paramref name="element"/>; -1 for the
    /// main tree, and -2 for an element in neither, which the window no longer shows.</summary>
    private int OverlayIndexOf(Element element)
    {
        var top = element;
        while (top.Parent is { } parent) top = parent;
        if (top == _root) return -1;
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].Content == top) return i;
        return -2;
    }

    private int TopmostModalIndex()
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (_overlays[i].IsModal) return i;
        return -1;
    }

    /// <summary>The tree Tab walks: the overlay holding the focus, unless a modal one is above
    /// it; else the topmost modal overlay; else the main tree.</summary>
    private Element? FocusScope()
    {
        int modal = TopmostModalIndex();
        int holding = _focusManager.FocusedElement is { } focused ? OverlayIndexOf(focused) : -1;
        if (holding >= 0 && holding >= modal) return _overlays[holding].Content;
        if (modal >= 0) return _overlays[modal].Content;
        return _root;
    }

    /// <summary>Where a key goes: the focused element — unless a modal overlay is open and the
    /// focus is not in it or above it (nothing focused, or something behind it focused from
    /// code), in which case the modal overlay has it, and nothing behind the dialog acts on it.</summary>
    private Element? KeyTarget()
    {
        var focused = _focusManager.FocusedElement;
        int modal = TopmostModalIndex();
        if (modal >= 0 && (focused is null || OverlayIndexOf(focused) < modal))
            return _overlays[modal].Content;
        return focused ?? _root;
    }

    public void UpdateOverlayPosition(OverlayHandle handle, float x, float y)
    {
        for (int i = 0; i < _overlays.Count; i++)
        {
            if (_overlays[i].Id == handle.Id)
            {
                _overlays[i].WantedX = x;
                _overlays[i].WantedY = y;
                var size = new Size(_overlays[i].Content.Layout.Width, _overlays[i].Content.Layout.Height);
                (x, y) = _overlays[i].Fit.Inset(x, y, size);
                MoveOverlay(_overlays[i], x, y);
                _root?.MarkPaintDirty();
                return;
            }
        }
    }

    /// <summary>
    /// The two-ring focus visual around whatever has focus, unless it shows the focus its own way.
    ///
    /// <para>Drawn by the window rather than by the element, because it sits <i>outside</i> the
    /// element's bounds: an element painting it into its own subtree would have it clipped by
    /// any scroll view or overflow-hidden ancestor, and covered by whatever is painted after it.
    /// Everything else about it is the theme's business.</para>
    ///
    /// <para>Rings are drawn from the control's edge outwards — the thin inner one first, then
    /// the thick outer one around it. Skia centres a stroke on the path, so each rect is
    /// inflated to put the band where it belongs, and the corner radius is inflated with it so
    /// the rings stay concentric with the control instead of squaring off at the corners.</para>
    ///
    /// <para>It goes round the part of the element that shows: a long text scrolled half away is ringed at
    /// the view's edge, not across the toolbar above it, and one scrolled right out has none. At the
    /// window's edge, where there is no room outside, the rings are drawn inside.</para>
    /// </summary>
    private void RenderFocusVisual(IRenderContext ctx, Element focused)
    {
        var fv = Application.Theme.FocusVisual;
        if (fv.KeyboardOnly && !_focusFromKeyboard) return;

        // The link in a text the keyboard is on has the ring, whatever the text itself asks for.
        if (LinkNodes.Of(focused) is { Current: >= 0 } links && RenderLinkRings(ctx, focused, links, fv)) return;
        if (!focused.ShowsFocusVisual) return;
        RenderFocusRings(ctx, focused, focused.WindowBorderBox, focused is BoxElement b ? b.CornerRadius.TopLeft : 0f, fv);
    }

    /// <summary>The focus visual round each line of the link in <paramref name="focused"/> the keyboard is
    /// on. False, drawing nothing, for one that is not drawn (past the end of a label cut short): the ring
    /// goes round the whole text then, so where the keyboard is still shows.</summary>
    private bool RenderLinkRings(IRenderContext ctx, Element focused, LinkNodes links, FocusVisualTheme fv)
    {
        _focusBoxes.Clear();
        links.AddFocusBoxes(_focusBoxes);
        foreach (var box in _focusBoxes) RenderFocusRings(ctx, focused, focused.LayoutToWindow(box), 0f, fv);
        return _focusBoxes.Count > 0;
    }

    private readonly List<Rect> _focusBoxes = [];

    /// <summary>The two rings of the focus visual round the part of <paramref name="box"/> that shows, in the
    /// window: <paramref name="focused"/> or a link in it.</summary>
    private void RenderFocusRings(IRenderContext ctx, Element focused, Rect box, float radius, FocusVisualTheme fv)
    {
        for (var e = focused.Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement) box = box.Intersect(e.WindowBorderBox);
        float reach = fv.Margin + fv.InnerThickness + fv.OuterThickness;
        box = box.Intersect(new Rect(reach, reach, PlatformWindow.LayoutWidth - reach * 2, PlatformWindow.LayoutHeight - reach * 2));
        if (box.Width <= 0 || box.Height <= 0) return;

        float innerMid = fv.Margin + fv.InnerThickness / 2f;
        float outerMid = fv.Margin + fv.InnerThickness + fv.OuterThickness / 2f;

        _focusRingDrawn = true;
        Draw(innerMid, fv.InnerThickness, fv.InnerColor);
        Draw(outerMid, fv.OuterThickness, fv.OuterColor);

        void Draw(float inflate, float thickness, Color color)
        {
            var rect = new Rect(
                box.X - inflate, box.Y - inflate,
                box.Width + inflate * 2f, box.Height + inflate * 2f);
            ctx.DrawRoundedRect(rect, new CornerRadius(radius > 0 ? radius + inflate : 0f),
                Color.Transparent, color, new Thickness(thickness));
        }
    }

    /// <summary>What a frame's overlays did before its accessibility phase (<see cref="PrepareOverlays"/>).</summary>
    [Flags]
    private enum OverlayChanges : byte
    {
        None = 0,
        /// <summary>Children added, removed or replaced in an overlay a reader sees.</summary>
        Structure = 1,
        /// <summary>An overlay a reader sees was laid out again or put somewhere else.</summary>
        Bounds = 2,
        /// <summary>Some overlay, a tooltip too, was styled or laid out again.</summary>
        Work = 4,
    }

    /// <summary>
    /// Styles, lays out and places the open overlays, as the root is styled and laid out, before
    /// the frame's accessibility phase; and says what changed in the ones a reader sees (any but a
    /// tooltip, <see cref="BuildAccessibilityTreeWithOverlays"/>): children (the tree is built again)
    /// or bounds (the coalesced layout refresh, as a scroll or a resize). Overlay trees are separate
    /// roots, so no flag of theirs reaches the root's. This ran in <see cref="RenderOverlays"/>, after
    /// the phase: a component that changed its children in an open dialog or command palette, a
    /// label that moved others in a menu, built no tree until something else did, and a reader kept
    /// the list it saw when the overlay opened. A window that draws nothing (minimized) runs it too.
    /// </summary>
    private OverlayChanges PrepareOverlays(Theme theme)
    {
        var changes = OverlayChanges.None;
        for (int i = 0; i < _overlays.Count; i++)
        {
            var overlay = _overlays[i];
            var content = overlay.Content;
            bool seen = overlay.IsHitTestable;

            if (!overlay.StyleResolved || (content.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(content, theme);
                // As the root's: what the pass resolved is not resolved again under a list that
                // realizes rows while it is drawn.
                ClearFlags(content, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                overlay.StyleResolved = true;
                changes |= OverlayChanges.Work;
            }

            if (!overlay.LayoutDone || (content.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutOverlay(overlay);
                changes |= OverlayChanges.Work;
                if (seen)
                {
                    changes |= OverlayChanges.Bounds;
                    overlay.A11yStale = true;
                }
            }

            // Every frame, not only on a relayout: the anchor moves with the page under it.
            if (overlay.Place is not null)
                PlaceOverlay(overlay);
            else if (overlay.WindowResized)
                KeepOverlayOnScreen(overlay);
            overlay.WindowResized = false;
            if (overlay.Moved)
            {
                overlay.Moved = false;
                if (seen)
                {
                    changes |= OverlayChanges.Bounds;
                    overlay.A11yStale = true;
                }
            }

            // The keyboard's place, where the popup scrolls: a dialog opens with its first control in
            // view, and a window that shrank under it shows the control the user was on. Scrolled with
            // the frame's other reveals (RevealMovedFocus).
            if (overlay.RevealFocus)
            {
                overlay.RevealFocus = false;
                if (_revealFocusOf is null && FocusedElement is { } focused && OverlayIndexOf(focused) == i)
                    _revealFocusOf = focused;
            }

            // A virtual list realizes its rows as it is drawn, after the accessibility phase. In an
            // overlay a reader sees, that would leave the part of the tree built in this frame
            // without them, and the flags that say so end with the frame: a command palette's list
            // was told a key late, or not at all. With a reader listening, a part about to be built
            // gets the rows now. What realizing marks on the way up (the layout a list has just done
            // itself) would have ended with the frame too: left set, the overlay was laid out again
            // as it was drawn.
            if (seen && (overlay.A11yStale || (content.DirtyFlags & DirtyFlags.Children) != 0)
                && _accessibilityBridge.IsActive)
            {
                UpdateScrollContent(content);
                ClearFlags(content, DirtyFlags.Layout);
            }
            if (seen && (overlay.A11ySelected || (content.DirtyFlags & DirtyFlags.Children) != 0))
            {
                overlay.A11ySelected = false;
                overlay.A11yStale = true;
                changes |= OverlayChanges.Structure | OverlayChanges.Work;
            }
        }
        return changes;
    }

    /// <summary>What drawing does first in each scroll view under <paramref name="element"/>
    /// (<see cref="ScrollViewElement.UpdateContentSize"/>): a list realizes the rows on screen.</summary>
    private static void UpdateScrollContent(Element element)
    {
        if (element is ScrollViewElement view) view.UpdateContentSize();
        var children = element.Children;   // by index, as in ClearFlags
        for (int i = 0; i < children.Count; i++)
            UpdateScrollContent(children[i]);
    }

    private void RenderOverlays(IRenderContext ctx, Element? focused, int focusLayer)
    {
        var theme = Application.Theme;
        int picture = 0;
        for (int i = 0; i < _overlays.Count; i++)
        {
            var overlay = _overlays[i];
            var content = overlay.Content;
            RenderOverlayPictures(ctx, ref picture, overlay.Id);

            // Done before the accessibility phase (PrepareOverlays); here for an overlay opened or
            // changed since, while the root was drawn.
            if (!overlay.StyleResolved || (content.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(content, theme);
                overlay.StyleResolved = true;
            }

            if (!overlay.LayoutDone || (content.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutOverlay(overlay);
            }

            // Again after the root is drawn: an anchor can be placed by its own drawing (a row
            // realized as its list draws). The same place as before, when it is not.
            if (overlay.Place is not null)
                PlaceOverlay(overlay);

            ctx.PushTranslate(overlay.X, overlay.Y);
            ElementRenderer.RenderTree(content, ctx);
            ctx.Pop();
            overlay.Drawn = true;
            if (i == focusLayer) RenderFocusVisual(ctx, focused!);
        }
        RenderOverlayPictures(ctx, ref picture, int.MaxValue);
    }

    /// <param name="pointer">What a press or hover there goes to (<see cref="HitTester.PointerTarget"/>),
    /// rather than what is drawn there.</param>
    private (Element? element, Point offset) HitTestOverlays(Point pos, bool pointer = false, bool realize = false)
    {
        // Test back-to-front: last overlay = topmost, checked first
        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            var overlay = _overlays[i];
            if (!overlay.IsHitTestable) continue;
            var localPoint = new Point(pos.X - overlay.X, pos.Y - overlay.Y);
            var hit = realize ? HitTestRealizing(overlay.Content, localPoint)
                : pointer ? HitTester.PointerTarget(overlay.Content, localPoint)
                : HitTester.HitTest(overlay.Content, localPoint);
            if (hit is not null)
                return (hit, new Point(overlay.X, overlay.Y));
        }
        return (null, default);
    }

    /// <summary>Whether <paramref name="pos"/>, a press on <paramref name="target"/>, is on the anchor of a
    /// light-dismiss overlay above level <paramref name="above"/> (-1 for the main tree).</summary>
    private bool PressIsOnAnchorAbove(Point pos, Element target, int above)
    {
        for (int i = _overlays.Count - 1; i > above; i--)
        {
            var overlay = _overlays[i];
            if (overlay.DismissOnOutsideClick && overlay.Anchor is { IsHosted: true } anchor
                && (anchor.WindowBorderBox.Contains(pos) || ReferenceEquals(anchor, target)))
                // A typed date picker's date: the press closes its calendar and puts the keyboard
                // on the part under it (IOverlayAnchor).
                return anchor is not IOverlayAnchor own || own.TakesPressWhileOpen(pos);
        }
        return false;
    }

    /// <summary>Closes the light-dismiss overlays above level <paramref name="above"/>: all of
    /// them for a press in the main tree (-1) or in a modal dialog, which is a page of its own;
    /// only anchored ones for a press in any other overlay, as a menu whose flyout stays open
    /// while its own rows are pressed. A context menu or a dropdown's list opened from a dialog
    /// (unanchored) stayed open on a press elsewhere in the dialog.</summary>
    private void DismissOverlaysOnOutsideClick(int above = -1)
    {
        bool all = above < 0 || _overlays[above].IsModal;
        for (int i = _overlays.Count - 1; i > above; i--)
        {
            // A dismissal callback can close other overlays.
            if (i >= _overlays.Count) continue;
            if (_overlays[i].DismissOnOutsideClick && (all || _overlays[i].Anchor is not null))
            {
                // Clear context menu state if this overlay is the context menu
                if (_overlays[i].Id == _contextMenuOverlay.Id)
                {
                    _contextMenuOverlay = default;
                    _contextMenuElement = null;
                    _contextMenuNavigate = null;
                    NotifyContextMenuClosed(MenuCloseReason.Dismissed);
                }
                // A flyout: it and the flyouts inside it leave the stack (those, above it, have gone
                // already in this loop), and the item it belonged to is no longer pinned open. Left
                // pinned, a hover back over that item opened nothing: its flyout was taken as open.
                for (int level = _contextSubmenus.Count - 1; level >= 0; level--)
                {
                    if (_contextSubmenus[level].Overlay.Id != _overlays[i].Id) continue;
                    _contextSubmenus.RemoveRange(level, _contextSubmenus.Count - level);
                    if (ContextMenuAt(level) is { } parent) PinContextMenuItem(parent, -1);
                    break;
                }
                var dismissed = _overlays[i].OnDismissed;
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                UnhandledExceptions.Call(dismissed);
            }
        }
    }

    // ──── Tooltip ────

    private void UpdateTooltipHover(Element? hitTarget)
    {
        // A finger hovers nothing: no tooltip opens for touch (a long press will show one,
        // docs/design/GESTURES.md §4), and one showing goes.
        if (PointerContext.IsTouch) hitTarget = null;
        var (owner, text) = FindTooltipOwner(hitTarget);

        // Same owner — nothing to do
        if (owner == _tooltipOwner) return;

        // The keyboard's tooltip stays while its owner has the focus, whatever the pointer crosses;
        // another owner under the pointer takes over.
        if (owner is null && _tooltipByFocus && !PointerContext.IsTouch) return;

        // The pointer is on the tooltip itself, or on its way there: it stays, to be read with a
        // magnifier that follows the pointer (WCAG 1.4.13, hoverable). Only once a move of the
        // pointer brought it there: a scroll that takes the owner away from under it closes it.
        if (_pointerOnTooltip && PointerIsOnTooltip()) return;

        // Owner changed — hide current tooltip/cancel pending timer
        HideTooltip();

        if (owner is null || text is null) return;

        ScheduleTooltip(owner, text);
    }

    /// <summary>The focus moved to <paramref name="element"/>. Moved by a key, it opens the tooltip a
    /// pointer over the element would, after the same delay; a tooltip the focus opened goes with it.</summary>
    private void UpdateTooltipFocus(Element? element)
    {
        var (owner, text) = _keyMovesFocus ? FindTooltipOwner(element) : (null, null);
        if (owner is null || text is null)
        {
            if (_tooltipByFocus) HideTooltip();
            return;
        }
        if (owner != _tooltipOwner)
        {
            HideTooltip();
            ScheduleTooltip(owner, text);
        }
        _tooltipByFocus = true;
    }

    /// <summary>Whether the pointer is on the open tooltip, or in the gap between it and its owner.</summary>
    private bool PointerIsOnTooltip()
    {
        if (!_tooltipOverlay.IsValid || _tooltipContent is not { } tip || _tooltipOwner is not { } owner) return false;
        var box = tip.WindowBorderBox;
        var from = owner.WindowBorderBox;
        float top = box.Y >= from.Bottom ? from.Bottom : box.Y;
        float bottom = box.Bottom <= from.Y ? from.Y : box.Bottom;
        return new Rect(box.X, top, box.Width, bottom - top).Contains(_pointerAt);
    }

    /// <summary>Closes the topmost tooltip, a control's own (a chart's) included, for Escape: it stays
    /// closed until the pointer or the focus comes to its owner anew. False when none is open.</summary>
    private bool DismissTooltip()
    {
        for (int i = _overlays.Count - 1; i >= 0; i--)
            if (DismissTooltipAt(i)) return true;
        return false;
    }

    /// <summary>Closes overlay <paramref name="i"/> if it is a tooltip, and tells its control.</summary>
    private bool DismissTooltipAt(int i)
    {
        // A control that is told can close other overlays.
        if (i >= _overlays.Count || !_overlays[i].IsTooltip) return false;
        var dismissed = _overlays[i].OnDismissed;
        // The owner is kept: a move over it is no news, and does not open the tooltip again.
        if (_overlays[i].Id == _tooltipOverlay.Id)
        {
            _tooltipOverlay = default;
            _tooltipContent = null;
        }
        RemoveOverlayAt(i);
        _root?.MarkPaintDirty();
        UnhandledExceptions.Call(dismissed);
        return true;
    }

    // A method of its own: the show callback captures owner and text, and C# allocates a
    // captured local's closure where the local's scope begins. In UpdateTooltipHover that was
    // its first line, which every pointer move runs, tooltip or not.
    private void ScheduleTooltip(Element owner, string text)
    {
        // Start show delay
        _tooltipOwner = owner;
        var theme = Application.Theme;
        float delay = theme.Tooltip.ShowDelay;
        // A timer: the loop wakes once for it, not every frame interval of the delay.
        _tooltipDelayTween = Animate.After(delay, () => ShowTooltipOverlay(owner, text));
    }

    private void ShowTooltipOverlay(Element owner, string text)
    {
        _tooltipDelayTween = null;

        // Owner may have left the window during the delay: removed itself, or under an ancestor
        // that was (which keeps the owner's OverlayHost), or in an overlay that has closed.
        if (owner.OverlayHost is null || !IsShownInWindow(owner)) return;

        var theme = Application.Theme;
        var tt = theme.Tooltip;

        var tooltip = new TooltipElement(text, tt);

        _tooltipContent = tooltip;
        _tooltipOverlay = ((IOverlayHost)this).ShowTooltip(tooltip, (tip, window) => PlaceTooltip(owner, tip, window));
    }

    /// <summary>Below the owner, or above it where the window has no room below: a tooltip pushed up
    /// from the window's edge covered the very control it is about.</summary>
    private Point PlaceTooltip(Element owner, Size tip, Size window)
    {
        // Window box rather than layout box: a tooltip on a row in a scrolled list would otherwise
        // appear beside where that row would be if nothing had scrolled, and one in a popover where
        // the popover's corner is.
        var at = owner.WindowContentBox;
        float gap = Application.Theme.Tooltip.Gap;
        float below = at.Y + owner.Layout.Height + gap;
        float above = owner.WindowBorderBox.Y - gap - tip.Height;
        float y = below + tip.Height <= window.Height ? below
            : above >= 0 ? above
            : Math.Max(0f, window.Height - tip.Height);
        return new Point(Math.Clamp(at.X, 0f, Math.Max(0f, window.Width - tip.Width)), y);
    }

    private void HideTooltip()
    {
        if (_tooltipDelayTween is { } tween)
        {
            tween.Cancel();
            _tooltipDelayTween = null;
        }

        if (_tooltipOverlay.IsValid)
        {
            CloseOverlay(_tooltipOverlay);
            _tooltipOverlay = default;
        }

        _tooltipContent = null;
        _tooltipOwner = null;
        _tooltipByFocus = false;
        _pointerOnTooltip = false;
    }

    /// <summary>The nearest element with a tooltip, from <paramref name="element"/> up, and its text;
    /// none while it has a popup open.</summary>
    private (Element? owner, string? text) FindTooltipOwner(Element? element)
    {
        var current = element;
        while (current is not null)
        {
            if (current.TooltipText is not null)
                return HasPopupOpen(current) ? (null, null) : (current, current.TooltipText);
            current = current.Parent;
        }
        return (null, null);
    }

    /// <summary>Whether a popup opened from <paramref name="owner"/>, or from inside it, is showing. A
    /// menu counts for every element: it has the keys, Escape among them, whatever it opened on.</summary>
    private bool HasPopupOpen(Element owner)
    {
        if (_contextMenuElement is not null) return true;
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i] is { IsPopup: true } popup && (IsIn(popup.Anchor) || IsIn(popup.FocusBefore)))
                return true;
        return false;

        bool IsIn(Element? element)
        {
            for (; element is not null; element = element.Parent)
                if (ReferenceEquals(element, owner)) return true;
            return false;
        }
    }

    bool IOverlayHost.HasPopupOpen(Element owner) => HasPopupOpen(owner);

    // ──── Context Menu ────

    /// <summary>Open <paramref name="target"/>'s context menu at <paramref name="pos"/>
    /// programmatically (e.g. from a left-click dropdown affordance), as if it had been
    /// right-clicked. No-op if the target (or an ancestor) has no context menu.</summary>
    public void OpenContextMenu(Element target, Point pos) => TryShowContextMenu(target, pos);

    /// <summary>
    /// Opens <paramref name="target"/>'s context menu (its own, or its nearest ancestor's) the
    /// way the Menu key does: against <see cref="Element.ContextMenuAnchor"/>, with the first
    /// item highlighted and mnemonics shown. A list opens the menu a right-click on the row of the
    /// item the keyboard is on opens (its current item, else its selected one), scrolled into view
    /// when it is off screen. False when no menu opened.
    /// </summary>
    public bool OpenContextMenu(Element target)
    {
        // A list's row first (KeyboardContextMenuRow), then up from it, as a right-click on it looks;
        // the list scrolls the row in to find it when it is off screen.
        var scroll = target as ScrollViewElement;
        float x = scroll?.ScrollOffsetX ?? 0f, y = scroll?.ScrollOffsetY ?? 0f;
        var row = target.KeyboardContextMenuRow();
        var (owner, itemsProvider) = FindContextMenuOwner(row ?? target);
        var items = owner is null || itemsProvider is null ? null : itemsProvider();
        if (items is not { Count: > 0 })
        {
            // Nothing opens: a list that scrolled to look goes back to where it was.
            if (scroll is not null && (scroll.ScrollOffsetX != x || scroll.ScrollOffsetY != y))
            {
                scroll.ScrollOffsetX = x;
                scroll.ScrollOffsetY = y;
            }
            return false;
        }
        ShowContextMenu(items, default, onClosed: null, anchor: target.ContextMenuAnchor);
        return true;
    }

    /// <summary>
    /// The keys that open the focused element's context menu when nothing handled them:
    /// Menu and Shift+F10 by default. An app with a remappable keymap sets its own; empty turns
    /// the framework's handling off. A key handler that stops the key or marks it handled keeps
    /// it for itself.
    /// </summary>
    public IReadOnlyList<KeyChord> ContextMenuKeys
    {
        get => _contextMenuKeys;
        set => _contextMenuKeys = value ?? throw new ArgumentNullException(nameof(value));
    }
    private IReadOnlyList<KeyChord> _contextMenuKeys = [new KeyChord(KeyCode.Menu), new KeyChord(KeyCode.F10, KeyModifiers.Shift)];

    private bool IsContextMenuKey(KeyDownEvent e)
    {
        var keys = _contextMenuKeys;
        for (int i = 0; i < keys.Count; i++)
            if (keys[i].Matches(e)) return true;
        return false;
    }

    /// <summary>
    /// A key pressed while a context menu is open, for its innermost level; true when the menu took
    /// it. Arrows, Home, End, PageUp, PageDown, Enter, Space, Esc, Backspace and Tab are the menu's;
    /// so is a character typed without Ctrl or Super — a mnemonic, else type-ahead — matched or not,
    /// and Alt with a character when an item has it as its mnemonic. Anything else (function keys,
    /// Ctrl and Super chords, Alt with no mnemonic) goes on, as a menu bar's F10 and Alt+letter need.
    /// </summary>
    private bool HandleMenuKey(InputEvent.KeyInput key)
    {
        var active = DeepestContextMenu!;
        int depth = _contextSubmenus.Count;
        bool chorded = (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Super)) != 0;
        bool alt = (key.Modifiers & KeyModifiers.Alt) != 0;
        long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        bool taken = true;
        switch (key.KeyCode)
        {
            case KeyCode.Up:
                active.MoveSelection(-1);
                break;
            case KeyCode.Down:
                active.MoveSelection(1);
                break;
            case KeyCode.Right:
                if (active.ItemAt(active.HoveredIndex) is { HasChildren: true })
                {
                    OnContextMenuHover(active, active.HoveredIndex);
                    if (_contextSubmenus.Count > depth) DeepestContextMenu!.MoveSelection(1);
                }
                // Nothing to open here: a menu bar moves to the next menu.
                else _contextMenuNavigate?.Invoke(1);
                break;
            case KeyCode.Left:
                if (depth > 0) CloseContextSubmenus(depth);
                else _contextMenuNavigate?.Invoke(-1);
                break;
            case KeyCode.Home:
                active.MoveToEdge(first: true);
                break;
            case KeyCode.End:
                active.MoveToEdge(first: false);
                break;
            // A page of a menu taller than the window, which scrolls; in one that fits, as Home and End.
            case KeyCode.PageUp:
                active.MovePage(-1);
                break;
            case KeyCode.PageDown:
                active.MovePage(1);
                break;
            case KeyCode.Enter or KeyCode.NumpadEnter:
                ActivateInMenu(active, depth);
                break;
            case KeyCode.Space when !chorded && !alt:
                if (active.IsTypingAhead(now))
                {
                    // A host that sends the space as text of its own (key.Text null) types it then.
                    if (key.Text is not null) TypeInMenu(active, ' ', alt: false, depth, now);
                    _previewStoppedText = key.Text;
                }
                else
                {
                    ActivateInMenu(active, depth);
                    // The space chose: its text, a host's own " " too, reaches nothing.
                    _previewStoppedText = key.Text ?? " ";
                }
                break;
            case KeyCode.Escape:
                if (depth > 0) CloseContextSubmenus(depth);
                else CloseContextMenu(MenuCloseReason.Escape);
                break;
            case KeyCode.Backspace:
                active.BackspaceTypeAhead();
                break;
            case KeyCode.Tab:
                break;
            default:
                var down = NewKeyDown(key, null);
                if (IsContextMenuKey(down)) break;
                // A key of a composition is the input method's, not a mnemonic or type-ahead.
                char typed = chorded || _composing ? '\0' : ContextMenuElement.TypedChar(down);
                if (typed == '\0' || char.IsControl(typed)) return false;
                // Text that comes on its own after the key (key.Text null: the WinForms host's
                // WM_CHAR, an input method's commit) is the menu's character: taken here, typed
                // then, once. An Alt chord brings no text, so it types from the key.
                if (key.Text is null && !alt) break;
                taken = TypeInMenu(active, typed, alt, depth, now);
                if (taken) _previewStoppedText = key.Text;
                break;
        }
        if (taken) ShowMenuMnemonics();
        return taken;
    }

    /// <summary>Enter in the menu: runs the highlighted item, or opens its submenu on its first entry.</summary>
    private void ActivateInMenu(ContextMenuElement menu, int depth)
    {
        menu.ActivateSelected();
        if (_contextSubmenus.Count > depth) DeepestContextMenu!.MoveSelection(1);
    }

    /// <summary>A character typed in the menu; false when it was not the menu's (Alt with no mnemonic).</summary>
    private bool TypeInMenu(ContextMenuElement menu, char typed, bool alt, int depth, long now)
    {
        var result = menu.HandleTypedKey(typed, alt, now);
        if (result == TypedKeyResult.NotHandled) return false;
        // A mnemonic that opened a submenu lands on its first entry, as Enter does.
        if (result == TypedKeyResult.Activated && _contextSubmenus.Count > depth)
            DeepestContextMenu!.MoveToEdge(first: true);
        return true;
    }

    /// <summary>Underlines the mnemonics in every open level: a key has been used in the menu.</summary>
    private void ShowMenuMnemonics()
    {
        if (_contextMenuElement is { } menu) menu.ShowMnemonics = true;
        for (int i = 0; i < _contextSubmenus.Count; i++) _contextSubmenus[i].Menu.ShowMnemonics = true;
    }

    /// <summary>
    /// Open a context menu of <paramref name="items"/> at <paramref name="pos"/>, for content
    /// that decides its menu itself and after the click that asked for it — a web page's
    /// engine answers a right-click a moment later, with the page's own items.
    /// </summary>
    /// <param name="items">What to show. Nothing opens for an empty list, and
    /// <paramref name="onClosed"/> still runs.</param>
    /// <param name="pos">Top-left corner, in window coordinates.</param>
    /// <param name="onClosed">Runs once, when the menu has closed for any reason — an item
    /// chosen, a click outside, Escape, another menu opening — and after the chosen item's
    /// action, so an owner waiting for a choice can treat a close with none as a dismissal.</param>
    public void OpenContextMenu(IReadOnlyList<ContextMenuItem> items, Point pos, Action? onClosed = null)
    {
        if (items.Count == 0)
        {
            if (onClosed is not null) Application.InvokeOnMainThread(onClosed);
            return;
        }
        ShowContextMenu(items, pos, onClosed is null ? null : _ => onClosed());
    }

    /// <inheritdoc/>
    /// <remarks>The menu is a context menu with an owner: it is told why the menu closed, and
    /// gets ← and → when the menu has no submenu to close or open — which is how a menu bar
    /// walks from one menu to the next.</remarks>
    public void OpenMenu(IReadOnlyList<ContextMenuItem> items, Point position, MenuRequest? request = null)
    {
        if (items.Count == 0)
        {
            if (request?.Closed is { } closed) Application.InvokeOnMainThread(() => closed(MenuCloseReason.Dismissed));
            return;
        }
        ShowContextMenu(items, position, request?.Closed);
        _contextMenuNavigate = request?.Navigate;
        if (request?.HighlightFirst == true && _contextMenuElement is { } menu)
        {
            // Opened from the keyboard (a menu bar's Alt+letter, F10, Enter): underlined at once. On
            // the first item, whatever ShowContextMenu made current for a reader: a step from there
            // went to the second.
            menu.MoveToEdge(first: true);
            menu.ShowMnemonics = true;
        }
    }

    /// <inheritdoc/>
    public void CloseMenu() => CloseContextMenu(MenuCloseReason.Dismissed);

    /// <summary>
    /// Closes every light-dismiss overlay — context menus, dropdown lists, popovers — as a press
    /// outside them does. The window does it itself when it loses the foreground
    /// (<see cref="Deactivated"/>) and on a press on its custom title bar or edges; this is for the
    /// presses it still never hears of, as one on a standard (non-custom) title bar on Windows.
    /// Overlays shown with <c>dismissOnOutsideClick: false</c> (dialogs, tooltips) stay.
    /// </summary>
    public void DismissPopups()
    {
        if (_overlays.Count > 0) DismissOverlaysOnOutsideClick();
    }

    /// <summary>
    /// Closes every overlay the window shows — menus, dropdown lists, popovers, tooltips and
    /// overlays their owners close themselves — and, with <paramref name="includeDialogs"/>, the
    /// modal ones too: <see cref="Core.Dialogs.Dialog.Confirm"/>, <see cref="Core.Dialogs.Dialog.Show{TResult}"/>
    /// and any other overlay shown with <c>modal: true</c>. Each closes the way a dismissal
    /// closes it: a menu's owner is told <see cref="MenuCloseReason.Dismissed"/>, an overlay's
    /// <c>onDismissed</c> runs, and a dialog resolves with its default result, as Escape gives
    /// (false for a confirmation), even one that does not close on Escape. For a window whose
    /// content is replaced at once, a lock screen: nothing it showed stays above it.
    /// </summary>
    public void CloseOverlays(bool includeDialogs = false)
    {
        // Before the early return: a tooltip still in its show delay is no overlay yet, and
        // would otherwise open over whatever replaced its owner's content.
        HideTooltip();
        if (_overlays.Count > 0)
        {
            CloseContextMenu(MenuCloseReason.Dismissed);
            for (int i = _overlays.Count - 1; i >= 0; i--)
            {
                // A dismissal callback can close other overlays.
                if (i >= _overlays.Count) continue;
                var entry = _overlays[i];
                if (entry.IsModal && !includeDialogs) continue;
                RemoveOverlayAt(i);
                _root?.MarkPaintDirty();
                UnhandledExceptions.Call(entry.OnDismissed);
            }
        }
        // Nor does one fade away over it.
        EndOverlayPictures();
    }

    private void TryShowContextMenu(Element target, Point pos)
    {
        var (owner, itemsProvider) = FindContextMenuOwner(target);
        if (owner is null || itemsProvider is null) return;

        var items = itemsProvider();
        if (items.Count == 0) return;
        ShowContextMenu(items, pos, onClosed: null);
    }

    /// <param name="items">The items.</param>
    /// <param name="pos">Top-left corner, in window coordinates; unused with <paramref name="anchor"/>.</param>
    /// <param name="onClosed">Told why the menu closed.</param>
    /// <param name="anchor">Opened from the keyboard: the box the menu goes below (above, when there
    /// is no room below), with its first item highlighted and its mnemonics shown.</param>
    private void ShowContextMenu(IReadOnlyList<ContextMenuItem> items, Point pos, Action<MenuCloseReason>? onClosed, Rect? anchor = null)
    {
        // Close any existing context menu first
        CloseContextMenu(MenuCloseReason.Replaced);
        _contextMenuClosed = onClosed;

        var theme = Application.Theme;
        var menuElement = new ContextMenuElement(items, theme.ContextMenu, () => CloseContextMenu(MenuCloseReason.Chosen), theme);
        menuElement.HoverChanged = index => OnContextMenuHover(menuElement, index);
        if (anchor is not null)
        {
            menuElement.MoveToEdge(first: true);
            menuElement.ShowMnemonics = true;
        }
        // With a reader on, a menu opened by the pointer or a reader's click holds the reader's
        // focus from the start (UpdateA11yMenuFocus), on its checked item, else its first. Opened with
        // nothing current, the focus went to the menu itself (TalkBack on Aperture's genre and
        // quality chips, a Galaxy S25); a long press's menu went there too before this.
        else if (Core.Accessibility.AccessibilityClients.Active) menuElement.MoveToChoice();
        _contextMenuElement = menuElement;
        _contextMenuOverlay = ShowOverlay(menuElement, pos.X, pos.Y, dismissOnOutsideClick: true, hitTestable: true);
        if (anchor is not { } a) return;

        // Laid out by ShowOverlay: below the anchor's bottom-left corner, above it when there is no
        // room below, and in from the window's edges.
        float w = menuElement.Layout.Width, h = menuElement.Layout.Height;
        float vw = PlatformWindow.LayoutWidth, vh = PlatformWindow.LayoutHeight;
        float x = Math.Clamp(a.X, 0, Math.Max(0, vw - w));
        float y = a.Bottom;
        if (y + h > vh) y = a.Y - h >= 0 ? a.Y - h : Math.Max(0, vh - h);
        UpdateOverlayPosition(_contextMenuOverlay, x, y);
    }

    /// <summary>The menu at <paramref name="level"/>: 0 the menu, 1 its open flyout, 2 that one's, and
    /// so on; null past the innermost open.</summary>
    private ContextMenuElement? ContextMenuAt(int level) =>
        level == 0 ? _contextMenuElement
        : level <= _contextSubmenus.Count ? _contextSubmenus[level - 1].Menu
        : null;

    /// <summary>The level of <paramref name="menu"/> (see <see cref="ContextMenuAt"/>), or -1 for a menu
    /// that is not open.</summary>
    private int ContextMenuLevel(ContextMenuElement menu)
    {
        if (ReferenceEquals(menu, _contextMenuElement)) return 0;
        for (int i = 0; i < _contextSubmenus.Count; i++)
            if (ReferenceEquals(_contextSubmenus[i].Menu, menu)) return i + 1;
        return -1;
    }

    /// <summary>Hover moved to an item of a menu at any level: open its flyout when it has children
    /// (beside the item), closing the flyouts deeper than its menu; close them when it has none.</summary>
    private void OnContextMenuHover(ContextMenuElement menu, int index)
    {
        int level = ContextMenuLevel(menu);
        if (level < 0) return;

        var item = menu.ItemAt(index);
        if (item is not { HasChildren: true })
        {
            CloseContextSubmenus(level + 1);
            return;
        }
        if (menu.PinnedIndex == index) return;   // this item's flyout is already open

        CloseContextSubmenus(level + 1);
        var theme = Application.Theme;
        var sub = new ContextMenuElement(item.Children!, theme.ContextMenu, () => CloseContextMenu(MenuCloseReason.Chosen), theme);
        sub.HoverChanged = i => OnContextMenuHover(sub, i);
        PinContextMenuItem(menu, index);

        var parent = level == 0 ? _contextMenuOverlay : _contextSubmenus[level - 1].Overlay;
        float parentX = 0, parentY = 0;
        foreach (var o in _overlays)
            if (o.Id == parent.Id) { parentX = o.X; parentY = o.Y; break; }
        // Slight overlap keeps the pointer inside a menu while crossing over; the first child row
        // lines up with the parent item. With no room on the right it opens on the parent's left
        // (FlipRightEdge), as a deep menu near the window's edge does, rather than over the parent.
        var flyout = Show(new OverlayEntry
        {
            Id = _nextOverlayId++,
            Content = sub,
            X = parentX + menu.Layout.Width - 4,
            Y = parentY + menu.ItemTop(index) - theme.ContextMenu.Padding.Top,
            FlipRightEdge = parentX + 4,
            DismissOnOutsideClick = true,
            IsHitTestable = true,
            FocusBefore = _focusManager.FocusedElement,
        });
        _contextSubmenus.Add((flyout, sub));
    }

    /// <summary>Closes the flyouts at <paramref name="fromLevel"/> and deeper (1 is the menu's own
    /// flyout; see <see cref="ContextMenuAt"/>), innermost first, and unpins the item of the menu
    /// above them whose flyout that was.</summary>
    private void CloseContextSubmenus(int fromLevel)
    {
        if (fromLevel < 1 || fromLevel > _contextSubmenus.Count) return;
        for (int i = _contextSubmenus.Count - 1; i >= fromLevel - 1; i--)
        {
            CloseOverlay(_contextSubmenus[i].Overlay);
            _contextSubmenus.RemoveAt(i);
        }
        if (ContextMenuAt(fromLevel - 1) is { } parent) PinContextMenuItem(parent, -1);
    }

    /// <summary>Pins the entry of <paramref name="menu"/> whose flyout is open (-1: none). The entry's
    /// expanded state is its, so the menu's part of the accessibility tree is built again, in the frame
    /// the flyout's part comes or goes in (<see cref="TryRebuildOverlays"/>). It was told only because
    /// every flyout's opening and closing built the whole tree.</summary>
    private void PinContextMenuItem(ContextMenuElement menu, int index)
    {
        if (menu.PinnedIndex == index) return;
        menu.PinnedIndex = index;
        if (OverlayHolding(menu) is not { } entry) return;
        entry.A11yStale = true;
        _a11yOverlayRefreshPending = true;
    }

    private void CloseContextMenu(MenuCloseReason reason = MenuCloseReason.Dismissed)
    {
        CloseContextSubmenus(1);
        if (_contextMenuOverlay.IsValid)
        {
            CloseOverlay(_contextMenuOverlay);
            _contextMenuOverlay = default;
        }
        _contextMenuElement = null;
        _contextMenuNavigate = null;
        NotifyContextMenuClosed(reason);
    }

    /// <summary>
    /// Tells the owner of the menu that just closed. Posted, not called: a chosen item closes
    /// the menu first and runs its action after, and the owner must see the action before the
    /// close, or it would take every choice for a dismissal.
    /// </summary>
    private void NotifyContextMenuClosed(MenuCloseReason reason)
    {
        var closed = _contextMenuClosed;
        _contextMenuClosed = null;
        if (closed is not null) Application.InvokeOnMainThread(() => closed(reason));
    }

    private static (Element? owner, Func<IReadOnlyList<ContextMenuItem>>? itemsProvider) FindContextMenuOwner(Element? element)
    {
        var current = element?.NearestEnabled;
        while (current is not null)
        {
            if (current.ContextMenuItems is not null)
                return (current, current.ContextMenuItems);
            current = current.Parent;
        }
        return (null, null);
    }

    // ──── Window chrome hit test ────

    private int HandleWindowHitTest(int x, int y)
    {
        // x, y arrive already converted to layout units (see SDL3Window's hit
        // test callback), so compare against the layout viewport, not pixels.
        int w = (int)PlatformWindow.LayoutWidth;
        int h = (int)PlatformWindow.LayoutHeight;
        int border = ResizeBorderWidth;

        // Don't show resize handles when maximized
        if (!IsMaximized)
        {
            var edges = _resizableEdges;
            bool left = (edges & ResizeEdges.Left) != 0 && x < border;
            bool right = (edges & ResizeEdges.Right) != 0 && x >= w - border;
            bool top = (edges & ResizeEdges.Top) != 0 && y < border;
            bool bottom = (edges & ResizeEdges.Bottom) != 0 && y >= h - border;

            if (top && left) return 2;     // SDL_HITTEST_RESIZE_TOPLEFT
            if (top && right) return 4;    // SDL_HITTEST_RESIZE_TOPRIGHT
            if (bottom && left) return 8;  // SDL_HITTEST_RESIZE_BOTTOMLEFT
            if (bottom && right) return 6; // SDL_HITTEST_RESIZE_BOTTOMRIGHT
            if (top) return 3;             // SDL_HITTEST_RESIZE_TOP
            if (bottom) return 7;          // SDL_HITTEST_RESIZE_BOTTOM
            if (left) return 9;            // SDL_HITTEST_RESIZE_LEFT
            if (right) return 5;           // SDL_HITTEST_RESIZE_RIGHT
        }

        return IsWindowDragRegion(x, y) ? 1 /* DRAGGABLE */ : 0 /* NORMAL */;
    }

    /// <summary>
    /// True when the given layout-unit point falls in a window drag region and
    /// not over an interactive element. Used by both the SDL hit-test path and
    /// the Windows native frame to decide the caption/drag area. If the hit
    /// element itself has event handlers (e.g. a button in the title bar), the
    /// click belongs to it, not to window dragging.
    /// </summary>
    private bool IsWindowDragRegion(int x, int y)
    {
        if (_root is null) return false;
        var hit = HitTester.PointerTarget(_root, new Point(x, y));
        return hit is not null && !hit.HasAnyEventHandlers && HasWindowDragAncestor(hit);
    }

    /// <summary>True when the layout-unit point falls on the element flagged as the
    /// window maximize button. The native frame reports HTMAXBUTTON there so Windows
    /// shows its Snap Layouts flyout on hover.</summary>
    private bool IsWindowMaximizeRegion(int x, int y) => HitMaximizeButton(x, y) is not null;

    private Element? HitMaximizeButton(int x, int y)
    {
        if (_root is null) return null;
        var hit = HitTester.HitTest(_root, new Point(x, y));
        for (var el = hit; el is not null; el = el.Parent)
            if (el.IsWindowMaximizeButton) return el;
        return null;
    }

    // Cached result of the last full-tree search. The button is looked up every
    // frame (caption height) and from non-client callbacks, so an O(n) walk per
    // call adds up in large trees. The cache is trusted only while the element
    // still carries the flag and is still attached under the current root —
    // reconciliation can detach or repurpose it at any time.
    private Element? _maxButtonCache;

    private Element? FindMaximizeButton()
    {
        if (_root is null) return null;
        if (_maxButtonCache is { IsWindowMaximizeButton: true } cached && IsAttachedToRoot(cached))
            return cached;
        _maxButtonCache = FindMaximizeButton(_root);
        return _maxButtonCache;
    }

    private bool IsAttachedToRoot(Element e)
    {
        for (Element? cur = e; cur is not null; cur = cur.Parent)
            if (ReferenceEquals(cur, _root)) return true;
        return false;
    }

    private static Element? FindMaximizeButton(Element e)
    {
        if (e.IsWindowMaximizeButton) return e;
        var children = e.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
            if (FindMaximizeButton(children[i]) is { } found) return found;
        return null;
    }

    // The maximize button lives in the non-client area (it returns HTMAXBUTTON), so
    // Windows sends WM_NCMOUSEMOVE there instead of client moves — the normal hover
    // pipeline never sees it. Drive the button's hover highlight from the frame's NC
    // tracking by feeding the pointer state directly, so HoverBg still lights up.
    private Element? _maxButtonHovered;
    private Color? _maxButtonHoverBg;   // the hover background the app applied, re-asserted each frame

    // Drive the maximize button's hover directly (enter/leave dispatched to the
    // button), NOT through _pointerState. The button is non-client, so the shared
    // pointer-hover state belongs to the client pipeline; mixing the two made the
    // client's hover updates fire leave on the button (blanking the highlight while
    // _maxButtonHovered stayed set) and popped the app tooltip.
    private void SetMaximizeButtonHover(bool hovered)
    {
        if (hovered)
        {
            if (FindMaximizeButton() is not BoxElement btn || ReferenceEquals(btn, _maxButtonHovered)) return;
            _maxButtonHovered = btn;
            btn.SetInteractionHovered(true);
            // Both, and in this order. Declarative hover styling (.OnHover, which is what
            // HoverBg compiles to) is applied by the interaction state, not by handlers,
            // so dispatching the event alone silently stopped highlighting this button
            // when HoverBg went declarative. Apps with imperative OnPointerEnter handlers
            // still need the event.
            EventDispatcher.DispatchDirect(new PointerEnterEvent { Position = default, Modifiers = KeyModifiers.None }, btn);
            // Capture the colour the app's hover styling just applied so we can
            // re-assert it after rebuilds (see ReassertMaximizeButtonHover).
            _maxButtonHoverBg = btn.BackgroundColor;
        }
        else
        {
            if (_maxButtonHovered is not { } old) return;
            _maxButtonHovered = null;
            _maxButtonHoverBg = null;
            old.SetInteractionHovered(false);
            EventDispatcher.DispatchDirect(new PointerLeaveEvent { Position = default, Modifiers = KeyModifiers.None }, old);
        }
        _root?.MarkPaintDirty();
    }

    /// <summary>True when the element is (or is inside) the maximize button while the
    /// Windows custom frame owns it as non-client. The client pointer pipeline skips
    /// it so it doesn't double-drive the hover or pop the app tooltip over the flyout.</summary>
    private bool IsNonClientMaximizeButton(Element? el)
    {
        if (_chrome is not { UsesWindowsNativeFrame: true }) return false;
        for (var e = el; e is not null; e = e.Parent)
            if (e.IsWindowMaximizeButton) return true;
        return false;
    }

    // Keeps the Windows custom frame's caption region tall enough to contain the
    // maximize button, so Windows offers Snap Layouts when the window isn't
    // maximized. Recomputed from the button's laid-out bounds; the platform side
    // no-ops when the value is unchanged or the frame isn't the Windows one.
    private void UpdateCaptionHeight()
    {
        if (_chrome is not { UsesWindowsNativeFrame: true } chrome) return;
        if (FindMaximizeButton() is not { } btn) return;
        var bottomDip = btn.Layout.AbsoluteBorderBox.Bottom;
        if (bottomDip <= 0) return;
        int px = (int)MathF.Ceiling(bottomDip * PlatformWindow.DisplayScale) + 1;
        chrome.SetCaptionHeightPx(px);
    }

    /// <summary>Re-applies the maximize button's hover background each rendered frame
    /// while it's hovered in the non-client area. A rebuild's PatchFrom resets the
    /// button's background to its built (transparent) value, and — with the pointer
    /// held still over the button to summon Snap Layouts — no further NC mouse-move
    /// arrives to restore it, so the highlight would blink off. Called before paint.</summary>
    private void ReassertMaximizeButtonHover()
    {
        if (_maxButtonHovered is null || _maxButtonHoverBg is not Color bg) return;
        if (FindMaximizeButton() is BoxElement btn && btn.BackgroundColor != bg)
        {
            btn.BackgroundColor = bg;
            btn.MarkPaintDirty();
        }
    }

    private static bool HasWindowDragAncestor(Element element)
    {
        // Walk from the hit element up toward the root. If we find an element with
        // event handlers before finding a drag region, the click belongs to that
        // interactive element (e.g. a button inside the title bar), not the drag region.
        Element? current = element;
        while (current is not null)
        {
            if (current.IsWindowDragRegion)
                return true;
            if (current.HasAnyEventHandlers)
                return false;
            current = current.Parent;
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // A closed window shows nothing, though its tree keeps its host: what asked to hear of its
        // going (a pending completion, a spinner's loop) hears it now.
        if (_goneWatchers.Count > 0)
        {
            var left = _goneWatchers.ToArray();
            _goneWatchers.Clear();
            foreach (var owner in left) (owner as IWindowClaimant)?.LeftWindow();
        }
        EndPictures(static (_, _) => true);
        // Out of its owner's list, and its own owned windows on their own.
        _owner?._owned.Remove(this);
        _owner = null;
        foreach (var owned in _owned) owned._owner = null;
        _owned.Clear();
        FailFrameSaves();
        if (_tracer.IsRecording && !string.IsNullOrEmpty(_envTracePath))
            _tracer.StopRecording(_envTracePath);
        // The handler the constructor subscribed: the logging one while a frame log is on.
        PlatformWindow.InputReceived -= _inputHandler;
        (_accessibilityBridge as IDisposable)?.Dispose();
        PlatformWindow.Dispose();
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
                    or AccessibilityProperties.Text
                && element.AccessibleTextSource is IVersionedAccessibleTextSource)
            {
                if (!window._a11yTextChanged.Contains(element)) window._a11yTextChanged.Add(element);
            }
            else
                window._a11yPropertyDirty = true;
        }
    }
}
