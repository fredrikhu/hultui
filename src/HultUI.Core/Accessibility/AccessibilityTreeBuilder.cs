using System.Numerics;
using System.Text;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI.Core.Accessibility;

public static partial class AccessibilityTreeBuilder
{
    /// <summary>
    /// Switch point between the two ways a virtualized list exposes its items.
    /// At or below this count, every item is materialized as a child node (simple,
    /// and hit-testable straight off the snapshot tree). Above it, the list is
    /// marked <see cref="AccessibilityNode.IsVirtualItemContainer"/> and the bridge
    /// provisions items on demand by index, so a list of any size costs nothing
    /// until assistive tech walks into it. This is the number for the AT-SPI bridge and any
    /// bridge that does not say another (<see cref="IEagerItemsLimit"/>); the UIA bridge
    /// serves a list over 200 items on demand.
    /// </summary>
    internal const int MaxEagerVirtualItems = 2000;

    /// <summary>The number of items past which <paramref name="bridge"/> has a list's items served on
    /// demand: its own (<see cref="IEagerItemsLimit"/>), or <see cref="MaxEagerVirtualItems"/>.</summary>
    internal static int MaxEagerVirtualItemsOf(IAccessibilityBridge bridge) =>
        bridge is IEagerItemsLimit limit ? Math.Max(0, limit.MaxEagerVirtualItems) : MaxEagerVirtualItems;

    /// <summary>
    /// The nodes built so far on this thread whose parent is still being built, deepest last.
    /// How many children a node gets is known only once its element's subtree has been walked
    /// (decorative containers pass theirs up), so they wait here and the node takes them in one
    /// array of the exact size: a tree is rebuilt in full on every change a screen reader can
    /// see, and a growing list per parent was garbage on each of them.
    /// </summary>
    [ThreadStatic] private static List<AccessibilityNode>? t_pending;

    /// <summary>
    /// Builds an accessibility tree from the element tree rooted at the given element.
    /// Decorative containers (BoxElements with no role, name, or semantic children) are
    /// flattened — their children are promoted to the parent accessibility node.
    /// When <paramref name="focusManager"/> is supplied, the focused element gets
    /// <see cref="AccessibilityNode.IsFocused"/> set.
    /// </summary>
    /// <param name="originX">Where this tree's root sits on screen, when its elements do
    /// not know. Overlay content — a context menu, a dropdown list, a dialog — is placed by
    /// the overlay system at render time, so its element boxes are relative to the overlay
    /// and every node would otherwise report bounds near the window's top-left corner:
    /// wrong for a screen reader's highlight, and wrong for anything hit-testing off the
    /// snapshot.</param>
    /// <param name="originY">The vertical half of <paramref name="originX"/>.</param>
    public static AccessibilityNode Build(Element root, FocusManager? focusManager = null,
        float originX = 0f, float originY = 0f)
        => Build(root, focusManager, originX, originY, default);

    /// <param name="scrollAbove">How far the node this tree's root goes under is scrolled, with
    /// the scroll views above it: an open overlay's part goes under the window's root node
    /// (<see cref="AccessibilityNode.ScrollAbove"/>), which may scroll, and the overlay does not
    /// move with it.</param>
    /// <param name="maxEager">The most items a list has as item nodes; past it, they are served on
    /// demand: the window's bridge's number (<see cref="MaxEagerVirtualItemsOf"/>).</param>
    internal static AccessibilityNode Build(Element root, FocusManager? focusManager, float originX, float originY,
        Point scrollAbove, int maxEager = MaxEagerVirtualItems)
    {
        Realize(root);
        // Threaded as a negative scroll: the builder already subtracts an accumulated
        // offset from every box, which is exactly this with the other sign.
        float ox = -originX, oy = -originY;
        var place = new Place(ox, oy, ox - scrollAbove.X, oy - scrollAbove.Y);
        // No cut above the root (t_cut) and no frame (t_frame), and what was in force before is put
        // back after.
        var outerCut = t_cut;
        var outerFrame = t_frame;
        t_cut = null;
        t_frame = null;
        try
        {
            if (root.HasTransform) place = Framed(root, place);
            var box = root.Layout.AbsoluteBorderBox;
            var node = CreateNode(root, focusManager, place.Unscrolled(box), place);
            // The root is the top-level visible region; descendants clipped out of it
            // (and out of any scroll view along the way) are marked offscreen.
            var childClip = place.OnScreen(box);
            var childPlace = Inside(root, place, ref childClip, out var cut);
            cut.Enter();
            if (!TryBuildContent(root, node, childPlace, childClip)
                && !TryBuildVirtualItems(root, node, focusManager, childPlace, childClip, maxEager))
            {
                var pending = t_pending ??= [];
                int start = pending.Count;
                try
                {
                    BuildElementChildren(root, node, pending, focusManager, childPlace, childClip, maxEager);
                }
                finally
                {
                    // Something is left only when the walk threw: drop it rather than hold its nodes.
                    if (pending.Count > start) pending.RemoveRange(start, pending.Count - start);
                }
                if (root is IAccessibleItemSource { PublishesItemNodes: false } rows) MarkRowSource(node, root, rows);
            }
            return node;
        }
        finally
        {
            t_cut = outerCut;
            t_frame = outerFrame;
        }
    }

    /// <summary>
    /// Where the elements of a subtree sit. <see cref="ScrollX"/> is what is subtracted from an
    /// element's box to put it on screen: the offsets of the scroll views above it, and, threaded
    /// as a negative scroll, a sticky element's shift and an overlay's origin. Element boxes are
    /// laid out ignoring scroll — a scroll view shifts its children only at render time — so the
    /// walk sums it on the way down. <see cref="ShiftX"/> is the part of it that is no scroll
    /// view's offset: what a node's own box keeps subtracted
    /// (<see cref="AccessibilityNode.UnscrolledRect"/>), its place in its scroll views' content.
    /// The scroll views' offsets are their nodes' (<see cref="AccessibilityNode.ScrollOffset"/>),
    /// and a node's box on screen subtracts them from there.
    /// <para>What the boxes above that hide their overflow leave of the subtree is the walk's cut
    /// (<see cref="t_cut"/>), and inside a transformed element the frame its subtree is drawn in
    /// (<see cref="t_frame"/>), apart from this: four floats are what the walks copy at every element.</para>
    /// </summary>
    private readonly record struct Place(float ScrollX, float ScrollY, float ShiftX, float ShiftY)
    {
        /// <summary>A box on screen: what decides what is clipped out of view. In a frame
        /// (<see cref="t_frame"/>), the box where its transforms draw it: under a rotation, the rotated
        /// box's bounds.</summary>
        public Rect OnScreen(Rect box) => t_frame is { } frame
            ? Element.MapRect(new Rect(box.X - ScrollX, box.Y - ScrollY, box.Width, box.Height), frame.ToScreen)
            : new(box.X - ScrollX, box.Y - ScrollY, box.Width, box.Height);

        /// <summary>A box in the content of the scroll views above. In a frame, the box on screen with the
        /// offsets of the scroll views above put back, which is what a node's box on screen takes them
        /// off again from (<see cref="AccessibilityNode.BoundingRect"/>).</summary>
        public Rect Unscrolled(Rect box)
        {
            if (t_frame is not { } frame) return new(box.X - ShiftX, box.Y - ShiftY, box.Width, box.Height);
            var drawn = Element.MapRect(new Rect(box.X - ScrollX, box.Y - ScrollY, box.Width, box.Height), frame.ToScreen);
            return new(drawn.X + frame.ScrolledX + (ScrollX - ShiftX), drawn.Y + frame.ScrolledY + (ScrollY - ShiftY),
                drawn.Width, drawn.Height);
        }

        /// <summary>A node's box: <see cref="Unscrolled"/>, cut to what the boxes above that hide their
        /// overflow leave of it (<see cref="t_cut"/>), which is what is drawn of it.</summary>
        public Rect Kept(Rect box) => t_cut is { } cut ? CutTo(Unscrolled(box), cut) : Unscrolled(box);

        /// <summary>Inside a scroll view scrolled this far.</summary>
        public Place Scrolled(float x, float y) => this with { ScrollX = ScrollX + x, ScrollY = ScrollY + y };

        /// <summary>A sticky element, moved by its shift, subtree and all.</summary>
        public Place Shifted(Point shift) =>
            new(ScrollX - shift.X, ScrollY - shift.Y, ShiftX - shift.X, ShiftY - shift.Y);
    }

    /// <summary>
    /// What the boxes above the walk's place that hide their overflow leave of what is under them, in
    /// the same content as a node's box: from those below the nearest scroll view above, whose content
    /// moves under them. Null for none, as for almost every element. Drawing and the pointer's hit test
    /// clip an element's children to its content box when it hides its overflow on either axis; what
    /// they hide is out of view to a reader too. A panned line's box ran on past its cell's edges, and
    /// with it a reader's highlight and the point a client clicks. It changes only where an element
    /// hides its overflow or a scroll view starts under a cut (<see cref="Inside"/>, <see cref="CutChange"/>);
    /// the walks' entry points start it at none and put back what they found. Kept out of
    /// <see cref="Place"/>, so that an element that changes nothing copies four floats as before and
    /// the refresh's <c>MatchChild</c> still ends in a plain call for it: work after that call cost a
    /// refresh of a tree of 1,000 rows 3–6 %.
    /// </summary>
    [ThreadStatic] private static Rect? t_cut;

    /// <summary>
    /// The frame the boxes of a transformed element's subtree are in (<see cref="Element.Transform"/>):
    /// null outside any, as for almost every element. A scale or a rotation does not move a box by a
    /// constant as a scroll does, so in a frame a <see cref="Place"/> holds only what is inside it, from
    /// none at the transformed element (<see cref="Framed"/>), and this maps the result to the screen.
    /// Kept out of <see cref="Place"/> as the cut is: an element with no transform above it copies
    /// what it copied before. The walks reach a transformed element where they place a child
    /// (<see cref="BuildChild"/>, the refresh's <c>MatchChild</c>, <see cref="RowsPlace"/>) or start at a
    /// root, put its frame in force for its own box and its subtree, and put back the one before.
    /// </summary>
    [ThreadStatic] private static Frame? t_frame;

    /// <param name="ToScreen">From the layout space of the elements in the frame, less the
    /// <see cref="Place"/> inside it, to the screen: each transformed element's matrix and the scrolls
    /// between them, in the order drawing applies them.</param>
    /// <param name="ScrolledX">How far the scroll views above the frame are scrolled, summed: what a
    /// node's box keeps added (<see cref="Place.Unscrolled"/>).</param>
    /// <param name="ScrolledY">The vertical half of <paramref name="ScrolledX"/>.</param>
    private readonly record struct Frame(Matrix3x2 ToScreen, float ScrolledX, float ScrolledY);

    /// <summary>Puts in force the frame of <paramref name="element"/>, which has a transform, placed at
    /// <paramref name="place"/> (a sticky one's shift applied: drawing moves it before it transforms it),
    /// inside the frame in force, if any. Returns the place its box and its subtree have in it: none.</summary>
    private static Place Framed(Element element, Place place)
    {
        var toScreen = element.TransformMatrix * Matrix3x2.CreateTranslation(-place.ScrollX, -place.ScrollY);
        float scrolledX = place.ScrollX - place.ShiftX, scrolledY = place.ScrollY - place.ShiftY;
        if (t_frame is { } outer)
        {
            toScreen *= outer.ToScreen;
            scrolledX += outer.ScrolledX;
            scrolledY += outer.ScrolledY;
        }
        t_frame = new Frame(toScreen, scrolledX, scrolledY);
        return default;
    }

    /// <summary>A described content's device pixels per layout unit on each axis
    /// (<see cref="IAccessibleContentSource.AccessibleContentScale"/>), less the scale of the frame in
    /// force, if any: content in a subtree drawn at half size has its nodes at half size.</summary>
    private static (float X, float Y) ContentScale(float scale)
    {
        if (t_frame is not { } frame) return (scale, scale);
        var m = frame.ToScreen;
        float across = MathF.Sqrt(m.M11 * m.M11 + m.M12 * m.M12), down = MathF.Sqrt(m.M21 * m.M21 + m.M22 * m.M22);
        return (across > 0f ? scale / across : scale, down > 0f ? scale / down : scale);
    }

    /// <summary>How <see cref="Inside"/> changes the cut for an element's children, if it does: put in
    /// force for them (<see cref="Enter"/>) and back after them (<see cref="Leave"/>).</summary>
    private readonly record struct CutChange(bool Changes, Rect? Cut)
    {
        /// <summary>Puts the children's cut in force; the one it replaced, for <see cref="Leave"/>.</summary>
        public Rect? Enter()
        {
            if (!Changes) return null;
            var outer = t_cut;
            t_cut = Cut;
            return outer;
        }

        public void Leave(Rect? outer)
        {
            if (Changes) t_cut = outer;
        }
    }

    /// <summary><paramref name="box"/> cut to <paramref name="cut"/>: each axis as it is, to the bit, where
    /// the box lies inside on it; of no size, at the nearest point of <paramref name="cut"/>, when nothing
    /// of it does.</summary>
    internal static Rect CutTo(Rect box, Rect cut)
    {
        float left = Math.Max(box.X, cut.X), top = Math.Max(box.Y, cut.Y);
        float right = Math.Min(box.Right, cut.Right), bottom = Math.Min(box.Bottom, cut.Bottom);
        bool acrossKept = left == box.X && right == box.Right, downKept = top == box.Y && bottom == box.Bottom;
        if (acrossKept && downKept) return box;
        if (right <= left || bottom <= top)
            return new Rect(Math.Clamp(box.X, cut.X, cut.Right), Math.Clamp(box.Y, cut.Y, cut.Bottom), 0f, 0f);
        return new Rect(acrossKept ? box.X : left, downKept ? box.Y : top,
            acrossKept ? box.Width : right - left, downKept ? box.Height : bottom - top);
    }

    private static bool RectsIntersect(Rect a, Rect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static Rect IntersectRects(Rect a, Rect b)
    {
        float x = Math.Max(a.X, b.X), y = Math.Max(a.Y, b.Y);
        float right = Math.Min(a.Right, b.Right), bottom = Math.Min(a.Bottom, b.Bottom);
        return new Rect(x, y, Math.Max(0, right - x), Math.Max(0, bottom - y));
    }

    /// <summary>
    /// Where the children of <paramref name="element"/> at <paramref name="place"/> sit, what clips
    /// them (<paramref name="clip"/>, the element's own on the way in) and what cuts their boxes
    /// (<paramref name="cut"/>). A scroll view's content scrolls, its viewport clips
    /// (<see cref="ScrollClip"/>), and nothing above cuts it. An element that hides its overflow cuts
    /// its children's boxes to its content box and clips them to it, so a child it hides entirely is
    /// offscreen. Any other passes all three on as they are: one type test and one read of its box
    /// style, as every walk reaches every element.
    /// </summary>
    // Element AbsoluteBorderBox is laid out ignoring scroll — a ScrollView shifts
    // its children only at render time. So the on-screen rect of a node is its
    // box minus the accumulated scroll offset of its ancestor scroll views. We
    // thread that accumulation down the element tree (which the a11y flattening
    // walks anyway): what is clipped out of view is decided on screen, and a node
    // keeps its box in its scroll views' content, which a scroll leaves as it is.
    /// <summary>Whether <paramref name="element"/> changes what is under it for the walks: it scrolls, or
    /// hides its overflow (<see cref="Inside"/>).</summary>
    private static bool Encloses(Element element)
    {
        if (element is ScrollViewElement) return true;
        var style = element.BoxRead;
        return style.OverflowX == Layout.Overflow.Hidden || style.OverflowY == Layout.Overflow.Hidden;
    }

    private static Place Inside(Element element, Place place, ref Rect clip, out CutChange cut)
    {
        if (element is ScrollViewElement sv)
        {
            clip = ScrollClip(sv, clip, place);
            cut = t_cut is null ? default : new CutChange(true, null);
            return place.Scrolled(sv.ScrollShiftX, sv.ScrollOffsetY);
        }
        var style = element.BoxRead;
        if (style.OverflowX != Layout.Overflow.Hidden && style.OverflowY != Layout.Overflow.Hidden)
        {
            cut = default;
            return place;
        }
        var content = element.Layout.AbsoluteContentBox;
        clip = IntersectRects(clip, place.OnScreen(content));
        var box = place.Unscrolled(content);
        cut = new CutChange(true, t_cut is { } outer ? IntersectRects(outer, box) : box);
        return place;
    }

    /// <summary>The visible region for a scroll view's children: its own clip, narrowed to its
    /// viewport, less a list's header band.</summary>
    private static Rect ScrollClip(Element element, Rect clip, Place place)
    {
        var viewport = place.OnScreen(element.Layout.AbsoluteContentBox);
        // The rows scroll under a list's header, whose nodes are not among them (HeaderOf).
        if (HeaderOf(element) is { } header)
        {
            float top = viewport.Y + header.Layout.Height;
            viewport = new Rect(viewport.X, top, viewport.Width, Math.Max(0f, viewport.Bottom - top));
        }
        return IntersectRects(clip, viewport);
    }

    /// <summary>
    /// The header a list holds above its rows (<see cref="VirtualListElement{T}.Header"/>). Its nodes
    /// go before the list's own, as the list's siblings, and not under the list's node, whose children
    /// a bridge takes for its items. So a list that is a tree's root has no nodes for its header: it
    /// has no siblings.
    /// </summary>
    private static ListHeaderHost? HeaderOf(Element element) => ListHeaderHost.Of(element);

    /// <summary>Where the header of <paramref name="list"/> at <paramref name="place"/> sits. In the
    /// list's content it stands at the offset down, and the offset moves it sideways with the rows; its
    /// nodes, the list's siblings, have no scroll of the list's above them, so to them the offset is a
    /// shift, as a sticky element's is.</summary>
    private static Place HeaderPlace(ScrollViewElement list, Place place) =>
        place.Shifted(new Point(-list.ScrollShiftX, -list.ScrollOffsetY));

    /// <summary>What a header's nodes are clipped by: the list's whole viewport.</summary>
    private static Rect HeaderClip(Element list, Rect clip, Place place) =>
        IntersectRects(clip, place.OnScreen(list.Layout.AbsoluteContentBox));

    /// <summary>The box of <paramref name="element"/>'s node: its border box, less a list's header band
    /// (<see cref="HeaderOf"/>), whose nodes are its siblings: a point in the band is theirs.</summary>
    private static Rect NodeBox(Element element)
    {
        var box = element.Layout.AbsoluteBorderBox;
        if (HeaderOf(element) is not { } header) return box;
        float top = element.Layout.AbsoluteContentBox.Y + header.Layout.Height;
        return new Rect(box.X, top, box.Width, Math.Max(0f, box.Bottom - top));
    }


    /// <param name="unscrolled">The node's box: the element's in the content of the scroll views
    /// above it (<see cref="AccessibilityNode.UnscrolledRect"/>), cut to what hides overflow above
    /// (<see cref="Place.Kept"/>).</param>
    /// <param name="place">Where the element is: a scroll view's viewport is placed as its box is
    /// (<see cref="Place.Unscrolled"/>).</param>
    private static AccessibilityNode CreateNode(Element element, FocusManager? focusManager, Rect unscrolled,
        Place place)
    {
        var textSource = element.AccessibleTextSource;
        // A source that makes its text on request gives a version, and the value comes from it
        // too: a long document's text and value are made when a reader asks, not on every rebuild.
        var versioned = textSource as IVersionedAccessibleTextSource;
        var name = ResolveName(element);
        var node = new AccessibilityNode(
            element.Id,
            ResolveRole(element),
            name,
            ResolveDescription(element, name),
            unscrolled,
            isFocusable: element.IsFocusable,
            isFocused: focusManager is not null && ReferenceEquals(focusManager.FocusedElement, element),
            isEnabled: element.IsEnabledForAccessibility,
            isToggled: ResolveIsToggled(element),
            value: versioned is null ? ResolveValue(element) : null,
            automationId: element.AutomationId,
            expanded: element.AccessibleExpanded,
            isPassword: element is TextInputElement { Masked: true },
            isSelected: ResolveIsSelected(element));
        node.NativeContent = element.NativeAccessibleContent;
        node.AccessKey = element.AccessibleAccessKey;
        node.Semantics = ResolveSemantics(element);
        if (MarksLongPress && OffersLongPress(element)) node.OffersLongPress = true;
        if (element is IRangeValueElement range)
            node.Range = AccessibleRange.Of(range);
        // A menu bar's titles are its choices: the highlighted one is its current item. A list's is
        // given with its items (MarkItemSource).
        if (element is Builders.MenuBarElement bar)
            node.SetCurrentItem(CurrentTitleOf(bar));
        // A text's links are its children, and the one the keyboard is on its current item.
        else if (LinkNodes.Of(element) is { KeyboardStops: true } links)
            node.SetCurrentItem(links.Current);
        // What Inside subtracts from everything under it, and what UI Automation's Scroll
        // pattern answers from: it read the live scroll view through a walk of the element tree on
        // the client's thread.
        if (element is ScrollViewElement sv)
        {
            node.SetScrollView(new Point(sv.ScrollShiftX, sv.ScrollOffsetY),
                place.Unscrolled(element.Layout.AbsoluteContentBox),
                new Size(sv.ContentWidth, sv.ContentHeight), sv.IsRightToLeft);
        }
        if (textSource is not null)
        {
            node.TextSource = textSource;
            if (versioned is not null) node.TextVersion = versioned.CurrentVersion;
            else node.Text = textSource.AccessibleText;
        }
        return node;
    }

    /// <summary>
    /// Whether nodes say where a long press means something (<see cref="AccessibilityNode.OffersLongPress"/>):
    /// set once, process-wide, by a bridge whose platform has the action (TalkBack's, on Android). A
    /// walk up from each element, which no desktop build makes: the desktop readers open a context
    /// menu from the keyboard.
    /// </summary>
    internal static volatile bool MarksLongPress;

    /// <summary>Whether a finger's long press on <paramref name="element"/> would do something: a
    /// long-press handler or a context menu on it or above it, disabled elements passed over (Window's long
    /// press looks the same way).</summary>
    internal static bool OffersLongPress(Element element)
    {
        for (var e = element.NearestEnabled; e is not null; e = e.Parent)
            if (e.ContextMenuItems is not null || e.HasEventHandler<Events.LongPressEvent>()) return true;
        return false;
    }

    /// <summary>Builds <paramref name="node"/>'s children from <paramref name="element"/>'s, on top
    /// of <paramref name="pending"/>, and gives them to the node.</summary>
    private static void BuildElementChildren(Element element, AccessibilityNode node, List<AccessibilityNode> pending,
        FocusManager? focusManager, Place place, Rect clip, int maxEager)
    {
        int start = pending.Count;
        BuildChildren(element, pending, focusManager, place, clip, maxEager);
        TakePending(node, pending, start);
    }

    /// <summary>Gives <paramref name="node"/> what waits in <paramref name="pending"/> from
    /// <paramref name="start"/> on, in one array of the exact size.</summary>
    private static void TakePending(AccessibilityNode node, List<AccessibilityNode> pending, int start)
    {
        int count = pending.Count - start;
        if (count == 0) return;
        var children = new AccessibilityNode[count];
        pending.CopyTo(start, children, 0, count);
        pending.RemoveRange(start, count);
        node.SetChildren(children);
    }

    private static void BuildChildren(Element element, List<AccessibilityNode> pending, FocusManager? focusManager,
        Place place, Rect clip, int maxEager)
    {
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child is ListHeaderHost) continue;   // its nodes are the list's siblings (HeaderOf)
            BuildChild(child, pending, focusManager, Placed(child, place), clip, maxEager);
        }
    }

    /// <summary>Where <paramref name="child"/> of an element at <paramref name="place"/> sits. A
    /// sticky child is moved by its shift, subtree and all — to the builder, a negative scroll.</summary>
    private static Place Placed(Element child, Place place) =>
        child.PositionRead.Type == Layout.PositionType.Sticky ? place.Shifted(child.StickyShift) : place;

    /// <summary>
    /// A list whose rows are its accessible content has them as elements once they are realized,
    /// which drawing does after the frame's accessibility phase: what a walk reads of it, it asks
    /// for as it reaches it (<see cref="ScrollViewElement.RealizeForAccessibility"/>). The walks are
    /// the one place that knows the tree is being read, so a frame with nothing to tell asks for
    /// nothing, and a window nobody reads never comes here. It changes the elements, not the tree
    /// being walked: the list's children are read after it. What realizing marks on the way up is
    /// the frame's, and ends with it; the phase has read those flags by then.
    /// </summary>
    private static void Realize(Element element)
    {
        if (element is ScrollViewElement view) view.RealizeForAccessibility();
    }

    private static void BuildChild(Element child, List<AccessibilityNode> pending, FocusManager? focusManager,
        Place place, Rect clip, int maxEager)
    {
        if (child.AccessibilityHidden) return;   // it and all under it are out (Element.AccessibilityHidden)
        if (child.HasTransform)
        {
            // Its box and its subtree in its frame (t_frame), and the one before put back after them.
            var outerFrame = t_frame;
            BuildPlaced(child, pending, focusManager, Framed(child, place), clip, maxEager);
            t_frame = outerFrame;
            return;
        }
        BuildPlaced(child, pending, focusManager, place, clip, maxEager);
    }

    /// <summary><see cref="BuildChild"/> for a child that is in the tree, at its place in the frame in force.</summary>
    private static void BuildPlaced(Element child, List<AccessibilityNode> pending, FocusManager? focusManager,
        Place place, Rect clip, int maxEager)
    {
        Realize(child);
        // A list's header comes first, read before the rows it names.
        if (HeaderOf(child) is { } header)
            BuildChild(header, pending, focusManager, HeaderPlace((ScrollViewElement)child, place),
                HeaderClip(child, clip, place), maxEager);
        // The child's own box sits in the parent's scroll space; its own
        // scroll (if it's a ScrollView) applies to its descendants.
        var childClip = clip;
        var childPlace = Inside(child, place, ref childClip, out var cut);
        if (IsSemantic(child))
        {
            var box = NodeBox(child);
            var childNode = CreateNode(child, focusManager, place.Kept(box), place);
            childNode.IsOffscreen = !RectsIntersect(clip, place.OnScreen(box));
            pending.Add(childNode);
            var outer = cut.Enter();
            // A virtualized list only materializes on-screen rows as elements;
            // expose every item to assistive tech instead. Otherwise, unless a
            // text-only button folded its text into its own name (which would
            // double-announce), walk the real children.
            if (!TryBuildContent(child, childNode, childPlace, childClip)
                && !TryBuildVirtualItems(child, childNode, focusManager, childPlace, childClip, maxEager) && !ConsumesTextContent(child))
            {
                BuildElementChildren(child, childNode, pending, focusManager, childPlace, childClip, maxEager);
                if (child is IAccessibleItemSource { PublishesItemNodes: false } rows) MarkRowSource(childNode, child, rows);
            }
            cut.Leave(outer);
        }
        else
        {
            // Flatten: promote this element's children directly into the parent's
            var outer = cut.Enter();
            BuildChildren(child, pending, focusManager, childPlace, childClip, maxEager);
            cut.Leave(outer);
        }
    }

    /// <summary>
    /// An element whose content is data (seam W11): its nodes, under the element's own, in
    /// place of its element children. Bounds come in device pixels from the element's content
    /// box and are made layout units here, scroll-adjusted and clipped like any child's.
    /// </summary>
    private static bool TryBuildContent(Element element, AccessibilityNode node, Place place, Rect clip)
    {
        if (element.ContentSource is not { } source) return false;
        var content = element.Layout.AbsoluteContentBox;
        var (scaleX, scaleY) = ContentScale(source.AccessibleContentScale > 0 ? source.AccessibleContentScale : 1f);
        var roots = source.AccessibleContent;
        if (roots.Count > 0)
            node.SetChildren(BuildContent(AccessibleOwnerSlots.SlotOf(element.Id), roots, element.IsEnabledForAccessibility,
                place.Unscrolled(content), place.OnScreen(content), scaleX, scaleY, clip, t_cut));
        return true;
    }

    /// <summary>One node per item of <paramref name="data"/>, each with its own under it. The
    /// owner's slot comes in looked up: it is the same for every node.</summary>
    /// <param name="enabled">Whether the source is: nothing in a disabled one can be used.</param>
    /// <param name="unscrolled">The source's content box in its scroll views' content: what the
    /// nodes' boxes are placed in.</param>
    /// <param name="onScreen">The same on screen: what decides what is clipped out of view.</param>
    /// <param name="scaleX">The content's device pixels per layout unit across, less the scale it is drawn at
    /// (<see cref="ContentScale"/>).</param>
    /// <param name="scaleY">The same down.</param>
    /// <param name="cut">What the boxes above that hide their overflow leave (<see cref="t_cut"/>).</param>
    private static AccessibilityNode[] BuildContent(uint ownerSlot, IReadOnlyList<AccessibleContentNode> data, bool enabled,
        Rect unscrolled, Rect onScreen, float scaleX, float scaleY, Rect clip, Rect? cut)
    {
        var nodes = new AccessibilityNode[data.Count];
        for (int i = 0; i < nodes.Length; i++)
        {
            var item = data[i];
            var b = item.Bounds;
            float x = b.X / scaleX, y = b.Y / scaleY, width = b.Width / scaleX, height = b.Height / scaleY;
            var box = ContentBox(unscrolled, x, y, width, height, cut);
            var node = MakeContentNode(ownerSlot, item, enabled, box,
                item.Parts is { Count: 0 } || !RectsIntersect(clip, new Rect(onScreen.X + x, onScreen.Y + y, width, height)));
            if (item.Parts is not null) node.SetParts(PartsOf(item, box, scaleX, scaleY));
            var children = item.Children;
            if (children.Count > 0)
                node.SetChildren(BuildContent(ownerSlot, children, enabled, unscrolled, onScreen, scaleX, scaleY, clip, cut));
            nodes[i] = node;
        }
        return nodes;
    }

    /// <summary>A described node's box, at <paramref name="x"/>, <paramref name="y"/> in its source's
    /// content box <paramref name="unscrolled"/>, cut to what hides overflow above (<paramref name="cut"/>).</summary>
    private static Rect ContentBox(Rect unscrolled, float x, float y, float width, float height, Rect? cut)
    {
        var box = new Rect(unscrolled.X + x, unscrolled.Y + y, width, height);
        return cut is { } c ? CutTo(box, c) : box;
    }

    /// <summary>The parts of <paramref name="item"/> (<see cref="AccessibleContentNode.Parts"/>) in layout
    /// units from the corner of its node's box, <paramref name="box"/>; null for one box, or one that is
    /// cut, whose parts are not told apart.</summary>
    private static Rect[]? PartsOf(AccessibleContentNode item, Rect box, float scaleX, float scaleY)
    {
        if (item.Parts is not { Count: > 1 } data
            || box.Width != item.Bounds.Width / scaleX || box.Height != item.Bounds.Height / scaleY)
            return null;
        var parts = new Rect[data.Count];
        for (int i = 0; i < parts.Length; i++) parts[i] = PartOf(item, data[i], scaleX, scaleY);
        return parts;
    }

    private static Rect PartOf(AccessibleContentNode item, Rect part, float scaleX, float scaleY) =>
        new((part.X - item.Bounds.X) / scaleX, (part.Y - item.Bounds.Y) / scaleY, part.Width / scaleX, part.Height / scaleY);

    /// <summary>Whether <paramref name="node"/> has the parts <paramref name="item"/> has in
    /// <paramref name="box"/> now (<see cref="PartsOf"/>), without making them.</summary>
    private static bool SameParts(AccessibilityNode node, AccessibleContentNode item, Rect box, float scaleX, float scaleY)
    {
        if (node.Parts is not { } parts)
            return item.Parts is not { Count: > 1 } || PartsOf(item, box, scaleX, scaleY) is null;
        if (item.Parts is not { } data || data.Count != parts.Length
            || box.Width != item.Bounds.Width / scaleX || box.Height != item.Bounds.Height / scaleY)
            return false;
        for (int i = 0; i < parts.Length; i++)
            if (parts[i] != PartOf(item, data[i], scaleX, scaleY)) return false;
        return true;
    }

    /// <summary>The node of <paramref name="item"/>, described content of the source holding
    /// <paramref name="ownerSlot"/>, without its children.</summary>
    private static AccessibilityNode MakeContentNode(uint ownerSlot, AccessibleContentNode item, bool enabled, Rect unscrolled,
        bool offscreen) =>
        new(ContentNodeId.ForSlot(ownerSlot, item.Key),
            item.Role,
            item.Name,
            item.Description,
            unscrolled,
            isFocusable: item.IsFocusable,
            isFocused: item.IsFocused,
            isEnabled: enabled && item.IsEnabled,
            isToggled: item.IsToggled,
            value: item.Value,
            expanded: item.Expanded,
            // Described content says checked for a radio or a tab; for those, that is selected.
            isSelected: ContentSelected(item))
        {
            IsOffscreen = offscreen,
            Semantics = item.HeadingLevel == 0 ? null : new() { HeadingLevel = (byte)item.HeadingLevel },
        };

    private static bool? ContentSelected(AccessibleContentNode item) =>
        item.Role is AccessibilityRole.RadioButton or AccessibilityRole.Tab ? item.IsToggled : null;

    /// <summary>
    /// If the element is a virtualized list small enough to expand eagerly, emits
    /// its item nodes and returns true; otherwise returns false so the caller
    /// falls back to walking realized children.
    /// </summary>
    private static bool TryBuildVirtualItems(Element element, AccessibilityNode node, FocusManager? focusManager,
        Place place, Rect clip, int maxEager)
    {
        if (element is not IAccessibleItemSource source) return false;
        // A container whose rows are composite (a grid row of cards) publishes nothing of
        // its own: its realized rows carry the real controls, and one node per row would
        // bury them.
        if (!source.PublishesItemNodes) return false;
        int count = source.ItemCount;
        MarkItemSource(node, element, source, count);
        var open = OpenRow(element, source, focusManager);
        // A row that holds the focus hangs under its item's node, which a list served on demand does
        // not have: it has item nodes for as long as the row is open.
        if (count <= maxEager || open.Element is not null)
            // Small enough: materialize every item as a child node (fast, and
            // supports hit-testing directly off the snapshot tree).
            BuildVirtualItems(element, source, node, open, focusManager, place, clip, maxEager);
        else
            // Too large to expand eagerly: mark it so the bridge provisions items on demand by
            // index instead of building/diffing them all. What is told of them, their number and
            // which are selected, the list's node carries.
            ServeOnDemand(node, source, count);
        return true;
    }

    /// <summary>
    /// What a list's node carries of the list itself, as it is built (here, and where a layout refresh
    /// makes the node again): the list, which a bridge asks for the items it serves on demand without
    /// finding it first; its current item (<see cref="AccessibilityNode.CurrentItem"/>); and, for a list
    /// whose current item stands for the focus of the element above it, that element.
    /// </summary>
    private static void MarkItemSource(AccessibilityNode node, Element list, IAccessibleItemSource source, int count)
    {
        node.ItemSource = source;
        node.SetCurrentItem(CurrentOf(source, count));
        if (source.TakesAncestorFocus && FocusHolderOf(list) is { } holder) node.SetFocusHolder(holder.Id);
    }

    /// <summary>
    /// What the node of a list whose rows are read as they are (composite rows) carries of the list, once
    /// its children are made: the row the keyboard is on among them (<see cref="AccessibilityNode.CurrentRow"/>),
    /// and, for a list whose cursor stands for the focus of the element above it, that element.
    /// </summary>
    private static void MarkRowSource(AccessibilityNode node, Element list, IAccessibleItemSource source)
    {
        node.SetCurrentRow(CurrentRowOf(source, node.Children));
        node.SetRowPlaces(RowPlacesOf(source, node.Children, had: null));
        if (source.TakesAncestorFocus && FocusHolderOf(list) is { } holder) node.SetFocusHolder(holder.Id);
    }

    /// <summary>
    /// Which item each of <paramref name="rows"/> (the children of the node of a list whose rows are read
    /// as they are) is the row of, and its place in its set: a reader's place in the set of a row. It was
    /// the row's place among the rows on screen, or nothing for a row that is no list item: a folder of 64
    /// files read "32 of 32" on every row, Junction's Changes rows (buttons) "0 of 0". The set is the list's
    /// items, or in a list of sections (<see cref="IAccessibleItemSections"/>: a virtual list's sticky rows)
    /// the section's, a header in none: Junction's Changes rows were counted among all the items, its two
    /// headers too ("f01.txt … 3 of 66" with 64 changed files and none staged; "1 of 64" now).
    /// <paramref name="had"/> when nothing changed, so a walk that finds the rows as they were makes
    /// nothing; null for no rows. One lookup a row in the order the list keeps them, and a scan of the
    /// realized rows for a node out of that order (the first, a header's, a row held above the others).
    /// </summary>
    internal static AccessibleRowPlaces? RowPlacesOf(IAccessibleItemSource source, IReadOnlyList<AccessibilityNode> rows,
        AccessibleRowPlaces? had)
    {
        int n = rows.Count;
        if (n == 0) return null;
        int count = source.ItemCount;
        var sections = source as IAccessibleItemSections;
        var kept = had is not null && had.Rows.Length == n ? had.Rows : null;
        AccessibleRowPlace[]? made = null;
        int next = -1;
        for (int i = 0; i < n; i++)
        {
            var id = rows[i].ElementId;
            int item;
            if (next >= 0 && source.RowOfItem(next) is { } guess && guess.Id == id) item = next++;
            else if ((item = source.ItemOfRowId(id)) >= 0) next = item + 1;
            // A row past the items (changed in place, the list hears of it with the frame) is no row's.
            var row = (uint)item < (uint)count
                ? sections?.PlaceOfItem(item) is { } p ? new AccessibleRowPlace(id, p.At, p.Of)
                    : new AccessibleRowPlace(id, item + 1, count)
                : AccessibleRowPlace.NoRow(id);
            if (made is null)
            {
                if (kept is not null && kept[i] == row) continue;
                made = new AccessibleRowPlace[n];
                if (kept is not null) Array.Copy(kept, made, i);
            }
            made[i] = row;
        }
        return made is not null ? new AccessibleRowPlaces(made) : had;
    }

    /// <summary>
    /// Where, among <paramref name="rows"/> (the children of the node of a list whose rows are read as
    /// they are), the node of the realized row of the item the keyboard is on is
    /// (<see cref="IAccessibleItemSource.CurrentIndex"/>); -1 for no current item, one with no realized
    /// row, or a row with no node of its own (a box with no role, whose children stand in its place). A
    /// lookup and a scan of the rows on screen.
    /// </summary>
    internal static int CurrentRowOf(IAccessibleItemSource source, IReadOnlyList<AccessibilityNode> rows)
    {
        if (rows.Count == 0) return -1;
        int current = source.CurrentIndex;
        if ((uint)current >= (uint)source.ItemCount || source.RowOfItem(current) is not { } row) return -1;
        var id = row.Id;
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].ElementId == id) return i;
        return -1;
    }

    /// <summary>The item the keyboard is on (<see cref="IAccessibleItemSource.CurrentIndex"/>), or -1
    /// for none or one past the <paramref name="count"/> items.</summary>
    internal static int CurrentOf(IAccessibleItemSource source, int count)
    {
        int current = source.CurrentIndex;
        return (uint)current < (uint)count ? current : -1;
    }

    /// <summary>The nearest focusable element above <paramref name="element"/>, or null: what holds the
    /// focus a list that takes its ancestor's focus stands for. A walk up, for such a list only.</summary>
    internal static Element? FocusHolderOf(Element element)
    {
        for (var above = element.Parent; above is not null; above = above.Parent)
            if (above.IsFocusable) return above;
        return null;
    }

    /// <summary>The element a list's node names as the one whose focus its current item stands for
    /// (<see cref="AccessibilityNode.FocusHolder"/>), as a build would make it now: default for none.</summary>
    internal static ElementId FocusHolderIdOf(Element list, IAccessibleItemSource source) =>
        source.TakesAncestorFocus && FocusHolderOf(list) is { } holder ? holder.Id : default;

    /// <summary>
    /// A container's current item as a build would give its node now
    /// (<see cref="AccessibilityNode.CurrentItem"/>): a list's or a menu's that publishes item nodes, a
    /// menu bar's highlighted title, the link in a text the keyboard is on; -1 for anything else.
    /// </summary>
    internal static int CurrentItemOf(Element element) => element switch
    {
        Builders.MenuBarElement bar => CurrentTitleOf(bar),
        IAccessibleItemSource { PublishesItemNodes: true } source => CurrentOf(source, source.ItemCount),
        _ => LinkNodes.Of(element) is { KeyboardStops: true } links ? links.Current : -1,
    };

    /// <summary>A menu bar's highlighted title among its titles, whose nodes are its node's children in
    /// order (each is a menu item), or -1.</summary>
    private static int CurrentTitleOf(Builders.MenuBarElement bar)
    {
        int title = bar.CurrentTitle;
        return (uint)title < (uint)bar.Children.Count ? title : -1;
    }

    /// <summary>Adds <paramref name="listNode"/> and its current item now to <paramref name="currents"/>
    /// when that is not the one the node carries.</summary>
    private static void AddCurrentMove(AccessibilityNode listNode, IAccessibleItemSource source, int count,
        List<(AccessibilityNode Node, int Current)> currents)
    {
        int current = CurrentOf(source, count);
        if (listNode.TracksCurrentItem && current != listNode.CurrentItem) currents.Add((listNode, current));
    }

    /// <summary>A realized row of a list and the item it stands for.</summary>
    private readonly record struct ItemRow(Element? Element, int Item)
    {
        public static readonly ItemRow None = new(null, -1);
    }

    /// <summary>
    /// The row of <paramref name="list"/>, whose items stand for its rows, that holds the keyboard
    /// focus. It is open: what it holds is read through its elements, under its item's node, as a
    /// composite list's rows are, because the focus has to be on a node for a reader to follow it.
    /// There is one at most, and it costs a walk up from the focused element. Every other row has
    /// nothing but its item (<see cref="InClosedRow"/>).
    /// </summary>
    private static ItemRow OpenRow(Element list, IAccessibleItemSource source, FocusManager? focusManager)
    {
        var below = focusManager?.FocusedElement;
        for (var above = below?.Parent; above is not null; below = above, above = above.Parent)
        {
            if (!ReferenceEquals(above, list)) continue;
            // Past the items when they were changed in place: the list hears of it with the frame.
            int item = source.ItemOfRow(below!);
            return (uint)item >= (uint)source.ItemCount ? ItemRow.None : new ItemRow(below, item);
        }
        return ItemRow.None;
    }

    /// <summary>Whether <paramref name="element"/> is in a row of a list whose items stand for its
    /// rows and the row does not hold <paramref name="focused"/>: it has no node, in this tree or
    /// the next (<see cref="OpenRow"/>).</summary>
    internal static bool InClosedRow(Element element, Element? focused)
    {
        for (var below = element; below.Parent is { } above; below = above)
            if (above is IAccessibleItemSource { PublishesItemNodes: true } && below is not ListHeaderHost
                && !Holds(below, focused))
                return true;
        return false;
    }

    /// <summary>Whether <paramref name="element"/> is in a row of a list whose items stand for its
    /// rows, open or not. A list's header is no row (<see cref="HeaderOf"/>).</summary>
    internal static bool InItemRow(Element element) => ItemRowListOf(element) is not null;

    /// <summary>The nearest list above <paramref name="element"/> whose items stand for its rows and that
    /// has it in a row, open or not; null for none (<see cref="InItemRow"/>).</summary>
    internal static Element? ItemRowListOf(Element element)
    {
        for (var below = element; below.Parent is { } above; below = above)
            if (above is IAccessibleItemSource { PublishesItemNodes: true } && below is not ListHeaderHost) return above;
        return null;
    }

    /// <summary>The item of <paramref name="list"/> whose row holds the focus (<see cref="OpenRow"/>), or -1.</summary>
    internal static int OpenItemOf(Element list, IAccessibleItemSource source, FocusManager? focusManager) =>
        OpenRow(list, source, focusManager).Item;

    /// <summary>
    /// The nodes of the row of <paramref name="list"/> (whose items stand for its rows) that holds the focus,
    /// as a build makes them under the row's item's node (<see cref="BuildVirtualItems"/>), without a tree:
    /// placed and clipped as a build's walk down from <paramref name="root"/>, the window's root, places and
    /// clips them, through the list's ancestors only. So a focus move into such a row patches the row in
    /// (the window's, after a focus move), where it built the whole window's tree for the row's few nodes: a
    /// click on a line of Vesper's reader 22.5 KB with UIA against 8.7 without, on a code line of Junction's
    /// Commit diff 452 against 407. None when no row of the list holds the focus; null when the list is not
    /// under <paramref name="root"/> or is it.
    /// </summary>
    internal static AccessibilityNode[]? BuildOpenRow(Element root, Element list, IAccessibleItemSource source,
        FocusManager? focusManager, int maxEager)
    {
        if (ReferenceEquals(list, root)) return null;
        if (OpenRow(list, source, focusManager).Element is not { } row) return [];
        // The cut and the frame as a build has them at the list's rows: RowsPlace puts them in force on
        // the way down.
        var outerCut = t_cut;
        var outerFrame = t_frame;
        t_cut = null;
        t_frame = null;
        var pending = t_pending ??= [];
        int start = pending.Count;
        try
        {
            if (!RowsPlace(root, list, out var place, out var clip)) return null;
            BuildChild(row, pending, focusManager, Placed(row, place), clip, maxEager);
            if (pending.Count == start) return [];
            var nodes = new AccessibilityNode[pending.Count - start];
            pending.CopyTo(start, nodes, 0, nodes.Length);
            return nodes;
        }
        finally
        {
            pending.RemoveRange(start, pending.Count - start);
            t_cut = outerCut;
            t_frame = outerFrame;
        }
    }

    /// <summary>Where the children of <paramref name="element"/> sit and what clips them, as a build that
    /// starts at <paramref name="root"/> (a tree with no origin) reaches them: the root's place and clip,
    /// then each element down to <paramref name="element"/> placed and clipping its children as
    /// <see cref="BuildChild"/> does, in its order, so the boxes come out as a build's, with the cut
    /// they make put in force, and the frames (<see cref="t_cut"/>, <see cref="t_frame"/>: the caller puts
    /// back what they were). False when
    /// <paramref name="element"/> is not under <paramref name="root"/>, or is in a list's header, which a
    /// build places otherwise (<see cref="HeaderPlace"/>).</summary>
    private static bool RowsPlace(Element root, Element element, out Place place, out Rect clip)
    {
        if (ReferenceEquals(element, root))
        {
            var start = new Place(-0f, -0f, -0f, -0f);
            if (root.HasTransform) start = Framed(root, start);
            clip = start.OnScreen(root.Layout.AbsoluteBorderBox);
            place = Inside(root, start, ref clip, out var rootCut);
            rootCut.Enter();
            return true;
        }
        if (element is ListHeaderHost || element.Parent is not { } parent || !RowsPlace(root, parent, out place, out clip))
        {
            place = default;
            clip = default;
            return false;
        }
        var placed = Placed(element, place);
        if (element.HasTransform) placed = Framed(element, placed);
        place = Inside(element, placed, ref clip, out var cut);
        cut.Enter();
        return true;
    }

    private static bool Holds(Element row, Element? descendant)
    {
        for (; descendant is not null; descendant = descendant.Parent)
            if (ReferenceEquals(descendant, row)) return true;
        return false;
    }

    /// <summary>Marks <paramref name="node"/> as a list whose <paramref name="count"/> items are
    /// served on demand, with their number and selection as they are now.</summary>
    private static void ServeOnDemand(AccessibilityNode node, IAccessibleItemSource source, int count)
    {
        node.IsVirtualItemContainer = true;
        node.SetServedItems(count, SelectedItemsOf(source, count));
    }

    /// <summary>
    /// The indices of <paramref name="source"/>'s selected items below <paramref name="count"/>,
    /// ascending: the one at <see cref="IAccessibleItemSource.SelectedIndex"/>, or a multi-selection's
    /// (<see cref="IAccessibleItemSource.SelectedIndices"/>), as
    /// <see cref="IAccessibleItemSource.IsItemSelected"/> answers for each item. O(1) for one
    /// selection; a multi-selection's are its own number.
    /// </summary>
    internal static int[] SelectedItemsOf(IAccessibleItemSource source, int count)
    {
        if (!source.CanSelectMultiple)
        {
            int index = source.SelectedIndex;
            return index >= 0 && index < count ? [index] : [];
        }
        var indices = source.SelectedIndices;
        int kept = 0;
        bool ascending = true;
        for (int i = 0; i < indices.Count; i++)
        {
            int index = indices[i];
            if (index < 0 || index >= count) continue;
            kept++;
            if (i > 0 && index <= indices[i - 1]) ascending = false;
        }
        if (kept == 0) return [];
        var selected = new int[kept];
        int at = 0;
        for (int i = 0; i < indices.Count; i++)
            if (indices[i] >= 0 && indices[i] < count) selected[at++] = indices[i];
        if (!ascending)
        {
            // The interface says ascending; one that is not is read as the set it holds.
            Array.Sort(selected);
            at = 1;
            for (int i = 1; i < selected.Length; i++)
                if (selected[i] != selected[at - 1]) selected[at++] = selected[i];
            if (at < selected.Length) Array.Resize(ref selected, at);
        }
        return selected;
    }

    /// <summary>Whether <paramref name="told"/> holds the items of <paramref name="source"/> that are
    /// selected now (below <paramref name="count"/>), without making a list of them for one selection.</summary>
    private static bool SameSelection(ServedItems told, IAccessibleItemSource source, int count)
    {
        if (!source.CanSelectMultiple)
        {
            int index = source.SelectedIndex;
            var selected = told.Selected;
            return index >= 0 && index < count ? selected.Length == 1 && selected[0] == index : selected.Length == 0;
        }
        return told.Selected.SequenceEqual(SelectedItemsOf(source, count));
    }

    /// <summary>
    /// What a change of a list served on demand tells, between what <paramref name="listNode"/> carries
    /// and what the list has now: its items in another number (<see cref="AccessibilityProperties.ItemCount"/>),
    /// another selection (<see cref="AccessibilityProperties.ItemSelection"/>), each added to
    /// <paramref name="changes"/> with a stand-in for the node as it is (<see cref="AccessibilityNode.ScrollStandIn"/>),
    /// in the order a diff lists them; and what to put on the node, in <paramref name="served"/>. The node
    /// is not touched. Nothing when nothing changed.
    /// </summary>
    internal static void ServedItemChanges(AccessibilityNode listNode, IAccessibleItemSource source,
        List<PropertyChange> changes, List<(AccessibilityNode Node, int Count, int[] Selected)> served)
    {
        int count = source.ItemCount;
        var told = listNode.Served;
        bool counted = told.Count != count;
        bool moved = !SameSelection(told, source, count);
        if (!counted && !moved) return;
        var standIn = listNode.ScrollStandIn();
        if (counted) changes.Add(new PropertyChange(listNode, AccessibilityProperties.ItemCount, standIn));
        if (moved) changes.Add(new PropertyChange(listNode, AccessibilityProperties.ItemSelection, standIn));
        served.Add((listNode, count, moved ? SelectedItemsOf(source, count) : told.SelectedArray));
    }

    /// <summary>
    /// Emits one <see cref="AccessibilityRole.ListItem"/> node per item of a
    /// virtualized list (a <see cref="AccessibilityRole.MenuItem"/> per item of a menu, a
    /// <see cref="AccessibilityRole.Row"/> of a table, <see cref="ItemRoleOf"/>) — including the off-screen items the list hasn't realized
    /// as elements. Item positions are derived from the fixed item height and the
    /// list's content box, scroll-adjusted like any other node so bounds and
    /// hit-testing stay correct as the list scrolls.
    /// </summary>
    private static void BuildVirtualItems(Element list, IAccessibleItemSource source,
        AccessibilityNode listNode, ItemRow open, FocusManager? focusManager, Place place, Rect clip, int maxEager)
    {
        int count = source.ItemCount;
        if (count == 0) return;

        float itemHeight = source.ItemHeight;
        var content = list.Layout.AbsoluteContentBox;
        // Every item's id packs the list's slot: look it up once, not under a lock per item.
        uint slot = AccessibleOwnerSlots.SlotOf(list.Id);
        var role = ItemRoleOf(listNode.Role);
        var items = new AccessibilityNode[count];
        // A long press on a row finds what the list's does.
        bool longPress = listNode.OffersLongPress;
        bool enabled = list.IsEnabledForAccessibility;
        for (int i = 0; i < count; i++)
        {
            var box = ItemBox(source, i, content, itemHeight);
            items[i] = MakeItemNode(slot, i, role, source.GetItemLabel(i), place.Kept(box), source.ItemIsToggled(i),
                source.ItemIsExpanded(i), source.IsItemSelected(i), enabled && source.ItemIsEnabled(i),
                !RectsIntersect(clip, place.OnScreen(box)));
            if (longPress) items[i].OffersLongPress = true;
        }
        if (open.Element is { } row)
        {
            var pending = t_pending ??= [];
            int start = pending.Count;
            BuildChild(row, pending, focusManager, Placed(row, place), clip, maxEager);
            TakePending(items[open.Item], pending, start);
        }
        listNode.SetChildren(items);
    }

    /// <summary>
    /// Item <paramref name="index"/>'s box in the list's <paramref name="content"/>, unscrolled: where
    /// the list places it on both axes (<see cref="IAccessibleItemSource.ItemRect"/>, a list in
    /// columns), else a row as wide as the content, at its place when the items are uneven (a menu
    /// with separators in it, rows of unequal heights) and stacked at one height otherwise.
    /// </summary>
    private static Rect ItemBox(IAccessibleItemSource source, int index, Rect content, float itemHeight)
    {
        if (source.ItemRect(index) is { } r)
            return new Rect(source is Element { IsRightToLeft: true } ? content.Right - r.X - r.Width : content.X + r.X,
                content.Y + r.Y, r.Width, r.Height);
        var (localTop, height) = source.ItemBounds(index) ?? (index * itemHeight, itemHeight);
        return new Rect(content.X, content.Y + localTop, content.Width, height);
    }

    /// <summary>
    /// The role of the items a list publishes (<see cref="IAccessibleItemSource"/>), from the list's:
    /// a <see cref="AccessibilityRole.Menu"/>'s are <see cref="AccessibilityRole.MenuItem"/>s (a
    /// context menu's, a menu bar's menu's), a <see cref="AccessibilityRole.Table"/>'s
    /// <see cref="AccessibilityRole.Row"/>s, anything else's <see cref="AccessibilityRole.ListItem"/>s
    /// (a list's, a dropdown's popup's). The bridges ask it for the items they serve on demand too.
    /// </summary>
    internal static AccessibilityRole ItemRoleOf(AccessibilityRole listRole) => listRole switch
    {
        AccessibilityRole.Menu => AccessibilityRole.MenuItem,
        AccessibilityRole.Table => AccessibilityRole.Row,
        _ => AccessibilityRole.ListItem,
    };

    /// <summary>The table whose row <paramref name="cell"/>, a cell a <see cref="Builders.TableView{T}"/> made, is
    /// in; null for one that stands anywhere else, or in a list of composite rows.</summary>
    private static Element? TableOf(Element cell) =>
        ItemRowListOf(cell) is { AccessibleColumns: not null } list && ResolveRole(list) == AccessibilityRole.Table ? list : null;

    /// <summary>
    /// What <paramref name="cell"/>, a cell with a node (its row holds the focus), says: its column's text of
    /// the row's item, as the cells of the other rows do, so a cell drawn as a bar is not silent for the
    /// focus being in its row. Null for a column that gives none, and for what is no such cell: the name is
    /// then what the cell holds.
    /// </summary>
    private static string? CellText(Element cell)
    {
        if (TableOf(cell) is not IAccessibleItemSource source) return null;
        var row = cell;
        while (!ReferenceEquals(row.Parent, source)) row = row.Parent!;
        int item = source.ItemOfRow(row);
        return item >= 0 && source.GetCellText(item, cell.Semantics!.Column - 1) is { Length: > 0 } text ? text : null;
    }

    /// <summary>The node of item <paramref name="index"/> of the list holding <paramref name="slot"/>.</summary>
    private static AccessibilityNode MakeItemNode(uint slot, int index, AccessibilityRole role, string? label, Rect unscrolled,
        bool? toggled, bool? expanded, bool selected, bool enabled, bool offscreen) =>
        new(VirtualItemId.ForSlot(slot, index),
            role,
            label,
            description: null,
            unscrolled,
            isFocusable: false,
            isFocused: false,
            // A menu's disabled entry (IAccessibleItemSource.ItemIsEnabled): every item was published
            // as enabled until plan 17 round 8, step 2, and a reader offered it as one to run.
            isEnabled: enabled,
            isToggled: toggled,
            value: null,
            expanded: expanded,
            // In the node, so the differ sees a move of the selection: without it a move that
            // scrolled nothing changed no node, and no reader heard which item was selected.
            isSelected: selected)
        {
            IsOffscreen = offscreen,
        };

    /// <summary>
    /// What a move of a list's selection changes in an applied tree's node of the list, without
    /// building the tree again: an <see cref="AccessibilityProperties.IsSelected"/> change for each
    /// item node whose state is not the list's now, in item order, as the differ would report
    /// them, added to <paramref name="changes"/>. The nodes are not touched. False, adding nothing,
    /// when the node's items cannot be patched and the tree has to be built again: the list does
    /// not publish item nodes (its rows are composite), or its items are not the node's (their
    /// number changed, or crossed <paramref name="maxEager"/> with no row open). A list whose items are
    /// served on demand has no item nodes: the selection, and the items' number, are its node's own
    /// (<see cref="ServedItemChanges"/>), what to put on it added to <paramref name="served"/>.
    /// </summary>
    /// <remarks>Only the selected state, and the item the keyboard is on (<see cref="AccessibilityNode.CurrentItem"/>):
    /// when it moved, the node and the index now go to <paramref name="currents"/>, to write in place
    /// (no diff reports it). An item whose label changed with the move is told by the
    /// next rebuild, when the list's layout refresh comes due, as a change of items always was.
    /// <c>maxEager</c> is the number of items the tree was built to serve a list's items on demand past
    /// (<see cref="MaxEagerVirtualItemsOf"/>).</remarks>
    internal static bool ItemSelectionChanges(AccessibilityNode listNode, IAccessibleItemSource source,
        List<PropertyChange> changes, List<(AccessibilityNode Node, int Count, int[] Selected)> served,
        List<(AccessibilityNode Node, int Current)> currents, int maxEager = MaxEagerVirtualItems)
    {
        if (!source.PublishesItemNodes) return false;
        int count = source.ItemCount;
        if (listNode.IsVirtualItemContainer)
        {
            if (count <= maxEager) return false;
            ServedItemChanges(listNode, source, changes, served);
            AddCurrentMove(listNode, source, count, currents);
            return true;
        }
        var items = listNode.Children;
        if (items.Count != count) return false;
        int start = changes.Count;
        for (int i = 0; i < count; i++)
        {
            var item = items[i];
            if (item.IsSelected is not { } selected)
            {
                // Not an item node: the list's children are something else since the tree was built.
                changes.RemoveRange(start, changes.Count - start);
                return false;
            }
            if (selected != source.IsItemSelected(i))
                changes.Add(new PropertyChange(item, AccessibilityProperties.IsSelected));
        }
        AddCurrentMove(listNode, source, count, currents);
        return true;
    }

    /// <summary>
    /// What a keystroke, or a move of the caret or the selection, changes in an applied tree's node of
    /// text that is made on request (<see cref="IVersionedAccessibleTextSource"/>: the rich text
    /// editor's, a text area's), without building the tree again: the version the source has now, in
    /// <paramref name="next"/> (null when it is the node's own), and the
    /// <see cref="AccessibilityProperties.Text"/>, <see cref="AccessibilityProperties.TextSelection"/> and
    /// <see cref="AccessibilityProperties.TextAttributes"/> changes the differ would report, added to <paramref name="changes"/> in its order with a
    /// stand-in for the node as it was (<see cref="AccessibilityNode.TextStandIn"/>). A version that
    /// differs in what is not the text (its layout, its scroll, read-only) is put in place with
    /// nothing to tell. The node is not touched. False, adding nothing, when the tree has to be built
    /// again: the node carries no version of this source's kind.
    /// </summary>
    internal static bool TextChanges(AccessibilityNode node, IVersionedAccessibleTextSource source,
        List<PropertyChange> changes, out AccessibleTextVersion? next)
    {
        next = null;
        if (node.TextVersion is not { } previous) return false;
        var current = source.CurrentVersion;
        if (ReferenceEquals(current, previous)) return true;
        if (current.GetType() != previous.GetType()) return false;
        next = current;
        bool sameText = current.SameText(previous), sameSelection = current.SameSelection(previous);
        bool sameAttributes = current.SameAttributes(previous, sameText);
        if (sameText && sameSelection && sameAttributes) return true;
        var standIn = node.TextStandIn(previous);
        // A one-line field's value is told too, before its text, in the differ's order.
        if (!sameText && current.TellsValue) changes.Add(new PropertyChange(node, AccessibilityProperties.Value, standIn));
        if (!sameText) changes.Add(new PropertyChange(node, AccessibilityProperties.Text, standIn));
        if (!sameSelection) changes.Add(new PropertyChange(node, AccessibilityProperties.TextSelection, standIn));
        if (!sameAttributes) changes.Add(new PropertyChange(node, AccessibilityProperties.TextAttributes, standIn));
        return true;
    }

    /// <summary>
    /// What a change of a leaf's own properties changes in an applied tree's node of it, without
    /// building the tree again: the node made again from the element now, in
    /// <paramref name="remade"/> (null when nothing a reader is told changed), and the changes the
    /// differ reports between the two, added to <paramref name="changes"/> in its order, each on the
    /// remade node (a range's with the applied node as the previous one). The applied node is not
    /// touched. A leaf is an element with no children whose node has none: its node's properties are
    /// its own, and no other node takes anything from them but an ancestor named from its content (a
    /// button's, a tab's name is the text inside), so a change of a name, a description or an
    /// expanded state under one is not patched. The remade node keeps the applied node's box and
    /// offscreen state: whatever moved marked layout, and the coalesced layout refresh tells it, as it
    /// tells every move.
    /// <para>A leaf that offers text (a text input, a text area, the rich text editor, a canvas or a
    /// terminal with a text source) is made again with its text as a build takes it: the version its
    /// source has now, or the text it makes, compared as a diff compares them, so a change of its text,
    /// its caret or its selection since the applied tree is told with the rest, in the diff's order.
    /// When nothing is told but its text's version is newer (what is not its text moved: a layout, a
    /// scroll, read-only), that version is in <paramref name="textVersion"/>, to go on the applied
    /// node in place, as a caret move's patch puts it (<see cref="TextChanges"/>). A placeholder that
    /// names a text input built and diffed the whole tree for its one node.</para>
    /// <para>False, adding nothing, when the tree has to be built again: the element is not a leaf,
    /// offers content, items or a scroll of its own, is not a node any more (no longer semantic), is
    /// the tree's root, has another text source than its node or a version of its text of another
    /// kind, changed anything but its name, description, value, range, toggle, expanded state, text,
    /// label, error or whether it is required, or has an ancestor named from its content and changed its
    /// name, description or expanded state.</para>
    /// </summary>
    internal static bool RemakeLeaf(Element element, AccessibilityNode applied, FocusManager? focusManager,
        List<PropertyChange> changes, out AccessibilityNode? remade, out AccessibleTextVersion? textVersion)
    {
        remade = null;
        textVersion = null;
        if (applied.Parent is null || applied.Children.Count != 0 || element.Children.Count != 0
            || applied.ScrollExtent is not null || applied.ItemSource is not null
            || applied.IsVirtualItemContainer || !applied.NativeContent.IsEmpty
            || element is ScrollViewElement or IAccessibleItemSource || element.ContentSource is not null
            || !element.NativeAccessibleContent.IsEmpty
            || !IsSemantic(element))
            return false;
        var node = CreateNode(element, focusManager, applied.UnscrolledRect, default);
        node.IsOffscreen = applied.IsOffscreen;
        // Not compared by the differ, so not told; a bridge keeps it from the node it was made from.
        if (node.IsFocusable != applied.IsFocusable) return false;
        // Nor are a text source (a field's mask going on or off) or a version of another kind, which a
        // diff would compare by the text made.
        if (!ReferenceEquals(node.TextSource, applied.TextSource)
            || node.TextVersion?.GetType() != applied.TextVersion?.GetType())
            return false;
        int start = changes.Count;
        AccessibilityTreeDiffer.CompareNodes(changes, applied, node);
        bool named = false;
        for (int i = start; i < changes.Count; i++)
        {
            switch (changes[i].PropertyName)
            {
                case AccessibilityProperties.Name or AccessibilityProperties.Description or AccessibilityProperties.IsExpanded:
                    named = true;
                    break;
                case AccessibilityProperties.Value or AccessibilityProperties.RangeValue or AccessibilityProperties.IsToggled
                    or AccessibilityProperties.Text or AccessibilityProperties.TextSelection or AccessibilityProperties.TextAttributes
                    or AccessibilityProperties.IsRequired or AccessibilityProperties.IsReadOnly
                    or AccessibilityProperties.Error or AccessibilityProperties.Label:
                    break;
                default:
                    changes.RemoveRange(start, changes.Count - start);
                    return false;
            }
        }
        if (named && NamedFromContentAbove(element))
        {
            changes.RemoveRange(start, changes.Count - start);
            return false;
        }
        if (changes.Count > start) remade = node;
        else if (!ReferenceEquals(node.TextVersion, applied.TextVersion)) textVersion = node.TextVersion;
        return true;
    }

    /// <summary>Whether an ancestor of <paramref name="element"/> takes its name from the text inside it
    /// (<see cref="GetContentText"/>): a button or a tab with no name of its own, or a row of a list
    /// whose rows are read as they are with none, which has a node.</summary>
    private static bool NamedFromContentAbove(Element element)
    {
        for (var ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (GivenName(ancestor) is null && (IsNameFromContentRole(ResolveRole(ancestor))
                    || IsCompositeRow(ancestor) && IsSemantic(ancestor)))
                return true;
        return false;
    }


    /// <summary>
    /// Determines whether an element is semantically meaningful in the accessibility tree.
    /// Elements with explicit roles, accessible names, or inferred roles are semantic.
    /// Plain BoxElements acting as layout containers are not.
    /// </summary>
    internal static bool IsSemantic(Element element)
    {
        if (element.Role != AccessibilityRole.None)
            return true;
        if (GivenName(element) is not null)
            return true;
        if (element.AccessibleDescription is not null || element.AccessibleError is not null || element.TooltipText is { Length: > 0 })
            return true;

        return InferRole(element) != AccessibilityRole.None;
    }

    /// <summary>
    /// Resolves the final accessibility role for an element.
    /// Explicit Role takes priority over inference.
    /// </summary>
    public static AccessibilityRole ResolveRole(Element element)
    {
        if (element.Role != AccessibilityRole.None)
            return element.Role;

        return InferRole(element);
    }

    /// <summary>
    /// Infers a role from the element's type and behavior.
    /// </summary>
    internal static AccessibilityRole InferRole(Element element) => element switch
    {
        // Given a level, whatever it is made of (Element.HeadingLevel).
        { HeadingLevel: > 0 } => AccessibilityRole.Heading,
        { Semantics.Column: > 0 } when TableOf(element) is not null => AccessibilityRole.Cell,
        TextInputElement => AccessibilityRole.TextInput,
        TextAreaElement => AccessibilityRole.TextInput,
        SliderElement => AccessibilityRole.Slider,
        ScrollbarElement => AccessibilityRole.ScrollBar,
        CheckboxElement => AccessibilityRole.Checkbox,
        ToggleSwitchElement => AccessibilityRole.Switch,
        ProgressBarElement => AccessibilityRole.ProgressBar,
        RadioButtonElement => AccessibilityRole.RadioButton,
        TextElement => AccessibilityRole.Label,
        ImageElement => AccessibilityRole.Image,
        // Checked before ScrollViewElement: a virtualized list derives from it but
        // is semantically a list of items, or a table of rows when it has columns. Not one whose rows
        // are read as they are (composite rows): it publishes no rows for cells to be in.
        IAccessibleItemSource { PublishesItemNodes: true } when element.AccessibleColumns is not null => AccessibilityRole.Table,
        IAccessibleItemSource => AccessibilityRole.List,
        // A plain box until the window is too small for the popup it is in.
        PopupScrollElement popup => popup.Scrolls ? AccessibilityRole.ScrollView : AccessibilityRole.None,
        ScrollViewElement => AccessibilityRole.ScrollView,
        CanvasElement => AccessibilityRole.Group,
        // A button is a button whether or not anything has subscribed to its click yet.
        ButtonElement => AccessibilityRole.Button,
        BoxElement box when box.HasEventHandler<ClickEvent>() && !HoldsPopup(box) => AccessibilityRole.Button,
        _ => AccessibilityRole.None
    };

    /// <summary>
    /// Whether <paramref name="element"/>'s click handlers decide what it is to a reader: a box with no
    /// role of its own and of no kind <see cref="InferRole"/> names otherwise, a button while it has one
    /// (unless it holds a popup) and nothing without. Asked when its handlers came or went
    /// (<see cref="AccessibilityProperties.ClickHandlers"/>): a button's, a scroll view's or a list's
    /// role stays.
    /// </summary>
    internal static bool ClickDecidesRole(Element element) =>
        element.Role == AccessibilityRole.None && element is BoxElement and not ButtonElement
        && InferRole(element) is AccessibilityRole.Button or AccessibilityRole.None;

    /// <summary>
    /// Whether a child of <paramref name="box"/> has the role <see cref="AccessibilityRole.Dialog"/>
    /// or <see cref="AccessibilityRole.Menu"/>: the box is its backdrop, and its click closes it
    /// (<c>Dialog.Show</c>'s scrim, a modal or a menu an app keeps in its own tree). It is no button: a
    /// reader heard the dialog inside one named after all of the dialog's text, told again with every
    /// change of that text, and a change of a name inside it could not be patched
    /// (<see cref="NamedFromContentAbove"/>), so each one built the whole tree. A reader closes a
    /// dialog or a menu with Escape, or with a control of its own.
    /// </summary>
    private static bool HoldsPopup(Element box)
    {
        var children = box.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
            if (children[i].Role is AccessibilityRole.Dialog or AccessibilityRole.Menu) return true;
        return false;
    }

    /// <summary>
    /// The name the app gives <paramref name="element"/>: its <see cref="Element.AccessibleName"/>, or else
    /// the words of its label (<see cref="TextElement.LabelFor{T}"/>). Null when it gives none, and the name
    /// is what the element holds (<see cref="ResolveName"/>). As in HTML, where <c>aria-label</c> comes
    /// before <c>&lt;label&gt;</c>, and that before a placeholder and a title.
    /// </summary>
    internal static string? GivenName(Element element) =>
        element.AccessibleName ?? (element.LabelElement is { } label && (label.AccessibleName ?? label.Content) is { Length: > 0 } words ? words : null);

    /// <summary>The element's semantics as its node has them: its own object, or a copy: for a label and for a
    /// field that has one, saying which node the other is, and for an element inside one with a language,
    /// saying which.</summary>
    private static AccessibleSemantics? ResolveSemantics(Element element)
    {
        var own = element.Semantics;
        var related = RelatedId(element);
        var language = element.LanguageInForce;
        if (related == default && own?.LabelFor is null)
        {
            if (own?.Language == language) return own;
            if (own is null) return SaysOnly(language!);
        }
        return (own ?? new()) with
        {
            LabelFor = null, Related = related, IsLabel = own?.LabelFor is not null, Language = language,
        };
    }

    /// <summary>Semantics that say a language and nothing else. The nodes under one element all have the
    /// same, so the last one made is kept: a page in a language of its own costs a build one object.</summary>
    private static AccessibleSemantics SaysOnly(string language) =>
        s_saysOnly is { } last && last.Language == language ? last : s_saysOnly = new() { Language = language };
    private static AccessibleSemantics? s_saysOnly;

    /// <summary>The field <paramref name="element"/> labels, or its own label
    /// (<see cref="AccessibleSemantics.Related"/>).</summary>
    private static ElementId RelatedId(Element element) =>
        element.Semantics?.LabelFor is { } field
            ? field.Target is Element { IsMounted: true } target && ReferenceEquals(field.Label, element) ? target.Id : default
            : element.LabelElement?.Id ?? default;

    /// <summary>
    /// Resolves the accessible name. The one the app gives wins (<see cref="GivenName"/>).
    /// Falls back to text content for TextElements, or element Name for others.
    /// </summary>
    internal static string? ResolveName(Element element)
    {
        if (GivenName(element) is { } given)
            return given;

        if (element is TextElement text && !string.IsNullOrEmpty(text.Content))
            return text.Content;

        if (element.Semantics is { Column: > 0 } && CellText(element) is { } said)
            return said;

        // A dropdown or a picker the app did not name reads as its choice, a spinner as what it is.
        if (element.DefaultAccessibleName is { } own)
            return own;

        // Labels on checkboxes/radios serve as the accessible name when no
        // explicit AccessibleName is set.
        if (element is CheckboxElement checkbox && !string.IsNullOrEmpty(checkbox.DisplayLabel))
            return checkbox.DisplayLabel;
        if (element is RadioButtonElement radio && !string.IsNullOrEmpty(radio.Label))
            return radio.Label;
        if (element is ToggleSwitchElement toggle && !string.IsNullOrEmpty(toggle.Label))
            return toggle.Label;

        // Name from content: a button with no explicit name takes the
        // concatenated text of its descendants (e.g. a Box wrapping Text "Save"). So does a row of a
        // list whose rows are read as they are (NamedByContent).
        if (NamedByContent(element) && GetContentText(element) is { } content)
            return content;

        if (!string.IsNullOrEmpty(element.Name)) return element.Name;
        return PlaceholderName(element) ?? TooltipName(element) ?? element.Name;
    }

    /// <summary>An element's tooltip as its name, for one that has no other: an icon a pointer is told
    /// about and a reader was not.</summary>
    private static string? TooltipName(Element element) =>
        element.TooltipText is { Length: > 0 } tip ? tip : null;

    /// <summary>
    /// What is said after the name: the description the app gave, or else the element's tooltip, which
    /// a reader's user has no other way to. Not one that only repeats <paramref name="name"/>, the
    /// element's resolved name, which would be read twice.
    /// </summary>
    internal static string? ResolveDescription(Element element, string? name) =>
        element is TextAreaElement area ? area.DescriptionWithKeys(GivenDescription(element, name)) : GivenDescription(element, name);

    private static string? GivenDescription(Element element, string? name)
    {
        if (element.AccessibleDescription is { } description) return description;
        return TooltipName(element) is { } tip && !string.Equals(tip, name, StringComparison.OrdinalIgnoreCase) ? tip : null;
    }

    /// <summary>
    /// Whether <paramref name="element"/>, with no name of its own, is named by the texts inside it: a
    /// button or a tab (<see cref="IsNameFromContentRole"/>), or a row of a list whose rows a reader reads
    /// as they are (<see cref="IsCompositeRow"/>). Such a row is where a reader's focus goes as the list's
    /// cursor moves (<see cref="AccessibilityNode.CurrentRow"/>), and a tree item that holds a file's name
    /// had none to say. Its texts stay its children, as a tree item's do on the web.
    /// </summary>
    private static bool NamedByContent(Element element) =>
        IsNameFromContentRole(ResolveRole(element)) || IsCompositeRow(element);

    /// <summary>Whether <paramref name="element"/> is a row of a list whose rows a reader reads as they are
    /// (<see cref="IAccessibleItemSource.PublishesItemNodes"/> false: <c>RowsAreComposite</c>): a child of
    /// the list, not its header.</summary>
    internal static bool IsCompositeRow(Element element) =>
        element.Parent is IAccessibleItemSource { PublishesItemNodes: false } && element is not ListHeaderHost;

    /// <summary>
    /// A text field's placeholder ("Search", "A number"), which names it when nothing else does, as a
    /// browser names an input by its placeholder: a field the app gave no label was read as "edit" and
    /// nothing more ("Edit box" on TalkBack). Last, after the element's own <see cref="Element.Name"/>.
    /// The name stays once text is typed, as a browser's does: it says what the field is for. Null for
    /// anything but a text input, a text area or the rich text editor, and for an empty placeholder.
    /// </summary>
    private static string? PlaceholderName(Element element) => element switch
    {
        TextInputElement { Placeholder.Length: > 0 } input => input.Placeholder,
        TextAreaElement { Placeholder.Length: > 0 } area => area.Placeholder,
        RichTextEditorElement { Placeholder.Length: > 0 } editor => editor.Placeholder,
        _ => null,
    };

    /// <summary>
    /// Whether <see cref="ResolveName"/> would name <paramref name="element"/> <paramref name="name"/>,
    /// by the same rules, building nothing: a name from content is matched text by text. The in-place
    /// walk asks it of every node on every refresh, and joining the texts of a button named by two or
    /// more of them made a string per button and walk on an unchanged tree (plan 17 round 8, step 2).
    /// </summary>
    internal static bool NameIs(Element element, string? name)
    {
        if (GivenName(element) is { } given) return given == name;
        if (element is TextElement text && !string.IsNullOrEmpty(text.Content)) return text.Content == name;
        if (element.Semantics is { Column: > 0 } && CellText(element) is { } said) return said == name;
        if (element.DefaultAccessibleName is { } own) return own == name;
        if (element is CheckboxElement checkbox && !string.IsNullOrEmpty(checkbox.DisplayLabel)) return checkbox.DisplayLabel == name;
        if (element is RadioButtonElement radio && !string.IsNullOrEmpty(radio.Label)) return radio.Label == name;
        if (element is ToggleSwitchElement toggle && !string.IsNullOrEmpty(toggle.Label)) return toggle.Label == name;
        if (NamedByContent(element))
        {
            int at = 0;
            bool any = false;
            if (!ContentTextMatches(element, name, ref at, ref any)) return false;
            // A text matched, so there is a name, and all of it must be the texts.
            if (any) return at == name!.Length;
        }
        if (!string.IsNullOrEmpty(element.Name)) return element.Name == name;
        return (PlaceholderName(element) ?? TooltipName(element) ?? element.Name) == name;
    }

    /// <summary>Matches the texts <see cref="AppendContentText"/> joins, one space between two, against
    /// <paramref name="name"/> from <paramref name="at"/>; false at the first that differs.</summary>
    private static bool ContentTextMatches(Element element, string? name, ref int at, ref bool any)
    {
        var children = element.Children;   // by index, as AppendContentText
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.AccessibilityHidden) continue;
            if (child is TextElement text && !string.IsNullOrEmpty(text.Content))
            {
                if (name is null) return false;
                var rest = name.AsSpan(at);
                if (any)
                {
                    if (rest.Length == 0 || rest[0] != ' ') return false;
                    rest = rest[1..];
                    at++;
                }
                if (!rest.StartsWith(text.Content.AsSpan(), StringComparison.Ordinal)) return false;
                at += text.Content.Length;
                any = true;
            }
            if (!ContentTextMatches(child, name, ref at, ref any)) return false;
        }
        return true;
    }

    /// <summary>
    /// Roles whose accessible name is derived from descendant text when no
    /// explicit <see cref="Element.AccessibleName"/> is set (as in the UIA/HTML
    /// "name from content" rule). Currently buttons, tabs, headings (a row of an icon and a text) and
    /// cells, which ARIA names from content too.
    /// </summary>
    private static bool IsNameFromContentRole(AccessibilityRole role)
        => role is AccessibilityRole.Button or AccessibilityRole.Tab or AccessibilityRole.Heading or AccessibilityRole.Cell;

    /// <summary>
    /// Concatenates the text of an element's descendant <see cref="TextElement"/>s
    /// in document order, or <c>null</c> if there is none.
    /// </summary>
    internal static string? GetContentText(Element element)
    {
        // Mostly one text names the control: then its string is the name, and the tree, rebuilt
        // on every change a reader can see, builds no string per button to say so.
        string? first = null;
        StringBuilder? joined = null;
        AppendContentText(element, ref first, ref joined);
        return joined?.ToString() ?? first;
    }

    private static void AppendContentText(Element element, ref string? first, ref StringBuilder? joined)
    {
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.AccessibilityHidden) continue;   // names nothing (Element.AccessibilityHidden)
            if (child is TextElement text && !string.IsNullOrEmpty(text.Content))
            {
                if (first is null) first = text.Content;
                else (joined ??= new StringBuilder(first)).Append(' ').Append(text.Content);
            }
            AppendContentText(child, ref first, ref joined);
        }
    }

    /// <summary>
    /// True when a node's descendant text is fully captured by its own accessible
    /// name, so the text children can be dropped from the tree. Requires a
    /// name-from-content role, no explicit name (else the name may differ from the
    /// text), and only plain-text semantic descendants (no nested controls/images
    /// to preserve).
    /// </summary>
    private static bool ConsumesTextContent(Element element)
    {
        if (GivenName(element) is not null)
            return false;
        if (!IsNameFromContentRole(ResolveRole(element)))
            return false;
        return HasOnlyTextDescendants(element);
    }

    private static bool HasOnlyTextDescendants(Element element)
    {
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            if (child.AccessibilityHidden) continue;
            // A label with links has a node for each, which a control's name cannot stand for.
            if (IsSemantic(child) && (ResolveRole(child) != AccessibilityRole.Label || child.ContentSource is not null))
                return false;
            if (!HasOnlyTextDescendants(child))
                return false;
        }
        return true;
    }

    internal static bool? ResolveIsToggled(Element element) => element switch
    {
        CheckboxElement cb => cb.IsChecked,
        ToggleSwitchElement ts => ts.IsOn,
        _ => element.AccessibleToggled,
    };

    /// <summary>Selected, for one of a set: a radio button is when it is checked; a menu's entry
    /// while the pointer is on it, as a context menu's item is, unless it says otherwise; anything
    /// else says so with <see cref="Element.AccessibleSelected"/>.</summary>
    internal static bool? ResolveIsSelected(Element element) => element switch
    {
        RadioButtonElement rb => rb.IsChecked,
        { AccessibleSelected: null, IsMenuEntry: true } => element.IsHovered,
        _ => element.AccessibleSelected,
    };

    internal static string? ResolveValue(Element element) => element switch
    {
        TextInputElement ti => ti.ShownText,
        TextAreaElement ta => ta.Text,
        NumericUpDownElement n => n.DisplayText,
        // The pickers carry a value a reader needs and a name that describes the control,
        // so they cannot fold the two together the way a button does. Their value stays when the
        // app gave no name and the name is the value too (Element.DefaultAccessibleName): a reader tells an edit
        // of a focused field by its value, and without one a time field stepped by its arrows
        // would tell only a change of its name.
        DatePickerElement dp => dp.Value is { } d ? dp.DisplayText : "",
        TimePickerElement tp => tp.Value is null ? "" : tp.DisplayText,
        CalendarElement cal => cal.AccessibleValueText,
        // A dropdown the app named says what it is for in its name and carries its choice here.
        // One it did not name reads as its choice already, and a value as well would say it twice.
        DropdownElement dd when GivenName(dd) is not null => dd.AccessibleValue ?? dd.SelectedItem ?? "",
        _ => element.AccessibleValue
    };
}
