using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Headless;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// The keyboard and screen readers (DIAGRAMS.md §8), and drilling down (§7): the one Tab stop, the
/// arrows between nodes and frames, Space, Enter and Backspace to the app, the edges in a node's
/// description, and the zoom in to a level and back out to the one the user left.
/// </summary>
public sealed class KeysAndDrillTests
{
    private static string? FocusedId(HultUI.Headless.HeadlessSession session) => session.Window.Window.FocusedElement switch
    {
        ItemHost h => h.ItemId,
        FrameElement f => f.ContainerId,
        _ => null,
    };

    [Fact]
    public void Tab_EntersAtTheFirstNode_OrTheSelectedOne()
    {
        var (session, scene, surface) = SurfaceTests.Host(buttons: false);
        using var _ = session;

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(1);
        // Program is at the top left.
        Assert.Equal("app.Main", FocusedId(session));
        Assert.Equal(-1, surface.TabIndex);

        scene.Selected = "core.Box";
        scene.Rebuild();
        session.PumpFrames(1);
        Assert.Equal("core.Box", surface.TabStop);
        Assert.Equal(0, surface.NodeElement("core.Box")!.Parent!.TabIndex);
        Assert.Equal(-1, surface.NodeElement("app.Main")!.Parent!.TabIndex);
    }

    [Fact]
    public void TheArrows_MoveToTheNearestNodeOrFrame_AndSelectANode()
    {
        var (session, scene, surface) = SurfaceTests.Host(buttons: false);
        using var _ = session;
        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrames(1);

        session.Window.PressKey(KeyCode.Down);
        session.PumpFrames(1);
        Assert.Equal("app.Window", FocusedId(session));
        Assert.Equal("app.Window", scene.Selected);

        // Below Window is a frame's title: the frame takes the focus, and the selection stays.
        session.Window.PressKey(KeyCode.Down);
        session.PumpFrames(1);
        Assert.IsType<FrameElement>(session.Window.Window.FocusedElement);
        string frame = FocusedId(session)!;
        Assert.Equal("app.Window", scene.Selected);

        session.Window.PressKey(KeyCode.Space);
        session.Window.PressKey(KeyCode.Enter);
        session.Window.PressKey(KeyCode.Backspace);
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Alt);
        session.PumpFrames(1);
        Assert.Equal([frame], scene.Toggled);
        Assert.Equal([frame], scene.Drilled);
        Assert.Equal(2, scene.DrilledOut);

        // Back up, and Up goes back to Window.
        session.Window.PressKey(KeyCode.Up);
        session.PumpFrames(1);
        Assert.Equal("app.Window", FocusedId(session));
    }

    [Fact]
    public void ANodesDescription_ListsItsEdges_HeaviestFirst()
    {
        var (session, _, surface) = SurfaceTests.Host(buttons: false);
        using var _s = session;
        var engine = session.Window.FindByRole(AccessibilityRole.ListItem, "LayoutEngine");

        Assert.NotNull(engine);
        Assert.Equal("To: Element, 30. From: Flex, 5; Window, 2.", engine.Node.Description);
        Assert.Equal(false, engine.Node.IsSelected);
    }

    [Fact]
    public void ACollapse_HandsTheFocusToTheNodeThatTookTheFramesPlace()
    {
        var (session, scene, surface) = SurfaceTests.Host(buttons: false, motion: true);
        using var _ = session;
        var full = scene.View;
        ((Core.Elements.Element)surface.NodeElement("layout.Flex")!.Parent!.Parent!).Focus();
        session.PumpFrames(1);
        Assert.Equal("layout", FocusedId(session));

        scene.View = StableUpdateTests.Collapse(full, "layout");
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.Equal("layout", FocusedId(session));
        Assert.IsType<ItemHost>(session.Window.Window.FocusedElement);
    }

    // ── Drilling ──

    /// <summary>What is inside Layout, as a view of its own.</summary>
    private static DiagramView Inside() => new(
        [new("layout.Engine", "LayoutEngine"), new("layout.Flex", "Flex"), new("core", "HultUI.Core.Elements")],
        null,
        [new("layout.Flex", "layout.Engine", 5), new("layout.Engine", "core", 30)]);

    /// <summary>Pumps until the drill is over, about 32 frames. It runs on the session's clock alone, so the
    /// limit is in frames and not in real time: a machine that stalls is no failure.</summary>
    private static void FinishDrill(HeadlessSession session, DiagramSurfaceElement surface)
    {
        for (int i = 0; i < 120 && (surface.IsDrilling || surface.Camera.IsAnimating); i++) session.PumpFrame();
        Assert.False(surface.IsDrilling || surface.Camera.IsAnimating, "the drill is not over after 120 frames");
    }

    [Fact]
    public void DrillingIn_ZoomsOntoTheContainer_ThenShowsWhatIsInside()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        float scale = surface.Camera.Scale;
        var frame = surface.Placed!.Containers["layout"];

        scene.Path = ["layout"];
        scene.View = Inside();
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.True(surface.IsDrilling);
        Assert.Empty(surface.ShownPath);
        Assert.True(surface.Placed!.Containers.ContainsKey("app"), "the old level is shown while the camera zooms");
        session.PumpFrames(12);
        Assert.True(surface.Camera.Scale > scale, "zooming in on Layout");
        var centre = surface.Camera.ToContent(new Point(surface.Camera.Viewport.Width / 2, surface.Camera.Viewport.Height / 2));
        Assert.True(MathF.Abs(centre.X - (frame.X + 24 + frame.Width / 2)) < frame.Width, $"towards Layout: {centre}");

        FinishDrill(session, surface);
        Assert.Equal(["layout"], surface.ShownPath);
        Assert.True(surface.Placed!.Nodes.ContainsKey("core"));
        Assert.False(surface.Placed!.Containers.ContainsKey("app"));
        Assert.Equal(1, surface.ContentElement.Opacity);
    }

    [Fact]
    public void DrillingOut_BringsBackThePictureAndTheCameraTheUserLeft()
    {
        var (session, scene, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        var full = scene.View;
        surface.Camera.PanBy(-40, 25);
        var (scale, offset) = (surface.Camera.Scale, surface.Camera.Offset);
        var placed = surface.Placed;

        scene.Path = ["layout"];
        scene.View = Inside();
        scene.Rebuild();
        FinishDrill(session, surface);
        scene.Path = [];
        scene.View = full;
        scene.Rebuild();
        session.PumpFrames(1);
        Assert.True(surface.IsDrilling);
        FinishDrill(session, surface);

        Assert.Empty(surface.ShownPath);
        Assert.Same(placed, surface.Placed);
        Assert.Equal(scale, surface.Camera.Scale, 0.001f);
        Assert.Equal(offset.X, surface.Camera.Offset.X, 0.01f);
        Assert.Equal(offset.Y, surface.Camera.Offset.Y, 0.01f);
    }

    [Fact]
    public void ReducedMotion_DrillsAtOnce()
    {
        var (session, scene, surface) = SurfaceTests.Host();
        using var _ = session;

        scene.Path = ["layout"];
        scene.View = Inside();
        scene.Rebuild();
        session.PumpFrames(1);

        Assert.False(surface.IsDrilling);
        Assert.Equal(["layout"], surface.ShownPath);
        Assert.True(surface.Placed!.Nodes.ContainsKey("core"));
    }
}
