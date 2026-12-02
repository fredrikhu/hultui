// UiaHostBridge is marked for Windows, but what is asked of it here reads only the element tree,
// so it runs anywhere.
#pragma warning disable CA1416
using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// A list's own header (<see cref="VirtualListElement{T}.Header"/>) in a real window: it is drawn
/// over the rows, which never show through it; it moves across with the rows and stays at the top
/// however they are scrolled (the wheel, a screen reader's scroll); and Tab reaches its cells first,
/// revealing them sideways without moving the rows down.
/// </summary>
public class VirtualListHeaderTests
{
    private const float HeaderHeight = 30f;
    private static readonly Color Red = new(255, 0, 0);

    private sealed record Mounted(VirtualListElement<string> List, BoxElement Name, BoxElement Size);

    private static BoxElement Cell(string name)
    {
        var cell = Box.New().Width(100f).Height(HeaderHeight);
        cell.Role = AccessibilityRole.ColumnHeader;
        cell.AccessibleName = name;
        cell.IsFocusable = true;
        return cell;
    }

    /// <summary>Red rows of 40, 900 wide, under a see-through header of two cells.</summary>
    private static Mounted Mount(HeadlessSession session)
    {
        var name = Cell("Name");
        var size = Cell("Size");
        var list = VirtualListElement<string>.New()
            .ItemHeight(40f)
            .Items(Enumerable.Range(0, 100).Select(i => $"item {i}").ToList())
            .AccessibleItemLabel(t => t)
            .RenderWith(t => Flex.Row().Background(Red).Children(TextB.New(t).FontSize(12f)))
            .RowWidth(900)
            .Header(Flex.Row().Height(HeaderHeight).Children(name, size));
        session.Window.SetRoot(Flex.Column().FlexGrow(1).Children(list.FlexGrow(1)));
        session.PumpFrames(2);
        return new Mounted(list, name, size);
    }

    private static Color PixelAt(HeadlessSession session, float x, float y)
    {
        using var image = session.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        var c = bitmap.GetPixel((int)x, (int)y);
        return new Color(c.Red, c.Green, c.Blue);
    }

    /// <summary>The header stands where the list's offset says: at the viewport's top, moved left
    /// by the offset across.</summary>
    private static void AssertInStep(Mounted m)
    {
        var view = m.List.ScreenContentBox;
        var cell = m.Name.ScreenBorderBox;
        Assert.Equal(view.X - m.List.ScrollOffsetX, cell.X, 0.01f);
        Assert.Equal(view.Y, cell.Y, 0.01f);
    }

    [Fact]
    public void RowsScrolledUnderASeeThroughHeader_AreNotDrawnThere()
    {
        using var session = HeadlessSession.Create(400, 300);
        var m = Mount(session);
        m.List.ScrollOffsetY = 25;   // row 0 from 5 to 45 down the viewport
        session.PumpFrames(2);
        var view = m.List.WindowContentBox;

        Assert.NotEqual(Red, PixelAt(session, view.X + 300, view.Y + 15));
        Assert.Equal(Red, PixelAt(session, view.X + 300, view.Y + 40));
    }

    [Fact]
    public void TheWheel_MovesTheHeaderAcrossWithTheRows_AndNotDown()
    {
        using var session = HeadlessSession.Create(400, 300);
        var m = Mount(session);

        session.Window.Wheel(200, 150, 0, -1, KeyModifiers.Shift);   // sideways
        session.PumpFrame();
        Assert.True(m.List.ScrollOffsetX > 0);
        AssertInStep(m);

        session.Window.Wheel(200, 150, 0, -3);
        session.PumpFrame();
        Assert.True(m.List.ScrollOffsetY > 0);
        AssertInStep(m);
    }

    [Fact]
    public void AScreenReadersScroll_KeepsTheHeaderInStep()
    {
        using var session = HeadlessSession.Create(400, 300);
        var window = session.Window.Window;
        var router = new AccessibilityActionRouter(window);
        var host = new UiaHostBridge(window, router);
        var m = Mount(session);

        // UI Automation's Scroll pattern: no UserScrolled, which a header kept in step by the app
        // listens for. The bridge queues it for the UI thread; this router is the test's own.
        host.SetScrollPercent(m.List.Id, 50, 50);
        router.DrainPendingActions();
        session.PumpFrames(2);

        Assert.True(m.List.ScrollOffsetX > 0);
        Assert.True(m.List.ScrollOffsetY > 0);
        AssertInStep(m);
        // Its items are placed below the header as the bridge reads them.
        int first = (int)((m.List.ScrollOffsetY + 1) / 40f);
        Assert.True(host.TryGetItemLayout(m.List.Id, first + 1, out var item));
        Assert.Equal(m.List.ScreenContentBox.Y + HeaderHeight + (first + 1) * 40f - m.List.ScrollOffsetY, item.Y, 0.01f);
    }

    [Fact]
    public void Tab_ReachesTheHeaderBeforeTheRows()
    {
        using var session = HeadlessSession.Create(400, 300);
        var m = Mount(session);

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Same(m.Name, session.Window.Window.FocusedElement);

        session.Window.PressKey(KeyCode.Tab);
        session.PumpFrame();
        Assert.Same(m.Size, session.Window.Window.FocusedElement);
    }

    /// <summary>Where the focus is scrolled into view (a D-pad window,
    /// <see cref="Window.ArrowKeysMoveFocus"/>), a header cell is brought in sideways and the rows stay:
    /// the header is at the top of the viewport already, and a reveal down to it moved the rows up by
    /// its height.</summary>
    [Fact]
    public void ARevealedHeaderCell_ComesInSideways_AndTheRowsStay()
    {
        using var session = HeadlessSession.Create(400, 300);
        session.Window.Window.ArrowKeysMoveFocus = true;
        var m = Mount(session);
        m.List.ScrollOffsetX = 400;
        m.List.ScrollOffsetY = 300;
        session.PumpFrames(2);

        m.Size.Focus();
        // The reveal is the next frame's, once the boxes are its own.
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);

        Assert.Same(m.Size, session.Window.Window.FocusedElement);
        Assert.Equal(100, m.List.ScrollOffsetX);   // the cell spans 100 to 200 across the row
        Assert.Equal(300, m.List.ScrollOffsetY);
        AssertInStep(m);
    }
}
