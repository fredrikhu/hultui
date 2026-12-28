using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Headless;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>The surface hosted headlessly: measuring and placing the app's elements, routing,
/// the camera's input, selection, and what a rebuild keeps.</summary>
public sealed class SurfaceTests
{
    internal sealed class Scene : Component
    {
        public DiagramView View { get; set; } = PlacementTests.Sample();
        public string? Selected { get; set; }
        public Func<DiagramNode, string> Label { get; set; } = n => n.Label;
        public int Builds { get; private set; }
        public bool FitOnReshape { get; set; }
        public bool Motion { get; set; }
        /// <summary>What the surface is told when there is <see cref="Motion"/>.</summary>
        public bool? Reduced { get; set; } = false;
        /// <summary>Nodes as buttons (each a Tab stop of its own), or the surface's default cards.</summary>
        public bool Buttons { get; set; } = true;
        /// <summary>Titles with a button after the name, as Lattice's: wider than the node a
        /// container collapses to.</summary>
        public bool WideTitles { get; set; }
        public IReadOnlyList<string> Path { get; set; } = [];
        public List<string> Toggled { get; } = [];
        public List<string> Drilled { get; } = [];
        public int DrilledOut { get; private set; }

        public void Rebuild() => MarkDirty();

        public override Element Build()
        {
            Builds++;
            var surface = Diagram.Surface(View);
            if (Buttons) surface.Node(n => Button.New(Label(n), ButtonVariant.Secondary));
            if (WideTitles) surface.Container(c => Flex.Row().Gap(8).AlignItems(AlignItems.Center).Children(
                Core.Builders.Text.New(c.Title).FontSize(12), Button.New("Collapse " + c.Title, ButtonVariant.Secondary)));
            return Flex.Column().Children(
                surface
                    .DrillPath(Path)
                    .OnToggle(Toggled.Add)
                    .OnDrill(Drilled.Add)
                    .OnDrillOut(() => DrilledOut++)
                    .Selected(Selected)
                    .OnSelect(n =>
                    {
                        Selected = n.Id;
                        MarkDirty();
                    })
                    .ReducedMotion(Motion ? Reduced : true)
                    .FitOnReshape(FitOnReshape)
                    .FlexGrow(1));
        }
    }

    internal static (HeadlessSession Session, Scene Scene, DiagramSurfaceElement Surface) Host(int width = 900, int height = 600,
        Theme? theme = null, float scale = 1f, HeadlessOptions? options = null, bool motion = false, bool buttons = true)
    {
        var session = HeadlessSession.Create(width, height, scale: scale, options: options);
        if (theme is not null) session.Application.Theme = theme;
        var scene = new Scene { Motion = motion, Buttons = buttons };
        session.Window.SetRoot(scene.Mount());
        session.PumpFrames(2);
        var surface = (DiagramSurfaceElement)session.Window.FindByRole(AccessibilityRole.Group, "Diagram")!.Element;
        return (session, scene, surface);
    }

    /// <summary>Where a point of the diagram (in its own units) is in the window.</summary>
    private static Point InWindow(DiagramSurfaceElement surface, Point diagram)
    {
        var box = surface.Layout.AbsoluteContentBox;
        var v = surface.Camera.ToViewport(new Point(diagram.X + 24, diagram.Y + 24));
        return new Point(box.X + v.X, box.Y + v.Y);
    }

    private static Rect InWindow(DiagramSurfaceElement surface, Rect diagram)
    {
        var tl = InWindow(surface, new Point(diagram.X, diagram.Y));
        return new Rect(tl.X, tl.Y, diagram.Width * surface.Camera.Scale, diagram.Height * surface.Camera.Scale);
    }

    private static void Near(Rect expected, Rect actual, float within = 1)
    {
        Assert.True(MathF.Abs(expected.X - actual.X) <= within && MathF.Abs(expected.Y - actual.Y) <= within
            && MathF.Abs(expected.Width - actual.Width) <= within && MathF.Abs(expected.Height - actual.Height) <= within,
            $"expected {expected}, was {actual}");
    }

    [Fact]
    public void TheNodesElements_AreMeasuredPlacedAndFitted_InTheFirstFrame()
    {
        var session = HultUI.Headless.HeadlessSession.Create(900, 600);
        using var _ = session;
        var scene = new Scene();
        session.Window.SetRoot(scene.Mount());
        session.PumpFrame();
        var surface = (DiagramSurfaceElement)session.Window.FindByRole(AccessibilityRole.Group, "Diagram")!.Element;

        var layout = surface.Placed;
        Assert.NotNull(layout);
        foreach (var n in scene.View.Nodes)
        {
            var element = surface.NodeElement(n.Id)!;
            // Each node is its element's own size (placement rounds up to whole units), where
            // placement put it.
            Assert.InRange(layout.Nodes[n.Id].Width - element.Layout.Width, 0, 1);
            Assert.InRange(layout.Nodes[n.Id].Height - element.Layout.Height, 0, 1);
            Near(InWindow(surface, layout.Nodes[n.Id]), element.WindowBorderBox);
        }
        // All of it shows, at most at full size.
        Assert.True(surface.Camera.Scale <= 1);
        var all = InWindow(surface, new Rect(-24, -24, layout.Size.Width + 48, layout.Size.Height + 48));
        var view = surface.Layout.AbsoluteContentBox;
        Assert.True(all.X >= view.X - 0.5f && all.Right <= view.Right + 0.5f && all.Y >= view.Y - 0.5f && all.Bottom <= view.Bottom + 0.5f);
    }

    [Fact]
    public void Containers_AreGroupsNamedByTheirTitles()
    {
        var (session, _, _) = Host();
        using var _s = session;
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Group, "HultUI.Core.Elements"));
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Group, "HultUI.Core"));
        Assert.NotNull(session.Window.FindByText("LayoutEngine"));
    }

    [Fact]
    public void Edges_AreRoutedOffTheUiThread_AndFoundUnderThePointer()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));

        var routes = surface.Routes!;
        int i = scene.View.Edges.ToList().FindIndex(e => e.From == "layout.Engine" && e.To == "core.Element");
        var route = routes[i];
        var mid = route.Points[route.Points.Length / 2];
        var at = InWindow(surface, mid);
        Assert.Equal(scene.View.Edges[i], surface.EdgeAt(at));
        Assert.Null(surface.EdgeAt(new Point(at.X + 40, at.Y + 40)) is { } far && far == scene.View.Edges[i] ? far : null);
    }

    /// <summary>A view without the edge under a resting pointer: the highlight goes with the edge. It stayed,
    /// with everything else dimmed, until the pointer moved.</summary>
    [Fact]
    public void AnEdgeThatGoes_TakesItsHighlightWithIt()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));
        var view = scene.View;
        int i = view.Edges.ToList().FindIndex(e => e.From == "layout.Engine" && e.To == "core.Element");
        var points = surface.Routes![i].Points;
        var at = InWindow(surface, points[points.Length / 2]);
        session.Window.MoveMouse(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(("layout.Engine", "core.Element"), surface.HighlightedEdge);
        Assert.True(surface.NodeOpacity("core.Theme") < 1);

        // Another edge gone: this one is still under the pointer.
        scene.View = new DiagramView(view.Nodes, view.Containers, view.Edges.Where(e => e.From != "app.Main").ToList());
        scene.Rebuild();
        session.PumpFrames(3);
        Assert.Equal(("layout.Engine", "core.Element"), surface.HighlightedEdge);

        scene.View = new DiagramView(view.Nodes, view.Containers, view.Edges.Where((_, n) => n != i).ToList());
        scene.Rebuild();
        session.PumpFrames(3);
        Assert.Null(surface.HighlightedEdge);
        Assert.All(view.Nodes, n => Assert.Equal(1, surface.NodeOpacity(n.Id)));
    }

    [Fact]
    public void CtrlAndTheWheel_ZoomAtThePointer()
    {
        var (session, _, surface) = Host();
        using var _s = session;
        var box = surface.Layout.AbsoluteContentBox;
        var pointer = new Point(box.X + 300, box.Y + 200);
        var under = surface.Camera.ToContent(new Point(300, 200));
        float scale = surface.Camera.Scale;

        session.Window.Wheel(pointer.X, pointer.Y, 0, 1, KeyModifiers.Ctrl);
        session.PumpFrame();
        Assert.Equal(scale * 1.2f, surface.Camera.Scale, 3);
        var still = surface.Camera.ToContent(new Point(300, 200));
        Assert.Equal(under.X, still.X, 2);
        Assert.Equal(under.Y, still.Y, 2);
    }

    [Fact]
    public void TheWheelAndADragOnTheBackground_Pan()
    {
        var (session, _, surface) = Host();
        using var _s = session;
        surface.Camera.Set(1.5f, new Point(0, 0));
        session.PumpFrame();
        var box = surface.Layout.AbsoluteContentBox;

        var before = surface.Camera.Offset;
        session.Window.Wheel(box.X + 450, box.Y + 300, 0, -2);
        session.PumpFrame();
        Assert.Equal(before.Y - 80, surface.Camera.Offset.Y, 2);

        // The margin around the diagram is background: a drag there moves the camera.
        before = surface.Camera.Offset;
        var from = new Point(box.X + 6, box.Y + 6);
        session.Window.Drag(from, new Point(from.X + 30, from.Y + 20));
        session.PumpFrame();
        Assert.Equal(before.X + 30, surface.Camera.Offset.X, 1);
        Assert.Equal(before.Y + 20, surface.Camera.Offset.Y, 1);
    }

    [Fact]
    public void PlusMinusAndZero_ZoomAndFit()
    {
        var (session, _, surface) = Host();
        using var _s = session;
        var box = surface.Layout.AbsoluteContentBox;
        session.Window.Click(box.X + 4, box.Y + 4); // the background: focuses the surface
        session.PumpFrame();
        float fitted = surface.Camera.Scale;

        session.Window.PressKey(KeyCode.Equals, KeyModifiers.Shift); // "+" on a US keyboard
        session.PumpFrame();
        Assert.Equal(fitted * 1.25f, surface.Camera.Scale, 3);
        session.Window.PressKey(KeyCode.Minus);
        session.Window.PressKey(KeyCode.Minus);
        session.PumpFrame();
        Assert.Equal(fitted / 1.25f, surface.Camera.Scale, 3);
        session.Window.PressKey(KeyCode.Digit0);
        session.PumpFrame();
        Assert.Equal(fitted, surface.Camera.Scale, 3);
    }

    [Fact]
    public void PressingANode_SelectsIt_AndRingsIt()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        session.Window.Click(surface.NodeElement("core.Theme")!);
        session.PumpFrames(2);
        Assert.Equal("core.Theme", scene.Selected);
        Assert.Equal("core.Theme", surface.SelectedNode);
        var ring = surface.Placed!.Nodes["core.Theme"];
        var ringElement = surface.Children[0].Children.OfType<SelectionRingElement>().Single();
        Near(InWindow(surface, new Rect(ring.X - 4, ring.Y - 4, ring.Width + 8, ring.Height + 8)), ringElement.WindowBorderBox);
    }

    [Fact]
    public void ARebuildWithTheSameView_KeepsThePlaces_AndPatchesTheElements()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        var layout = surface.Placed;
        var element = surface.NodeElement("core.Box");
        scene.View = PlacementTests.Sample(); // equal, not the same object
        scene.Rebuild();
        session.PumpFrames(2);
        Assert.Same(layout, surface.Placed);
        Assert.Same(element, surface.NodeElement("core.Box"));
    }

    [Fact]
    public void ANodeThatGrows_PlacesTheViewAgain()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        float width = surface.Placed!.Nodes["core.Box"].Width;
        scene.Label = n => n.Id == "core.Box" ? "A much longer name for the box type" : n.Label;
        scene.Rebuild();
        session.PumpFrame();
        var layout = surface.Placed!;
        Assert.True(layout.Nodes["core.Box"].Width > width + 50);
        Near(InWindow(surface, layout.Nodes["core.Box"]), surface.NodeElement("core.Box")!.WindowBorderBox);
        Assert.True(layout.Containers["core"].Width >= layout.Nodes["core.Box"].Width + 24);
    }

    [Fact]
    public void ANewNodeAndAGoneOne_ArePlacedInTheNextFrame()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        var old = PlacementTests.Sample();
        scene.View = new DiagramView(old.Nodes.Where(n => n.Id != "Lonely").Append(new DiagramNode("layout.Grid", "Grid", "layout")),
            old.Containers, old.Edges.Append(new DiagramEdge("layout.Grid", "layout.Engine", 4)));
        scene.Rebuild();
        session.PumpFrame();
        Assert.Null(surface.NodeElement("Lonely"));
        Assert.NotNull(surface.NodeElement("layout.Grid"));
        Assert.True(surface.Placed!.Nodes.ContainsKey("layout.Grid"));
        Assert.False(surface.Placed.Nodes.ContainsKey("Lonely"));
        Near(InWindow(surface, surface.Placed.Nodes["layout.Grid"]), surface.NodeElement("layout.Grid")!.WindowBorderBox);
    }

    [Fact]
    public void AViewOfAnotherShape_KeepsTheCamera_OrFitsItWhenAsked()
    {
        var (session, scene, surface) = Host();
        using var _s = session;
        var old = PlacementTests.Sample();
        surface.Camera.PanBy(120, 80);
        var panned = surface.Camera.Offset;

        scene.View = new DiagramView(old.Nodes.Where(n => n.Id != "Lonely"), old.Containers, old.Edges);
        scene.Rebuild();
        session.PumpFrame();
        Assert.Equal(panned, surface.Camera.Offset);

        scene.FitOnReshape = true;
        scene.View = old;
        scene.Rebuild();
        session.PumpFrame();
        Assert.NotEqual(panned, surface.Camera.Offset);
        var layout = surface.Placed!;
        var all = InWindow(surface, new Rect(-24, -24, layout.Size.Width + 48, layout.Size.Height + 48));
        var box = surface.Layout.AbsoluteContentBox;
        Assert.True(all.X >= box.X - 0.5f && all.Right <= box.Right + 0.5f && all.Y >= box.Y - 0.5f && all.Bottom <= box.Bottom + 0.5f);

        // The same shape again keeps where the camera was moved to.
        surface.Camera.PanBy(30, 0);
        var moved = surface.Camera.Offset;
        scene.View = PlacementTests.Sample();
        scene.Rebuild();
        session.PumpFrame();
        Assert.Equal(moved, surface.Camera.Offset);
    }

    [Fact]
    public void TabbingToANodeOutOfView_PansTheCameraToIt()
    {
        var (session, _, surface) = Host();
        using var _s = session;
        // Zoomed in on the top left: most nodes are off screen.
        surface.Camera.Set(3f, new Point(0, 0));
        session.PumpFrame();
        var view = surface.Layout.AbsoluteContentBox;
        for (int i = 0; i < 12; i++)
        {
            session.Window.PressKey(KeyCode.Tab);
            session.PumpFrame();
            var focused = session.Window.Window.FocusedElement;
            if (focused is null) continue;
            var b = focused.WindowBorderBox;
            Assert.True(b.X >= view.X - 0.5f && b.Right <= view.Right + 0.5f && b.Y >= view.Y - 0.5f && b.Bottom <= view.Bottom + 0.5f,
                $"focused {b} is outside {view}");
        }
    }
}
