using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Events;

/// <summary>A D-pad press: which way the focus moves (docs/design/DPAD-FOCUS.md).</summary>
internal enum FocusDirection : byte { Up, Down, Left, Right }

/// <summary>
/// A place Tab goes on from that is no stop itself: where a press was that focused nothing, or where what had
/// the focus was before it left the tree. HTML calls it the sequential focus navigation starting point.
/// </summary>
/// <param name="At">The element the place is in, or after.</param>
/// <param name="After">Past everything in <paramref name="At"/>, rather than before what is in it.</param>
/// <param name="Link">In a text whose links are its only stops, the first link after the place, or the number
/// of links; -1 in anything else.</param>
internal readonly record struct TabPlace(Element At, bool After = false, int Link = -1);

/// <summary>
/// Collects focusable elements and provides next/previous navigation for Tab/Shift+Tab.
/// Follows HTML <c>tabindex</c> semantics: positive values are sequenced first in ascending
/// order, then zero values in document order. Negative values are skipped (still focusable
/// programmatically via <see cref="Element.Focus"/>).
/// </summary>
internal static class FocusTraversal
{
    /// <param name="wrap">
    /// Whether reaching the end returns to the first element. True is what a window
    /// wants — Tab cycles forever, because there is nowhere else for focus to go. False
    /// is what an <em>embedded</em> tree wants: returning null at the end is how the
    /// host learns that Tab should leave the HultUI region and carry on into whatever
    /// is next in its own tab order.
    /// </param>
    /// <param name="controlsOnly">
    /// Passes a scroll view that is a stop for its keys only (<see cref="ScrollViewElement.IsScrollStop"/>):
    /// a popup opens on its first control and not on the text above it, and arrow keys that walk the controls
    /// would end in the view, which spends them.
    /// </param>
    public static Element? FindNext(Element root, Element? current, bool wrap = true, bool controlsOnly = false) =>
        Find(root, current, null, forward: true, wrap, controlsOnly);

    /// <inheritdoc cref="FindNext"/>
    public static Element? FindPrevious(Element root, Element? current, bool wrap = true, bool controlsOnly = false) =>
        Find(root, current, null, forward: false, wrap, controlsOnly);

    /// <summary>The stop after <paramref name="from"/>, or the one before it: in document order, whatever
    /// their <see cref="Element.TabIndex"/>, as in a browser. The ends are as <see cref="FindNext"/>'s.</summary>
    public static Element? FindFrom(Element root, TabPlace from, bool forward, bool wrap = true) =>
        Find(root, null, from, forward, wrap, controlsOnly: false);

    private static Element? Find(Element root, Element? current, TabPlace? from, bool forward, bool wrap, bool controlsOnly)
    {
        var scratch = RentList();
        try
        {
            var walk = new Walk
            {
                Stops = scratch,
                // What has the focus and is no stop, its TabIndex being negative, is a place too: a click on
                // such a text sent the next Tab to the window's first control.
                Place = from?.At ?? current,
                After = from is { After: true },
                Keeps = current is { IsEffectivelyEnabled: false } and not ScrollViewElement,
                ControlsOnly = controlsOnly,
            };
            var focusable = CollectFocusable(root, ref walk);
            if (focusable.Count == 0) return null;

            var stops = focusable;
            int next = current is null ? -1 : focusable.IndexOf(current);
            if (next >= 0) next += forward ? 1 : -1;
            else if (walk.At >= 0)
            {
                stops = scratch;
                next = forward ? walk.At : walk.At - 1;
            }
            else return forward ? focusable[0] : focusable[^1];

            if ((uint)next < (uint)stops.Count) return CanStop(stops[next]) ? stops[next] : null;
            if (!wrap) return null;
            var end = forward ? focusable[0] : focusable[^1];
            return CanStop(end) ? end : null;
        }
        finally { ReturnList(scratch); }
    }

    /// <summary>
    /// The place a press at <paramref name="at"/>, where its pointer events arrive, leaves for Tab to go on
    /// from, <paramref name="pressed"/> being what it hit. On a box's own ground, between two controls or
    /// beside them, that is past the last thing in the box above the press or before it on its line: at the
    /// box itself, as Chrome has it, Tab would go to the box's first control from anywhere in it. In a text
    /// whose links are its only stops, it is before the first link after the press.
    /// </summary>
    public static TabPlace PlaceOf(Element pressed, Point at)
    {
        if (LinkNodes.Of(pressed) is { OnlyStops: true, KeyboardStops: true } links && pressed is { IsFocusable: true, TabIndex: >= 0 })
            return new TabPlace(pressed, Link: links.FirstAfter(at));

        var children = pressed.Children;
        if (children.Count == 0) return new TabPlace(pressed);
        at = pressed.PointerToLayout(at);
        if (pressed is ScrollViewElement view) at = new Point(at.X + view.ScrollOffsetX, at.Y + view.ScrollOffsetY);
        for (int i = children.Count - 1; i >= 0; i--)
        {
            // Out of the flow (a card's close button, a list's header), its place says nothing of the order.
            if (children[i].PositionRead.Type == Layout.PositionType.Absolute) continue;
            var box = children[i].Layout.AbsoluteBorderBox;
            if (box.Width <= 0 || box.Height <= 0) continue;
            if (box.Bottom <= at.Y || (box.Y <= at.Y && box.Right <= at.X)) return new TabPlace(children[i], After: true);
        }
        return new TabPlace(pressed);
    }

    /// <summary>Whether Tab stops at something inside <paramref name="element"/>, itself aside.</summary>
    public static bool HoldsStop(Element element)
    {
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (children[i] is { IsFocusable: true, TabIndex: >= 0 } || HoldsStop(children[i])) return true;
        return false;
    }

    /// <summary>
    /// The focusable element a D-pad press in <paramref name="direction"/> goes to from
    /// <paramref name="current"/>: Android's <c>FocusFinder</c> rule over where each is in the window
    /// (<see cref="Element.WindowBorderBox"/>, scroll applied). Null when nothing lies that way.
    /// Candidates are Tab's (focusable, <see cref="Element.TabIndex"/> 0 or more), with a box, and
    /// neither inside <paramref name="current"/> nor around it. docs/design/DPAD-FOCUS.md §2.
    ///
    /// <para>The nearest scroll view around <paramref name="current"/> is searched first, then each one
    /// out from it, then the whole <paramref name="root"/>, as the web's spatial navigation searches
    /// its containers. A press leaves a scrolled page only when nothing in it lies that way. By the
    /// distance alone, Up from a setting near the foot of a TV's settings page went to the side rail's
    /// lower doors, just above it at the window's edge, past the page's own buttons further up.</para>
    /// </summary>
    public static Element? FindInDirection(Element root, Element current, FocusDirection direction)
    {
        for (var container = ScrollViewAround(current, root); ; container = ScrollViewAround(container, root))
        {
            if (FindInDirectionWithin(container ?? root, current, current.WindowBorderBox, direction) is { } found) return found;
            if (container is null) return null;
        }
    }

    /// <summary>The same for a press that comes from outside the window, from a control of a host's at
    /// <paramref name="from"/>: what is scrolled out of view is not there.</summary>
    public static Element? FindInDirection(Element root, Rect from, FocusDirection direction) =>
        FindInDirectionWithin(root, null, from, direction);

    /// <summary>The nearest scroll view around <paramref name="element"/> inside <paramref name="root"/>,
    /// or null when there is none short of it.</summary>
    private static ScrollViewElement? ScrollViewAround(Element element, Element root)
    {
        for (var e = element.Parent; e is not null && !ReferenceEquals(e, root); e = e.Parent)
            if (e is ScrollViewElement view) return view;
        return null;
    }

    private static Element? FindInDirectionWithin(Element root, Element? current, Rect from, FocusDirection direction)
    {
        var scratch = RentList();
        try
        {
            CollectReachable(root, scratch);
            Element? best = null;
            Rect bestBox = default;
            for (int i = 0; i < scratch.Count; i++)
            {
                var candidate = scratch[i];
                if (current is not null
                    && (ReferenceEquals(candidate, current) || Encloses(candidate, current) || Encloses(current, candidate)))
                    continue;
                var box = candidate.WindowBorderBox;
                if (box.Width <= 0 || box.Height <= 0 || !IsToward(direction, from, box)) continue;
                if (HiddenFrom(candidate, box, current)) continue;
                if (best is null || IsBetter(direction, from, box, bestBox))
                {
                    best = candidate;
                    bestBox = box;
                }
            }
            return best;
        }
        finally { ReturnList(scratch); }
    }

    /// <summary>
    /// The focusable element nearest <paramref name="where"/> (centre to centre), for the focus to go
    /// to when the element that had it at that place left the tree. Null when nothing is focusable.
    /// </summary>
    public static Element? FindNearest(Element root, Rect where)
    {
        var scratch = RentList();
        try
        {
            CollectReachable(root, scratch);
            Element? best = null;
            float bestDistance = float.MaxValue;
            float cx = where.X + where.Width / 2f, cy = where.Y + where.Height / 2f;
            for (int i = 0; i < scratch.Count; i++)
            {
                var box = scratch[i].WindowBorderBox;
                if (box.Width <= 0 || box.Height <= 0) continue;
                float dx = box.X + box.Width / 2f - cx, dy = box.Y + box.Height / 2f - cy;
                float distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    best = scratch[i];
                    bestDistance = distance;
                }
            }
            return best;
        }
        finally { ReturnList(scratch); }
    }

    /// <summary>
    /// Whether <paramref name="candidate"/> lies outside the viewport of a scroll view the focus is not
    /// in. Moving inside a list walks on into its hidden part, which then scrolls in; from outside it,
    /// the hidden part is not there: on a Shield, Down from the rail's last door went to a card below the
    /// bottom of Home's scrolled page.
    /// </summary>
    private static bool HiddenFrom(Element candidate, Rect box, Element? current)
    {
        for (var e = candidate.Parent; e is not null; e = e.Parent)
        {
            if (e is not ScrollViewElement view || (current is not null && Encloses(view, current))) continue;
            var shown = view.WindowContentBox;
            if (box.Right <= shown.X || box.X >= shown.Right || box.Bottom <= shown.Y || box.Y >= shown.Bottom)
                return true;
        }
        return false;
    }

    /// <summary>The scope's first stop the D-pad can reach (<see cref="CollectReachable"/>), for the
    /// window's own choice of focus; null when there is none.</summary>
    public static Element? FindFirstReachable(Element root)
    {
        var scratch = RentList();
        try
        {
            CollectReachable(root, scratch);
            if (scratch.Count == 0) return null;
            // Tab's order: a positive TabIndex first, in order, then document order.
            Element? best = null;
            foreach (var e in scratch)
                if (best is null || Order(e) < Order(best)) best = e;
            return best;
        }
        finally { ReturnList(scratch); }

        static int Order(Element e) => e.TabIndex == 0 ? int.MaxValue : e.TabIndex;
    }

    /// <summary>
    /// Tab's stops, less those in a subtree marked <see cref="Element.AccessibilityHidden"/>: what is
    /// covered (a page under a player's sheet) is no part of what a reader meets, nor of what a D-pad
    /// reaches. On a Shield, Right along the player's bar went to a cast card of the film's page under
    /// the player, and Back from there left the film.
    /// </summary>
    private static void CollectReachable(Element element, List<Element> result)
    {
        if (element.AccessibilityHidden) return;
        // A list's header is met before the list, as in CollectRecursive.
        var header = ListHeaderHost.Of(element);
        if (header is not null) CollectReachable(header, result);
        int before = result.Count;
        if (element.IsFocusable && element.TabIndex >= 0)
            result.Add(element);
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (!ReferenceEquals(children[i], header)) CollectReachable(children[i], result);
        if (element is ScrollViewElement view) AddScrollStop(view, result, before);
    }

    /// <summary>A scroll view that nothing in it scrolls, before what it holds
    /// (<see cref="ScrollViewElement.IsScrollStop"/>). <paramref name="before"/> is how many stops there
    /// were as the walk came to it.</summary>
    private static bool AddScrollStop(ScrollViewElement view, List<Element> result, int before)
    {
        if (!view.IsScrollStop(holdsStop: result.Count > before)) return false;
        result.Insert(before, view);
        return true;
    }

    /// <summary>Everything Tab stops at in <paramref name="root"/>, itself included.</summary>
    internal static List<Element> Stops(Element root)
    {
        var walk = new Walk { Stops = [] };
        return CollectFocusable(root, ref walk);
    }

    /// <summary>Whether <paramref name="inner"/> is inside <paramref name="outer"/>, and not it.</summary>
    internal static bool Encloses(Element outer, Element inner)
    {
        for (var e = inner.Parent; e is not null; e = e.Parent)
            if (ReferenceEquals(e, outer)) return true;
        return false;
    }

    // The rest is Android's FocusFinder (frameworks/base, core/java/android/view/FocusFinder.java),
    // as every TV app's D-pad moves.

    /// <summary>Whether <paramref name="to"/> lies in <paramref name="direction"/> from
    /// <paramref name="from"/>: Android's test (its far edge past the source's, and not starting
    /// behind it), and its centre past the source's leading edge, as the web's spatial navigation has
    /// it. Android's alone took what is mostly beside the source: on a Shield, Up from a top-row
    /// poster went to the rail's second door, beside the poster and a few pixels higher.</summary>
    private static bool IsToward(FocusDirection direction, Rect from, Rect to) => direction switch
    {
        FocusDirection.Left => (from.Right > to.Right || from.X >= to.Right) && from.X > to.X
            && to.X + to.Width / 2f < from.X,
        FocusDirection.Right => (from.X < to.X || from.Right <= to.X) && from.Right < to.Right
            && to.X + to.Width / 2f > from.Right,
        FocusDirection.Up => (from.Bottom > to.Bottom || from.Y >= to.Bottom) && from.Y > to.Y
            && to.Y + to.Height / 2f < from.Y,
        _ => (from.Y < to.Y || from.Bottom <= to.Y) && from.Bottom < to.Bottom
            && to.Y + to.Height / 2f > from.Bottom,
    };

    /// <summary>Whether <paramref name="to"/> overlaps the source across the direction: in the
    /// band the source would sweep moving that way.</summary>
    private static bool InBeam(FocusDirection direction, Rect from, Rect to) =>
        direction is FocusDirection.Left or FocusDirection.Right
            ? to.Bottom > from.Y && to.Y < from.Bottom
            : to.Right > from.X && to.X < from.Right;

    /// <summary>The gap from the source's leading edge to the near edge of <paramref name="to"/>.</summary>
    private static float MajorDistance(FocusDirection direction, Rect from, Rect to) => Math.Max(0f, direction switch
    {
        FocusDirection.Left => from.X - to.Right,
        FocusDirection.Right => to.X - from.Right,
        FocusDirection.Up => from.Y - to.Bottom,
        _ => to.Y - from.Bottom,
    });

    /// <summary>The gap from the source's leading edge to the far edge of <paramref name="to"/>.</summary>
    private static float MajorDistanceToFarEdge(FocusDirection direction, Rect from, Rect to) => Math.Max(1f, direction switch
    {
        FocusDirection.Left => from.X - to.X,
        FocusDirection.Right => to.Right - from.Right,
        FocusDirection.Up => from.Y - to.Y,
        _ => to.Bottom - from.Bottom,
    });

    /// <summary>How far the centres are apart across the direction.</summary>
    private static float MinorDistance(FocusDirection direction, Rect from, Rect to) =>
        direction is FocusDirection.Left or FocusDirection.Right
            ? Math.Abs(from.Y + from.Height / 2f - (to.Y + to.Height / 2f))
            : Math.Abs(from.X + from.Width / 2f - (to.X + to.Width / 2f));

    /// <summary>Whether <paramref name="a"/> is a better move than <paramref name="b"/>; both lie in
    /// the direction. One in the beam wins (across always; along, unless the other is nearer than its
    /// far edge), then the weighted distance: 13 times the gap squared plus the offset squared.</summary>
    private static bool IsBetter(FocusDirection direction, Rect from, Rect a, Rect b)
    {
        if (BeamBeats(direction, from, a, b)) return true;
        if (BeamBeats(direction, from, b, a)) return false;
        return Weighted(direction, from, a) < Weighted(direction, from, b);
    }

    private static bool BeamBeats(FocusDirection direction, Rect from, Rect a, Rect b)
    {
        if (!InBeam(direction, from, a) || InBeam(direction, from, b)) return false;
        if (direction is FocusDirection.Left or FocusDirection.Right) return true;
        return MajorDistance(direction, from, a) < MajorDistanceToFarEdge(direction, from, b);
    }

    private static float Weighted(FocusDirection direction, Rect from, Rect to)
    {
        float major = MajorDistance(direction, from, to), minor = MinorDistance(direction, from, to);
        return 13f * major * major + minor * minor;
    }

    // Every Tab walks the whole tree into a list. Grown from empty each time, that list was
    // most of what a Tab allocated (~8 KB of arrays for 300 fields), so one list is kept per
    // thread and emptied after each use: it holds no element between Tabs, only its array,
    // sized for the most focusable elements one tree has had. A nested call (there is none
    // today) would find the slot empty and use a list of its own.
    [ThreadStatic] private static List<Element>? _scratch;

    private static List<Element> RentList()
    {
        var list = _scratch ?? [];
        _scratch = null;
        return list;
    }

    private static void ReturnList(List<Element> list)
    {
        list.Clear();
        _scratch = list;
    }

    /// <summary>False for a disabled element the focus is on: its place is where Tab goes on from
    /// (<see cref="Walk.Keeps"/>), and it is no stop itself. A scroll view among the stops is one
    /// (<see cref="AddScrollStop"/>), a disabled one too: the keys scroll it, as the wheel does.</summary>
    private static bool CanStop(Element element) => element.IsFocusable || element is ScrollViewElement;

    /// <summary>One walk of the tree for a Tab: the stops it finds, and where among them a place is.</summary>
    private struct Walk()
    {
        /// <summary>The stops, in document order.</summary>
        public required List<Element> Stops;

        /// <summary>The element to look for: what has the focus, or that of a <see cref="TabPlace"/>. Null for none.</summary>
        public Element? Place;

        /// <summary>Whether the place is past everything in <see cref="Place"/>, rather than before it.</summary>
        public bool After;

        /// <summary>Whether <see cref="Place"/> has the focus though it is disabled now: it is put among the stops
        /// where it stands, so Tab goes on from there. A button that disables itself as it is pressed sent the
        /// next Tab to the window's first control.</summary>
        public bool Keeps;

        /// <summary>How many of <see cref="Stops"/> come before the place; -1 until the walk meets it.</summary>
        public int At = -1;

        /// <summary>Whether to pass the scroll views that are stops for their keys only.</summary>
        public bool ControlsOnly;
    }

    /// <summary>Tab's stops in its order: the walk's own list, when no element has a positive
    /// <see cref="Element.TabIndex"/>.</summary>
    private static List<Element> CollectFocusable(Element root, ref Walk walk)
    {
        CollectRecursive(root, ref walk);
        var inDocOrder = walk.Stops;

        // Positive values are rare. Without one, every element collected has TabIndex 0, the
        // sort below keeps document order, and sorting it only cost a key array, a map and a
        // second list on every Tab.
        for (int i = 0; i < inDocOrder.Count; i++)
        {
            if (inDocOrder[i].TabIndex <= 0) continue;

            // OrderBy is a stable sort, so equal TabIndex values preserve document order.
            // Mapping 0 → int.MaxValue places zero-indexed elements after all positive ones.
            return inDocOrder
                .OrderBy(e => e.TabIndex == 0 ? int.MaxValue : e.TabIndex)
                .ToList();
        }
        return inDocOrder;
    }

    private static void CollectRecursive(Element element, ref Walk walk)
    {
        // A list's header is met before the list: it stands above the rows, and Tab goes from the
        // column heads to the rows, as it did when the header was the list's sibling above it.
        var view = element as ScrollViewElement;
        var header = view is null ? null : ListHeaderHost.Of(view);
        if (header is not null) CollectRecursive(header, ref walk);
        var stops = walk.Stops;
        int before = stops.Count;
        bool metBefore = view is not null && walk.At >= 0, isPlace = ReferenceEquals(element, walk.Place);
        if ((element.IsFocusable || (isPlace && walk.Keeps)) && element.TabIndex >= 0)
            stops.Add(element);
        if (isPlace && !walk.After) walk.At = stops.Count;

        // By index: foreach over the Children interface boxes an enumerator per container,
        // and this walks the whole tree on every Tab.
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (!ReferenceEquals(children[i], header)) CollectRecursive(children[i], ref walk);
        if (isPlace && walk.After) walk.At = stops.Count;
        // The view comes before a place in it.
        if (view is not null && !walk.ControlsOnly && AddScrollStop(view, stops, before) && !metBefore && walk.At >= 0) walk.At++;
    }
}
