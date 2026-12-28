using System.Numerics;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;

// Hit testing traverses children in reverse z-order (highest ZIndex first = front-to-back).

namespace HultUI.Core.Events;

public static class HitTester
{
    /// <summary>
    /// Find the deepest element at the given point.
    /// Traverses depth-first in reverse child order (front-to-back).
    /// </summary>
    public static Element? HitTest(Element root, Point point)
    {
        return HitTestRecursive(root, point, clipRect: null, Look.Drawn);
    }

    /// <summary>How <see cref="HitTestRecursive"/> looks.</summary>
    [Flags]
    private enum Look : byte
    {
        /// <summary>For the deepest element, over the rows the last frame made.</summary>
        Drawn = 0,
        /// <summary>First brings the content of each scroll view on the way up to date.</summary>
        Realize = 1,
        /// <summary>For the deepest element that is there for the user (<see cref="IsUi"/>), through every other.</summary>
        UiOnly = 2,
    }

    /// <summary>
    /// Whether <paramref name="point"/> is on something in this tree that is there for the user, rather than
    /// on what is behind the tree: something that takes the pointer, scrolls or fills its box, at any depth,
    /// or a small target's larger area (<see cref="Element.ExtendsHitArea"/>). The boxes that only lay out
    /// others are looked through, unlike in <see cref="HitTest(Element, Point)"/>, which ends at the first
    /// one there. docs/design/HOST-INPUT.md §2.
    /// </summary>
    internal static bool HasUiAt(Element root, Point point) =>
        HitTestRecursive(root, point, clipRect: null, Look.UiOnly) is not null
        || (root.HasExtendedHitAreaBelow && PointerTarget(root, point) is { ExtendsHitArea: true });

    /// <summary>Whether <paramref name="element"/> itself, its children aside, is there for the user. What
    /// takes the pointer counts at opacity 0 as well, as a press there goes to it.</summary>
    private static bool IsUi(Element element) =>
        element.TakesPointer
        || element is ScrollViewElement { CanAutoScroll: true }
        || (element.FillsBox && IsShown(element));

    /// <summary>Whether nothing from <paramref name="element"/> up is at opacity 0.</summary>
    private static bool IsShown(Element element)
    {
        for (Element? e = element; e is not null; e = e.Parent)
            if (e.RenderOpacity <= 0f) return false;
        return true;
    }

    /// <summary>The side a small target's area is widened to: WCAG 2.5.8's.</summary>
    internal const float MinTarget = 24f;

    /// <summary>
    /// What a press at <paramref name="point"/> goes to, and hover, the cursor and a tooltip with it:
    /// <see cref="HitTest(Element, Point)"/>, or, where that finds nothing that takes the pointer, the
    /// nearest element that asks for a larger area (<see cref="Element.ExtendsHitArea"/>) and whose
    /// area the point is in. The wheel, a drop and a screen reader's hit test go by what is drawn.
    ///
    /// <para>Such an element gives way to what takes the pointer beside it and to what lies over it, but not
    /// to what it is in: a tab's close button takes the press from the tab. Its area ends at a clip,
    /// at a scroll view's edge and at the edge of the popup it is in, and is moved, scaled and turned with
    /// it. A tree with none costs one field read more than an exact hit test.</para>
    /// </summary>
    /// <param name="realize">First brings the content of every scroll view the point is over up to date, as
    /// drawing does before it draws one (<see cref="ScrollViewElement.UpdateContentSize"/>): a virtual list
    /// makes the rows its offset now shows. For a hit test between a scroll and the frame that draws it,
    /// which would otherwise find the rows the list had before the scroll, or none where new ones come.</param>
    internal static Element? PointerTarget(Element root, Point point, bool realize = false)
    {
        var hit = HitTestRecursive(root, point, clipRect: null, realize ? Look.Realize : Look.Drawn);
        if (!root.HasExtendedHitAreaBelow) return hit;

        // The nearest thing round the point that is there for the pointer: only what is in it may take the point.
        var within = hit;
        while (within is not null && !Claims(within, point)) within = within.Parent;
        within ??= root;
        if (!within.HasExtendedHitAreaBelow) return hit;

        var at = within.PointerToLayout(point);
        // Nothing hit is a point outside the tree, or one over something the pointer looks through.
        if (hit is null && !within.HitTest(at)) return null;
        Element? nearest = null;
        float distance = float.MaxValue;
        FindNearest(within, at, ref nearest, ref distance);
        return nearest is not null && ShowsNear(root, nearest, point) ? nearest : hit;
    }

    /// <summary>Where <paramref name="element"/> takes the pointer when nothing else does, in its layout
    /// space.</summary>
    internal static Rect PointerArea(Element element)
    {
        var box = element.Layout.AbsoluteBorderBox;
        return element.ExtendsHitArea && box is { Width: > 0, Height: > 0 } ? Widened(box) : box;
    }

    /// <summary><paramref name="box"/>, or where it is smaller than <see cref="MinTarget"/>, that much round
    /// its centre.</summary>
    internal static Rect Widened(Rect box)
    {
        float x = Math.Max(0, (MinTarget - box.Width) / 2), y = Math.Max(0, (MinTarget - box.Height) / 2);
        return new Rect(box.X - x, box.Y - y, box.Width + 2 * x, box.Height + 2 * y);
    }

    /// <summary>Whether <paramref name="element"/>, which <paramref name="point"/> is on, keeps it from a
    /// small neighbour: the pointer does something there, or it is a layer of its own.</summary>
    internal static bool Claims(Element element, Point point) =>
        element.TakesPointer
        || element.PositionRead is { Type: not Layout.PositionType.Relative } or { ZIndex: not 0 }
        || element is IScrollbarDraggable bar && bar.IsPointOverScrollbar(point);

    /// <summary>The element under <paramref name="element"/> that asks for a larger area, has
    /// <paramref name="point"/> (in <paramref name="element"/>'s layout space) in it, and is nearest.</summary>
    private static void FindNearest(Element element, Point point, ref Element? nearest, ref float distance)
    {
        // Clipped as in HitTestRecursive.
        bool scrolls = element is ScrollViewElement;
        if ((scrolls || element.BoxRead.OverflowX == Layout.Overflow.Hidden || element.BoxRead.OverflowY == Layout.Overflow.Hidden)
            && !element.Layout.AbsoluteContentBox.Contains(point)) return;
        if (scrolls)
        {
            var view = (ScrollViewElement)element;
            point = new Point(point.X + view.ScrollOffsetX, point.Y + view.ScrollOffsetY);
        }

        var children = element.Children;
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var child = children[i];
            // Disabled is no target: it takes no more than its box, and leaves the rest to what it is in.
            if ((!child.ExtendsHitArea && !child.HasExtendedHitAreaBelow) || !child.IsEffectivelyEnabled) continue;
            var at = point;
            if (child.PositionRead.Type == Layout.PositionType.Sticky)
            {
                var stick = child.StickyShift;
                at = new Point(at.X - stick.X, at.Y - stick.Y);
            }
            if (child.HasTransform) at = InverseTransformPoint(child, child.Transform!.Value, at);

            // What is in a box reaches at most half a target past it.
            var box = child.Layout.AbsoluteBorderBox;
            float dx = Math.Max(0, Math.Max(box.X - at.X, at.X - box.Right));
            float dy = Math.Max(0, Math.Max(box.Y - at.Y, at.Y - box.Bottom));
            if (dx > MinTarget / 2 || dy > MinTarget / 2) continue;
            if (child.ExtendsHitArea && child.IsHitTestVisible && box is { Width: > 0, Height: > 0 }
                && dx * dx + dy * dy < distance && Widened(box).Contains(at))
            {
                nearest = child;
                distance = dx * dx + dy * dy;
            }
            if (child.HasExtendedHitAreaBelow) FindNearest(child, at, ref nearest, ref distance);
        }
    }

    /// <summary>Whether <paramref name="element"/> shows where it is nearest to <paramref name="point"/>: not
    /// scrolled away there, cut off or under something else.</summary>
    private static bool ShowsNear(Element root, Element element, Point point)
    {
        // Half a unit inside its edge, which a neighbour may share.
        var box = element.Layout.AbsoluteBorderBox.Deflate(new Thickness(0.5f));
        var at = element.PointerToLayout(point);
        at = new Point(Math.Clamp(at.X, box.X, box.Right), Math.Clamp(at.Y, box.Y, box.Bottom));
        for (var hit = HitTestRecursive(root, element.LayoutToPointer(at), clipRect: null, Look.Drawn); hit is not null; hit = hit.Parent)
            if (ReferenceEquals(hit, element)) return true;
        return false;
    }

    private static Element? HitTestRecursive(Element element, Point point, Rect? clipRect, Look look)
    {
        // If we have a clip rect, check if the point is inside it (parent space).
        if (clipRect.HasValue && !clipRect.Value.Contains(point))
            return null;

        // A sticky element is drawn moved by its shift: the point goes into its unmoved space,
        // and the clip with it, for it and its subtree.
        if (element.PositionRead.Type == Layout.PositionType.Sticky && element.StickyShift is { } stick
            && (stick.X != 0 || stick.Y != 0))
        {
            point = new Point(point.X - stick.X, point.Y - stick.Y);
            if (clipRect is { } c) clipRect = c.Translate(-stick.X, -stick.Y);
        }

        // A transform maps this element and its subtree about its centre; invert it
        // so the point is in the element's own untransformed space for every bounds
        // check below. The parent's axis-aligned clip no longer applies here: the point
        // was checked against it above, in the parent's space.
        if (element.HasTransform)
        {
            point = InverseTransformPoint(element, element.Transform!.Value, point);
            clipRect = null;
        }

        // Check if the element itself contains the point
        if (!element.HitTest(point))
            return null;

        // Determine clip rect and point transform for children
        Rect? childClip = clipRect;
        Point childPoint = point;

        if (element is ScrollViewElement scrollView)
        {
            if ((look & Look.Realize) != 0) scrollView.UpdateContentSize();
            // ScrollView clips to content box and offsets hit test point.
            // Both point and clip rect must be transformed into content-space
            // so that child AbsoluteX/Y (which don't account for scroll) can be
            // compared correctly against the scroll-adjusted point.
            if (scrollView.ContentClip is { } seenThrough)
            {
                var screenClip = clipRect.HasValue ? Intersect(clipRect.Value, seenThrough) : seenThrough;
                childClip = new Rect(
                    screenClip.X + scrollView.ScrollOffsetX,
                    screenClip.Y + scrollView.ScrollOffsetY,
                    screenClip.Width,
                    screenClip.Height);
            }
            childPoint = new Point(
                point.X + scrollView.ScrollOffsetX,
                point.Y + scrollView.ScrollOffsetY);
        }
        else if (element.BoxRead.OverflowX == Layout.Overflow.Hidden || element.BoxRead.OverflowY == Layout.Overflow.Hidden)
        {
            var contentBox = element.Layout.AbsoluteContentBox;
            childClip = clipRect.HasValue ? Intersect(clipRect.Value, contentBox) : contentBox;
        }

        // Traverse children in reverse z-order (highest ZIndex / last child = front-most)
        var children = ZOrderHelper.GetChildrenInZOrder(element);
        for (int i = children.Count - 1; i >= 0; i--)
        {
            var hit = HitTestRecursive(children[i], childPoint, childClip, look);
            if (hit is not null)
                return hit;
        }

        // No child was hit, this element is the target — unless it has asked to be
        // looked through, in which case whatever is behind it gets the pointer.
        return element.IsHitTestVisible && ((look & Look.UiOnly) == 0 || IsUi(element)) ? element : null;
    }

    /// <summary>
    /// Maps a point in window coordinates into the untransformed layout space of
    /// <paramref name="element"/> — the space its <c>Layout.Absolute*</c> boxes are in — by
    /// undoing the <see cref="Element.Transform"/> of every ancestor and of the element itself,
    /// outermost first, as hit testing does. Without transforms on the way it returns
    /// <paramref name="windowPoint"/> unchanged. It undoes transforms only, so it is right for a point
    /// with no scroll view between the transforms; <see cref="PointerEvent.LocalPosition"/> undoes
    /// scrolls, sticky shifts and transforms together, in the order drawing applies them.
    /// </summary>
    public static Point ToElementSpace(Element element, Point windowPoint)
    {
        ArgumentNullException.ThrowIfNull(element);
        List<Element>? transformed = null;
        for (var e = element; e is not null; e = e.Parent)
            if (e.HasTransform)
                (transformed ??= []).Add(e);
        if (transformed is null) return windowPoint;
        var p = windowPoint;
        for (int i = transformed.Count - 1; i >= 0; i--)
            p = InverseTransformPoint(transformed[i], transformed[i].Transform!.Value, p);
        return p;
    }

    private static Point InverseTransformPoint(Element element, Transform2D t, Point p)
    {
        var b = element.Layout.AbsoluteBorderBox;
        var m = t.ToMatrix(b.X + b.Width * 0.5f, b.Y + b.Height * 0.5f);
        if (Matrix3x2.Invert(m, out var inv))
        {
            var v = Vector2.Transform(new Vector2(p.X, p.Y), inv);
            return new Point(v.X, v.Y);
        }
        return p; // singular (e.g. zero scale) — leave unchanged
    }

    private static Rect Intersect(Rect a, Rect b)
    {
        float x = Math.Max(a.X, b.X);
        float y = Math.Max(a.Y, b.Y);
        float right = Math.Min(a.X + a.Width, b.X + b.Width);
        float bottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        float w = Math.Max(0, right - x);
        float h = Math.Max(0, bottom - y);
        return new Rect(x, y, w, h);
    }
}
