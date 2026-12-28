using HultUI.Core.Accessibility;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// A change of the picture moving (DIAGRAMS.md §7), and the highlight (§5): a collapse and an
/// expand in place, every box from where it was to where it goes, a change in the middle starting
/// from where things are, the edges out and back, and the edges of the node under the pointer.
/// </summary>
public sealed class MotionTests
{
    /// <summary>Frames of 16.7 ms: more than a move takes, with its edges' fade.</summary>
    private const int Settle = 40;

    private static Point Mid(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    [Fact]
    public void ACollapse_MovesWhatIsBelow_AndLeavesTheRestStill()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        var app = surface.DrawnFrame("app")!.Value;
        var elementBefore = surface.DrawnNode("core.Element")!.Value;
        var frameBefore = surface.Placed!.Containers["layout"];

        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.True(surface.IsMoving);
        var elementAfter = surface.Placed!.Nodes["core.Element"];
        Assert.True(elementAfter.Y < elementBefore.Y, "the namespace below moves up into the gap");
        // The collapsed frame is still drawn, shrinking, but a reader no longer meets it.
        Assert.Equal(3, surface.LeavingCount);   // the frame, and the two nodes in it
        Assert.Null(session.Window.FindByRole(AccessibilityRole.Group, "HultUI.Core.Layout"));
        // The node it became arrives at the frame's top left, faded in.
        Assert.Equal(frameBefore.TopLeft(), surface.DrawnNode("layout")!.Value.TopLeft());
        Assert.True(surface.NodeOpacity("layout") < 1);

        session.PumpFrames(7);
        var mid = surface.DrawnNode("core.Element")!.Value;
        Assert.True(mid.Y < elementBefore.Y && mid.Y > elementAfter.Y, $"half way: {mid.Y} between {elementBefore.Y} and {elementAfter.Y}");
        Assert.Equal(app, surface.DrawnFrame("app")!.Value);

        session.PumpFrames(Settle);
        Assert.False(surface.IsMoving);
        Assert.Equal(0, surface.LeavingCount);
        Assert.Equal(elementAfter, surface.DrawnNode("core.Element")!.Value);
        Assert.Equal(app, surface.DrawnFrame("app")!.Value);
        Assert.Equal(1, surface.NodeOpacity("layout"));
        // Laid out where it is drawn.
        var host = surface.NodeElement("core.Element")!.Parent!;
        var content = surface.ContentElement.Layout.AbsoluteBorderBox;
        Assert.Equal(content.X + 24 + elementAfter.X, host.Layout.AbsoluteBorderBox.X, 0.5f);
        Assert.Equal(content.Y + 24 + elementAfter.Y, host.Layout.AbsoluteBorderBox.Y, 0.5f);
    }

    [Fact]
    public void AnExpand_GrowsTheFrameOutOfTheNode()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(Settle);
        var node = surface.DrawnNode("layout")!.Value;

        scene.View = full;
        scene.Rebuild();
        session.PumpFrames(1);

        var start = surface.DrawnFrame("layout")!.Value;
        var end = surface.Placed!.Containers["layout"];
        Assert.Equal(node, start);
        Assert.Equal(node.TopLeft(), end.TopLeft());
        Assert.True(end.Height > start.Height, $"from {start} to {end}");
        session.PumpFrames(Settle);
        Assert.Equal(end, surface.DrawnFrame("layout")!.Value);
        Assert.NotNull(session.Window.FindByRole(AccessibilityRole.Group, "HultUI.Core.Layout"));
    }

    [Fact]
    public void AChangeWhileMoving_StartsFromWhereThingsAre()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        var start = surface.DrawnNode("core.Element")!.Value;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(1);
        float target = surface.Placed!.Nodes["core.Element"].Y;
        session.PumpFrames(6);

        scene.View = full;
        scene.Rebuild();
        session.PumpFrames(1);

        // Up the way it was going, not back at the start: it turns round from there.
        var now = surface.DrawnNode("core.Element")!.Value;
        Assert.True(now.Y < start.Y - 0.2f * (start.Y - target) && now.Y > target, $"no jump: {start.Y} → {now.Y}, going to {target}");
        session.PumpFrames(5);
        Assert.True(surface.DrawnNode("core.Element")!.Value.Y > now.Y);
        session.PumpFrames(Settle);
        Assert.True(start == surface.DrawnNode("core.Element")!.Value, $"back at {start}: {surface.DrawnNode("core.Element")}");
        Assert.Equal(0, surface.LeavingCount);
    }

    [Fact]
    public void AChangeAsAMoveEnds_IsNotUndoneByThatMovesEnd()
    {
        // The perf suite found it: a move ending on the frame a new view synced put the old view
        // back, over hosts the new one had taken away.
        for (int k = 12; k <= 19; k++)
        {
            var (session, scene, surface) = SurfaceTests.Host(motion: true);
            using var _ = session;
            var full = scene.View;
            var start = surface.DrawnNode("core.Element")!.Value;
            scene.View = StableUpdateTests.Collapse(full, "layout");
            scene.Rebuild();
            session.PumpFrames(k);
            scene.View = full;
            scene.Rebuild();
            session.PumpFrames(Settle);

            Assert.False(surface.IsMoving, $"after {k} frames");
            Assert.True(start == surface.DrawnNode("core.Element")!.Value, $"after {k} frames: back at {start}, is {surface.DrawnNode("core.Element")}");
            Assert.NotNull(surface.DrawnFrame("layout"));
            Assert.Equal(0, surface.LeavingCount);
        }
    }

    [Fact]
    public void AnExpand_UnderATitleWiderThanTheNode_EndsWhenItsMoveDoes()
    {
        // Lattice found it: the frame growing out of the node is narrower than its own title for
        // a while, and the title squeezed by it was a new size to place again, every frame.
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        scene.WideTitles = true;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(Settle);
        Assert.False(surface.IsMoving);

        scene.View = full;
        scene.Rebuild();
        int frames = 0;
        do { session.PumpFrame(); frames++; } while (surface.IsMoving && frames < 200);

        Assert.True(frames <= 20, $"the expand took {frames} frames");
        Assert.True(surface.Placed!.Titles["layout"].Width > 0);
        Assert.Equal(surface.Placed.Containers["layout"], surface.DrawnFrame("layout")!.Value);
    }

    [Fact]
    public void ARebuildWithTheSameView_LetsTheMoveFinish()
    {
        // A rebuild for something else (the selection, the app's own state) while a move runs:
        // the view is the same, so the move goes on to its end.
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));
        var full = scene.View;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(1);
        var target = surface.Placed!.Nodes["core.Element"];
        session.PumpFrames(5);
        Assert.True(surface.IsMoving);

        scene.Selected = "core.Box";
        scene.Rebuild();
        session.PumpFrames(Settle);

        Assert.False(surface.IsMoving);
        Assert.True(target == surface.DrawnNode("core.Element")!.Value, $"at {target}: {surface.DrawnNode("core.Element")}");
        Assert.Equal(0, surface.LeavingCount);
        session.PumpUntil(() => surface.EdgeOpacity >= 1, TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void TheEdges_FadeOut_AndComeBackOnTheNewView()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        session.PumpUntil(() => surface.EdgesRouted, TimeSpan.FromSeconds(20));
        var full = scene.View;

        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(4);
        Assert.True(surface.EdgeOpacity < 0.5f);
        Assert.Same(full, surface.ShownEdges!.View);

        session.PumpUntil(() => !surface.IsMoving && surface.EdgesRouted && surface.EdgeOpacity >= 1, TimeSpan.FromSeconds(20));
        Assert.Same(scene.View, surface.ShownEdges!.View);
    }

    [Fact]
    public void ReducedMotion_Jumps()
    {
        var (session, scene, surface) = SurfaceTests.Host();
        using var _ = session;
        scene.View = StableUpdateTests.Collapse(scene.View, "layout");
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.False(surface.IsMoving);
        Assert.Equal(0, surface.LeavingCount);
        Assert.Equal(surface.Placed!.Nodes["core.Element"], surface.DrawnNode("core.Element")!.Value);
    }

    /// <summary>Told nothing, a diagram does what the user asked the desktop for, also when that changes;
    /// told, what it is told.</summary>
    [Theory]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public void Nodes_FollowTheDesktop_UnlessTold(bool? told, bool jumps)
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        scene.Reduced = told;
        scene.Rebuild();
        session.SetReducedMotion();
        session.PumpFrame();
        scene.View = StableUpdateTests.Collapse(scene.View, "layout");
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.Equal(jumps, !surface.IsMoving);
        Assert.Equal(jumps, surface.LeavingCount == 0);
    }

    [Fact]
    public void TheNodeUnderThePointer_HasItsEdgesDrawnOverTheRest()
    {
        var (session, scene, surface) = SurfaceTests.Host();
        using var _ = session;
        var theme = new DiagramTheme();
        var engine = surface.NodeElement("layout.Engine")!.WindowBorderBox;

        session.Window.MoveMouse(Mid(engine).X, Mid(engine).Y);
        session.PumpFrames(1);

        Assert.Equal("layout.Engine", surface.HighlightedNode);
        Assert.Equal(1, surface.NodeOpacity("core.Element"));    // an end of one of its edges
        Assert.Equal(1, surface.NodeOpacity("app.Window"));
        Assert.Equal(theme.DimmedNodeOpacity, surface.NodeOpacity("core.Color"));
        Assert.True(surface.IsHighlighted(new DiagramEdge("app.Window", "layout.Engine")));
        Assert.False(surface.IsHighlighted(new DiagramEdge("core.Theme", "core.Color")));

        // Off it, the selected node is highlighted, and with none nothing is.
        scene.Selected = "core.Theme";
        scene.Rebuild();
        session.Window.MouseLeaveWindow();
        session.PumpFrames(1);
        Assert.Equal("core.Theme", surface.HighlightedNode);
        scene.Selected = null;
        scene.Rebuild();
        session.PumpFrames(1);
        Assert.Null(surface.HighlightedNode);
        Assert.Null(surface.IsHighlighted(new DiagramEdge("core.Theme", "core.Color")));
        Assert.Equal(1, surface.NodeOpacity("core.Color"));
    }
    /// <summary>Where a box of the diagram (in its own units) is in the surface's viewport.</summary>
    private static Rect OnScreen(DiagramSurfaceElement surface, Rect box)
    {
        var tl = surface.Camera.ToViewport(new Point(box.X + 24, box.Y + 24));
        var br = surface.Camera.ToViewport(new Point(box.Right + 24, box.Bottom + 24));
        return new Rect(tl.X, tl.Y, br.X - tl.X, br.Y - tl.Y);
    }

    private static void AssertInView(DiagramSurfaceElement surface, Rect box)
    {
        var r = OnScreen(surface, box);
        var port = surface.Camera.Viewport;
        Assert.True(r.X >= 16 - 0.5f && r.Y >= 16 - 0.5f && r.Right <= port.Width - 16 + 0.5f && r.Bottom <= port.Height - 16 + 0.5f,
            $"{r} in {port}");
    }

    [Fact]
    public void AnExpand_MovesTheCameraTheLeastThatShowsTheFrame_AndACollapseInViewLeavesIt()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(Settle);

        // The collapsed node near the window's bottom edge, at full size: the frame it opens
        // into would go past it.
        var camera = surface.Camera;
        var node = surface.DrawnNode("layout")!.Value;
        var port = camera.Viewport;
        camera.Set(1f, new Point(port.Width / 2 - (node.X + 24), port.Height - 40 - (node.Bottom + 24)));
        session.PumpFrames(1);
        AssertInView(surface, node);
        var before = camera.Offset;

        scene.View = full;
        scene.Rebuild();
        session.PumpFrames(Settle);
        Assert.False(camera.IsAnimating);
        var frame = surface.Placed!.Containers["layout"];
        Assert.True(frame.Width < port.Width / 2 - 32 && frame.Height < port.Height - 32, "the frame fits at full size");
        Assert.Equal(1f, camera.Scale);
        AssertInView(surface, frame);
        // The least: up until the frame's bottom is at the margin, and not sideways at all.
        Assert.Equal(port.Height - 16, OnScreen(surface, frame).Bottom, 0.5f);
        Assert.Equal(before.X, camera.Offset.X, 0.01f);

        // Collapsing it again: the node it becomes is in view where it is, so the camera stays.
        var offset = camera.Offset;
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(Settle);
        Assert.Equal(offset, camera.Offset);
        Assert.Equal(1f, camera.Scale);
    }

    [Fact]
    public void AnExpand_BiggerThanTheWindow_ZoomsOutToFitIt_NeverIn()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        var frame = surface.Placed!.Containers["layout"];   // where it opens again
        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(Settle);

        var camera = surface.Camera;
        var node = surface.DrawnNode("layout")!.Value;
        var port = camera.Viewport;
        // Zoomed in so far that the frame cannot fit, the node in the middle of the window.
        float scale = 1.2f * MathF.Max((port.Width - 32) / frame.Width, (port.Height - 32) / frame.Height);
        camera.Set(scale, new Point(port.Width / 2 - (node.X + 24 + node.Width / 2) * scale, port.Height / 2 - (node.Y + 24 + node.Height / 2) * scale));
        session.PumpFrames(1);

        scene.View = full;
        scene.Rebuild();
        session.PumpFrames(Settle);
        Assert.True(camera.Scale < scale, $"zoomed out from {scale} to {camera.Scale}");
        AssertInView(surface, surface.Placed!.Containers["layout"]);
    }
}
