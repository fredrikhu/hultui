using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Moving tabs. Headers were not draggable and the header's key handler left every chord alone,
/// so a tab stayed where the app put it. Now a strip with <see cref="TabsElement.OnTabMoved"/>
/// asks the app to move a tab dragged along it or moved with Ctrl+Shift+PageUp/PageDown, shows
/// where a dragged tab would go, and says the moved tab's new place to a reader; strips of one
/// <see cref="TabsElement.DragGroup"/> take each other's keyed tabs.
/// </summary>
public class TabsReorderTests
{
    private static Element Strip(TabsElement tabs) =>
        LayoutProbe.Descendants<Element>(tabs).First(e => e.Role == AccessibilityRole.TabList);

    private static IReadOnlyList<Element> Headers(TabsElement tabs) => Strip(tabs).Children;

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static Point Centre(Element e)
    {
        var box = e.WindowBorderBox;
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    /// <summary>A point a little past the middle of <paramref name="e"/>, along the strip.</summary>
    private static Point PastCentre(Element e)
    {
        var box = e.WindowBorderBox;
        return new Point(box.X + box.Width * 0.75f, box.Y + box.Height / 2);
    }

    private static HeadlessSession Show(Element root)
    {
        var session = HeadlessSession.Create(640, 240);
        session.Application.SetRoot(root);
        session.PumpFrames(2);
        return session;
    }

    private static TabsElement Three(List<(int, int)> moves) => Tabs.New()
        .OnTabMoved((from, to) => moves.Add((from, to)))
        .Tab("a", () => TextElement.New("a"))
        .Tab("b", () => TextElement.New("b"))
        .Tab("c", () => TextElement.New("c"));

    /// <summary>The app's keyed tabs, which it moves when asked.</summary>
    private sealed class Movable : Component
    {
        public readonly List<string> Names = ["a", "b", "c"];
        public readonly List<Element> Built = [];

        public override Element Build() =>
            Names.Aggregate(
                Tabs.New().OnTabMoved((from, to) =>
                {
                    var name = Names[from];
                    Names.RemoveAt(from);
                    Names.Insert(to, name);
                    MarkDirty();
                }),
                (tabs, name) => tabs.Tab(new TabItem
                {
                    Key = name,
                    Label = name,
                    KeepAlive = true,
                    Content = () => { var panel = TextElement.New(name); Built.Add(panel); return panel; },
                }));
    }

    [Fact]
    public void DraggingATabPastItsNeighbour_AsksToMoveIt()
    {
        var moves = new List<(int, int)>();
        var tabs = Three(moves);
        using var session = Show(Box.New().Children(tabs));

        session.Window.Drag(Centre(Headers(tabs)[0]), PastCentre(Headers(tabs)[2]));
        Assert.Equal([(0, 2)], moves);

        // Back onto itself: nowhere new to go.
        var h1 = Headers(tabs)[1].WindowBorderBox;
        session.Window.Drag(Centre(Headers(tabs)[1]), new Point(h1.X + h1.Width * 0.6f, h1.Y + h1.Height / 2));
        Assert.Equal([(0, 2)], moves);
    }

    [Fact]
    public void ADraggedMove_IsAnnouncedToo()
    {
        var app = new Movable();
        var root = app.Mount();
        using var session = Show(root);
        var bridge = session.Window.InstallAccessibilityBridge();
        var tabs = LayoutProbe.Descendants<TabsElement>(root).Single();

        session.Window.Drag(Centre(Headers(tabs)[0]), PastCentre(Headers(tabs)[1]));
        session.PumpFrames(2);

        Assert.Equal(["b", "a", "c"], app.Names);
        Assert.Same(Headers(tabs)[1], Focused(session));
        Assert.Contains(bridge.Announcements, a => a.Text == "a, tab 2 of 3");
    }

    [Fact]
    public void TheGapIsShownWhileDragging_AndGoneAfter()
    {
        var moves = new List<(int, int)>();
        var tabs = Three(moves);
        var panelArea = Box.New().Height(100);
        using var session = Show(Box.New().Children(tabs, panelArea));

        var from = Centre(Headers(tabs)[0]);
        session.Window.MouseDown(from.X, from.Y);
        session.Window.MoveMouse(from.X + 8, from.Y);
        var to = PastCentre(Headers(tabs)[2]);
        session.Window.MoveMouse(to.X, to.Y);
        Assert.Equal(3, tabs.ShownDropGap);

        var away = Centre(panelArea);
        session.Window.MoveMouse(away.X, away.Y);
        Assert.Equal(-1, tabs.ShownDropGap);

        session.Window.MouseUp(away.X, away.Y);
        Assert.Equal(-1, tabs.ShownDropGap);
        Assert.Empty(moves);
    }

    [Fact]
    public void ATabMovedByTheApp_KeepsTheSelectionTheKeyboardAndItsPanel()
    {
        var app = new Movable();
        var root = app.Mount();
        using var session = Show(root);
        var bridge = session.Window.InstallAccessibilityBridge();
        var tabs = LayoutProbe.Descendants<TabsElement>(root).Single();
        session.Window.Click(Headers(tabs)[1]);
        session.PumpFrames(2);
        var panel = app.Built[^1];

        Headers(tabs)[1].Focus();
        session.Window.PressKey(KeyCode.PageDown, KeyModifiers.Ctrl | KeyModifiers.Shift);
        session.PumpFrames(2);

        Assert.Equal(["a", "c", "b"], app.Names);
        Assert.Equal(2, tabs.SelectedIndex);
        Assert.Same(Headers(tabs)[2], Focused(session));
        Assert.Same(panel, LayoutProbe.Descendants<Element>(tabs).Single(e => e.Role == AccessibilityRole.TabPanel).Children[0]);
        Assert.Contains(bridge.Announcements, a => a.Text == "b, tab 3 of 3");
    }

    [Fact]
    public void TheMoveKeysStopAtTheEnds_AndNeedOnTabMoved()
    {
        var moves = new List<(int, int)>();
        int heard = 0;
        var withMoves = Three(moves);
        var without = Tabs.New().Tab("x", () => TextElement.New("x")).Tab("y", () => TextElement.New("y"));
        var root = Box.New().Children(withMoves, without);
        root.OnKeyDown(e => { if (e.Key == KeyCode.PageUp) heard++; });
        using var session = Show(root);

        Headers(withMoves)[0].Focus();
        session.Window.PressKey(KeyCode.PageUp, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Assert.Empty(moves);
        Assert.Equal(0, heard);

        Headers(without)[0].Focus();
        session.Window.PressKey(KeyCode.PageUp, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Assert.Equal(1, heard);
    }

    private static TabsElement Grouped(string group, List<(int, int)> moves, List<TabDrop> drops, params (string? Key, string Label)[] tabs)
    {
        var strip = Tabs.New().Width(300).OnTabMoved((from, to) => moves.Add((from, to))).DragGroup(group, drops.Add);
        foreach (var (key, label) in tabs)
            strip.Tab(new TabItem { Key = key, Label = label, Content = () => TextElement.New(label) });
        return strip;
    }

    [Fact]
    public void ATabDraggedToAnotherStripOfTheGroup_ArrivesThere()
    {
        var leftMoves = new List<(int, int)>();
        var rightMoves = new List<(int, int)>();
        var leftDrops = new List<TabDrop>();
        var rightDrops = new List<TabDrop>();
        var left = Grouped("g", leftMoves, leftDrops, ("a", "a"), ("b", "b"));
        var right = Grouped("g", rightMoves, rightDrops, ("x", "x"), ("y", "y"));
        using var session = Show(Flex.Row().Children(left, right));

        session.Window.Drag(Centre(Headers(left)[1]), PastCentre(Headers(right)[0]));

        Assert.Equal([new TabDrop("b", 1, 1)], rightDrops);
        Assert.Empty(leftMoves);
        Assert.Empty(rightMoves);
        Assert.Empty(leftDrops);
    }

    [Fact]
    public void OnlyKeyedTabsOfTheSameGroupCross()
    {
        var moves = new List<(int, int)>();
        var drops = new List<TabDrop>();
        var unkeyed = Grouped("g", moves, drops, (null, "plain"), ("k", "keyed"));
        var otherGroup = Grouped("h", moves, drops, ("o", "other"), ("p", "more"));
        var target = Grouped("g", moves, drops, ("x", "x"), ("y", "y"));
        using var session = Show(Flex.Column().Children(unkeyed, otherGroup, target));

        foreach (var from in new[] { Headers(unkeyed)[0], Headers(otherGroup)[0] })
        {
            var start = Centre(from);
            var over = Centre(Headers(target)[0]);
            session.Window.MouseDown(start.X, start.Y);
            session.Window.MoveMouse(start.X + 8, start.Y);
            session.Window.MoveMouse(over.X, over.Y);
            Assert.Equal(-1, target.ShownDropGap);
            session.Window.MouseUp(over.X, over.Y);
        }

        Assert.Empty(drops);
        Assert.Empty(moves);
    }
}
