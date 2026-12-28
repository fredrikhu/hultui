using HultUI.Core.Primitives;
using HultUI.Diagrams.Edges;
using HultUI.Diagrams.Layout;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>The view, the skeleton, placement, routing and edge hit testing, without a window.</summary>
public sealed class PlacementTests
{
    private static DiagramSizes Sizes(DiagramView view, float w = 100, float h = 30) =>
        new(view.Nodes.ToDictionary(n => n.Id, _ => new Size(w, h)),
            view.Containers.ToDictionary(c => c.Id, c => new Size(c.Title.Length * 7, 16)));

    /// <summary>Two namespaces in an assembly, a third at the top, edges inside and across.</summary>
    internal static DiagramView Sample() => new(
        [
            new("core.Element", "Element", "core"), new("core.Box", "Box", "core"), new("core.Text", "Text", "core"),
            new("core.Theme", "Theme", "core"), new("core.Color", "Color", "core"),
            new("layout.Engine", "LayoutEngine", "layout"), new("layout.Flex", "Flex", "layout"),
            new("app.Window", "Window", "app"), new("app.Main", "Program", "app"),
            new("Lonely", "Lonely"),
        ],
        [new("asm", "HultUI.Core"), new("core", "HultUI.Core.Elements", "asm"), new("layout", "HultUI.Core.Layout", "asm"), new("app", "App")],
        [
            new("core.Box", "core.Element", 12), new("core.Text", "core.Element", 9), new("core.Element", "core.Theme", 4),
            new("core.Theme", "core.Color", 20), new("core.Box", "core.Color", 3),
            new("layout.Engine", "core.Element", 30), new("layout.Flex", "layout.Engine", 5),
            new("app.Window", "layout.Engine", 2), new("app.Window", "core.Box", 7), new("app.Main", "app.Window", 1),
        ]);

    // ── The view ──

    [Fact]
    public void AView_AddsEdgesBetweenTheSameNodes_AndDropsOnesToThemselves()
    {
        var view = new DiagramView([new("a", "A"), new("b", "B")], null,
            [new("a", "b", 2), new("a", "a", 5), new("a", "b", 3) { Tag = "second" }, new("b", "a")]);
        Assert.Equal(2, view.Edges.Count);
        Assert.Equal(5, view.Edges[0].Count);
        Assert.Equal(("b", "a"), (view.Edges[1].From, view.Edges[1].To));
    }

    [Fact]
    public void AView_RefusesWhatItCannotDraw()
    {
        Assert.Throws<ArgumentException>(() => new DiagramView([new("a", "A", "nowhere")]));
        Assert.Throws<ArgumentException>(() => new DiagramView([new("a", "A"), new("a", "B")]));
        Assert.Throws<ArgumentException>(() => new DiagramView([new("x", "X")], [new("x", "X")]));
        Assert.Throws<ArgumentException>(() => new DiagramView([], [new("p", "P", "q"), new("q", "Q", "p")]));
        Assert.Throws<ArgumentException>(() => new DiagramView([new("a", "A")], null, [new("a", "b")]));
    }

    [Fact]
    public void AViewBuiltAgain_HasTheSameShape()
    {
        Assert.True(Sample().SameShape(Sample()));
        var other = new DiagramView(Sample().Nodes, Sample().Containers, Sample().Edges.Skip(1));
        Assert.False(Sample().SameShape(other));
    }

    // ── The skeleton ──

    [Fact]
    public void TheSkeleton_DropsAShortcut_AndKeepsACycleWhole()
    {
        // a → b → c, and a → c; then a cycle c → d → e → c.
        var edges = new (int, int, int)[] { (0, 1, 1), (1, 2, 1), (0, 2, 9), (2, 3, 1), (3, 4, 1), (4, 2, 1) };
        var keep = Skeleton.Of(5, edges, strongest: 0);
        Assert.Equal([true, true, false, true, true, true], keep);
    }

    [Fact]
    public void TheSkeleton_KeepsEachNodesHeaviestEdges()
    {
        // Node 0 calls four others, none through another.
        var edges = new (int, int, int)[] { (0, 1, 1), (0, 2, 7), (0, 3, 3), (0, 4, 7) };
        Assert.Equal([false, true, false, true], Skeleton.Of(5, edges, strongest: 2));
        Assert.Equal([false, true, false, false], Skeleton.Of(5, edges, strongest: 1));
    }

    [Fact]
    public void TheSkeleton_OfALongChain_DoesNotOverflowTheStack()
    {
        const int n = 20_000;
        var edges = Enumerable.Range(0, n - 1).Select(i => (i, i + 1, 1)).Append((n - 1, 0, 1)).ToArray();
        var keep = Skeleton.Of(n, edges, strongest: 2);
        Assert.All(keep, Assert.True); // one cycle: all of it stays
    }

    // ── Placement ──

    [Fact]
    public void Placement_PutsEveryNodeInItsContainer_AndNothingOnAnythingElse()
    {
        var view = Sample();
        var layout = new LayeredPlacement().Place(view, Sizes(view));

        foreach (var n in view.Nodes)
        {
            var r = layout.Nodes[n.Id];
            Assert.Equal(new Size(100, 30), new Size(r.Width, r.Height));
            if (n.Container is { } c) Assert.True(Inside(r, layout.Containers[c]), $"{n.Id} is outside {c}");
            Assert.True(Inside(r, new Rect(0, 0, layout.Size.Width, layout.Size.Height)));
        }
        foreach (var c in view.Containers)
        {
            if (c.Parent is { } p) Assert.True(Inside(layout.Containers[c.Id], layout.Containers[p]), $"{c.Id} is outside {p}");
            Assert.True(Inside(layout.Titles[c.Id], layout.Containers[c.Id]));
        }

        // Siblings never overlap: nodes with nodes, frames with frames and nodes.
        var boxes = view.Nodes.Select(n => (n.Id, Parent: n.Container, Box: layout.Nodes[n.Id]))
            .Concat(view.Containers.Select(c => (c.Id, c.Parent, Box: layout.Containers[c.Id]))).ToList();
        foreach (var a in boxes)
            foreach (var b in boxes)
                if (a.Id != b.Id && a.Parent == b.Parent)
                    Assert.False(Overlap(a.Box, b.Box), $"{a.Id} overlaps {b.Id}");
    }

    [Fact]
    public void Placement_PutsCallersAboveWhatTheyCall()
    {
        var view = Sample();
        var layout = new LayeredPlacement().Place(view, Sizes(view));
        // Inside HultUI.Core.Elements: Box and Text use Element, Element uses Theme, Theme uses Color.
        Assert.True(layout.Nodes["core.Box"].Y < layout.Nodes["core.Element"].Y);
        Assert.True(layout.Nodes["core.Element"].Y < layout.Nodes["core.Theme"].Y);
        Assert.True(layout.Nodes["core.Theme"].Y < layout.Nodes["core.Color"].Y);
        // Across containers: the layout namespace uses the elements one, so sits above it.
        Assert.True(layout.Containers["layout"].Y < layout.Containers["core"].Y);
    }

    [Fact]
    public void Placement_PacksUnconnectedNodesInRows_ByName()
    {
        var names = new[] { "Delta", "alpha", "Charlie", "bravo", "Echo", "foxtrot", "Golf", "hotel" };
        var view = new DiagramView(names.Select(n => new DiagramNode(n, n)));
        var layout = new LayeredPlacement().Place(view, Sizes(view));
        var order = view.Nodes.OrderBy(n => layout.Nodes[n.Id].Y).ThenBy(n => layout.Nodes[n.Id].X).Select(n => n.Label);
        Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), order);
        // A block, not a line: more than one row, and wider than tall at most by the aim.
        int rows = view.Nodes.Select(n => layout.Nodes[n.Id].Y).Distinct().Count();
        Assert.InRange(rows, 2, 4);
    }

    [Fact]
    public void Placement_IsTheSameEveryTime()
    {
        var view = Sample();
        var a = new LayeredPlacement().Place(view, Sizes(view));
        var b = new LayeredPlacement().Place(Sample(), Sizes(view));
        Assert.Equal(a.Size, b.Size);
        foreach (var n in view.Nodes) Assert.Equal(a.Nodes[n.Id], b.Nodes[n.Id]);
        foreach (var c in view.Containers) Assert.Equal(a.Containers[c.Id], b.Containers[c.Id]);
    }

    [Fact]
    public void AContainer_IsAtLeastAsWideAsItsTitle()
    {
        var view = new DiagramView([new("a", "A", "c")], [new("c", "A very long namespace name indeed")]);
        var sizes = new DiagramSizes(new Dictionary<string, Size> { ["a"] = new(40, 20) }, new Dictionary<string, Size> { ["c"] = new(300, 16) });
        var layout = new LayeredPlacement().Place(view, sizes);
        Assert.True(layout.Containers["c"].Width >= 300 + 24);
        // The node sits in the middle of the frame's width.
        var frame = layout.Containers["c"];
        var node = layout.Nodes["a"];
        Assert.Equal(frame.X + frame.Width / 2, node.X + node.Width / 2, 1);
    }

    [Fact]
    public void AnEmptyView_PlacesNothing()
    {
        var layout = new LayeredPlacement().Place(DiagramView.Empty, Sizes(DiagramView.Empty));
        Assert.Empty(layout.Nodes);
        Assert.Equal(Size.Zero, layout.Size);
    }

    [Fact]
    public void EdgesBetweenContainers_AreThinnedToASkeleton_EdgesBetweenNodesAreNot()
    {
        // Items 0–3 are nodes, 10–13 containers.
        var nodes = new Dictionary<(int, int), int> { [(0, 1)] = 1, [(1, 2)] = 1, [(0, 2)] = 1, [(0, 3)] = 1, [(3, 0)] = 1 };
        Assert.Equal(nodes.Keys.ToHashSet(), LayeredPlacement.Thinned(nodes, 10, 2));

        // Four namespaces, each using every other: each keeps its two heaviest.
        var all = new Dictionary<(int, int), int>();
        for (int a = 10; a < 14; a++)
            for (int b = 10; b < 14; b++)
                if (a != b) all[(a, b)] = 1 + (a * 7 + b * 3) % 11;
        var kept = LayeredPlacement.Thinned(all, 10, 2);
        for (int a = 10; a < 14; a++)
        {
            var heaviest = all.Where(e => e.Key.Item1 == a).OrderByDescending(e => e.Value).Take(2).Select(e => e.Key);
            Assert.Equal(heaviest.ToHashSet(), kept.Where(e => e.Item1 == a).ToHashSet());
        }

        // No cycle: a reference already reached through another goes.
        var chain = new Dictionary<(int, int), int> { [(10, 11)] = 5, [(11, 12)] = 5, [(10, 12)] = 9, [(3, 10)] = 1 };
        Assert.Equal([(10, 11), (11, 12), (3, 10)], LayeredPlacement.Thinned(chain, 10, 2));
    }

    // ── Edges ──

    [Fact]
    public void RoutedEdges_RunFromBorderToBorder_AroundTheOtherBoxes()
    {
        var view = Sample();
        var layout = new LayeredPlacement().Place(view, Sizes(view));
        var routes = EdgeRouter.Route(view, layout);
        Assert.Equal(view.Edges.Count, routes.Length);
        for (int i = 0; i < routes.Length; i++)
        {
            var e = view.Edges[i];
            var from = layout.Nodes[e.From];
            var to = layout.Nodes[e.To];
            var route = routes[i];
            Assert.True(Near(route.Points[0], from, 2), $"{e.From} → {e.To} starts away from its source");
            Assert.True(Near(route.Tip, to, 2), $"{e.From} → {e.To} ends away from its target");
            // Through no other node (a little slack at the corners MSAGL rounds).
            foreach (var n in view.Nodes)
            {
                if (n.Id == e.From || n.Id == e.To) continue;
                var r = Shrink(layout.Nodes[n.Id], 3);
                Assert.DoesNotContain(route.Points, p => r.Contains(p));
            }
        }
    }

    [Fact]
    public void StraightEdges_StopAtTheBoxes()
    {
        var view = new DiagramView([new("a", "A"), new("b", "B")], null, [new("a", "b")]);
        var layout = new DiagramLayout(
            new Dictionary<string, Rect> { ["a"] = new(0, 0, 100, 40), ["b"] = new(300, 0, 100, 40) },
            new Dictionary<string, Rect>(), new Dictionary<string, Rect>(), new Size(400, 40), [true]);
        var route = EdgeRouter.Straight(view, layout)[0];
        Assert.Equal(new Point(100, 20), route.Points[0]);
        Assert.Equal(new Point(300, 20), route.Tip);
        Assert.Equal(300 - EdgeRouter.ArrowLength, route.Tail.X, 3);
    }

    [Fact]
    public void TheEdgeIndex_FindsTheNearestLine_WithinReach()
    {
        RoutedEdge Line(float y) => new(new HultUI.Core.Rendering.CanvasPath(), [new(0, y), new(500, y)], new(500, y), new(492, y));
        var index = new EdgeIndex([Line(100), Line(108), Line(400)], reach: 6);
        Assert.Equal(0, index.At(new Point(250, 102), 6));
        Assert.Equal(1, index.At(new Point(250, 106), 6));
        Assert.Equal(2, index.At(new Point(10, 397), 6));
        Assert.Equal(-1, index.At(new Point(250, 300), 6));
        Assert.Equal(-1, index.At(new Point(250, 102), 1)); // within what the caller asks, not only the reach
    }

    private static bool Inside(Rect inner, Rect outer) =>
        inner.X >= outer.X - 0.01f && inner.Y >= outer.Y - 0.01f && inner.Right <= outer.Right + 0.01f && inner.Bottom <= outer.Bottom + 0.01f;

    private static bool Overlap(Rect a, Rect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static bool Near(Point p, Rect r, float d) => p.X >= r.X - d && p.X <= r.Right + d && p.Y >= r.Y - d && p.Y <= r.Bottom + d;

    private static Rect Shrink(Rect r, float d) => new(r.X + d, r.Y + d, r.Width - 2 * d, r.Height - 2 * d);
}
