using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// Moving a tab with no drag (plan 25, step 2.7; WCAG 2.5.7 and 2.1.1): along its strip and to another
/// strip of its group, from its context menu, by clicks alone and by keys alone.
/// </summary>
public class TabsMoveMenuTests
{
    /// <summary>Two strips of one group, whose tabs the app moves when asked.</summary>
    private sealed class TwoStrips : Component
    {
        public readonly List<string> Left = ["a", "b", "c"];
        public readonly List<string> Right = ["x"];
        public readonly List<TabDrop> Drops = [];
        public string? RightName = "Archive";
        public bool OwnMenu;
        public bool RightOff;
        public TabPlacement Placement = TabPlacement.Top;

        public void Refresh() => MarkDirty();

        public override Element Build() => Flex.Row().Children(
            Strip(Left, Right, "Work"), Strip(Right, Left, RightName).Enabled(!RightOff));

        private Element Strip(List<string> names, List<string> others, string? name)
        {
            var tabs = Tabs.New().Placement(Placement)
                .OnTabMoved((from, to) =>
                {
                    var moved = names[from];
                    names.RemoveAt(from);
                    names.Insert(to, moved);
                    MarkDirty();
                })
                .DragGroup("g", drop =>
                {
                    Drops.Add(drop);
                    others.Remove(drop.Key);
                    names.Insert(drop.ToIndex, drop.Key);
                    MarkDirty();
                });
            tabs.AccessibleName = name;
            foreach (var n in names)
                tabs.Tab(new TabItem
                {
                    Key = n,
                    Label = n,
                    Content = () => TextElement.New("panel " + n),
                    ContextMenu = OwnMenu ? () => [new ContextMenuItem { Label = "Close" }] : null,
                });
            return tabs.Width(300).Height(200);
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(640, 300);
        public readonly TwoStrips App;
        public readonly ComponentHost Host;
        public HeadlessWindow Window => Session.Window;

        public Fixture(TwoStrips? app = null)
        {
            App = app ?? new TwoStrips();
            Host = App.Mount();
            Window.SetRoot(Host);
            Session.PumpFrames(2);
        }

        public Element Tab(string name) =>
            LayoutProbe.Descendants<Element>(Host).Single(e => e.Role == AccessibilityRole.Tab
                && LayoutProbe.Descendants<TextElement>(e).First().Content == name);

        public string[] Menu => Items.Select(n => n.Name!.Split(',')[0]).ToArray();
        public IEnumerable<AccessibilityNode> Items => Walk(Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem);

        public void OpenBy(string tab)
        {
            Window.RightClick(Tab(tab));
            Session.PumpFrames(2);
        }

        public void ClickItem(string name)
        {
            var at = Items.Single(n => n.Name!.Split(',')[0] == name).BoundingRect;
            Window.Click(at.X + at.Width / 2, at.Y + at.Height / 2);
            Session.PumpFrames(2);
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrames(2);
        }

        public void Dispose() => Session.Dispose();
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);

    [Fact]
    public void ADisabledStrip_IsNoPlaceToGo_AsForADrag()
    {
        using var f = new Fixture(new TwoStrips { RightOff = true });
        f.OpenBy("b");
        Assert.Equal(["Move left", "Move right"], f.Menu);
        f.Press(KeyCode.Escape);

        // Disabled with the menu open.
        f.App.RightOff = false;
        f.App.Refresh();
        f.Session.PumpFrames(2);
        f.OpenBy("b");
        f.App.RightOff = true;
        f.App.Refresh();
        f.Session.PumpFrames(2);
        f.ClickItem("Move to Archive");
        Assert.Empty(f.App.Drops);
    }

    [Fact]
    public void ByClicksAlone_ATabMovesAlongItsStrip_AndToAnother()
    {
        using var f = new Fixture();
        f.OpenBy("b");
        Assert.Equal(["Move left", "Move right", "Move to Archive"], f.Menu);
        f.ClickItem("Move left");
        Assert.Equal(["b", "a", "c"], f.App.Left);

        f.OpenBy("b");
        f.ClickItem("Move right");
        Assert.Equal(["a", "b", "c"], f.App.Left);

        f.OpenBy("b");
        f.ClickItem("Move to Archive");
        // As a drop past the last tab of that strip.
        Assert.Equal([new TabDrop("b", 1, 1)], f.App.Drops);
        Assert.Equal((["a", "c"], ["x", "b"]), (f.App.Left.ToArray(), f.App.Right.ToArray()), Same);
    }

    [Fact]
    public void ByKeysAlone_TheTabMoves_AndTheKeyboardGoesWithIt()
    {
        using var f = new Fixture();
        var bridge = f.Window.InstallAccessibilityBridge();
        f.Session.PumpFrame();
        f.Press(KeyCode.Tab);
        Assert.True(f.Tab("a").IsFocused);

        // "Move left" is disabled, so the menu opens on "Move right".
        f.Press(KeyCode.F10, KeyModifiers.Shift);
        f.Press(KeyCode.Enter);
        Assert.Equal(["b", "a", "c"], f.App.Left);
        Assert.True(f.Tab("a").IsFocused);

        bridge.ClearAnnouncements();
        f.Press(KeyCode.Menu);
        f.Press(KeyCode.End);
        f.Press(KeyCode.Enter);
        Assert.Equal((["b", "c"], ["x", "a"]), (f.App.Left.ToArray(), f.App.Right.ToArray()), Same);
        Assert.True(f.Tab("a").IsFocused);
        Assert.Equal(["a, tab 2 of 2"], bridge.Announcements.Select(a => a.Text));
    }

    /// <summary>A finger's way, which never drags a tab.</summary>
    [Fact]
    public void ALongPressOpensTheMenu()
    {
        using var f = new Fixture();
        f.Window.LongPress(f.Tab("c"));
        f.Session.PumpFrames(2);
        Assert.Equal(["Move left", "Move right", "Move to Archive"], f.Menu);
    }

    [Fact]
    public void AtTheEnds_TheMoveIsDisabled()
    {
        using var f = new Fixture();
        f.OpenBy("a");
        Assert.Equal([false, true, true], f.Items.Select(n => n.IsEnabled));
        f.Press(KeyCode.Escape);
        f.OpenBy("c");
        Assert.Equal([true, false, true], f.Items.Select(n => n.IsEnabled));
    }

    [Fact]
    public void TheAppsOwnItemsComeFirst()
    {
        using var f = new Fixture(new TwoStrips { OwnMenu = true });
        f.OpenBy("a");
        Assert.Equal(["Close", "Move left", "Move right", "Move to Archive"], f.Menu);
        Assert.True(f.Tab("a").ContextMenuItems!()[1].IsSeparator);
    }

    [Fact]
    public void AStripDownTheSide_MovesUpAndDown_AndOneWithNoNameIsCalledByItsOpenTab()
    {
        using var f = new Fixture(new TwoStrips { Placement = TabPlacement.Left, RightName = null });
        f.OpenBy("b");
        Assert.Equal(["Move up", "Move down", "Move to the tabs with x"], f.Menu);
        f.Press(KeyCode.Escape);

        // The only tab of its strip has nowhere to go along it.
        f.OpenBy("x");
        Assert.Equal(["Move to Work"], f.Menu);
        f.ClickItem("Move to Work");
        f.OpenBy("x");
        Assert.Equal(["Move up", "Move down"], f.Menu.Take(2));
    }

    /// <summary>A tab with no menu of its own that cannot go anywhere leaves the menu to what is around
    /// the strip, as one that cannot be dragged does.</summary>
    [Fact]
    public void WithNowhereToGo_TheMenuAroundTheStripOpens()
    {
        var tabs = Tabs.New().OnTabMoved((_, _) => { }).Tab("only", () => TextElement.New("p"));
        var box = Box.New().Children(tabs);
        box.ContextMenuItems = () => [new ContextMenuItem { Label = "Around" }];
        using var session = HeadlessSession.Create(400, 200);
        session.Window.SetRoot(box);
        session.PumpFrames(2);
        var header = LayoutProbe.Descendants<Element>(tabs).Single(e => e.Role == AccessibilityRole.Tab);
        session.Window.RightClick(header);
        session.PumpFrames(2);
        var item = Walk(session.Window.AccessibilityTree).Single(n => n.Role == AccessibilityRole.MenuItem);
        Assert.Equal("Around", item.Name);
    }

    private static bool Same((string[], string[]) a, (string[], string[]) b) =>
        a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2);
}
