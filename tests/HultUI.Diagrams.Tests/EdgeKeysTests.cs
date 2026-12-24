using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Headless;
using HultUI.Themes;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// One edge at a time by key (DIAGRAMS.md §8, plan 25 step 3.5b): Shift and an arrow go through the
/// focused node's edges, each a link a reader tells with its other end, Enter follows it and Escape goes
/// back to the node.
/// </summary>
public sealed class EdgeKeysTests
{
    /// <summary>The sample with the focus on <paramref name="node"/>, reached as the keys reach one.</summary>
    private sealed class Fixture : IDisposable
    {
        public HeadlessSession Session { get; }
        public SurfaceTests.Scene Scene { get; }
        public DiagramSurfaceElement Surface { get; }

        public Fixture(string node = "layout.Engine", bool motion = false, Theme? theme = null, int width = 900, int height = 600)
        {
            (Session, Scene, Surface) = SurfaceTests.Host(width, height, theme: theme, buttons: false, motion: motion);
            Host(node).Focus();
            Scene.Selected = node;
            Scene.Rebuild();
            Session.PumpFrame();
        }

        public Element Host(string node) => Surface.NodeElement(node)!.Parent!;

        public Element? Focused => Session.Window.Window.FocusedElement;

        /// <summary>The focused node's id, or the edge with the focus as a reader has it.</summary>
        public string? At => Focused switch
        {
            ItemHost h => h.ItemId,
            FrameElement f => f.ContainerId,
            EdgeStop => Told,
            _ => null,
        };

        /// <summary>Name and description of what has the focus, from the tree a reader reads.</summary>
        public string? Told
        {
            get
            {
                var node = Session.Window.AccessibilityTree.Descendants().SingleOrDefault(n => n.IsFocused);
                return node is null ? null : $"{node.Role} {node.Name} | {node.Description}";
            }
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Session.Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public void Next() => Press(KeyCode.Right, KeyModifiers.Shift);

        public void Previous() => Press(KeyCode.Left, KeyModifiers.Shift);

        public int Stops => Surface.ContentElement.DescendantsAndSelf().Count(e => e is EdgeStop);

        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void ShiftAndAnArrow_GoThroughTheNodesEdges_InTheOrderOfItsDescription()
    {
        using var f = new Fixture();
        Assert.Equal("ListItem LayoutEngine | To: Element, 30. From: Flex, 5; Window, 2.", f.Told);

        f.Next();
        Assert.Equal("Link To Element, 30 | Edge 1 of 3.", f.At);
        f.Press(KeyCode.Down, KeyModifiers.Shift);
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);
        f.Next();
        Assert.Equal("Link From Window, 2 | Edge 3 of 3.", f.At);
        f.Next();
        Assert.Equal("Link To Element, 30 | Edge 1 of 3.", f.At);
        f.Press(KeyCode.Up, KeyModifiers.Shift);
        Assert.Equal("Link From Window, 2 | Edge 3 of 3.", f.At);
        f.Previous();
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);

        // One at a time, in the tree too.
        Assert.Equal(1, f.Stops);
    }

    [Fact]
    public void ThePreviousEdge_FromTheNode_IsItsLast()
    {
        using var f = new Fixture();
        f.Previous();
        Assert.Equal("Link From Window, 2 | Edge 3 of 3.", f.At);
    }

    [Fact]
    public void TheEdgeTheKeysAreOn_IsDrawnOverTheRest_AndNothingMoves()
    {
        using var f = new Fixture();
        var theme = new DiagramTheme();
        var offset = f.Surface.Camera.Offset;
        var box = f.Surface.NodeElement("layout.Engine")!.WindowBorderBox;
        Assert.Equal("layout.Engine", f.Surface.HighlightedNode);

        f.Next();

        Assert.Equal(("layout.Engine", "core.Element"), f.Surface.HighlightedEdge);
        Assert.Null(f.Surface.HighlightedNode);
        Assert.True(f.Surface.IsHighlighted(new DiagramEdge("layout.Engine", "core.Element")));
        Assert.False(f.Surface.IsHighlighted(new DiagramEdge("layout.Flex", "layout.Engine")));
        Assert.Equal(1, f.Surface.NodeOpacity("core.Element"));
        Assert.Equal(1, f.Surface.NodeOpacity("layout.Engine"));
        Assert.Equal(theme.DimmedNodeOpacity, f.Surface.NodeOpacity("layout.Flex"));
        Assert.Equal("layout.Engine", f.Scene.Selected);
        Assert.Equal(offset, f.Surface.Camera.Offset);
        Assert.Equal(box, f.Surface.NodeElement("layout.Engine")!.WindowBorderBox);

        // Away from the diagram, the node has its edges again.
        f.Session.Window.Window.FocusedElement!.Parent!.Focus();
        f.Session.PumpFrame();
        Assert.Null(f.Surface.HighlightedEdge);
        Assert.Equal("layout.Engine", f.Surface.HighlightedNode);
        Assert.Equal(1, f.Surface.NodeOpacity("layout.Flex"));
        Assert.Equal(0, f.Stops);
    }

    /// <summary>A node with one edge has it lit already: the ring along the line is what says the focus is
    /// on it now (WCAG 2.4.7), in a diagram zoomed far out to fit as well.</summary>
    [Theory]
    [InlineData(900, 600)]
    [InlineData(420, 300)]
    [InlineData(300, 220)]
    public void TheFocus_IsSeenOnTheLine(int width, int height)
    {
        using var f = new Fixture("app.Main", width: width, height: height);
        var ring = f.Session.Application.Theme.FocusRing;
        // Of the points along the line, how many have the ring's colour beside them. The nodes' sizes, and
        // so the zoom, go by the machine's fonts.
        int Rings()
        {
            using var shot = SkiaSharp.SKBitmap.FromImage(f.Session.Window.CapturePixels());
            var line = f.Surface.Routes![f.Surface.View.Edges.ToList().FindIndex(e => e.From == "app.Main")];
            var view = f.Surface.Layout.AbsoluteContentBox;
            int found = 0;
            for (int step = 2; step <= 8; step++)
            {
                float t = step / 10f;
                bool here = false;
                var on = line.Path.PointAt(t);
                var at = f.Surface.Camera.ToViewport(new Point(on.X + 24, on.Y + 24));
                for (int dx = -5; dx <= 5; dx++)
                    for (int dy = -5; dy <= 5; dy++)
                    {
                        var c = shot.GetPixel((int)(view.X + at.X) + dx, (int)(view.Y + at.Y) + dy);
                        if (Math.Abs(c.Red - ring.R) + Math.Abs(c.Green - ring.G) + Math.Abs(c.Blue - ring.B) < 30) here = true;
                    }
                if (here) found++;
            }
            return found;
        }
        Assert.Equal(("app.Main", "app.Window"), (f.Surface.View.Edges[^1].From, f.Surface.View.Edges[^1].To));
        Assert.Equal(0, Rings());
        f.Next();
        Assert.Equal("Link To Window | Edge 1 of 1.", f.At);
        Assert.Equal(7, Rings());
        f.Next();
        Assert.Equal("Link To Window | Edge 1 of 1.", f.At);
    }

    [Fact]
    public void Enter_FollowsTheEdge_AndTheWayBackIsOneStep()
    {
        using var f = new Fixture();
        f.Next();
        f.Next();
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);

        f.Press(KeyCode.Enter);
        Assert.Equal("layout.Flex", f.At);
        Assert.Equal("layout.Flex", f.Scene.Selected);
        Assert.Empty(f.Scene.Drilled);
        Assert.Equal(0, f.Stops);

        // The edge it came by, whichever of the node's own that is.
        f.Next();
        Assert.Equal("Link To LayoutEngine, 5 | Edge 1 of 1.", f.At);
        f.Press(KeyCode.NumpadEnter);
        Assert.Equal("layout.Engine", f.At);
        f.Previous();
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);
    }

    [Fact]
    public void FollowingAnEdge_PansTheOtherEndIntoView()
    {
        using var f = new Fixture();
        f.Surface.Camera.Set(2.5f, f.Surface.Camera.Offset);
        f.Host("layout.Engine").Focus();
        f.Session.PumpFrame();
        f.Next();
        Assert.Equal("Link To Element, 30 | Edge 1 of 3.", f.At);
        f.Press(KeyCode.Enter);
        f.Session.PumpFrames(2);
        var view = f.Surface.WindowBorderBox;
        var box = f.Surface.NodeElement("core.Element")!.WindowBorderBox;
        Assert.True(box.X >= view.X && box.Right <= view.Right && box.Y >= view.Y && box.Bottom <= view.Bottom, $"{box} in {view}");
    }

    /// <summary>What a reader's own "activate" does on a link: a click on the element.</summary>
    [Fact]
    public void AReader_FollowsItAsALink()
    {
        using var f = new Fixture();
        f.Next();
        var link = f.Session.Window.AccessibilityTree.Descendants().Single(n => n.Role == AccessibilityRole.Link);
        Assert.True(link.IsFocused);
        EventDispatcher.Dispatch(new ClickEvent(), f.Focused!);
        f.Session.PumpFrame();
        Assert.Equal("core.Element", f.At);
        Assert.Equal("core.Element", f.Scene.Selected);
    }

    [Fact]
    public void Escape_GoesBackToTheNode_BeforeTheAppHearsOne()
    {
        using var f = new Fixture();
        int heard = 0;
        Element app = f.Surface;
        while (app.Parent is { } parent) app = parent;
        app.On<KeyDownEvent>(e => { if (e.Key == KeyCode.Escape && !e.Handled) heard++; });
        f.Next();
        f.Next();
        f.Press(KeyCode.Escape);
        Assert.Equal("layout.Engine", f.At);
        Assert.Equal(0, heard);
        // Stepping goes on from where it was.
        f.Next();
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);
        f.Press(KeyCode.Escape);
        f.Press(KeyCode.Escape);
        Assert.Equal(1, heard);
    }

    [Fact]
    public void TheOtherKeys_AreItsNodes()
    {
        using var f = new Fixture("app.Main");
        f.Next();
        f.Press(KeyCode.Down);
        Assert.Equal("app.Window", f.At);
        Assert.Equal(0, f.Stops);

        f.Next();
        f.Press(KeyCode.Space);
        Assert.Empty(f.Scene.Toggled);
        f.Press(KeyCode.Backspace);
        f.Press(KeyCode.Left, KeyModifiers.Alt);
        Assert.Equal(2, f.Scene.DrilledOut);

        // The camera's keys leave the edge the focus.
        string? at = f.At;
        Assert.StartsWith("Link", at);
        float x = f.Surface.Camera.Offset.X;
        f.Press(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.NotEqual(x, f.Surface.Camera.Offset.X);
        Assert.Equal(at, f.At);
    }

    [Fact]
    public void WithNoEdges_ItSaysSo_AndOnTheDiagramItselfItGoesToANode()
    {
        using var f = new Fixture("Lonely");
        var bridge = f.Session.Window.InstallAccessibilityBridge();
        f.Session.PumpFrame();
        f.Next();
        Assert.Equal("Lonely", f.At);
        Assert.Equal(["No edges"], bridge.Announcements.Select(a => a.Text));

        f.Surface.Focus();
        f.Next();
        Assert.Equal("Lonely", f.At);

        // A frame has none of its own.
        var frame = f.Host("layout.Flex").Parent!;
        Assert.IsType<FrameElement>(frame).Focus();
        f.Next();
        Assert.Same(frame, f.Focused);
        Assert.Single(bridge.Announcements);
    }

    [Fact]
    public void ThePointer_TakesTheHighlightBack_WhenItMoves()
    {
        using var f = new Fixture();
        var flex = f.Surface.NodeElement("core.Theme")!.WindowBorderBox;
        f.Session.Window.MoveMouse(flex.X + 5, flex.Y + 5);
        f.Session.PumpFrame();
        Assert.Equal("core.Theme", f.Surface.HighlightedNode);

        f.Next();
        f.Session.PumpFrames(3);
        Assert.Equal(("layout.Engine", "core.Element"), f.Surface.HighlightedEdge);

        f.Session.Window.MoveMouse(flex.X + 7, flex.Y + 7);
        f.Session.PumpFrame();
        Assert.Equal("core.Theme", f.Surface.HighlightedNode);
        Assert.Null(f.Surface.HighlightedEdge);
        Assert.StartsWith("Link", f.At);
    }

    /// <summary>A dialog, or a menu over the app, gives the focus back to what had it.</summary>
    [Fact]
    public void AfterADialog_TheFocusIsOnTheEdgeAgain()
    {
        using var f = new Fixture();
        f.Next();
        f.Next();
        IDialogController<bool>? dialog = null;
        _ = Dialog.Show<bool>(f.Session.Window.Window, c =>
        {
            dialog = c;
            return Box.New().Children(Button.New("OK"));
        });
        f.Session.PumpFrames(12);
        Assert.IsNotType<EdgeStop>(f.Focused);
        Assert.Null(f.Surface.HighlightedEdge);

        dialog!.Close(true);
        f.Session.PumpFrames(12);
        Assert.Equal("Link From Flex, 5 | Edge 2 of 3.", f.At);
        Assert.Equal(("layout.Flex", "layout.Engine"), f.Surface.HighlightedEdge);
    }

    // ── The view changing under it ──

    [Fact]
    public void AnotherView_KeepsTheEdge_WithItsNewPlaceAndCount()
    {
        using var f = new Fixture();
        f.Next();
        f.Next();
        var stop = f.Focused;
        var was = f.Scene.View;
        f.Scene.View = new DiagramView(was.Nodes, was.Containers,
            was.Edges.Select(e => e.From == "layout.Flex" ? e with { Count = 40 } : e).Append(new DiagramEdge("app.Main", "layout.Engine")));
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.Same(stop, f.Focused);
        Assert.Equal("Link From Flex, 40 | Edge 2 of 4.", f.At);
        f.Next();
        Assert.Equal("Link From Window, 2 | Edge 3 of 4.", f.At);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEdgeThatGoes_LeavesTheFocusOnItsNode(bool motion)
    {
        using var f = new Fixture(motion: motion);
        f.Next();
        var was = f.Scene.View;
        f.Scene.View = new DiagramView(was.Nodes, was.Containers, was.Edges.Where(e => e.From != "layout.Engine"));
        f.Scene.Rebuild();
        f.Session.PumpFrame();
        Assert.Equal("layout.Engine", f.At);
        Assert.Null(f.Surface.HighlightedEdge);
        Assert.Equal(0, f.Stops);
        f.Session.PumpFrames(40);
        Assert.Equal("layout.Engine", f.At);
        f.Next();
        Assert.Equal("Link From Flex, 5 | Edge 1 of 2.", f.At);
    }

    /// <summary>A collapse by the pointer, the keys on an edge inside: the diagram has the focus, as when a
    /// node inside had it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANodeThatGoes_TakesItsEdgeWithIt(bool motion)
    {
        using var f = new Fixture(motion: motion);
        f.Next();
        f.Scene.Selected = null;
        f.Scene.View = StableUpdateTests.Collapse(f.Scene.View, "layout");
        f.Scene.Rebuild();
        f.Session.PumpFrame();
        Assert.Same(f.Surface, f.Focused);
        Assert.Equal(0, f.Stops);
        f.Session.PumpFrames(40);
        Assert.Same(f.Surface, f.Focused);
        Assert.Null(f.Surface.HighlightedEdge);
    }

    /// <summary>The app's element for the node is made anew (another kind of element) with the stop beside
    /// it.</summary>
    [Fact]
    public void ANodesElement_ReplacedWhileTheKeysAreOnItsEdge()
    {
        using var f = new Fixture();
        f.Next();
        f.Scene.Buttons = true;
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.IsType<ButtonElement>(f.Surface.NodeElement("layout.Engine"));
        Assert.Equal("Link To Element, 30 | Edge 1 of 3.", f.At);
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.IsType<ButtonElement>(f.Surface.NodeElement("layout.Engine"));
        Assert.Equal(1, f.Stops);
    }

    // ── What a reader has ──

    /// <summary>The stop is over its line: where a reader draws its box and a magnifier goes.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLink_IsWhereItsLineIs(bool motion)
    {
        using var f = new Fixture(motion: motion);
        // Long enough that the routes are there before it ends.
        f.Surface.MoveDuration = 10;
        f.Session.PumpUntil(() => f.Surface.EdgesRouted);
        f.Next();
        Rect OverItsLine()
        {
            f.Session.PumpUntil(() => f.Surface.EdgesRouted);
            Assert.Equal(motion && f.Scene.View.Nodes.Count > 10, f.Surface.IsMoving);
            f.Session.PumpFrame(TimeSpan.FromSeconds(11));
            f.Session.PumpFrames(2);
            Assert.False(f.Surface.IsMoving);
            var stop = Assert.IsType<EdgeStop>(f.Focused);
            var edges = f.Surface.ShownView!.Edges.ToList();
            var line = f.Surface.Routes![edges.FindIndex(e => e.From == stop.Edge.From && e.To == stop.Edge.To)].Bounds;
            var view = f.Surface.Layout.AbsoluteContentBox;
            var tl = f.Surface.Camera.ToViewport(new Point(line.X + 24, line.Y + 24));
            var br = f.Surface.Camera.ToViewport(new Point(line.Right + 24, line.Bottom + 24));
            var box = stop.WindowBorderBox;
            float around = 4 * f.Surface.Camera.Scale;
            Assert.Equal(view.X + tl.X - around, box.X, 1f);
            Assert.Equal(view.Y + tl.Y - around, box.Y, 1f);
            Assert.Equal(view.X + br.X + around, box.Right, 1f);
            Assert.Equal(view.Y + br.Y + around, box.Bottom, 1f);
            var node = f.Surface.Placed!.Nodes["layout.Engine"];
            return new Rect(line.X - node.X, line.Y - node.Y, line.Width, line.Height);
        }
        var before = OverItsLine();
        // The edge's two ends come further apart: more between them.
        var was = f.Scene.View;
        f.Scene.View = new DiagramView([.. was.Nodes, new("layout.New", "AnotherOneWithALongName", "layout")], was.Containers,
            [.. was.Edges, new DiagramEdge("layout.Engine", "layout.New", 50), new DiagramEdge("layout.New", "core.Element", 50)]);
        f.Scene.Rebuild();
        f.Session.PumpFrame();
        Assert.NotEqual(before, OverItsLine());
    }

    /// <summary>What the lines show by how they are drawn, an app says in words.</summary>
    [Fact]
    public void AnAppsWordsForAnEdge_AreSaidAfterItsPlace()
    {
        using var session = HeadlessSession.Create(600, 400);
        var view = new DiagramView([new("a", "A"), new("b", "B"), new("c", "C")], [],
            [new DiagramEdge("a", "b") { Tag = "inherits" }, new DiagramEdge("a", "c")]);
        var surface = Diagram.Surface(view).ReducedMotion().EdgeDescription(e => e.Tag as string).FlexGrow(1);
        session.Window.SetRoot(Flex.Column().Children(surface));
        session.PumpFrames(2);
        surface.NodeElement("a")!.Parent!.Focus();
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        Assert.Equal("Edge 1 of 2. inherits", session.Window.Window.FocusedElement!.AccessibleDescription);
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Shift);
        Assert.Equal("Edge 2 of 2.", session.Window.Window.FocusedElement!.AccessibleDescription);
    }

    public static TheoryData<string> Themes => ViewButtonsTests.Themes;

    [Theory, MemberData(nameof(Themes))]
    public void AnEdgeWithTheFocus_PassesTheAudit(string theme)
    {
        using var f = new Fixture(theme: theme switch
        {
            "Light" => Theme.Light,
            "Dark" => Theme.Dark,
            _ => ThemeCatalog.All.Single(t => t.Id == theme).ToTheme(),
        });
        f.Next();
        var stop = Assert.IsType<EdgeStop>(f.Focused);
        var found = f.Session.Window.AuditAccessibility().Where(x => ReferenceEquals(x.Element, stop)).ToList();
        Assert.True(found.Count == 0, string.Join("\n", found));
    }
}

internal static class Walks
{
    public static IEnumerable<AccessibilityNode> Descendants(this AccessibilityNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var n in child.Descendants()) yield return n;
    }

    public static IEnumerable<Element> DescendantsAndSelf(this Element e)
    {
        yield return e;
        foreach (var child in e.Children)
            foreach (var x in child.DescendantsAndSelf()) yield return x;
    }
}
