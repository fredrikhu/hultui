using HultUI.Core.Primitives;
using HultUI.Diagrams.Layout;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// <see cref="LayeredPlacement.Update"/>: a collapse or an expand changes the layout in place
/// (DIAGRAMS.md §4, steps 2 and 3), so everything outside the containers around the change keeps its
/// place, and what is next to it moves along its band.
/// </summary>
public sealed class StableUpdateTests
{
    private static readonly LayeredPlacement Placement = new();

    private static DiagramSizes Sizes(DiagramView view, Func<string, Size>? node = null) =>
        new(view.Nodes.ToDictionary(n => n.Id, n => node?.Invoke(n.Id) ?? new Size(100, 30)),
            view.Containers.ToDictionary(c => c.Id, c => new Size(c.Title.Length * 7, 16)));

    /// <summary><paramref name="view"/> with container <paramref name="id"/> drawn as one node in its
    /// place, its references summed onto it, as Lattice collapses a namespace.</summary>
    internal static DiagramView Collapse(DiagramView view, string id)
    {
        var c = view.Container(id)!;
        bool In(string? x) { for (; x is not null; x = view.Container(x)?.Parent) if (x == id) return true; return false; }
        string Of(string node) => In(view.Node(node)!.Container) ? id : node;
        var nodes = view.Nodes.Where(n => !In(n.Container)).Append(new DiagramNode(id, c.Title, c.Parent));
        var containers = view.Containers.Where(x => x.Id != id && !In(x.Parent));
        var edges = view.Edges.Select(e => new DiagramEdge(Of(e.From), Of(e.To), e.Count));
        return new DiagramView(nodes, containers, edges);
    }

    private static IEnumerable<string> Outside(DiagramView view, string id)
    {
        bool In(string? x) { for (; x is not null; x = view.Container(x)?.Parent) if (x == id) return true; return false; }
        return view.Nodes.Where(n => n.Id != id && !In(n.Container)).Select(n => n.Id)
            .Concat(view.Containers.Where(c => c.Id != id && !In(c.Parent)).Select(c => c.Id));
    }

    private static Rect Box(DiagramLayout l, string id) => l.Nodes.TryGetValue(id, out var r) ? r : l.Containers[id];

    [Fact]
    public void ACollapse_KeepsWhatIsAboveIt_AndClosesTheGapBelow()
    {
        var full = PlacementTests.Sample();
        var before = Placement.Place(full, Sizes(full));
        var collapsed = Collapse(full, "layout");
        var after = Placement.Update(full, before, collapsed, Sizes(collapsed));

        Assert.NotNull(after);
        // The node is where the frame's top left was, and the frame around it no taller than it needs.
        Assert.Equal(before.Containers["layout"].TopLeft(), after.Nodes["layout"].TopLeft());
        Assert.True(after.Containers["asm"].Height < before.Containers["asm"].Height);
        // The assembly is the only thing that changed size at the top: what is above it stays,
        // and what is below it moves up by as much as it shrank.
        float shrank = before.Containers["asm"].Height - after.Containers["asm"].Height;
        foreach (var id in new[] { "app", "app.Window", "app.Main" }) Assert.Equal(Box(before, id), Box(after, id));
        Assert.Equal(before.Containers["asm"].TopLeft(), after.Containers["asm"].TopLeft());
        Assert.Equal(before.Nodes["Lonely"].Y - shrank, after.Nodes["Lonely"].Y, 0.01f);
        // The namespace below the collapsed one moved up with what is in it, all by the same amount.
        float dy = before.Containers["core"].Y - after.Containers["core"].Y;
        Assert.True(dy > 0);
        foreach (var n in full.Nodes.Where(n => n.Container == "core"))
            Assert.Equal(new Point(before.Nodes[n.Id].X, before.Nodes[n.Id].Y - dy), after.Nodes[n.Id].TopLeft());
        AssertPlaced(collapsed, after);
    }

    [Fact]
    public void AnExpand_GrowsFromTheNodesTopLeft_AndMovesTheRestApart()
    {
        var full = PlacementTests.Sample();
        var collapsed = Collapse(full, "layout");
        var before = Placement.Place(collapsed, Sizes(collapsed));
        var after = Placement.Update(collapsed, before, full, Sizes(full));

        Assert.NotNull(after);
        Assert.Equal(before.Nodes["layout"].TopLeft(), after.Containers["layout"].TopLeft());
        Assert.True(after.Containers["layout"].Height > before.Nodes["layout"].Height);
        foreach (var id in new[] { "app", "app.Window", "app.Main" }) Assert.Equal(Box(before, id), Box(after, id));
        Assert.True(after.Containers["core"].Y > before.Containers["core"].Y);
        AssertPlaced(full, after);
    }

    [Fact]
    public void CollapsingAndExpandingAgain_PutsEverythingElseBack()
    {
        var full = PlacementTests.Sample();
        var first = Placement.Place(full, Sizes(full));
        var collapsed = Collapse(full, "layout");
        var shut = Placement.Update(full, first, collapsed, Sizes(collapsed))!;
        var open = Placement.Update(collapsed, shut, full, Sizes(full))!;

        foreach (var id in Outside(full, "layout")) Assert.Equal(Box(first, id), Box(open, id));
        Assert.Equal(first.Size, open.Size);
    }

    [Fact]
    public void ANodeThatGrows_PushesWhatIsAfterItInItsRow_AndNothingElse()
    {
        // Unconnected nodes are packed in rows by name.
        var view = new DiagramView(
            Enumerable.Range(0, 9).Select(i => new DiagramNode($"n{i}", $"Node {i}", "box")),
            [new DiagramContainer("box", "Box"), new DiagramContainer("other", "Other")]);
        view = new DiagramView(view.Nodes.Append(new DiagramNode("x", "X", "other")), view.Containers);
        var before = Placement.Place(view, Sizes(view));
        var row = view.Nodes.Where(n => n.Container == "box" && before.Nodes[n.Id].Y == before.Nodes["n0"].Y)
            .OrderBy(n => before.Nodes[n.Id].X).Select(n => n.Id).ToList();
        Assert.True(row.Count >= 2, "the first row has room for two");
        string grown = row[0];

        var after = Placement.Update(view, before, view, Sizes(view, id => id == grown ? new Size(160, 30) : new Size(100, 30)));

        Assert.NotNull(after);
        Assert.Equal(160, after.Nodes[grown].Width);
        Assert.Equal(before.Nodes[row[1]].X + 60, after.Nodes[row[1]].X, 0.01f);
        foreach (var n in view.Nodes.Where(n => n.Container == "box" && !row.Contains(n.Id)))
            Assert.Equal(before.Nodes[n.Id], after.Nodes[n.Id]);
        AssertPlaced(view, after);
    }

    [Fact]
    public void EdgesAlone_KeepEveryPlace()
    {
        var full = PlacementTests.Sample();
        var before = Placement.Place(full, Sizes(full));
        var fewer = new DiagramView(full.Nodes, full.Containers, full.Edges.Where(e => e.Count > 4));

        var after = Placement.Update(full, before, fewer, Sizes(fewer));

        Assert.NotNull(after);
        foreach (var n in full.Nodes) Assert.Equal(before.Nodes[n.Id], after.Nodes[n.Id]);
        foreach (var c in full.Containers) Assert.Equal(before.Containers[c.Id], after.Containers[c.Id]);
        Assert.Equal(fewer.Edges.Count, after.Skeleton.Count);
    }

    [Fact]
    public void AnythingElse_IsLeftToAWholePlacement()
    {
        var full = PlacementTests.Sample();
        var before = Placement.Place(full, Sizes(full));
        var added = new DiagramView(full.Nodes.Append(new DiagramNode("new", "New", "core")), full.Containers, full.Edges);
        var moved = new DiagramView(full.Nodes.Select(n => n.Id == "core.Box" ? n with { Container = "layout" } : n), full.Containers, full.Edges);

        Assert.Null(Placement.Update(full, before, added, Sizes(added)));
        Assert.Null(Placement.Update(full, before, moved, Sizes(moved)));
    }

    /// <summary>Every box inside its container's, and no two side by side overlapping.</summary>
    private static void AssertPlaced(DiagramView view, DiagramLayout layout)
    {
        var items = view.Nodes.Select(n => (n.Id, Parent: n.Container, Box: layout.Nodes[n.Id]))
            .Concat(view.Containers.Select(c => (c.Id, Parent: c.Parent, Box: layout.Containers[c.Id]))).ToList();
        foreach (var (id, parent, box) in items)
        {
            if (parent is not null)
            {
                var outer = layout.Containers[parent];
                Assert.True(box.X >= outer.X && box.Y >= outer.Y && box.Right <= outer.Right + 0.01f && box.Bottom <= outer.Bottom + 0.01f,
                    $"{id} {box} is not inside {parent} {outer}");
            }
            foreach (var (other, otherParent, otherBox) in items)
                if (string.CompareOrdinal(id, other) < 0 && parent == otherParent)
                    Assert.False(box.X < otherBox.Right && otherBox.X < box.Right && box.Y < otherBox.Bottom && otherBox.Y < box.Bottom,
                        $"{id} {box} overlaps {other} {otherBox}");
        }
    }
}
