using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Elements;

/// <summary>
/// A context menu taller than the height it is laid out in (an overlay's: the window's) is cut to
/// it and scrolls: its rows are drawn moved up by the scroll, in the band inside its padding, and a
/// key's move scrolls the least that shows the item. One that fits is as tall as its rows, as before.
/// </summary>
public class ContextMenuScrollTests
{
    private sealed class DrawnText(Rect? clip) : NullRenderContext, IRenderContext
    {
        public readonly List<(string Text, Rect At)> Drawn = [];
        public Rect? ClipBounds => clip;

        public override void DrawText(string text, Rect bounds, ResolvedInheritedStyle style,
            TextOverflow overflow, int? maxLines) => Drawn.Add((text, bounds));
    }

    private static ContextMenuElement Menu(int count, float height, Func<float, float>? room = null)
    {
        var items = new ContextMenuItem[count];
        for (int i = 0; i < count; i++) items[i] = new ContextMenuItem { Label = $"Row {i:000}" };
        var menu = new ContextMenuElement(items, new ContextMenuTheme(), closeMenu: () => { }) { RoomFor = room };
        StyleResolver.Resolve(menu, Theme.Light);
        new LayoutEngine(new StubMeasureContext()).PerformLayout(menu, 300, height, forceRootFill: false);
        return menu;
    }

    private static float Row(ContextMenuElement menu) => menu.ItemTop(1) - menu.ItemTop(0);

    /// <summary>Item <paramref name="index"/> is drawn whole in the rows' band, inside the padding.</summary>
    private static void AssertShown(ContextMenuElement menu, int index)
    {
        float top = menu.ItemTop(index);
        var padding = new ContextMenuTheme().Padding;
        Assert.True(top >= padding.Top - 0.01f && top + Row(menu) <= menu.Layout.Height - padding.Bottom + 0.01f,
            $"item {index} at {top}, the menu {menu.Layout.Height} tall");
    }

    [Fact]
    public void AMenuThatFits_IsAsTallAsItsRows_AndDoesNotScroll()
    {
        var tall = Menu(10, 20_000);
        float rows = tall.Layout.Height;
        var exact = Menu(10, rows);

        Assert.False(tall.Scrolls);
        Assert.False(exact.Scrolls);
        Assert.Equal(rows, exact.Layout.Height);
        Assert.Equal(float.PositiveInfinity, exact.LimitUsed);
    }

    [Fact]
    public void AMenuTallerThanItsHeight_IsCutToIt_AndScrolls()
    {
        var menu = Menu(100, 300);

        Assert.True(menu.Scrolls);
        Assert.Equal(300f, menu.Layout.Height);
        Assert.Equal(300f, menu.LimitUsed);
        Assert.Equal(0f, menu.ScrollOffset);
    }

    [Fact]
    public void TheRoomItsOwnerGives_CutsItShorter_ButThreeRowsAlwaysShow()
    {
        Assert.Equal(180f, Menu(100, 300, _ => 180f).Layout.Height);

        var squeezed = Menu(100, 300, _ => 2f);
        var padding = new ContextMenuTheme().Padding;
        Assert.Equal(padding.Top + 3 * Row(squeezed) + padding.Bottom, squeezed.Layout.Height, 0.01f);
    }

    [Fact]
    public void KeyMoves_ScrollTheLeastThatShowsTheItem()
    {
        var menu = Menu(100, 300);

        menu.MoveToEdge(first: false);
        Assert.Equal(99, menu.HoveredIndex);
        AssertShown(menu, 99);
        float bottom = menu.ScrollOffset;
        Assert.True(bottom > 0f, "the menu did not scroll to its last item");

        menu.MoveSelection(-1);   // still in sight: no scroll
        Assert.Equal(bottom, menu.ScrollOffset);

        menu.MovePage(-1);
        AssertShown(menu, menu.HoveredIndex);
        Assert.True(menu.HoveredIndex < 98);

        menu.MoveToEdge(first: true);
        Assert.Equal(0f, menu.ScrollOffset);

        menu.HandleTypedKey('r', alt: false, nowMs: 0);   // "Row 001", the next item starting with r
        Assert.Equal(1, menu.HoveredIndex);
    }

    [Fact]
    public void ASelectionSetBeforeTheFirstLayout_OpensAtTheTop()
    {
        var items = new ContextMenuItem[100];
        for (int i = 0; i < items.Length; i++) items[i] = new ContextMenuItem { Label = $"Row {i:000}" };
        var menu = new ContextMenuElement(items, new ContextMenuTheme(), closeMenu: () => { });
        menu.SetHoveredIndex(50);
        StyleResolver.Resolve(menu, Theme.Light);
        new LayoutEngine(new StubMeasureContext()).PerformLayout(menu, 300, 300, forceRootFill: false);

        Assert.Equal(new ContextMenuTheme().Padding.Top, menu.ItemTop(50), 0.01f);
    }

    [Fact]
    public void AScrolledMenu_DrawsTheRowsInItsBand_MovedUpByTheScroll()
    {
        var menu = Menu(100, 300);
        menu.MoveToEdge(first: false);
        var ctx = new DrawnText(new Rect(0, 0, 300, 300));
        ElementRenderer.RenderTree(menu, ctx);

        Assert.Contains(ctx.Drawn, d => d.Text == "Row 099");
        Assert.DoesNotContain(ctx.Drawn, d => d.Text == "Row 000");
        var last = ctx.Drawn.Single(d => d.Text == "Row 099");
        Assert.True(last.At.Bottom <= 300f, $"the last row's text ends at {last.At.Bottom}");
    }

    [Fact]
    public void PageKeys_InAMenuThatFits_GoToItsEnds()
    {
        var menu = Menu(10, 20_000);
        menu.MovePage(1);
        Assert.Equal(9, menu.HoveredIndex);
        menu.MovePage(-1);
        Assert.Equal(0, menu.HoveredIndex);
        Assert.Equal(0f, menu.ScrollOffset);
    }

    [Fact]
    public void PopupPlace_PutsACutListOnTheSideWithMoreRoom()
    {
        var window = new Size(800, 600);
        var high = new Rect(40, 40, 200, 30);   // more room below
        var low = new Rect(40, 500, 200, 30);   // more room above

        Assert.Equal(600f - 72f, PopupPlace.Room(high, 600, 2), 0.01f);
        Assert.Equal(498f, PopupPlace.Room(low, 600, 2), 0.01f);
        Assert.Equal(new Point(40, 72), PopupPlace.Beside(high, new Size(200, 528), window, 2, rtl: false));
        Assert.Equal(new Point(40, 0), PopupPlace.Beside(low, new Size(200, 498), window, 2, rtl: false));
        // A control scrolled below the window's bottom: never more room than the window.
        Assert.Equal(600f, PopupPlace.Room(new Rect(40, 900, 200, 30), 600, 2));
    }
}
