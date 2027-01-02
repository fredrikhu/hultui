using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A <see cref="TableView{T}"/>'s columns resized, hidden and shown with no drag: by clicks alone and by
/// keys alone (plan 25, step 2.7; WCAG 2.5.7 and 2.1.1).
/// </summary>
public sealed class TableViewWithoutDraggingTests
{
    private sealed record Entry(string Name, string Size, string Owner);

    private sealed class Page : Component
    {
        public readonly TableView<Entry> Table;
        public int Saved;
        public bool WithoutTable;
        public readonly Entry[] Entries =
        [
            new("a.txt", "1", "Me"), new("b.txt", "3", "Somebody with a rather long name"),
        ];

        public Page()
        {
            Table = new TableView<Entry>(
            [
                new TableColumn<Entry> { Id = "size", Header = "Size", Width = 90, MinWidth = 20, MaxWidth = 130, Text = e => e.Size,
                    Compare = (a, b) => string.CompareOrdinal(a.Size, b.Size) },
                new TableColumn<Entry> { Id = "owner", Header = "Owner", Width = 80, Text = e => e.Owner },
                new TableColumn<Entry> { Id = "name", Header = "Name", Fill = 1, CanHide = false, Text = e => e.Name },
            ], MarkDirty)
            {
                StateChanged = () => Saved++,
            };
        }

        public void Refresh() => MarkDirty();

        public override Element Build() => WithoutTable ? Box.New() :
            Flex.Column(gap: 0).Children(Table.Header(), Table.Body(Entries).FlexGrow(1));
    }

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(800, 400);
        public readonly Page Page = new();
        public readonly ComponentHost Host;
        public HeadlessWindow Window => Session.Window;

        public Fixture()
        {
            Host = Page.Mount();
            Window.SetRoot(Host);
            Session.PumpFrames(2);
        }

        public Element Header(string id) => Window.FindByAutomationId("column-" + id)!.Element;
        public float Width(string id) => Header(id).WindowBorderBox.Width;

        public TableView<Entry>.GripElement Grip(string id) =>
            LayoutProbe.Descendants<TableView<Entry>.GripElement>(Header(id)).Single();

        public Point At(string id)
        {
            var box = Grip(id).WindowBorderBox;
            return new Point(box.X + box.Width / 2f, box.Y + box.Height / 2f);
        }

        public List<AccessibilityNode> Menu =>
            Walk(Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem).ToList();

        /// <summary>By its label; the keys are part of its name to a reader.</summary>
        public AccessibilityNode Item(string label) => Menu.Single(n => n.Name == label || n.Name!.StartsWith(label + ", "));

        /// <summary>A click on the menu's item of that name. Its rows are virtual: pressed where the tree
        /// says one is.</summary>
        public void ClickItem(string name)
        {
            var at = Item(name).BoundingRect;
            Window.Click(at.X + at.Width / 2, at.Y + at.Height / 2);
            Session.PumpFrames(2);
        }

        public void Press(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
        {
            Window.PressKey(key, modifiers);
            Session.PumpFrames(2);
        }

        public void Dispose() => Session.Dispose();

        private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode node) => node.Children.SelectMany(Walk).Prepend(node);
    }

    // ── The edge: a click picks it up, the next one places it ──

    [Fact]
    public void AClickPicksTheEdgeUp_ItFollowsThePointer_AndTheNextClickPlacesIt()
    {
        using var f = new Fixture();
        var at = f.At("size");
        f.Window.Click(at.X, at.Y);
        f.Session.PumpFrame();
        Assert.True(f.Grip("size").PickedUp);

        f.Window.MoveMouse(at.X + 30, at.Y + 100);
        f.Session.PumpFrame();
        Assert.Equal(120f, f.Width("size"), 0.5f);
        Assert.Equal(0, f.Page.Saved);

        f.Window.Click(at.X + 30, at.Y + 100);
        f.Session.PumpFrame();
        Assert.False(f.Grip("size").PickedUp);
        Assert.Equal(1, f.Page.Saved);
        Assert.Null(f.Page.Table.SortColumn);

        f.Window.MoveMouse(at.X, at.Y);
        f.Session.PumpFrame();
        Assert.Equal(120f, f.Width("size"), 0.5f);
    }

    [Fact]
    public void ATapPicksTheEdgeUp_AndTheNextTapPlacesItWhereItLands()
    {
        using var f = new Fixture();
        var at = f.At("size");
        f.Window.Tap(at.X, at.Y);
        f.Session.PumpFrame();
        f.Window.Tap(at.X + 30, at.Y + 100);
        f.Session.PumpFrame();
        Assert.Equal(120f, f.Width("size"), 0.5f);
        Assert.False(f.Grip("size").PickedUp);
        Assert.Equal(1, f.Page.Saved);
    }

    public enum Ends { Escape, WindowLosesFocus, ColumnHidden, TableGoes }

    [Theory]
    [InlineData(Ends.Escape, false)]
    [InlineData(Ends.Escape, true)]
    [InlineData(Ends.WindowLosesFocus, false)]
    [InlineData(Ends.ColumnHidden, false)]
    [InlineData(Ends.TableGoes, true)]
    public void APickedUpEdge_GoesBack(Ends how, bool resizedBefore)
    {
        using var f = new Fixture();
        if (resizedBefore) f.Page.Table.SetWidth("size", 100);
        f.Session.PumpFrames(2);
        var before = f.Page.Table.State.Widths.ToArray();
        int saved = f.Page.Saved;
        var at = f.At("size");
        f.Window.Click(at.X, at.Y);
        f.Window.MoveMouse(at.X + 20, at.Y);
        f.Session.PumpFrame();
        Assert.Equal(resizedBefore ? 120f : 110f, f.Width("size"), 0.5f);

        switch (how)
        {
            case Ends.Escape: f.Window.PressKey(KeyCode.Escape); break;
            case Ends.WindowLosesFocus: f.Window.Deactivate(); break;
            case Ends.ColumnHidden: f.Page.Table.SetVisible("size", false); saved++; break;
            case Ends.TableGoes: f.Page.WithoutTable = true; f.Page.Refresh(); break;
        }
        f.Session.PumpFrames(3);
        Assert.Equal(before, f.Page.Table.State.Widths.ToArray());
        Assert.Equal(saved, f.Page.Saved);

        // And the pointer is free again.
        f.Window.MoveMouse(at.X + 60, at.Y);
        f.Session.PumpFrame();
        Assert.Equal(before, f.Page.Table.State.Widths.ToArray());
    }

    // ── The header's menu ──

    [Fact]
    public void ByClicksAlone_TheHeadersMenu_ResizesItsColumn()
    {
        using var f = new Fixture();
        f.Window.RightClick(f.Header("size"));
        f.Session.PumpFrames(2);
        Assert.Equal(["Wider, Ctrl+→", "Narrower, Ctrl+←", "Fit to content", "Move left, Ctrl+Shift+←", "Move right, Ctrl+Shift+→", "Size", "Owner"], f.Menu.Select(n => n.Name));
        f.ClickItem("Wider");
        Assert.Equal(110f, f.Width("size"), 0.5f);

        f.Window.RightClick(f.Header("size"));
        f.Session.PumpFrames(2);
        f.ClickItem("Narrower");
        Assert.Equal(90f, f.Width("size"), 0.5f);
        Assert.Equal(2, f.Page.Saved);

        // The name column fills: no width of its own, but the others can be hidden from it.
        f.Window.RightClick(f.Header("name"));
        f.Session.PumpFrames(2);
        Assert.Equal(["Move left, Ctrl+Shift+←", "Move right, Ctrl+Shift+→", "Size", "Owner"], f.Menu.Select(n => n.Name));
        f.ClickItem("Owner");
        Assert.Null(f.Window.FindByAutomationId("column-owner"));
    }

    [Fact]
    public void ALongPressOpensTheHeadersMenu()
    {
        using var f = new Fixture();
        f.Window.LongPress(f.Header("owner"));
        f.Session.PumpFrames(2);
        Assert.Contains(f.Menu, n => n.Name == "Fit to content");
        Assert.Null(f.Page.Table.SortColumn);
    }

    [Fact]
    public void ByKeysAlone_AColumnIsResized_FittedAndHidden()
    {
        using var f = new Fixture();
        f.Press(KeyCode.Tab);
        Assert.True(f.Header("size").IsFocused);
        f.Press(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.Equal(110f, f.Width("size"), 0.5f);
        f.Press(KeyCode.Left, KeyModifiers.Ctrl);
        f.Press(KeyCode.Left, KeyModifiers.Ctrl);
        Assert.Equal(70f, f.Width("size"), 0.5f);

        // "Owner" sorts nothing, and is a stop for its width and its menu.
        f.Press(KeyCode.Tab);
        Assert.True(f.Header("owner").IsFocused);
        f.Press(KeyCode.F10, KeyModifiers.Shift);
        f.Press(KeyCode.Down);
        f.Press(KeyCode.Down);
        f.Press(KeyCode.Enter);
        Assert.True(f.Width("owner") > 150f, $"{f.Width("owner")}");
        Assert.True(f.Header("owner").IsFocused);

        f.Press(KeyCode.Menu);
        f.Press(KeyCode.End);
        f.Press(KeyCode.Enter);
        Assert.Null(f.Window.FindByAutomationId("column-owner"));
        // Its header had the keyboard, and the one in its place has it now.
        Assert.True(f.Header("name").IsFocused);

        // Shown again, from there.
        f.Press(KeyCode.Menu);
        f.Press(KeyCode.End);
        f.Press(KeyCode.Enter);
        Assert.NotNull(f.Window.FindByAutomationId("column-owner"));
        Assert.True(f.Header("name").IsFocused);
    }

    /// <summary>As wide as the widest of the header and the cells on screen, to the unit: nothing is cut,
    /// and nothing is left over.</summary>
    [Fact]
    public void FitToContent_ShowsEveryCellWhole_AndNoWider()
    {
        using var f = new Fixture();
        TextElement Longest() => LayoutProbe.Descendants<TextElement>(f.Host).Single(t => t.Content.StartsWith("Somebody"));
        float whole = Longest().MeasureContent(LayoutSpace.Unbounded, LayoutSpace.Unbounded, TextMeasure.Context!).Width;
        Assert.True(Longest().Layout.ContentBox.Width < whole);

        f.Page.Table.FitWidth("owner");
        f.Session.PumpFrames(2);
        Assert.InRange(Longest().Layout.ContentBox.Width, whole, whole + 1.01f);
        Assert.Equal(MathF.Ceiling(f.Width("owner")), f.Width("owner"));
    }

    /// <summary>The header counts, with the mark it has while the rows are sorted by it.</summary>
    [Fact]
    public void FitToContent_CountsTheHeader_AndLeavesAFillColumnAlone()
    {
        using var f = new Fixture();
        f.Page.Table.FitWidth("size");
        f.Session.PumpFrames(2);
        float unsorted = f.Width("size");
        var label = LayoutProbe.Descendants<TextElement>(f.Header("size")).First();
        float whole = label.MeasureContent(LayoutSpace.Unbounded, LayoutSpace.Unbounded, TextMeasure.Context!).Width;
        Assert.InRange(label.Layout.ContentBox.Width, whole, whole + 1.01f);

        f.Page.Table.SetSort("size", SortDirection.Ascending);
        f.Page.Table.FitWidth("size");
        f.Session.PumpFrames(2);
        f.Page.Table.FitWidth("size");   // the mark is there from the build on
        f.Session.PumpFrames(2);
        Assert.InRange(f.Width("size"), unsorted + 8f, unsorted + 20f);

        f.Page.Table.FitWidth("name");
        Assert.DoesNotContain(f.Page.Table.State.Widths, w => w.Key == "name");
    }

    [Fact]
    public void AtTheEndOfItsRange_TheItemIsDisabled_AndTheKeyDoesNothing()
    {
        using var f = new Fixture();
        f.Press(KeyCode.Tab);
        f.Page.Table.SetWidth("size", 130);
        f.Session.PumpFrames(2);
        int saved = f.Page.Saved;
        f.Press(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.Equal((130f, saved), (f.Width("size"), f.Page.Saved));

        f.Press(KeyCode.Menu);
        Assert.False(f.Item("Wider").IsEnabled);
        Assert.True(f.Item("Narrower").IsEnabled);
    }

    /// <summary>A list that owns Tab keeps its headers out of it, and the menu shows no key that would do
    /// nothing.</summary>
    [Fact]
    public void WithHeadersOutOfTheTabOrder_TheMenuStillOpensByThePointer_WithNoKeysBesideItsItems()
    {
        using var f = new Fixture();
        f.Page.Table.HeadersTakeFocus = false;
        f.Page.Refresh();
        f.Session.PumpFrames(2);
        Assert.False(f.Header("owner").IsFocusable);
        var items = f.Header("owner").ContextMenuItems!();
        Assert.All(items, i => Assert.Null(i.Chord));
        f.Window.RightClick(f.Header("owner"));
        f.Session.PumpFrames(2);
        f.ClickItem("Wider");
        Assert.Equal(100f, f.Width("owner"), 0.5f);
    }

    [Fact]
    public void AKeyPlacesAPickedUpEdge_ThenMovesIt()
    {
        using var f = new Fixture();
        f.Press(KeyCode.Tab);
        var at = f.At("size");
        f.Window.Click(at.X, at.Y);
        f.Window.MoveMouse(at.X + 15, at.Y);
        f.Session.PumpFrame();
        f.Press(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.Equal(125f, f.Width("size"), 0.5f);
        f.Window.MoveMouse(at.X - 10, at.Y);
        f.Session.PumpFrame();
        Assert.Equal(125f, f.Width("size"), 0.5f);
        Assert.False(f.Grip("size").PickedUp);
    }

    [Fact]
    public void AReaderIsToldTheWidth_AndThatAnEdgeWasPickedUp()
    {
        using var f = new Fixture();
        var bridge = f.Window.InstallAccessibilityBridge();
        f.Session.PumpFrame();
        f.Press(KeyCode.Tab);
        bridge.ClearAnnouncements();
        f.Press(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.Equal(["Size, width 110"], bridge.Announcements.Select(a => a.Text));
        Assert.Equal(f.Header("size").Id, bridge.Announcements[0].Source?.ElementId);

        bridge.ClearAnnouncements();
        var at = f.At("size");
        f.Window.Click(at.X, at.Y);
        f.Window.Click(at.X, at.Y + 50);
        f.Session.PumpFrame();
        Assert.Equal(["Picked up. Click to place it, Escape to put it back", "Placed"], bridge.Announcements.Select(a => a.Text));
    }

    [Fact]
    public void APickedUpEdge_DrawsALineAtTheColumnsEdge()
    {
        using var f = new Fixture();
        var at = f.At("size");
        f.Window.Click(at.X, at.Y);
        f.Window.MoveMouse(at.X + 20, at.Y);
        f.Session.PumpFrame();
        var box = f.Header("size").WindowBorderBox;
        using var pixels = f.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(pixels);
        var line = bitmap.GetPixel((int)box.Right - 1, (int)(box.Y + box.Height / 2));
        var ring = Application.Current.Theme.FocusRing;
        Assert.Equal((ring.R, ring.G, ring.B), (line.Red, line.Green, line.Blue));
    }
}
