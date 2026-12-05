using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A strip with more tabs than fit. It was a plain row: long labels wrapped and made it taller,
/// and many tabs ran past the edge with nothing to reach them. With
/// <see cref="TabsElement.StripOverflow"/> set to <see cref="TabStripOverflow.Scroll"/> the tabs
/// shrink to <see cref="TabsElement.LabelWidth"/>'s minimum, then the strip scrolls (wheel, ‹ ›,
/// the edge while dragging), keeps the open tab in view, and ▾ or
/// <see cref="TabsElement.ShowTabList"/> lists every tab.
/// </summary>
public class TabsOverflowTests
{
    /// <summary>An app's scrolling strip, rebuilt on demand.</summary>
    private sealed class Strip : Component
    {
        public int Count = 30;
        public int? Selected;
        public float Width = 400;
        public TabPlacement Placement = TabPlacement.Top;
        public readonly List<int> Changed = [];
        public readonly List<(int, int)> Moves = [];
        public int Closed;
        public readonly Ref<TabsElement> Live = new();

        public void Rebuild() => MarkDirty();

        public override Element Build()
        {
            var tabs = Tabs.New().StripOverflow(TabStripOverflow.Scroll).LabelWidth(40, 120)
                .Placement(Placement).OnTabChanged(Changed.Add).OnTabMoved((from, to) => Moves.Add((from, to)));
            if (Selected is { } open) tabs.Selected(open);
            for (int i = 0; i < Count; i++)
            {
                int n = i;
                tabs.Tab(new TabItem
                {
                    Key = $"t{n}",
                    Label = n == 7 ? "Fonts" : $"Documents {n}",
                    Content = () => TextElement.New($"page {n}"),
                    OnClose = () => Closed++,
                });
            }
            return Box.New().Width(Width).Height(200).Children(tabs.FlexGrow(1).WithRef(Live));
        }
    }

    private static (HeadlessSession Session, Strip App, TabsElement Tabs) Mount(Strip app, int height = 240, int frames = 3)
    {
        var session = HeadlessSession.Create(600, height);
        session.Application.SetRoot(app.Mount());
        session.PumpFrames(frames);
        return (session, app, app.Live.Current!);
    }

    private static Element TabList(TabsElement tabs) =>
        LayoutProbe.Descendants<Element>(tabs).First(e => e.Role == AccessibilityRole.TabList);

    private static IReadOnlyList<Element> Headers(TabsElement tabs) => TabList(tabs).Children;

    private static ScrollViewElement Scroller(TabsElement tabs) =>
        LayoutProbe.Descendants<ScrollViewElement>(tabs).Single();

    private static bool InView(Element header, TabsElement tabs)
    {
        var h = header.WindowBorderBox;
        var v = Scroller(tabs).WindowBorderBox;
        return h.X >= v.X - 0.5f && h.Right <= v.Right + 0.5f && h.Y >= v.Y - 0.5f && h.Bottom <= v.Bottom + 0.5f;
    }

    private static bool HasButton(HeadlessSession session, string name) =>
        session.Window.FindByRole(AccessibilityRole.Button, name) is not null;

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode? node)
    {
        if (node is null) yield break;
        yield return node;
        foreach (var child in node.Children)
            foreach (var d in Walk(child))
                yield return d;
    }

    private static Point Centre(Element e)
    {
        var box = e.WindowBorderBox;
        return new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    [Fact]
    public void TabsShrinkToTheirMinimum_ThenTheStripScrolls()
    {
        var (session, app, tabs) = Mount(new Strip { Count = 3 });
        using var _ = session;

        Assert.All(Headers(tabs), h => Assert.True(h.Children[0].Layout.Width > 41f));
        Assert.False(HasButton(session, "All tabs"));

        app.Count = 20;
        app.Rebuild();
        session.PumpFrames(2);
        Assert.All(Headers(tabs), h => Assert.Equal(40f, h.Children[0].Layout.Width, 1f));
        var scroller = Scroller(tabs);
        Assert.True(scroller.ContentWidth > scroller.Layout.Width);
        Assert.True(HasButton(session, "All tabs"));
        Assert.True(HasButton(session, "Scroll tabs left"));
        Assert.True(HasButton(session, "Scroll tabs right"));

        app.Count = 3;
        app.Rebuild();
        session.PumpFrames(2);
        Assert.False(HasButton(session, "All tabs"));
        Assert.False(HasButton(session, "Scroll tabs left"));
        Assert.False(HasButton(session, "Scroll tabs right"));
    }

    [Fact]
    public void TheOpenTabIsKeptInView()
    {
        // A restored session: the last of thirty tabs is open from the start.
        var (session, app, tabs) = Mount(new Strip { Selected = 29 });
        using var _ = session;

        Assert.True(HasButton(session, "All tabs"));
        Assert.True(InView(Headers(tabs)[29], tabs));

        // Wheeled back to the start, a rebuild that changes nothing leaves it there.
        var at = Centre(Scroller(tabs));
        session.Window.Wheel(at.X, at.Y, 0, 100);
        session.PumpFrame();
        Assert.Equal(0f, Scroller(tabs).ScrollOffsetX);
        app.Rebuild();
        session.PumpFrames(2);
        Assert.Equal(0f, Scroller(tabs).ScrollOffsetX);

        // Less room: the open tab comes back into view.
        app.Width -= 100;
        app.Rebuild();
        session.PumpFrames(2);
        Assert.True(InView(Headers(tabs)[29], tabs));
    }

    [Fact]
    public void TheStepButtonsStepByATab()
    {
        var (session, _, tabs) = Mount(new Strip());
        using var __ = session;
        var view = Scroller(tabs).WindowBorderBox;
        var cut = Headers(tabs).First(h => h.WindowBorderBox.Right > view.Right + 0.5f);

        session.Window.Click(session.Window.FindByRole(AccessibilityRole.Button, "Scroll tabs right")!.Element);
        session.PumpFrame();

        Assert.True(InView(cut, tabs));
        Assert.Equal(view.Right, cut.WindowBorderBox.Right, 0.5f);
    }

    [Fact]
    public void TheListOpensTabs()
    {
        var (session, app, tabs) = Mount(new Strip(), height: 1100);
        using var _ = session;

        tabs.ShowTabList();
        session.PumpFrame();
        var items = Walk(session.Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem).ToList();
        Assert.Equal(30, items.Count);
        Assert.True(items[0].IsToggled);
        Assert.All(items.Skip(1), i => Assert.False(i.IsToggled == true));
        var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Last();
        Assert.Equal(0, menu.HoveredIndex);

        // The menu's type-ahead finds a tab by name.
        foreach (char c in "fo")
            session.Window.PressKey((KeyCode)((int)KeyCode.A + (c - 'a')), layoutKey: c, text: c.ToString());
        Assert.Equal(7, menu.HoveredIndex);

        var entry = items[25].BoundingRect;
        session.Window.Click(entry.X + entry.Width / 2, entry.Y + entry.Height / 2);
        session.PumpFrames(2);

        Assert.Equal(25, tabs.SelectedIndex);
        Assert.Equal([25], app.Changed);
        Assert.True(InView(Headers(tabs)[25], tabs));
    }

    [Fact]
    public void TheListButton_FromTheKeyboard_StartsOnTheFirstEntry()
    {
        var (session, _, tabs) = Mount(new Strip { Selected = 3 }, height: 1100);
        using var __ = session;

        session.Window.FindByRole(AccessibilityRole.Button, "All tabs")!.Element.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrame();

        Assert.Equal(0, session.Window.OverlayContents.OfType<ContextMenuElement>().Last().HoveredIndex);
    }

    [Fact]
    public void AMiddleClickInAScrollingStrip_ClosesAndDoesNotAutoscroll()
    {
        var (session, app, tabs) = Mount(new Strip());
        using var _ = session;
        float offset = Scroller(tabs).ScrollOffsetX;

        session.Window.Click(Headers(tabs)[1], MouseButton.Middle);
        session.PumpFrame();

        Assert.Equal(1, app.Closed);
        Assert.Equal(offset, Scroller(tabs).ScrollOffsetX);

        // Held and moved away, as an autoscroll starts: the strip does not scroll, and a release
        // that far off closes nothing.
        var from = Centre(Headers(tabs)[1]);
        session.Window.MouseDown(from.X, from.Y, MouseButton.Middle);
        session.Window.MoveMouse(from.X + 80, from.Y);
        for (int i = 0; i < 10; i++) session.PumpFrame(TimeSpan.FromMilliseconds(16));
        session.Window.MouseUp(from.X + 80, from.Y, MouseButton.Middle);

        Assert.Equal(1, app.Closed);
        Assert.Equal(offset, Scroller(tabs).ScrollOffsetX);
    }

    [Fact]
    public void ADraggedTabNearTheEnd_ScrollsTheStrip()
    {
        var (session, app, tabs) = Mount(new Strip());
        using var __ = session;
        var view = Scroller(tabs).WindowBorderBox;
        var from = Centre(Headers(tabs)[0]);

        session.Window.MouseDown(from.X, from.Y);
        session.Window.MoveMouse(from.X + 8, from.Y);
        session.Window.MoveMouse(view.Right - 10, from.Y);
        float before = Scroller(tabs).ScrollOffsetX;
        session.Window.MoveMouse(view.Right - 9, from.Y);
        session.Window.MoveMouse(view.Right - 8, from.Y);

        Assert.Equal(before + 24f, Scroller(tabs).ScrollOffsetX, 0.5f);

        // The drop goes where the mark is, though the release's own last look scrolls again.
        session.Window.MoveMouse(view.Right - 8, from.Y);
        int gap = tabs.ShownDropGap;
        session.Window.MouseUp(view.Right - 8, from.Y);
        Assert.Equal([(0, gap - 1)], app.Moves);
    }

    /// <summary>Options turned on and off on the live element: the tree goes back to the plain
    /// one, and the header with the keyboard keeps it throughout.</summary>
    [Fact]
    public void OptionsTurnedOnAndOff_KeepTheTreeAndTheKeyboard()
    {
        var tabs = Tabs.New().Tab("A", () => TextElement.New("a")).Tab("B", () => TextElement.New("b"));
        using var session = HeadlessSession.Create(480, 240);
        session.Application.SetRoot(Box.New().Children(tabs));
        session.PumpFrames(2);
        var strip = TabList(tabs);
        Headers(tabs)[1].Focus();
        var focused = session.Window.Window.FocusedElement;

        tabs.StripOverflow(TabStripOverflow.Scroll).OnNewTab(() => { });
        session.PumpFrames(2);
        Assert.Same(focused, session.Window.Window.FocusedElement);
        Assert.Same(strip, TabList(tabs));
        Assert.NotSame(strip, tabs.Children[0]);

        tabs.StripOverflow(TabStripOverflow.None);
        session.PumpFrames(2);
        Assert.Same(focused, session.Window.Window.FocusedElement);
        Assert.True(session.Window.Window.IsInTree(focused!));
    }

    [Fact]
    public void ASideStripScrollsDownwards()
    {
        var (session, _, tabs) = Mount(new Strip { Placement = TabPlacement.Left, Selected = 29 });
        using var __ = session;

        Assert.True(InView(Headers(tabs)[29], tabs));
        Assert.True(HasButton(session, "All tabs"));
        Assert.False(HasButton(session, "Scroll tabs left"));
        Assert.False(HasButton(session, "Scroll tabs right"));
    }
}
