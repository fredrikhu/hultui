using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Testing;
using Xunit;

namespace HultUI.Core.Tests.Events;

/// <summary>
/// <see cref="HitTester.PointerTarget"/>: a small element that <see cref="Element.ExtendsHitArea"/> takes a press
/// up to 24 × 24 round its centre, and gives way to everything that has a better claim to it.
/// </summary>
public class PointerTargetTests
{
    private static T At<T>(T el, float x, float y, float w, float h) where T : Element
    {
        el.Layout = new LayoutResult(x, y, w, h, default, default, default) { AbsoluteX = x, AbsoluteY = y };
        return el;
    }

    /// <summary>12 × 12 at (50, 50): its area is (44, 44) to (68, 68).</summary>
    private static BoxElement Small(float x = 50, float y = 50, float size = 12) =>
        At(BoxElement.New(), x, y, size, size).ExtendsHitArea().OnClick(_ => { });

    private static BoxElement Plain(float x, float y, float w, float h, params Element[] children)
    {
        var box = At(BoxElement.New(), x, y, w, h);
        box.ReplaceChildren(children);
        return box;
    }

    private static BoxElement Page(params Element[] children) => Plain(0, 0, 200, 200, children);

    private static Element? Press(Element root, float x, float y) => HitTester.PointerTarget(root, new Point(x, y));

    [Fact]
    public void ASmallElement_TakesAPress_24PixelsRoundItsCentre()
    {
        var small = Small();
        var page = Page(small);

        foreach (var (x, y) in new[] { (44.5f, 56f), (67.5f, 56f), (56f, 44.5f), (56f, 67.5f), (44.5f, 44.5f), (67.5f, 67.5f), (56f, 56f) })
            Assert.Same(small, Press(page, x, y));
        foreach (var (x, y) in new[] { (43.5f, 56f), (68.5f, 56f), (56f, 43.5f), (56f, 68.5f) })
            Assert.Same(page, Press(page, x, y));

        // What is drawn there is still the page: the wheel, a drop and the inspector go by it.
        Assert.Same(page, HitTester.HitTest(page, new Point(45, 56)));
        small.ExtendsHitArea = false;
        Assert.Same(page, Press(page, 45, 56));
    }

    [Fact]
    public void OnlyTheShortSide_IsWidened()
    {
        var bar = At(BoxElement.New(), 50, 50, 6, 100).ExtendsHitArea();
        var page = Page(bar);

        Assert.Same(bar, Press(page, 42, 100));
        Assert.Same(page, Press(page, 40, 100));
        Assert.Same(page, Press(page, 53, 49));
    }

    [Fact]
    public void WhatTakesThePointerBesideIt_KeepsItsOwnBox()
    {
        foreach (var claim in new Action<BoxElement>[]
        {
            b => b.OnClick(_ => { }),
            b => b.OnPointerDown(_ => { }),
            b => b.On<PointerEnterEvent>(_ => { }),
            b => b.Tooltip("Beside"),
            b => b.Draggable = true,
            b => b.ZIndex(1),
            b => b.Position.Type = PositionType.Absolute,
        })
        {
            var small = Small();
            var beside = Plain(64, 40, 60, 40, Plain(64, 40, 30, 30));
            var page = Page(small, beside);
            Assert.Same(small, Press(page, 66, 56));
            claim(beside);
            Assert.Same(beside.Children[0], Press(page, 66, 56));
            Assert.Same(small, Press(page, 63.5f, 56));   // up to it
        }

        // The wheel, a key and the focus are no reason: a scroll view beside a splitter has all three.
        var other = Small();
        var pane = Plain(64, 40, 60, 40);
        pane.On<ScrollEvent>(_ => { });
        pane.On<KeyDownEvent>(_ => { });
        pane.IsFocusable = true;
        Assert.Same(other, Press(Page(other, pane), 66, 56));
    }

    [Fact]
    public void WhatItIsIn_GivesWayToIt()
    {
        var close = Small();
        var tab = Plain(20, 40, 100, 32, close).OnClick(_ => { });
        var page = Page(tab);

        Assert.Same(close, Press(page, 45, 56));
        Assert.Same(tab, Press(page, 43, 56));
        // At the tab's edge it reaches past it, onto a page that takes presses too.
        At(tab, 48, 40, 100, 32);
        page.OnClick(_ => { });
        Assert.Same(close, Press(page, 45, 56));
    }

    [Fact]
    public void BetweenTwo_TheNearerTakesIt()
    {
        Element first = Small(50, 50), second = Small(50, 68);
        var page = Page(first, second);

        Assert.Same(first, Press(page, 56, 64));
        Assert.Same(second, Press(page, 56, 66));
        // Its own box is its own, however near the other's centre.
        Assert.Same(second, Press(page, 56, 68.5f));
    }

    [Fact]
    public void AClip_EndsTheArea()
    {
        var small = Small();
        var clip = Plain(48, 40, 60, 60, small).Overflow(Overflow.Hidden);
        var page = Page(clip);

        Assert.Same(small, Press(page, 49, 56));
        Assert.Same(page, Press(page, 47, 56));
    }

    [Fact]
    public void InAScrollView_ItMovesWithTheContent_AndEndsAtTheEdge()
    {
        var small = Small(50, 150);
        var view = At(ScrollViewElement.New(), 0, 0, 200, 100);
        view.ReplaceChildren(Plain(0, 0, 200, 400, small));
        view.UpdateContentSize();
        view.ScrollOffsetY = 100;
        var page = Page(view);

        Assert.Equal(100, view.ScrollOffsetY);
        Assert.Same(small, Press(page, 45, 56));

        // One unit of it left under the top edge: it shows, so it is there to press.
        view.ScrollOffsetY = 161;
        Assert.Same(small, Press(page, 56, 4));
        // Gone past the edge: nothing of it shows, though its area would reach in.
        view.ScrollOffsetY = 163;
        Assert.NotSame(small, Press(page, 56, 2));
    }

    [Fact]
    public void ACoveredOne_TakesNothing()
    {
        // A cover that takes no press itself, over the element and not over the point.
        var small = Small();
        var cover = Plain(49, 49, 40, 40);
        cover.ZIndex(1);
        var page = Page(small, cover);

        Assert.Same(page, Press(page, 46, 56));
        cover.IsHitTestVisible = false;
        Assert.Same(small, Press(page, 46, 56));
    }

    [Fact]
    public void ATransform_ScalesTheArea()
    {
        var small = Small();
        var layer = Plain(0, 0, 112, 112, small);
        layer.Transform = new Transform2D(0f, 2f, 2f, 0f, 0f);   // round its centre, (56, 56): the element's too
        var page = Page(layer);

        Assert.Same(small, Press(page, 56 - 23, 56));
        Assert.NotSame(small, Press(page, 56 - 25, 56));
    }

    [Fact]
    public void OneThatIsNotThere_LeavesThePressToTheNext()
    {
        var small = Small();
        var hidden = Small(64, 50);
        hidden.IsHitTestVisible = false;
        var empty = Small(67, 57, 0);
        Assert.Same(small, Press(Page(small, hidden, empty), 66, 56));
    }

    [Fact]
    public void OutsideTheTree_NothingIsHit()
    {
        // A popup's content, with a small element at its edge.
        Assert.Null(Press(Plain(48, 48, 40, 40, Small()), 46, 56));
    }

    [Fact]
    public void ItIsFound_WhereverItJoinedTheTree()
    {
        var late = At(BoxElement.New(), 50, 50, 12, 12);
        var page = Page(Plain(10, 10, 150, 150, late));
        Assert.False(page.HasExtendedHitAreaBelow);
        late.ExtendsHitArea = true;                                  // set on a live element
        Assert.True(page.HasExtendedHitAreaBelow);
        Assert.Same(late, Press(page, 45, 56));

        var inner = Plain(10, 10, 150, 150);
        page = Page(inner);
        inner.AddChild(Small());                                     // joins a live tree
        Assert.Same(inner.Children[0], Press(page, 45, 56));

        page = Page();
        page.InsertChild(0, Plain(10, 10, 150, 150, Small()));       // with what it is in
        Assert.Same(page.Children[0].Children[0], Press(page, 45, 56));

        var live = At(BoxElement.New(), 50, 50, 12, 12);             // patched by a build
        page = Page(live);
        live.PatchFrom(BoxElement.New().ExtendsHitArea());
        Assert.True(live.ExtendsHitArea);
        Assert.Same(live, Press(page, 45, 56));
    }

    [Fact]
    public void Asking_AllocatesNothing()
    {
        var page = Page(Plain(10, 10, 150, 150, Small(), Small(50, 68), Small(90, 50)));
        Assert.NotNull(Press(page, 45, 56));
        Assert.Equal(0, Allocations.Least(() =>
        {
            for (int i = 0; i < 100; i++) Press(page, 45 + i % 3, 56);
        }));
    }
}
