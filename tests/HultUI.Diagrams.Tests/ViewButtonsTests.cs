using HultUI.Testing;
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Headless;
using HultUI.Themes;
using Xunit;

namespace HultUI.Diagrams.Tests;

/// <summary>
/// The buttons in a diagram's corner (plan 25, step 2.7; WCAG 2.5.7): the camera moved by clicks alone and
/// by keys alone, with no drag and no wheel.
/// </summary>
public sealed class ViewButtonsTests
{
    private static readonly string[] Names = ["Zoom in", "Zoom out", "Fit to view", "Pan left", "Pan right", "Pan up", "Pan down"];

    private sealed class Scene : Component
    {
        public bool Controls = true;
        public DiagramView View = PlacementTests.Sample();
        public void Rebuild() => MarkDirty();

        public override Element Build() => Flex.Column().Children(
            Button.New("Before"),
            Diagram.Surface(View).Controls(Controls).ReducedMotion().FlexGrow(1),
            Button.New("After"));
    }

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session;
        public readonly Scene Scene = new();
        public readonly DiagramSurfaceElement Surface;
        public ZoomPanController Camera => Surface.Camera;

        public Fixture(int width = 900, int height = 640, Theme? theme = null)
        {
            Session = HeadlessSession.Create(width, height);
            if (theme is not null) Session.Application.Theme = theme;
            Session.Window.Window.Title = "Diagram";
            Session.Window.SetRoot(Scene.Mount());
            Session.PumpFrames(2);
            Surface = (DiagramSurfaceElement)Session.Window.FindByRole(AccessibilityRole.Group, "Diagram")!.Element;
            Session.PumpUntil(() => Surface.EdgesRouted, TimeSpan.FromSeconds(20));
        }

        public Element? Find(string name) => Session.Window.FindByRole(AccessibilityRole.Button, name)?.Element;

        public void Click(string name)
        {
            Session.Window.Click(Find(name)!);
            Session.PumpFrame();
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Session.Window.PressKey(key, modifiers);
            Session.PumpFrame();
        }

        public void Dispose() => Session.Dispose();
    }

    [Fact]
    public void ByClicksAlone_TheDiagramIsZoomedPannedAndFitted()
    {
        using var f = new Fixture();
        var (scale, offset) = (f.Camera.Scale, f.Camera.Offset);

        f.Click("Zoom in");
        Assert.Equal(scale * 1.25f, f.Camera.Scale, 3);
        f.Click("Zoom out");
        f.Click("Zoom out");
        Assert.Equal(scale / 1.25f, f.Camera.Scale, 3);
        f.Click("Fit to view");
        Assert.Equal((scale, offset), (f.Camera.Scale, f.Camera.Offset));

        // A quarter of the view, towards what the button names.
        var view = f.Camera.Viewport;
        f.Click("Pan left");
        Assert.Equal(offset.X + view.Width / 4, f.Camera.Offset.X, 1);
        f.Click("Pan right");
        f.Click("Pan up");
        Assert.Equal((offset.X, offset.Y + view.Height / 4), (f.Camera.Offset.X, f.Camera.Offset.Y), Near);
        f.Click("Pan down");
        Assert.Equal((offset.X, offset.Y), (f.Camera.Offset.X, f.Camera.Offset.Y), Near);
    }

    /// <summary>One Tab stop after the nodes', with the arrows between the buttons.</summary>
    [Fact]
    public void ByKeysAlone_TheButtonsAreReachedAndPressed()
    {
        using var f = new Fixture();
        float scale = f.Camera.Scale;
        f.Press(KeyCode.Tab);
        f.Press(KeyCode.Tab);   // the diagram's node
        f.Press(KeyCode.Tab);
        Assert.True(f.Find("Zoom in")!.IsFocused);
        var offset = f.Camera.Offset;
        f.Press(KeyCode.Enter);
        Assert.Equal(scale * 1.25f, f.Camera.Scale, 3);

        f.Press(KeyCode.Right);
        Assert.True(f.Find("Zoom out")!.IsFocused);
        f.Press(KeyCode.Space);
        Assert.Equal(scale, f.Camera.Scale, 3);
        f.Press(KeyCode.End);
        Assert.True(f.Find("Pan down")!.IsFocused);
        f.Press(KeyCode.Enter);
        Assert.True(f.Camera.Offset.Y < offset.Y);

        // The diagram's own keys work from there, and Tab goes on, and back to the button last used.
        f.Press(KeyCode.Up, KeyModifiers.Ctrl);
        Assert.True(f.Find("Pan down")!.IsFocused);
        f.Press(KeyCode.Tab);
        Assert.True(f.Find("After")!.IsFocused);
        f.Press(KeyCode.Tab, KeyModifiers.Shift);
        Assert.True(f.Find("Pan down")!.IsFocused);
    }

    /// <summary>Two clicks while the first still moves the camera go twice as far.</summary>
    [Fact]
    public void ClicksDuringAMove_AddUp()
    {
        var (session, _, surface) = SurfaceTests.Host(motion: true);
        using var _ = session;
        session.PumpFrames(60);
        var before = surface.Camera.Offset;
        var right = session.Window.FindByRole(AccessibilityRole.Button, "Pan right")!.Element;
        session.Window.Click(right);
        session.PumpFrames(2);
        Assert.True(surface.Camera.IsAnimating);
        session.Window.Click(right);
        session.PumpFrames(60);
        Assert.Equal(before.X - surface.Camera.Viewport.Width / 2, surface.Camera.Offset.X, 1);
    }

    /// <summary>A press on a button is not one on the diagram behind it, which would pan or clear the
    /// highlight, and the pointer over one lights up no edge under it.</summary>
    [Fact]
    public void AButton_KeepsThePointerFromTheDiagram()
    {
        using var f = new Fixture();
        var box = f.Find("Zoom in")!.WindowBorderBox;
        var offset = f.Camera.Offset;
        f.Session.Window.MouseDown(box.X + 5, box.Y + 5);
        Assert.False(f.Camera.IsDragging);
        f.Session.Window.MoveMouse(box.X - 60, box.Y - 60);
        f.Session.Window.MouseUp(box.X - 60, box.Y - 60);
        f.Session.PumpFrame();
        Assert.Equal(offset, f.Camera.Offset);
    }

    [Fact]
    public void AnAppWithItsOwn_TurnsThemOff_AndADiagramWithNothingInItHasNone()
    {
        using var f = new Fixture();
        f.Find("Fit to view")!.Focus();
        f.Scene.Controls = false;
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.All(Names, n => Assert.Null(f.Find(n)));
        Assert.True(f.Surface.IsFocused);

        f.Scene.Controls = true;
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.All(Names, n => Assert.NotNull(f.Find(n)));

        f.Scene.View = new DiagramView([], [], []);
        f.Scene.Rebuild();
        f.Session.PumpFrames(2);
        Assert.All(Names, n => Assert.Null(f.Find(n)));
    }

    /// <summary>Where they do not fit side by side they are in several rows, all inside.</summary>
    [Fact]
    public void OverANarrowDiagram_TheyWrap()
    {
        using var f = new Fixture(width: 160, height: 400);
        var view = f.Surface.WindowBorderBox;
        Assert.All(Names, n =>
        {
            var box = f.Find(n)!.WindowBorderBox;
            Assert.True(box.X >= view.X && box.Right <= view.Right && box.Bottom <= view.Bottom, $"{n}: {box} in {view}");
        });
        Assert.True(f.Find("Zoom in")!.WindowBorderBox.Y < f.Find("Pan down")!.WindowBorderBox.Y);
    }

    public static TheoryData<string> Themes => ["Light", "Dark", .. ThemeCatalog.All.Select(t => t.Id)];

    /// <summary>The audit of <c>AccessibilityGalleryTests</c>, which has the framework's own controls, for
    /// the buttons here: at rest, hovered and focused.</summary>
    [Theory, MemberData(nameof(Themes))]
    public void TheButtons_PassTheAudit(string theme)
    {
        using var f = new Fixture(theme: theme switch
        {
            "Light" => Theme.Light,
            "Dark" => Theme.Dark,
            _ => ThemeCatalog.All.Single(t => t.Id == theme).ToTheme(),
        });
        void Audit(string state)
        {
            var found = f.Session.Window.AuditAccessibility().Where(x => x.Element is ViewButtons or ViewGlyph
                || x.Element.Parent is ViewButtons).ToList();
            Assert.True(found.Count == 0, $"{state}: {string.Join("\n", found)}");
        }
        Audit("at rest");
        var up = f.Find("Pan up")!.WindowBorderBox;
        f.Session.Window.MoveMouse(up.X + 9, up.Y + 9);
        f.Session.PumpFrames(20);
        Audit("hovered");
        f.Press(KeyCode.Tab);
        f.Press(KeyCode.Tab);
        f.Press(KeyCode.Tab);
        Assert.True(f.Find("Zoom in")!.IsFocused);
        Audit("focused");
    }

    private static bool Near((float X, float Y) a, (float X, float Y) b) => MathF.Abs(a.X - b.X) < 0.1f && MathF.Abs(a.Y - b.Y) < 0.1f;

    /// <summary>A game round the diagram leaves alone the keys the diagram acts on
    /// (docs/design/HOST-INPUT.md): with the focus on a node, on the buttons in the corner, and with
    /// each node a button of its own.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryKeyADiagramActsOn_IsSaidToBeUsed(bool first)
    {
        Assert.Empty(KeyUse.Unmarked(() => new KeysScene().Mount().Width(480).Height(380), out int used,
            (session, _) => session.Window.Window.FocusEdge(first)));
        Assert.True(used >= 4, $"{used} keys");
    }

    private sealed class KeysScene : Component
    {
        public override Element Build() => Diagram.Surface(PlacementTests.Sample()).Controls().ReducedMotion();
    }
}
