using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Layout;

using Text = HultUI.Core.Builders.Text;

/// <summary>The layout from right to left: the mirror image of the one from left to right.</summary>
public class RightToLeftTests
{
    private static void Lay(Element root, float width = 500)
    {
        StyleResolver.Resolve(root);
        new LayoutEngine(new StubMeasureContext()).PerformLayout(root, width, 600);
    }

    private static T From<T>(T root) where T : Element { root.Inherited.LayoutDirection = LayoutDirection.Rtl; return root; }

    private static BoxElement Sized(float width = 50) => Box.New().Size(width, 10).FlexShrink(0);

    private static void At(float x, Element element) => Assert.Equal(x, element.Layout.AbsoluteBorderBox.X, 0.001f);

    // ──── What is written for left to right ────

    [Fact]
    public void ARow_StartsOnTheRight()
    {
        Element a = Sized(), b = Sized(70), c = Sized();
        Lay(From(Flex.Row(gap: 10).Width(400).Padding(new Thickness(0, 20, 0, 5)).Children(a, b, c)));
        At(400 - 5 - 50, a);
        At(400 - 5 - 50 - 10 - 70, b);
        At(400 - 5 - 50 - 10 - 70 - 10 - 50, c);
        // Its place along the line is from the start.
        Assert.Equal(60f, b.Layout.X);
    }

    [Fact]
    public void LeftIsTheSideALineStartsOn_ForPaddingMarginBorderAndPlace()
    {
        var (_, ltrInside, ltrPlaced) = Page(rtl: false);
        At(4 + 8 + 3, ltrInside);
        var (box, inside, placed) = Page(rtl: true);
        At(200, box);
        At(400 - 4 - 8 - 3 - 50, inside);
        At(400 - ltrPlaced.Layout.AbsoluteBorderBox.Right, placed);
        // As they are on screen.
        Assert.Equal(new Thickness(1, 8, 1, 2), box.Layout.Padding);
        Assert.Equal(new Thickness(0, 4, 0, 1), box.Layout.Border);
        Assert.Equal(new Thickness(0, 3, 0, 11), inside.Layout.Margin);

        static (Element Box, Element Inside, Element Placed) Page(bool rtl)
        {
            var inside = Sized().Margin(new Thickness(0, 11, 0, 3));
            var placed = Box.New().Size(20, 20);
            placed.Position.Type = PositionType.Absolute;
            placed.Position.Left = Dimension.Px(7);
            var box = Box.New().Width(200).Height(60).Padding(new Thickness(1, 2, 1, 8)).BorderWidth(new Thickness(0, 1, 0, 4))
                .Children(inside, placed);
            var page = Flex.Column(gap: 0).Width(400).AlignItems(AlignItems.FlexStart).Children(box);
            Lay(rtl ? From(page) : page);
            return (box, inside, placed);
        }
    }

    [Fact]
    public void APartFromLeftToRight_IsLaidOutSo_AndStandsWhereALineStarts()
    {
        Element a = Sized(), b = Sized();
        var island = Flex.Row(gap: 0).Width(200).Padding(new Thickness(0, 1, 0, 6)).Margin(new Thickness(0, 0, 0, 30)).Children(a, b);
        island.Inherited.LayoutDirection = LayoutDirection.Ltr;
        Lay(From(Flex.Row(gap: 0).Width(400).Children(island)));
        // Its own padding and children from left to right; its margin is on the side its parent's lines start.
        At(400 - 30 - 200, island);
        At(170 + 6, a);
        At(170 + 56, b);
        Assert.False(a.IsRightToLeft);
        Assert.True(island.Parent!.IsRightToLeft);
    }

    [Fact]
    public void TheDirection_IsInherited_AndChangesWhatIsLaidOut()
    {
        var inside = Sized();
        var root = Flex.Row(gap: 0).Width(400).Children(Flex.Row(gap: 0).FlexGrow(1).Children(inside));
        Lay(root);
        At(0, inside);
        root.Inherited.LayoutDirection = LayoutDirection.Rtl;
        root.MarkStyleDirty();
        Lay(root);
        At(350, inside);
        root.Inherited.LayoutDirection = null;
        root.MarkStyleDirty();
        Lay(root);
        At(0, inside);
    }

    [Fact]
    public void ABoxAsWideAsWhatItHolds_IsMirroredInTheWidthItGets()
    {
        Element a = Sized(), b = Sized(90);
        var fit = Flex.Column(gap: 0).AlignItems(AlignItems.FlexStart).Children(a, b);
        Lay(From(Flex.Row(gap: 0).Width(400).Children(fit)));
        Assert.Equal(90f, fit.Layout.Width);
        At(310, fit);
        At(350, a);
        At(310, b);
    }

    // ──── What text says of its own ────

    [Fact]
    public void Text_TakesItsDirectionFromItsLetters_UnlessTheAppSaysOne()
    {
        Element own = Text.New("one"), said = Text.New("two").TextDirection(TextDirection.Ltr), island = Box.New().Children(Text.New("three"));
        island.Inherited.LayoutDirection = LayoutDirection.Ltr;
        var root = From(Flex.Column().Children(own, said, island));
        Lay(root);
        Assert.Equal(TextDirection.AnyRtl, own.ResolvedInherited.TextDirection);
        Assert.Equal(TextDirection.Ltr, said.ResolvedInherited.TextDirection);
        Assert.Equal(TextDirection.Ltr, island.Children[0].ResolvedInherited.TextDirection);
        root.Inherited.TextDirection = TextDirection.Auto;
        root.MarkStyleDirty();
        Lay(root);
        Assert.Equal(TextDirection.Auto, own.ResolvedInherited.TextDirection);
    }

    /// <summary>A size or a path lines up with the Hebrew round it. Left and right of a text are said of the
    /// screen: start and end are there to follow the line.</summary>
    [Theory]
    [InlineData(TextAlign.Start, 1f)] [InlineData(TextAlign.Center, 0.5f)] [InlineData(TextAlign.End, 0f)]
    [InlineData(TextAlign.Left, 0f)] [InlineData(TextAlign.Right, 1f)]
    public void Text_StartsWhereTheLayoutsLinesDo_WhateverItsLetters(TextAlign align, float factor)
    {
        Assert.Equal(factor, TextAlignment.Factor(align, rtlParagraph: false, LayoutDirection.Rtl));
        Assert.Equal(factor, TextAlignment.Factor(align, rtlParagraph: true, LayoutDirection.Rtl));
    }

    // ──── Any page ────

    private static T Pick<T>(Random r, params T[] of) => of[r.Next(of.Length)];
    private static Thickness Sides(Random r) => r.Next(3) == 0 ? default : new Thickness(r.Next(9), r.Next(9), r.Next(9), r.Next(9));

    /// <summary>Any tree of rows, columns, wrapping ones, grids and things placed by hand, with text and boxes
    /// in them; with <paramref name="islands"/>, parts that go their own way.</summary>
    private static Element Any(Random r, int depth, bool islands)
    {
        if (depth == 0 || r.Next(4) == 0)
        {
            Element leaf = r.Next(2) == 0
                ? Text.New(string.Join(' ', Enumerable.Range(0, r.Next(1, 7)).Select(_ => new string('a', r.Next(1, 8)))))
                : Box.New().Size(r.Next(5, 60), r.Next(5, 40));
            leaf.Box.Margin = Sides(r);
            leaf.Box.Padding = Sides(r);
            InIts(r, leaf);
            return leaf;
        }
        var e = Box.New();
        e.Box.Margin = Sides(r);
        e.Box.Padding = Sides(r);
        e.Box.BorderWidth = Sides(r);
        bool grid = r.Next(5) == 0;
        if (grid)
        {
            e.Grid.ColumnTemplate = Enumerable.Range(0, r.Next(1, 4))
                .Select(_ => Pick(r, GridTrack.Auto, GridTrack.Fr(1), GridTrack.Fixed(r.Next(20, 80)))).ToArray();
            e.Grid.ColumnGap = r.Next(10);
            e.Grid.JustifyItems = Pick(r, JustifyItems.Start, JustifyItems.End, JustifyItems.Center, JustifyItems.Stretch);
        }
        e.Flex.Direction = Pick(r, FlexDirection.Row, FlexDirection.Row, FlexDirection.Column, FlexDirection.Column,
            FlexDirection.RowReverse, FlexDirection.ColumnReverse);
        e.Flex.Wrap = Pick(r, FlexWrap.NoWrap, FlexWrap.NoWrap, FlexWrap.Wrap, FlexWrap.WrapReverse);
        e.Flex.JustifyContent = (JustifyContent)r.Next(6);
        e.Flex.AlignItems = (AlignItems)r.Next(5);
        e.Flex.AlignContent = (AlignContent)r.Next(6);
        e.Flex.Gap = r.Next(12);
        if (r.Next(3) == 0) e.Box.Width = Pick(r, Dimension.Px(r.Next(40, 300)), Dimension.Percent(r.Next(20, 100)));
        if (r.Next(4) == 0) e.Box.MaxWidth = Dimension.Px(r.Next(40, 300));
        if (r.Next(4) == 0) e.Box.MinWidth = Dimension.Px(r.Next(10, 200));
        InIts(r, e);
        if (islands && r.Next(6) == 0) e.Inherited.LayoutDirection = Pick(r, LayoutDirection.Ltr, LayoutDirection.Rtl);
        for (int i = 0, n = r.Next(1, 5); i < n; i++)
        {
            var child = Any(r, depth - 1, islands);
            if (grid)
            {
                child.GridItem.Column = r.Next(3);
                child.GridItem.Row = i;
                child.GridItem.JustifySelf = (JustifySelf)r.Next(5);
            }
            e.AddChild(child);
        }
        return e;
    }

    private static void InIts(Random r, Element e)
    {
        if (r.Next(3) == 0) e.Flex.FlexGrow = r.Next(3);
        if (r.Next(3) == 0) e.Flex.AlignSelf = (AlignSelf)r.Next(6);
        if (r.Next(8) != 0) return;
        e.Position.Type = PositionType.Absolute;
        if (r.Next(2) == 0) e.Position.Left = Dimension.Px(r.Next(-5, 40));
        if (r.Next(2) == 0) e.Position.Right = Dimension.Px(r.Next(-5, 40));
    }

    private static List<Element> Flat(Element root)
    {
        var all = new List<Element>();
        Take(root);
        return all;
        void Take(Element e) { all.Add(e); foreach (var child in e.Children) Take(child); }
    }

    /// <summary>Two thousand trees, each laid out both ways.</summary>
    [Fact]
    public void AnyPage_IsTheMirrorImage()
    {
        for (int seed = 0; seed < 2000; seed++)
        {
            Element a = Any(new Random(seed), 4, false), b = From(Any(new Random(seed), 4, false));
            Lay(a);
            Lay(b);
            List<Element> ltr = Flat(a), rtl = Flat(b);
            // Round the middle of the root, whose own place is the caller's.
            float axis = a.Layout.AbsoluteX + a.Layout.Width + b.Layout.AbsoluteX;
            for (int i = 0; i < ltr.Count; i++)
            {
                LayoutResult x = ltr[i].Layout, y = rtl[i].Layout;
                Assert.True(MathF.Abs(axis - x.AbsoluteX - x.Width - y.AbsoluteX) < 0.02f && x.Width == y.Width && x.Height == y.Height
                    && MathF.Abs(x.AbsoluteY - y.AbsoluteY) < 0.001f, $"tree {seed}, element {i}: {x.AbsoluteBorderBox} and {y.AbsoluteBorderBox}, axis {axis}");
                Assert.Equal(x.Padding.In(LayoutDirection.Rtl), y.Padding);
            }
        }
    }

    /// <summary>A page that is laid out again after a change, with what the engine kept of the time before, is
    /// what a fresh one of it is: a width, a margin, a part's direction, another window.</summary>
    [Fact]
    public void AChange_LaidOutAgain_IsWhatAFreshLayoutGives()
    {
        for (int seed = 0; seed < 2000; seed++)
        {
            Element kept = From(Any(new Random(seed), 4, true)), fresh = From(Any(new Random(seed), 4, true));
            Lay(kept);
            List<Element> k = Flat(kept), f = Flat(fresh);
            var r = new Random(seed ^ 0x5555);
            int at = r.Next(k.Count), what = r.Next(4), v = r.Next(5, 90);
            float width = Pick(r, 500f, 430f, 610f);
            Change(k[at]);
            if (what == 2) k[at].MarkStyleDirty();
            k[at].MarkLayoutDirty();
            Change(f[at]);
            Lay(kept, width);
            Lay(fresh, width);
            for (int i = 0; i < k.Count; i++)
            {
                LayoutResult x = k[i].Layout, y = f[i].Layout;
                Assert.True(MathF.Abs(x.AbsoluteX - y.AbsoluteX) < 0.02f && MathF.Abs(x.AbsoluteY - y.AbsoluteY) < 0.02f
                    && x.Width == y.Width && x.Height == y.Height && x.Padding == y.Padding && x.Margin == y.Margin,
                    $"tree {seed}, change {what} of element {at}, element {i}: kept {x}, fresh {y}");
            }

            void Change(Element e)
            {
                if (what == 0) e.Box.Width = Dimension.Px(v);
                else if (what == 1) e.Box.Margin = new Thickness(1, v / 4, 2, 3);
                else if (what == 2) e.Inherited.LayoutDirection = LayoutDirection.Ltr;
            }
        }
    }
}
