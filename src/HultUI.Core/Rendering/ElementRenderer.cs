using System.Numerics;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;

namespace HultUI.Core.Rendering;

// Children are rendered in ZIndex order (ascending): low ZIndex = back, high ZIndex = front.
// When no child has a non-zero ZIndex, the original insertion order is used (zero allocation).

public static class ElementRenderer
{
    // ──── Elements that failed to draw ────
    //
    // An element whose drawing threw is left out of the picture, with what is in it, until it
    // changes (UnhandledExceptionSource.Draw): drawn every frame, it would fail every frame. The
    // window draws the frame again from the start without it, so half an element never shows.

    // The last exception that came out of a draw, and the innermost element it came out of.
    private static Exception? s_failure;
    private static Element? s_failed;
    private static LeavingPicture? s_failedPicture;

    // The elements left out, and the size of each when it failed. Weak: one that has left its
    // window is nobody's to clear.
    private static List<(WeakReference<Element> Element, float Width, float Height)>? s_leftOut;

    /// <summary>For the filter in <see cref="RenderInPlace"/>, which the innermost element's runs
    /// first. Always false: nothing is caught there.</summary>
    private static bool NoteFailure(Exception e, Element element)
    {
        if (!ReferenceEquals(e, s_failure)
            && (LeavingPicture.Drawing is null
                ? UnhandledExceptions.Catches(e, element, UnhandledExceptionSource.Draw)
                : UnhandledExceptions.MayCatch(e)))
        {
            s_failure = e;
            s_failed = element;
            s_failedPicture = LeavingPicture.Drawing;
        }
        return false;
    }

    /// <summary>When <paramref name="e"/> came out of the picture of something that has left, drops the picture:
    /// the frame is drawn again without it. Nobody is told. The app has let go of the element, and may have
    /// disposed of what it draws.</summary>
    internal static bool DropFailedPicture(Exception e)
    {
        if (!IsDrawFailure(e) || s_failedPicture is not { } picture) return false;
        s_failure = null;
        s_failed = null;
        s_failedPicture = null;
        picture.End();
        return true;
    }

    /// <summary>Whether <paramref name="e"/> came out of an element's drawing.</summary>
    internal static bool IsDrawFailure(Exception e) => ReferenceEquals(e, s_failure);

    /// <summary>The element that <see cref="IsDrawFailure">came</see> out of.</summary>
    internal static Element? Failed => s_failed;

    /// <summary>Leaves the element the last exception came out of out of the picture, and returns it.</summary>
    internal static Element LeaveOutFailed()
    {
        var element = s_failed!;
        s_failure = null;
        s_failed = null;
        element.LeftOut = true;
        (s_leftOut ??= []).Add((new WeakReference<Element>(element), element.Layout.Width, element.Layout.Height));
        return element;
    }

    /// <summary>
    /// Lets the elements that were left out and have changed since be drawn again. Twice a frame:
    /// before the style and layout passes, which clear the marks they act on, and after them, when
    /// an element may have another size.
    /// </summary>
    internal static void RetryChanged()
    {
        if (s_leftOut is not { } all) return;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            var (reference, width, height) = all[i];
            if (reference.TryGetTarget(out var element))
            {
                if (element.DirtyFlags == DirtyFlags.None
                    && element.Layout.Width == width && element.Layout.Height == height)
                    continue;
                element.LeftOut = false;
            }
            all.RemoveAt(i);
        }
        if (all.Count == 0) s_leftOut = null;
    }

    public static void RenderTree(Element root, IRenderContext ctx, FrameTracer? tracer = null)
    {
        // No clip region above the root, so nothing is culled at the top level
        // (top-level content may legitimately draw outside element bounds, e.g.
        // shadows). Culling switches on only once we descend into a clip.
        RenderElement(root, ctx, tracer, offsetX: 0, offsetY: 0, cull: null);
    }

    /// <summary>The same under a clip to <paramref name="seen"/>: what is outside it is not gone into.</summary>
    internal static void RenderTree(Element root, IRenderContext ctx, Rect seen) =>
        RenderElement(root, ctx, tracer: null, offsetX: 0, offsetY: 0, cull: seen);

    // <paramref name="offsetX"/>/<paramref name="offsetY"/> are the accumulated
    // render translation (from scroll views) so an element's on-screen rect is
    // its AbsoluteBorderBox shifted by this offset. <paramref name="cull"/>, when
    // set, is the visible region in screen space: an element whose on-screen rect
    // falls entirely outside it is skipped along with its whole subtree. It is
    // only ever set inside a clip (scroll view / overflow-hidden), where anything
    // outside is clipped away regardless — so for normal-flow content (a box
    // bounds its children) skipping is safe.
    private static void RenderElement(Element element, IRenderContext ctx, FrameTracer? tracer,
        float offsetX, float offsetY, Rect? cull)
    {
        // A page shows its part of a text that is split over several.
        if (PagePlan.Drawing is { } pages && pages.IsSplit(element, out var slice))
        {
            if (slice is not { } part) return;
            var box = element.Layout.AbsoluteBorderBox;
            ctx.PushTranslate(0f, part.Shift);
            ctx.PushClip(new Rect(box.X - box.Width, part.Top, 3 * box.Width, part.Bottom - part.Top));
            RenderInPlace(element, ctx, tracer, offsetX, offsetY + part.Shift, cull);
            ctx.Pop();
            ctx.Pop();
            return;
        }
        // A sticky element is drawn moved by its shift, subtree and all; culled where it is drawn.
        if (element.PositionRead.Type == PositionType.Sticky && element.StickyShift is { } stick
            && (stick.X != 0 || stick.Y != 0))
        {
            ctx.PushTranslate(stick.X, stick.Y);
            RenderInPlace(element, ctx, tracer, offsetX + stick.X, offsetY + stick.Y, cull);
            ctx.Pop();
            return;
        }
        RenderInPlace(element, ctx, tracer, offsetX, offsetY, cull);
    }

    private static void RenderInPlace(Element element, IRenderContext ctx, FrameTracer? tracer,
        float offsetX, float offsetY, Rect? cull)
    {
        if (element.LeftOut) return; // it failed to draw, and has not changed since

        if (cull is Rect clip && IsOutside(element, offsetX, offsetY, clip))
            return; // fully outside the visible clip region — skip the subtree

        // At opacity 0 the group would show nothing, so a subtree that only paints is left out as a
        // culled one is: a video player's hidden bar was drawn on every video frame (plan 17, round
        // 17: 24 elements a frame). One that does more in Render is drawn (Element.RenderOnlyPaints).
        float opacity = element.RenderOpacity;
        if (opacity <= 0f && OnlyPaints(element))
            return;

        using var _trace = tracer is null ? default : tracer.BeginElement("Render", element);

        try
        {
            // A transform rotates/scales the element and its subtree about its centre. The
            // subtree is culled in its own coordinates: the visible region taken back through
            // the transform (CullThrough), so a zoomed-in diagram draws the nodes in view only.
            bool hasTransform = element.HasTransform;
            if (hasTransform)
            {
                var matrix = element.TransformMatrix;
                ctx.PushTransform(matrix);
                cull = CullThrough(matrix, cull, ref offsetX, ref offsetY);
            }

            // Opacity blends the subtree as one group, drawn offscreen and composited once. The
            // group is sized to what the subtree paints — unbounded, it is the size of the clip,
            // the whole window or viewport for every faded element. It is pushed inside the
            // transform, so its bounds are in the element's own coordinates and the surface maps
            // them through the transform. A lone shape needs no group at all: it fades itself.
            bool hasOpacity = false;
            if (opacity < 1f)
            {
                if (element.Children.Count == 0 && element.Leaving is null && element.RenderWithOpacity(ctx, opacity))
                {
                    if (hasTransform)
                        ctx.Pop();
                    return;
                }
                if (SubtreePaintBounds(element, ctx, offsetX, offsetY, cull) is Rect bounds)
                    ctx.PushOpacity(opacity, bounds);
                else
                    ctx.PushOpacity(opacity);
                hasOpacity = true;
            }

            // Render self
            element.Render(ctx);
            if (element.PositionRead.Type == PositionType.Sticky)
                RenderOverSticky(element, ctx);

            // ScrollViewElement: clip + translate children, then draw scrollbars on top
            if (element is ScrollViewElement scrollView)
            {
                // One that has left makes no rows.
                if (LeavingPicture.Drawing is null) scrollView.UpdateContentSize();

                // None for a popup's part with nothing to scroll: it is drawn as the box it was.
                var seenThrough = scrollView.ContentClip;
                var clipRect = seenThrough ?? element.Layout.AbsoluteContentBox;
                // A list's header stands over the top of the viewport, and the rows are cut off below
                // it, so one whose fill is see-through never shows a row behind it.
                var header = ListHeaderHost.Of(element);
                var rowsClip = clipRect;
                if (header is not null)
                {
                    float band = Math.Min(header.Layout.Height, clipRect.Height);
                    rowsClip = new Rect(clipRect.X, clipRect.Y + band, clipRect.Width, clipRect.Height - band);
                }
                if (seenThrough is not null) ctx.PushClip(rowsClip);
                ctx.PushTranslate(-scrollView.ScrollShiftX, -scrollView.ScrollOffsetY);
                // Under the children, where they are: a virtual list's own selection highlight.
                scrollView.RenderUnderContent(ctx);

                // The viewport in screen space (the clip, shifted by the transform in
                // effect when it was pushed). Children are drawn under an extra scroll
                // translate, so they carry the reduced offset below.
                var viewport = clipRect.Translate(offsetX, offsetY);
                Rect? childCull = seenThrough is null ? cull : cull is Rect outer ? outer.Intersect(viewport) : viewport;
                float childOffsetX = offsetX - scrollView.ScrollShiftX;
                float childOffsetY = offsetY - scrollView.ScrollOffsetY;

                var scrollChildren = ZOrderHelper.GetChildrenInZOrder(element);
                if (element.Leaving is { } leavingView)
                    RenderWithLeaving(scrollChildren, leavingView, ctx, tracer, childOffsetX, childOffsetY, childCull);
                else for (int i = 0; i < scrollChildren.Count; i++)
                    if (!ReferenceEquals(scrollChildren[i], header))
                        RenderElement(scrollChildren[i], ctx, tracer, childOffsetX, childOffsetY, childCull);

                ctx.Pop(); // translate
                if (seenThrough is not null) ctx.Pop(); // clip

                if (header is not null)
                {
                    // Over the rows, in the whole viewport.
                    ctx.PushClip(clipRect);
                    ctx.PushTranslate(-scrollView.ScrollShiftX, -scrollView.ScrollOffsetY);
                    RenderElement(header, ctx, tracer, childOffsetX, childOffsetY, childCull);
                    ctx.Pop(); // translate
                    ctx.Pop(); // clip
                }

                scrollView.RenderScrollbars(ctx);

                if (hasOpacity)
                    ctx.Pop();
                if (hasTransform)
                    ctx.Pop();
                return;
            }

            // Clip to content box if overflow is hidden
            bool needsClip = element.BoxRead.OverflowX == Overflow.Hidden || element.BoxRead.OverflowY == Overflow.Hidden;
            Rect? childrenCull = cull;
            if (needsClip)
            {
                var clipRect = element.Layout.AbsoluteContentBox;
                // A rounded box clips round, the way `overflow: hidden` does with a
                // border-radius: otherwise an image inside a circular avatar is still a
                // square, and the corners of a rounded card square off wherever a child
                // paints over them.
                var radius = element is BoxElement rounded ? rounded.CornersOnScreen : CornerRadius.Zero;
                if (radius.IsZero) ctx.PushClip(clipRect);
                else ctx.PushRoundedClip(clipRect, radius);
                var clipScreen = clipRect.Translate(offsetX, offsetY);
                childrenCull = cull is Rect outer ? outer.Intersect(clipScreen) : clipScreen;
            }

            // Render children in z-order
            var children = ZOrderHelper.GetChildrenInZOrder(element);
            if (element.Leaving is { } leaving)
                RenderWithLeaving(children, leaving, ctx, tracer, offsetX, offsetY, childrenCull);
            else for (int i = 0; i < children.Count; i++)
                RenderElement(children[i], ctx, tracer, offsetX, offsetY, childrenCull);

            if (needsClip)
                ctx.Pop();

            if (hasOpacity)
                ctx.Pop();

            if (hasTransform)
                ctx.Pop();
        }
        catch (Exception e) when (NoteFailure(e, element))
        {
            throw; // never here: the filter only notes which element it was
        }
    }

    /// <summary>Whether the visible region has nothing of the element's box, and so nothing of what is in it. Not
    /// where a child has left with a picture: without the child the box may be empty.</summary>
    private static bool IsOutside(Element element, float offsetX, float offsetY, Rect clip) =>
        !element.Layout.AbsoluteBorderBox.Translate(offsetX, offsetY).IntersectsWith(clip)
        && !(LeavingPicture.Count > 0 && element.HadLeavingBelow);

    /// <summary>Draws an element's children, in paint order, and the pictures of those that have left it.</summary>
    private static void RenderWithLeaving(IReadOnlyList<Element> children, List<LeavingPicture> leaving,
        IRenderContext ctx, FrameTracer? tracer, float offsetX, float offsetY, Rect? cull)
    {
        for (int p = 0; p < leaving.Count; p++)
        {
            var picture = leaving[p];
            picture.Before = children.Count;
            while (picture.Before > 0 && picture.IsUnder(children[picture.Before - 1])) picture.Before--;
        }
        for (int i = 0; i <= children.Count; i++)
        {
            for (int p = 0; p < leaving.Count; p++)
                if (leaving[p].Before == i) RenderPicture(leaving[p], leaving[p].Shift, ctx, tracer, offsetX, offsetY, cull);
            if (i < children.Count) RenderElement(children[i], ctx, tracer, offsetX, offsetY, cull);
        }
    }

    /// <summary>Draws an overlay that has closed, where it was.</summary>
    internal static void RenderOverlayPicture(LeavingPicture picture, IRenderContext ctx) =>
        RenderPicture(picture, picture.OverlayAt, ctx, tracer: null, offsetX: 0, offsetY: 0, cull: null);

    private static void RenderPicture(LeavingPicture picture, Point shift, IRenderContext ctx, FrameTracer? tracer,
        float offsetX, float offsetY, Rect? cull)
    {
        ctx.PushTranslate(shift.X, shift.Y);
        var outer = LeavingPicture.Drawing;
        LeavingPicture.Drawing = picture;
        try
        {
            RenderInPlace(picture.Content, ctx, tracer, offsetX + shift.X, offsetY + shift.Y, cull);
        }
        finally
        {
            LeavingPicture.Drawing = outer;
        }
        ctx.Pop();
    }

    /// <summary>A sticky element is drawn over its siblings and over what its scroll view drew under
    /// the content, which its fill covers: the view draws that again on it (a list's highlights, on
    /// a held row or on a frozen column in a row).</summary>
    private static void RenderOverSticky(Element element, IRenderContext ctx)
    {
        Element child = element;
        for (var e = element.Parent; e is not null; child = e, e = e.Parent)
        {
            if (e is not ScrollViewElement view) continue;
            if (ReferenceEquals(child, element)) view.RenderOverStickyRow(ctx, element);
            else view.RenderOverStickyCell(ctx, element, child);
            return;
        }
    }

    /// <summary>Whether nothing in the subtree does more in Render than paint.</summary>
    private static bool OnlyPaints(Element element)
    {
        if (!element.RenderOnlyPaints) return false;
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            if (!OnlyPaints(children[i])) return false;
        return true;
    }

    /// <summary>
    /// The cull region for the subtree of an element drawn through <paramref name="matrix"/>, in the
    /// coordinates the subtree is drawn in, its own layout space (the offsets start again at zero there);
    /// null for none. The visible region taken back through the transform: for a scale and a move the
    /// rectangle itself, under a rotation the box round the rotated one, which holds every point of it,
    /// so nothing that shows is ever skipped. A transform of no size (no inverse) culls nothing.
    /// </summary>
    private static Rect? CullThrough(Matrix3x2 matrix, Rect? cull, ref float offsetX, ref float offsetY)
    {
        if (cull is not Rect clip || !Matrix3x2.Invert(matrix, out var inverse)) return null;
        var local = Element.MapRect(clip.Translate(-offsetX, -offsetY), inverse);
        offsetX = 0;
        offsetY = 0;
        return local;
    }

    /// <summary>
    /// What <see cref="RenderTree"/> paints for <paramref name="root"/> lies inside, in the
    /// coordinates it is drawn in (the root's own transform and sticky shift applied); null when an
    /// element in it cannot say (<see cref="Element.PaintBounds"/>). The window's drag ghost fades
    /// through a group of this size rather than one the window's size.
    /// </summary>
    internal static Rect? TreePaintBounds(Element root, IRenderContext ctx)
    {
        Point shift = root.PositionRead.Type == PositionType.Sticky ? root.StickyShift : default;
        if (SubtreePaintBounds(root, ctx, shift.X, shift.Y, cull: null) is not Rect bounds)
            return null;
        if (root.HasTransform)
            bounds = Element.MapRect(bounds, root.TransformMatrix);
        return bounds.Translate(shift.X, shift.Y);
    }

    // What `element` and the part of its subtree RenderInPlace would draw paint inside, in the
    // element's own coordinates (inside its transform); null when an element in it cannot say
    // (Element.PaintBounds). The walk follows the render's: the same cull, the same offsets.
    private static Rect? SubtreePaintBounds(Element element, IRenderContext ctx,
        float offsetX, float offsetY, Rect? cull)
    {
        if (element.PaintBounds(ctx) is not Rect bounds)
            return null;

        // A clipping element cuts its children to its content box, whatever they paint.
        if (element is ScrollViewElement { ContentClip: not null }
            || element is not ScrollViewElement && (element.BoxRead.OverflowX == Overflow.Hidden || element.BoxRead.OverflowY == Overflow.Hidden))
            return bounds.Union(element.Layout.AbsoluteContentBox);

        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
        {
            var child = children[i];
            Point shift = child.PositionRead.Type == PositionType.Sticky ? child.StickyShift : default;
            if (!AddPaintBounds(ref bounds, child, shift, ctx, offsetX, offsetY, cull)) return null;
        }
        if (element.Leaving is { } leaving)
            foreach (var picture in leaving)
                if (!AddPaintBounds(ref bounds, picture.Content, picture.Shift, ctx, offsetX, offsetY, cull)) return null;
        return bounds;
    }

    // Takes a child, drawn moved by `shift`, into the bounds; false when an element in it cannot say.
    private static bool AddPaintBounds(ref Rect bounds, Element child, Point shift, IRenderContext ctx,
        float offsetX, float offsetY, Rect? cull)
    {
        offsetX += shift.X;
        offsetY += shift.Y;
        if (cull is Rect clip && IsOutside(child, offsetX, offsetY, clip))
            return true; // culled: RenderInPlace skips it, subtree and all

        // As RenderInPlace culls a transformed child's subtree: in its own coordinates.
        if (child.HasTransform)
            cull = CullThrough(child.TransformMatrix, cull, ref offsetX, ref offsetY);
        if (SubtreePaintBounds(child, ctx, offsetX, offsetY, cull) is not Rect sub)
            return false;
        if (child.HasTransform)
            sub = Element.MapRect(sub, child.TransformMatrix);
        bounds = bounds.Union(sub.Translate(shift.X, shift.Y));
        return true;
    }
}
