using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Testing;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// What follows an element's <see cref="Element.Transform"/> besides drawing and hit testing (plan 23
/// step 3, docs/design/ELEMENT-TRANSFORM.md): the boxes anything placed against an element reads
/// (<see cref="Element.ScreenBorderBox"/>, so popovers, the focus's arrow moves and the headless driver),
/// the accessibility tree's rectangles, culling, a click's place in a text, and the reveal walks, which
/// ask an <see cref="IRevealHost"/>. A zoomed diagram is the case: its nodes are drawn through a camera
/// transform, and before, each of these read the nodes' layout boxes.
/// </summary>
public sealed class ElementTransformTests : IDisposable
{
    public ElementTransformTests() => AccessibilityClients.Force = true;

    public void Dispose() => AccessibilityClients.Force = null;

    private static void AssertBox(Rect expected, Rect actual, string what, float within = 0.01f)
    {
        bool near = MathF.Abs(expected.X - actual.X) < within && MathF.Abs(expected.Y - actual.Y) < within
            && MathF.Abs(expected.Width - actual.Width) < within && MathF.Abs(expected.Height - actual.Height) < within;
        Assert.True(near, $"{what}: expected {expected}, got {actual}");
    }

    private static bool Inside(Rect inner, Rect outer, float slack = 0.5f) =>
        inner.X >= outer.X - slack && inner.Y >= outer.Y - slack
        && inner.Right <= outer.Right + slack && inner.Bottom <= outer.Bottom + slack;

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static AccessibilityNode? Find(AccessibilityNode? node, ElementId id)
    {
        if (node is null) return null;
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (Find(child, id) is { } found) return found;
        return null;
    }

    private static void AssertFresh(HeadlessSession session, AccessibilityNode tree, string what)
    {
        var diff = AccessibilityTreeDiffer.Diff(tree, session.Window.Window.BuildAccessibilityTree());
        Assert.True(diff.IsEmpty,
            $"{what}: the applied tree is not what a build makes: {string.Join(", ", diff.PropertyChanged.Select(c => c.PropertyName))}; {diff.Added.Count} added, {diff.Removed.Count} removed");
    }

    // ── The boxes placed against ──

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ScreenBorderBox_IsWhereTheBoxIsDrawn_Scaled_ScaledAndMoved_AndRotated(float windowScale)
    {
        using var session = HeadlessSession.Create(800, 600, windowScale);
        var child = Box.New().Width(100f).Height(50f);
        var host = Box.New().Width(200f).Height(100f).AlignItems(AlignItems.FlexStart).Children(child);
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(host));
        session.PumpFrame();
        AssertBox(new Rect(0, 0, 100, 50), child.ScreenBorderBox, "untransformed");

        // Half size about the host's centre (100, 50).
        host.Transform = Transform2D.Scale(0.5f);
        AssertBox(new Rect(50, 25, 100, 50), host.ScreenBorderBox, "the scaled host");
        AssertBox(new Rect(50, 25, 50, 25), child.ScreenBorderBox, "scaled");
        AssertBox(new Rect(50, 25, 50, 25), child.WindowBorderBox, "scaled, in the window");

        host.Transform = new Transform2D(0f, 0.5f, 0.5f, 30f, 10f);
        AssertBox(new Rect(80, 35, 50, 25), child.ScreenBorderBox, "scaled and moved");
        var content = child.ScreenContentBox;
        AssertBox(new Rect(80, 35, 50, 25), content, "its content box, with no padding");

        // A quarter turn clockwise about (100, 50): the child's corners go to x 100–150, y −50–50, and
        // its box is the turned one's bounds, as a browser's getBoundingClientRect has it.
        host.Transform = Transform2D.Rotate(90f);
        AssertBox(new Rect(100, -50, 50, 100), child.ScreenBorderBox, "rotated", within: 0.001f);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void TheHeadlessDriversClick_LandsOnTheDrawnButton_AndTheTextUnderTheClick_IsWhereTheCaretGoes(float windowScale)
    {
        using var session = HeadlessSession.Create(800, 600, windowScale);
        int clicks = 0;
        var button = Button.New("Go").Width(120f).Height(40f).OnClick(_ => clicks++);
        var field = TextInput.New("abcdefghij").Width(300f).Height(40f);
        // Laid out at the panel's left edge, 300 down; drawn at half size about the panel's centre
        // (300, 200): the button at 150–210 × 250–270, so its layout centre (60, 320) is far from it,
        // and the field at 150–300 × 270–290.
        var panel = Flex.Column().Width(600f).Height(400f).Padding(new Thickness(300, 0, 0, 0))
            .AlignItems(AlignItems.FlexStart).Children(button, field);
        panel.Transform = Transform2D.Scale(0.5f);
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(panel));
        session.PumpFrame();

        session.Window.Click(button);
        Assert.Equal(1, clicks);

        // The end of the drawn text: a click there puts the caret after the last letter, and one at its
        // start before the first. Mapped from the pointer without the transform, the start's click was
        // 150 into the field's text, past its end.
        var drawn = field.WindowContentBox;
        session.Window.Click(drawn.Right - 1, drawn.Y + drawn.Height / 2);
        session.PumpFrame();
        Assert.Equal(10, field.CursorPosition);
        session.Window.Click(drawn.X + 1, drawn.Y + drawn.Height / 2);
        session.PumpFrame();
        Assert.Equal(0, field.CursorPosition);
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void APopover_OpenedFromAButtonInAHalfScaleSubtree_OpensBelowTheDrawnButton(float windowScale)
    {
        using var session = HeadlessSession.Create(800, 600, windowScale);
        var anchor = Button.New("Filters").Width(120f).Height(40f);
        var panel = Flex.Column().Width(600f).Height(400f).Padding(new Thickness(300, 0, 0, 0))
            .AlignItems(AlignItems.FlexStart).Children(anchor);
        panel.Transform = Transform2D.Scale(0.5f);
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(panel));
        session.PumpFrame();

        var popover = new Popover(() => Flex.Column().Padding(6).Children(Button.New("Only open")));
        popover.Open(anchor);
        session.PumpFrame();
        session.PumpFrame(TimeSpan.FromMilliseconds(300));

        var drawn = anchor.WindowBorderBox;
        var card = popover.Card!.WindowBorderBox;
        AssertBox(new Rect(150, 250, 60, 20), drawn, "the drawn button");
        Assert.True(card.Y >= drawn.Bottom - 0.5f && card.Y <= drawn.Bottom + 12f,
            $"the card's top {card.Y} is not just below the drawn button's bottom {drawn.Bottom}");
        Assert.True(MathF.Abs(card.X - drawn.X) < 1f, $"the card starts at {card.X}, the drawn button at {drawn.X}");
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void ArrowKeys_MoveBetweenTheDrawnButtons_OfAScaledAndMovedGrid(float windowScale)
    {
        using var session = HeadlessSession.Create(500, 400, windowScale);
        session.Window.Window.ArrowKeysMoveFocus = true;
        var start = Button.New("S").Width(60f).Height(20f);
        var cells = new ButtonElement[4];
        for (int i = 0; i < cells.Length; i++) cells[i] = Button.New($"{"ABCD"[i]}").Width(100f).Height(40f);
        var grid = Flex.Column().Width(200f).Height(80f).Children(
            Flex.Row().Children(cells[0], cells[1]), Flex.Row().Children(cells[2], cells[3]));
        // Laid out under S (40–120 down); drawn at half size beside it: A at 150–200 × 0–20, B right of
        // A, C and D under them. From the layout boxes the grid is below S, and Right from S found nothing.
        grid.Transform = new Transform2D(0f, 0.5f, 0.5f, 100f, -60f);
        var root = Flex.Column().AlignItems(AlignItems.FlexStart).Children(start, Box.New().Height(20f), grid);
        session.Window.SetRoot(root);
        session.PumpFrame();
        Assert.Same(start, session.Window.Window.FocusedElement);
        AssertBox(new Rect(150, 0, 50, 20), cells[0].WindowBorderBox, "A, drawn");

        session.Window.PressKey(KeyCode.Right);
        Assert.Same(cells[0], session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Right);
        Assert.Same(cells[1], session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Down);
        Assert.Same(cells[3], session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Left);
        Assert.Same(cells[2], session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Up);
        Assert.Same(cells[0], session.Window.Window.FocusedElement);
        session.Window.PressKey(KeyCode.Left);
        Assert.Same(start, session.Window.Window.FocusedElement);
    }

    // ── Hit testing and culling ──

    /// <summary>The pointer meets a transformed element's clip in the parent's space, before the
    /// transform: what a zoomed node draws outside the box that cuts it takes no click.</summary>
    [Fact]
    public void AZoomedNode_CutOffByTheBoxAroundIt_DoesNotTakeThePointerWhereItIsCut()
    {
        using var session = HeadlessSession.Create(400, 300);
        var node = Box.New().Width(100f).Height(60f).Background(new Color(40, 90, 200));
        var layer = Box.New().Width(260f).Height(160f).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Children(node);
        // 20 of padding all round the cut; the node drawn three times its size covers it and the padding.
        var surface = Box.New().Width(300f).Height(200f).Padding(20).Overflow(Overflow.Hidden).Children(layer);
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(surface));
        session.PumpFrame();
        layer.Transform = Transform2D.Scale(3f);
        session.PumpFrame();

        var root = session.Window.Window.Root!;
        Assert.Same(node, HitTester.HitTest(root, new Point(150, 100)));
        // The node is drawn over 0–300 × 10–190; in the padding it is clipped away, so the surface's.
        Assert.Same(surface, HitTester.HitTest(root, new Point(5, 50)));
        Assert.Same(surface, HitTester.HitTest(root, new Point(295, 150)));
    }

    /// <summary>A box that counts how often it is drawn.</summary>
    private sealed class Counted : BoxElement
    {
        public int Renders;

        public override void Render(IRenderContext ctx)
        {
            Renders++;
            base.Render(ctx);
        }
    }

    /// <summary>200 boxes of 40 × 30 in a layer of 800 × 300, in a surface of 400 × 300 that cuts them.</summary>
    private static (BoxElement Surface, BoxElement Layer, Counted[] Boxes) Grid200()
    {
        var boxes = new Counted[200];
        for (int i = 0; i < boxes.Length; i++)
        {
            boxes[i] = new Counted();
            boxes[i].Width(40f).Height(30f).FlexShrink(0).Background(new Color((byte)(i % 255), 120, 200));
        }
        var layer = Flex.Row().FlexWrap(FlexWrap.Wrap).Width(800f).Height(300f).FlexShrink(0).Children(boxes);
        var surface = Box.New().Width(400f).Height(300f).Overflow(Overflow.Hidden).AlignItems(AlignItems.FlexStart)
            .Children(layer);
        return (surface, layer, boxes);
    }

    private static int[] DrawnInAFrame(HeadlessSession session, Element surface, Counted[] boxes)
    {
        foreach (var box in boxes) box.Renders = 0;
        surface.MarkPaintDirty();
        session.PumpFrame();
        return boxes.Select(b => b.Renders).ToArray();
    }

    [Fact]
    public void AScaledUpSubtree_DrawsOnlyTheBoxesInView()
    {
        using var session = HeadlessSession.Create(500, 400);
        var (surface, layer, boxes) = Grid200();
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(surface));
        session.PumpFrame();
        // Unscaled, the left half of the layer shows: 10 columns of 10.
        Assert.Equal(100, DrawnInAFrame(session, surface, boxes).Count(n => n > 0));

        layer.Transform = new Transform2D(0f, 3.7f, 3.7f, 13f, -7f);
        session.PumpFrame();
        var drawn = DrawnInAFrame(session, surface, boxes);
        var view = surface.ScreenContentBox;
        for (int i = 0; i < boxes.Length; i++)
        {
            var at = boxes[i].ScreenBorderBox;
            float across = MathF.Min(at.Right, view.Right) - MathF.Max(at.X, view.X);
            float down = MathF.Min(at.Bottom, view.Bottom) - MathF.Max(at.Y, view.Y);
            if (across > 1f && down > 1f) Assert.True(drawn[i] > 0, $"box {i} at {at} is in view and was not drawn");
            if (across < -1f || down < -1f) Assert.True(drawn[i] == 0, $"box {i} at {at} is out of view and was drawn");
        }
        Assert.InRange(drawn.Count(n => n > 0), 4, 30);
    }

    [Fact]
    public void ARotatedSubtree_StillDrawsEveryBoxInView_AndSkipsTheFarOnes()
    {
        using var session = HeadlessSession.Create(500, 400);
        var (surface, layer, boxes) = Grid200();
        session.Application.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(surface));
        session.PumpFrame();
        layer.Transform = new Transform2D(30f, 3f, 3f, 0f, 0f);
        session.PumpFrame();
        var drawn = DrawnInAFrame(session, surface, boxes);

        // Culled against the bounds of the view taken back through the turn, which hold all of it: a box
        // whose drawn middle is in view is drawn.
        var view = surface.ScreenContentBox;
        var m = layer.TransformMatrix;
        for (int i = 0; i < boxes.Length; i++)
        {
            var b = boxes[i].Layout.AbsoluteBorderBox;
            var middle = System.Numerics.Vector2.Transform(new System.Numerics.Vector2(b.X + b.Width / 2, b.Y + b.Height / 2), m);
            if (view.Contains(new Point(middle.X, middle.Y)))
                Assert.True(drawn[i] > 0, $"box {i}, drawn round ({middle.X}, {middle.Y}), is in view and was not drawn");
        }
        Assert.InRange(drawn.Count(n => n > 0), 1, 199);
    }

    // ── Accessibility ──

    [Theory]
    [InlineData(1f)]
    [InlineData(1.5f)]
    public void TheAccessibilityTree_PutsAScaledSubtreesNodesWhereTheyAreDrawn_AndOneZoomedOutOfViewOffscreen(float windowScale)
    {
        using var session = HeadlessSession.Create(800, 600, windowScale);
        var bridge = session.Window.InstallAccessibilityBridge();
        var near = Button.New("Near").Width(120f).Height(40f);
        var far = Button.New("Far").Width(120f).Height(40f);
        var label = TextB.New("A label").Width(200f);
        // Near 20 down the layer, the label 200, Far 406; the layer's centre is 250 down it.
        var layer = Flex.Column(gap: 10).Width(600f).Height(500f).Padding(20).Children(
            near, Box.New().Height(120f), label, Box.New().Height(170f), far);
        var view = ScrollView.Vertical().Width(700f).Height(500f).Children(
            Flex.Column().FlexShrink(0).Children(Box.New().Height(100f), layer, Box.New().Height(400f)));
        session.Window.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(view));
        session.PumpFrames(2);
        view.ScrollOffsetY = 30f;
        layer.Transform = new Transform2D(0f, 0.6f, 0.6f, -40f, 10f);
        for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(150));

        foreach (var element in new Element[] { near, label, far })
            AssertBox(element.WindowBorderBox, Find(bridge.CurrentTree, element.Id)!.BoundingRect, $"{element}", within: 0.02f);
        AssertFresh(session, bridge.CurrentTree!, "scaled in a scrolled view");

        // Zoomed in about the layer's centre: Far is pushed below the view, Near above it, the label stays.
        layer.Transform = new Transform2D(0f, 2.5f, 2.5f, 0f, 0f);
        for (int i = 0; i < 3; i++) session.PumpFrame(TimeSpan.FromMilliseconds(150));
        var farNode = Find(bridge.CurrentTree, far.Id)!;
        AssertBox(far.WindowBorderBox, farNode.BoundingRect, "Far, zoomed", within: 0.02f);
        Assert.True(farNode.IsOffscreen, $"Far at {farNode.BoundingRect} is past the view's {view.WindowContentBox}");
        Assert.True(Find(bridge.CurrentTree, near.Id)!.IsOffscreen);
        var labelNode = Find(bridge.CurrentTree, label.Id)!;
        AssertBox(label.WindowBorderBox, labelNode.BoundingRect, "the label, zoomed", within: 0.02f);
        Assert.False(labelNode.IsOffscreen, $"the label at {labelNode.BoundingRect} is in the view's {view.WindowContentBox}");
        AssertFresh(session, bridge.CurrentTree!, "zoomed in");
    }

    [Fact]
    public void AFocusMoveBetweenRowsOfAScaledList_IsPatchedWhereTheRowsAreDrawn()
    {
        using var session = HeadlessSession.Create(700, 500);
        var bridge = session.Window.InstallAccessibilityBridge();
        var list = VirtualListElement<int>.New()
            .ItemHeight(30f)
            .Items(Enumerable.Range(0, 40).ToList())
            .RenderWith((i, _) => Flex.Row(gap: 8).Children(TextB.New($"Row {i}").Width(100f),
                Button.New("Act").AutomationId($"act {i}")))
            .AccessibleItemLabel(i => $"Item {i}")
            .Width(400f).Height(300f);
        var layer = Flex.Column().Width(500f).Height(400f).Padding(40).Children(list);
        layer.Transform = new Transform2D(0f, 0.75f, 0.75f, 20f, -15f);
        session.Window.SetRoot(Box.New().AlignItems(AlignItems.FlexStart).Children(layer));
        session.PumpFrames(3);
        for (int i = 0; i < 2; i++) session.PumpFrame(TimeSpan.FromMilliseconds(150));

        ButtonElement Act(int row) => (ButtonElement)Descendants(list).First(e => e.AutomationId == $"act {row}");
        Act(2).Focus();
        session.PumpFrames(2);
        AssertBox(Act(2).WindowBorderBox, Find(bridge.CurrentTree, Act(2).Id)!.BoundingRect, "the first row's button", within: 0.02f);
        AssertFresh(session, bridge.CurrentTree!, "the first row opened");

        int trees = session.Window.AccessibilityTreesBuilt;
        var next = Act(5);
        next.Focus();
        session.PumpFrames(2);
        Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
        AssertBox(next.WindowBorderBox, Find(bridge.CurrentTree, next.Id)!.BoundingRect, "the patched row's button", within: 0.02f);
        AssertFresh(session, bridge.CurrentTree!, "after the patch");
    }

    // ── Reveal ──

    /// <summary>A camera that pans its layer to bring what is asked into view: its box's top-left 10 in
    /// from its own.</summary>
    private sealed class Camera : BoxElement, IRevealHost
    {
        public readonly List<(Element Target, Rect Box)> Asked = [];
        public BoxElement Layer = null!;

        public bool Reveal(Element target, Rect box)
        {
            Asked.Add((target, box));
            var content = Layout.AbsoluteContentBox;
            var t = Layer.Transform ?? Transform2D.Identity;
            Layer.Transform = t with
            {
                TranslateX = t.TranslateX + content.X + 10 - box.X,
                TranslateY = t.TranslateY + content.Y + 10 - box.Y,
            };
            return true;
        }
    }

    /// <summary>A page that scrolls, with a camera far down it; in the camera's layer, a first button at its
    /// top-left and a target 700 across and 800 down, drawn at half size.</summary>
    private static (ScrollViewElement Page, Camera Camera, ButtonElement First, ButtonElement Target) RevealScene()
    {
        var first = Button.New("First").Width(100f).Height(30f);
        var target = Button.New("Target").Width(100f).Height(30f);
        var layer = Flex.Column().Width(1000f).Height(1000f).AlignItems(AlignItems.FlexStart).Children(
            first, Box.New().Height(770f), Flex.Row().Children(Box.New().Width(700f), target));
        layer.Transform = Transform2D.Scale(0.5f);
        var camera = new Camera { Layer = layer };
        camera.Width(400f).Height(200f).Overflow(Overflow.Hidden).AlignItems(AlignItems.FlexStart).Children(layer);
        var page = ScrollView.Vertical().Height(Dimension.Px(300)).Children(
            Flex.Column().FlexShrink(0).Children(Box.New().Height(600f), camera, Box.New().Height(600f)));
        return (page, camera, first, target);
    }

    [Fact]
    public void Tab_ToAButtonAHostKeepsOutOfView_AsksTheHost_ThenThePageShowsTheHost()
    {
        using var session = HeadlessSession.Create(500, 300);
        var (page, camera, first, target) = RevealScene();
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(page));
        session.PumpFrame();
        var drawn = target.ScreenBorderBox;   // the page unscrolled: in the camera's layout space
        first.Focus();
        session.PumpFrame();
        Assert.Equal(0f, page.ScrollOffsetY);

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();

        Assert.Same(target, session.Window.Window.FocusedElement);
        var (asked, box) = Assert.Single(camera.Asked);
        Assert.Same(target, asked);
        AssertBox(drawn, box, "the box the host was asked to show");
        session.PumpFrame();
        Assert.True(Inside(target.WindowBorderBox, camera.WindowContentBox),
            $"the target at {target.WindowBorderBox} is outside the camera's {camera.WindowContentBox}");
        Assert.True(Inside(camera.WindowBorderBox, page.WindowContentBox),
            $"the camera at {camera.WindowBorderBox} is outside the page's view {page.WindowContentBox}");
    }

    [Fact]
    public void AScreenReadersScrollIntoView_AsksTheHostToo()
    {
        using var session = HeadlessSession.Create(500, 300);
        var actions = session.Window.InstallActionRouter();
        var (page, camera, _, target) = RevealScene();
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(page));
        session.PumpFrames(2);
        var drawn = target.ScreenBorderBox;

        actions.ScrollElementIntoView(target.Id);
        session.PumpFrames(2);

        var (asked, box) = Assert.Single(camera.Asked);
        Assert.Same(target, asked);
        AssertBox(drawn, box, "the box the host was asked to show");
        Assert.True(Inside(camera.WindowBorderBox, page.WindowContentBox),
            $"the camera at {camera.WindowBorderBox} is outside the page's view {page.WindowContentBox}");
    }

    [Fact]
    public void Tab_IntoAScaledSubtreeInAScrollView_ScrollsTheDrawnBoxIntoView()
    {
        using var session = HeadlessSession.Create(500, 300);
        var first = Button.New("First").Width(100f).Height(30f);
        var target = Button.New("Target").Width(100f).Height(30f);
        // Laid out 1,400 down; drawn at half size about the layer's centre (800 down): at 1,100.
        var layer = Flex.Column().Width(400f).Height(1600f).AlignItems(AlignItems.FlexStart).Children(
            first, Box.New().Height(1370f), target);
        layer.Transform = Transform2D.Scale(0.5f);
        var page = ScrollView.Vertical().Height(Dimension.Px(300)).Children(Flex.Column().FlexShrink(0).Children(layer));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(page));
        session.PumpFrame();
        first.Focus();
        session.PumpFrame();

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();

        Assert.Same(target, session.Window.Window.FocusedElement);
        Assert.True(Inside(target.WindowBorderBox, page.WindowContentBox),
            $"the target at {target.WindowBorderBox} is outside the page's view {page.WindowContentBox}, scrolled {page.ScrollOffsetY}");
    }
}
