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
        return HitTestRecursive(root, point, clipRect: null, realize: false);
    }

    /// <summary>
    /// <see cref="HitTest(Element, Point)"/> that first brings the content of every scroll view the
    /// point is over up to date, as drawing does before it draws one
    /// (<see cref="ScrollViewElement.UpdateContentSize"/>): a virtual list makes the rows its offset
    /// now shows. For a hit test between a scroll and the frame that draws it, which would otherwise
    /// find the rows the list had before the scroll, or none where new ones come.
    /// </summary>
    internal static Element? HitTestRealizing(Element root, Point point)
    {
        return HitTestRecursive(root, point, clipRect: null, realize: true);
    }

    private static Element? HitTestRecursive(Element element, Point point, Rect? clipRect, bool realize)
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
            if (realize) scrollView.UpdateContentSize();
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
            var hit = HitTestRecursive(children[i], childPoint, childClip, realize);
            if (hit is not null)
                return hit;
        }

        // No child was hit, this element is the target — unless it has asked to be
        // looked through, in which case whatever is behind it gets the pointer.
        return element.IsHitTestVisible ? element : null;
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
