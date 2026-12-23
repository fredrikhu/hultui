#pragma warning disable CA1416
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A dropdown's list, a context menu and a menu bar's menu taller than the window. They ran past the
/// window's edge — a dropdown of a few hundred branches 8,795 px tall in a 600 px window, over its own
/// control — with no way to the rows out there but the keyboard, which moved the highlight out of
/// sight. Now such a list is cut to the window (a dropdown's to the room beside its control), scrolls
/// by the wheel, a finger and its bar, and scrolls to each item a key moves to. A list that fits is
/// as it was (ControlGoldenTests.Dropdown_OpenList_ThatFits).
/// </summary>
public class DropdownLongListTests
{
    private static readonly string[] Words =
    [
        "apple", "birch", "cedar", "delta", "ember", "fjord", "grove", "harbor", "iris", "juniper", "kestrel",
        "lagoon", "maple", "nectar", "orchid", "pine", "quartz", "raven", "sage", "tundra", "umber", "violet",
        "willow", "xenon", "yarrow",
    ];

    /// <summary>300 items, twelve to a word: "apple-00" … "yarrow-11".</summary>
    private static string[] Items() => Enumerable.Range(0, 300).Select(i => $"{Words[i / 12]}-{i % 12:00}").ToArray();

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session;
        public readonly DropdownElement Dropdown;
        public readonly string[] Labels = Items();

        public Fixture(int width = 800, int height = 600, int selected = -1, float top = 40)
        {
            Session = HeadlessSession.Create(width, height);
            Dropdown = HultUI.Core.Builders.Dropdown.New(Labels, selected);
            Session.Window.SetRoot(Box.New().Padding(new Thickness(top, 40, 0, 40)).Children(Dropdown));
            Session.PumpFrame();
            Dropdown.Focus();
            Session.PumpFrame();
        }

        public HeadlessWindow Window => Session.Window;
        public ContextMenuElement List => Dropdown.OpenList!;

        public void Open()
        {
            Window.PressKey(KeyCode.Enter);
            Session.PumpFrames(2);
            Assert.True(Dropdown.IsOpen);
        }

        public void Key(KeyCode key)
        {
            Window.PressKey(key);
            Session.PumpFrames(2);
        }

        public void Type(char c)
        {
            Window.PressKey((KeyCode)((int)KeyCode.A + (c - 'a')), layoutKey: c, text: c.ToString());
            Session.PumpFrames(2);
        }

        public string Highlighted => Labels[List.HoveredIndex];

        public void Dispose() => Session.Dispose();
    }

    /// <summary>The highlighted row is drawn whole inside the list's frame and the window.</summary>
    private static void AssertHighlightOnScreen(ContextMenuElement list, float windowHeight)
    {
        var box = list.WindowBorderBox;
        int index = list.HoveredIndex;
        Assert.True(index >= 0, "nothing is highlighted");
        float top = box.Y + list.ItemTop(index);
        float bottom = top + (list.ItemTop(1) - list.ItemTop(0));
        Assert.True(top >= box.Y && bottom <= box.Bottom, $"row {index} at {top}–{bottom}, the list at {box.Y}–{box.Bottom}");
        Assert.True(top >= 0 && bottom <= windowHeight, $"row {index} at {top}–{bottom}, the window 0–{windowHeight}");
    }

    [Fact]
    public void ALongList_FitsInTheRoomUnderItsControl_AndScrolls()
    {
        using var f = new Fixture();
        f.Open();
        var box = f.List.WindowBorderBox;
        var control = f.Dropdown.WindowBorderBox;

        Assert.True(f.List.Scrolls);
        Assert.Equal(control.Bottom + 2f, box.Y, 0.01f);   // under the control, the gap below it
        Assert.Equal(600f, box.Bottom, 0.01f);             // down to the window's edge, not past it
        Assert.Equal(0f, f.List.ScrollOffset);

        // The wheel scrolls it, a notch a scroll view's step.
        f.Window.Wheel(box.X + 40, box.Y + 100, 0, -3);
        f.Session.PumpFrames(2);
        Assert.Equal(3 * ContextMenuElement.WheelStep, f.List.ScrollOffset, 0.01f);
        Assert.True(f.Dropdown.IsOpen);
    }

    [Fact]
    public void WithMoreRoomAboveItsControl_ALongListGoesAbove()
    {
        using var f = new Fixture(top: 480);
        f.Open();
        var box = f.List.WindowBorderBox;
        var control = f.Dropdown.WindowBorderBox;

        Assert.True(f.List.Scrolls);
        Assert.Equal(0f, box.Y, 0.01f);
        Assert.Equal(control.Y - 2f, box.Bottom, 0.01f);
    }

    [Fact]
    public void ALongList_OpensScrolledToTheChoice()
    {
        using var f = new Fixture(selected: 150);
        f.Open();

        Assert.Equal(150, f.List.HoveredIndex);
        Assert.True(f.List.ScrollOffset > 0f);
        AssertHighlightOnScreen(f.List, 600);
    }

    [Fact]
    public void KeysMoveTheHighlight_AndKeepItOnScreen()
    {
        using var f = new Fixture();
        f.Open();
        float row = f.List.ItemTop(1) - f.List.ItemTop(0);
        int page = (int)((f.List.WindowBorderBox.Height - 8f) / row) - 1;

        f.Key(KeyCode.Down);
        Assert.Equal(0, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        f.Key(KeyCode.PageDown);
        Assert.Equal(page, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        f.Key(KeyCode.PageDown);
        Assert.Equal(2 * page, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        f.Key(KeyCode.End);
        Assert.Equal(299, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        f.Key(KeyCode.PageUp);
        Assert.Equal(299 - page, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        f.Key(KeyCode.Home);
        Assert.Equal(0, f.List.HoveredIndex);
        Assert.Equal(0f, f.List.ScrollOffset);

        // Up from the first wraps to the last, as it did, and now shows it.
        f.Key(KeyCode.Up);
        Assert.Equal(299, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);

        // The wheel took the highlight out of sight: the next key's item is shown.
        f.Window.Wheel(f.List.WindowBorderBox.X + 40, 300, 0, 5);
        f.Session.PumpFrames(2);
        f.Key(KeyCode.Down);
        Assert.Equal(0, f.List.HoveredIndex);
        AssertHighlightOnScreen(f.List, 600);
    }

    [Fact]
    public void TypingJumpsToTheFirstItemStartingWithIt_AndShowsIt()
    {
        using var f = new Fixture();
        f.Open();

        f.Type('w');
        Assert.Equal("willow-00", f.Highlighted);
        AssertHighlightOnScreen(f.List, 600);

        // The same letter again walks the items starting with it.
        f.Type('w');
        Assert.Equal("willow-01", f.Highlighted);

        // A pause, then a run: "ra" is the first item starting with it.
        f.List.BackspaceTypeAhead();
        f.List.BackspaceTypeAhead();
        f.Type('r');
        f.Type('a');
        Assert.Equal("raven-00", f.Highlighted);
        AssertHighlightOnScreen(f.List, 600);

        // Typing chose nothing; Enter does.
        Assert.True(f.Dropdown.IsOpen);
        Assert.Equal(-1, f.Dropdown.SelectedIndex);
        f.Key(KeyCode.Enter);
        Assert.False(f.Dropdown.IsOpen);
        Assert.Equal(Array.IndexOf(f.Labels, "raven-00"), f.Dropdown.SelectedIndex);
    }

    [Fact]
    public void AClickOnAScrolledRow_ChoosesThatRow()
    {
        using var f = new Fixture();
        f.Open();
        f.Key(KeyCode.End);
        var box = f.List.WindowBorderBox;
        float row = f.List.ItemTop(1) - f.List.ItemTop(0);

        // The last row but one, scrolled into the window with the last; a click there picks it.
        float y = box.Y + f.List.ItemTop(298) + row / 2;
        Assert.True(y < 600f, $"row 298 is drawn at {y}, below the window");
        f.Window.Click(box.X + 60, y);
        f.Session.PumpFrames(2);
        Assert.False(f.Dropdown.IsOpen);
        Assert.Equal(298, f.Dropdown.SelectedIndex);
    }

    [Fact]
    public void ItsScrollbar_DragsTheRows_AndPicksNothing()
    {
        using var f = new Fixture();
        f.Open();
        var box = f.List.WindowBorderBox;

        // The thumb sits at the top of the bar, inside the frame's right edge.
        f.Window.Drag(new Point(box.Right - 5, box.Y + 12), new Point(box.Right - 5, box.Y + 212));
        f.Session.PumpFrames(2);
        Assert.True(f.List.ScrollOffset > 1000f, $"the rows scrolled {f.List.ScrollOffset}");
        Assert.True(f.Dropdown.IsOpen);
        Assert.Equal(-1, f.Dropdown.SelectedIndex);
    }

    [Fact]
    public void Escape_ClosesTheList_AndTheControlKeepsTheFocus()
    {
        using var f = new Fixture(selected: 3);
        f.Open();
        f.Key(KeyCode.End);
        f.Key(KeyCode.Escape);

        Assert.False(f.Dropdown.IsOpen);
        Assert.Empty(f.Window.OverlayContents);
        Assert.True(f.Dropdown.IsFocused);
        Assert.Equal(3, f.Dropdown.SelectedIndex);
    }

    [Fact]
    public void ALongList_StillAndOpen_DrawsNoFrames()
    {
        using var f = new Fixture();
        f.Open();
        f.Key(KeyCode.PageDown);
        f.Session.PumpFrames(3);
        int drawn = 0;
        for (int i = 0; i < 20; i++) if (f.Session.PumpFrame(TimeSpan.FromMilliseconds(16))) drawn++;
        Assert.Equal(0, drawn);
    }

    [Fact]
    public void ALongList_IsCutAgain_WhenTheWindowOrThePageMoves()
    {
        using var f = new Fixture();
        f.Open();

        f.Window.SetClientSize(800, 400);
        f.Session.PumpFrames(2);
        Assert.Equal(400f, f.List.WindowBorderBox.Bottom, 0.01f);
        Assert.Equal(f.Dropdown.WindowBorderBox.Bottom + 2f, f.List.WindowBorderBox.Y, 0.01f);

        f.Window.SetClientSize(800, 600);
        f.Session.PumpFrames(2);
        Assert.Equal(600f, f.List.WindowBorderBox.Bottom, 0.01f);
    }

    [Fact]
    public void InAScrolledPage_ALongListIsCutToTheRoomWhereTheControlIsNow()
    {
        using var session = HeadlessSession.Create(800, 600);
        var dropdown = Dropdown.New(Items(), -1);
        var scroll = ScrollView.New().Height(600f).Children(
            Box.New().Height(200f).FlexShrink(0),
            Box.New().FlexShrink(0).Children(dropdown),
            Box.New().Height(1200f).FlexShrink(0));
        session.Window.SetRoot(scroll);
        session.PumpFrame();
        dropdown.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        var list = dropdown.OpenList!;
        Assert.Equal(600f, list.WindowBorderBox.Bottom, 0.01f);
        float height = list.WindowBorderBox.Height;

        scroll.ScrollOffsetY = 200f;
        session.PumpFrames(2);
        Assert.Equal(dropdown.WindowBorderBox.Bottom + 2f, list.WindowBorderBox.Y, 0.01f);
        Assert.Equal(600f, list.WindowBorderBox.Bottom, 0.01f);
        Assert.Equal(height + 200f, list.WindowBorderBox.Height, 0.01f);
    }

    [Fact]
    public void AShortList_IsAsTallAsItsItems_AndDoesNotScroll()
    {
        using var session = HeadlessSession.Create(400, 300);
        var dropdown = Dropdown.New(["Alpha", "Beta", "Gamma", "Delta", "Epsilon"], 0);
        session.Window.SetRoot(Box.New().Padding(new Thickness(16)).Children(dropdown));
        session.PumpFrame();
        dropdown.Focus();
        session.Window.PressKey(KeyCode.Enter);
        session.PumpFrames(2);
        var list = dropdown.OpenList!;

        Assert.False(list.Scrolls);
        float row = list.ItemTop(1) - list.ItemTop(0);
        Assert.Equal(4f + 5 * row + 4f, list.WindowBorderBox.Height, 0.01f);   // the padding and five rows
        // PageDown in a list that fits goes to its last item, as End.
        session.Window.PressKey(KeyCode.PageDown);
        session.PumpFrame();
        Assert.Equal(4, list.HoveredIndex);
        Assert.Equal(0f, list.ScrollOffset);
    }

    [WindowsFact]
    public void AReader_HearsEachMoveInALongList()
    {
        using var f = new Fixture();
        using var reader = HeadlessUiaReader.Install(f.Window);
        f.Session.PumpFrames(2);
        f.Open();
        f.Session.PumpFrames(2);

        foreach (var key in new[] { KeyCode.Down, KeyCode.PageDown, KeyCode.End, KeyCode.PageUp, KeyCode.Home })
        {
            reader.Clear();
            f.Key(key);
            f.Session.PumpFrames(2);
            Assert.True(reader.FocusEvents().Count >= 1, $"{key}: no focus event");
            Assert.Contains(reader.Raised, e => e.Kind == HeadlessUiaEventKind.Property && e.Id == HeadlessUiaReader.IsSelectedProperty);
        }
        reader.Clear();
        f.Type('s');
        f.Session.PumpFrames(2);
        Assert.Equal("sage-00", f.Highlighted);
        Assert.True(reader.FocusEvents().Count >= 1, "typing: no focus event");
    }

    [Fact]
    public void AContextMenuTallerThanTheWindow_IsCutToIt_AndScrollsToTheKeys()
    {
        using var session = HeadlessSession.Create(400, 300);
        var items = Enumerable.Range(0, 40).Select(i => new ContextMenuItem { Label = $"Command {i:00}" }).ToArray();
        var target = Box.New().Width(80).Height(24).ContextMenu(() => items);
        session.Window.SetRoot(Flex.Column().Padding(new Thickness(16)).Children(target));
        session.PumpFrame();
        session.Window.Window.OpenContextMenu(target);
        session.PumpFrames(2);
        var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Single();

        Assert.True(menu.Scrolls);
        // The window less a margin at both ends (PopupFit).
        Assert.Equal(8f, menu.WindowBorderBox.Y, 0.01f);
        Assert.Equal(292f, menu.WindowBorderBox.Bottom, 0.01f);

        session.Window.PressKey(KeyCode.End);
        session.PumpFrames(2);
        Assert.Equal(39, menu.HoveredIndex);
        AssertHighlightOnScreen(menu, 300);

        session.Window.PressKey(KeyCode.PageUp);
        session.PumpFrames(2);
        Assert.InRange(menu.HoveredIndex, 25, 35);
        AssertHighlightOnScreen(menu, 300);
    }

    [Fact]
    public void AMenuBarMenuTallerThanTheWindow_IsCutToIt()
    {
        using var session = HeadlessSession.Create(500, 300);
        var bar = new MenuBar(
        [
            new("&File", Enumerable.Range(0, 40).Select(i => new ContextMenuItem { Label = $"Recent {i:00}" }).ToArray()),
        ]);
        session.Window.SetRoot(Flex.Column(gap: 0).Children(bar.Mount()));
        session.PumpFrame();
        var title = session.Window.FindByRole(HultUI.Core.Accessibility.AccessibilityRole.MenuItem, "File")!;
        session.Window.Click(title.Element);
        session.PumpFrames(2);
        var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Single();

        Assert.True(menu.Scrolls);
        Assert.True(menu.WindowBorderBox.Bottom <= 300.01f, $"the menu ends at {menu.WindowBorderBox.Bottom}");
        session.Window.PressKey(KeyCode.End);
        session.PumpFrames(2);
        AssertHighlightOnScreen(menu, 300);
    }
}
