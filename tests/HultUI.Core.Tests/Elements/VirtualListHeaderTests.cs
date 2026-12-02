using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Elements;

/// <summary>
/// <see cref="VirtualListElement{T}.Header"/>: a header the list owns, at the top of the viewport
/// whatever the vertical offset, as wide as a row and moved sideways by the list's own offset, so it
/// cannot come apart from the rows however they are scrolled. And the room the scroll bars take at
/// the ends: the last row clears the horizontal bar, the end of a wide row the vertical one.
/// </summary>
public class VirtualListHeaderTests
{
    private const float Viewport = 200f;   // the list's height
    private const float HeaderHeight = 30f;
    private const float Row = 40f;
    private const float BarBand = 12f;     // a bar's press band (Scrollbar.HitWidth)

    private readonly LayoutEngine _layout = new(new StubMeasureContext());

    private static BoxElement Head(string name = "Name")
    {
        var head = BoxElement.New();
        head.Box.Height = HeaderHeight;
        var cell = BoxElement.New();
        cell.Role = AccessibilityRole.ColumnHeader;
        cell.AccessibleName = name;
        cell.IsFocusable = true;
        cell.Box.Width = 100;
        cell.Box.Height = HeaderHeight;
        head.AddChild(cell);
        return head;
    }

    private static Element CellOf(Element head) => head.Children[0];

    private static VirtualListElement<string> Make(float width, float rowWidth, int count, Element? header)
    {
        var vl = VirtualListElement<string>.New()
            .ItemHeight(Row)
            .Items(Enumerable.Range(0, count).Select(i => $"Item {i}").ToList())
            .RenderWith(item => Flex.Row().Children(TextElement.New(item)))
            .AccessibleItemLabel(item => item)
            .RowWidth(rowWidth)
            .Header(header);
        vl.Box.Width = width;
        vl.Box.Height = Viewport;
        return vl;
    }

    private VirtualListElement<string> List(float width = 300, float rowWidth = 0, int count = 50, Element? header = null)
    {
        var vl = Make(width, rowWidth, count, header ?? Head());
        Lay(vl);
        return vl;
    }

    /// <summary>As a frame does it: layout, style, the render hook that realizes rows and places the
    /// header, and layout again.</summary>
    private void Lay(Element root)
    {
        float width = root.BoxRead.Width.Value, height = root.BoxRead.Height.Value;
        _layout.PerformLayout(root, width, height);
        StyleResolver.Resolve(root);
        Realize(root);
        _layout.PerformLayout(root, width, height);
        Realize(root);
    }

    private static void Realize(Element element)
    {
        if (element is ScrollViewElement view) view.UpdateContentSize();
        foreach (var child in element.Children.ToArray()) Realize(child);
    }

    private static Element RowOf(VirtualListElement<string> vl, int index) =>
        vl.Children.First(c => c is not ListHeaderHost && c.Children.Count > 0
            && c.Children[0] is TextElement { Content: var text } && text == $"Item {index}");

    // ──── The header's place ────

    [Fact]
    public void TheHeaderStandsAtTheTop_AndTheRowsStartBelowIt()
    {
        var vl = List();
        var box = vl.Layout.AbsoluteContentBox;

        Assert.Equal(HeaderHeight, vl.HeaderHeight);
        Assert.Equal(box.Y, vl.Header!.Layout.AbsoluteBorderBox.Y);
        Assert.Equal(300, vl.Header.Layout.AbsoluteBorderBox.Width);
        Assert.Equal(box.Y + HeaderHeight, RowOf(vl, 0).Layout.AbsoluteBorderBox.Y);
        // No bar across, so no room for one: the header and the rows, nothing else.
        Assert.Equal(HeaderHeight + 50 * Row, vl.ContentHeight);
    }

    [Fact]
    public void TheHeaderIsAsWideAsARow()
    {
        var vl = List(width: 300, rowWidth: 800);

        Assert.Equal(800, vl.Header!.Layout.AbsoluteBorderBox.Width);
        Assert.Equal(800, CellOf(vl.Header).Parent!.Layout.AbsoluteBorderBox.Width);
    }

    [Fact]
    public void TheHeaderFollowsScrollsMadeInCode_DownAndAcross()
    {
        var vl = List(width: 300, rowWidth: 800);
        var box = vl.Layout.AbsoluteContentBox;

        // The setters, as UI Automation's SetScrollPercent uses them: no UserScrolled.
        vl.ScrollOffsetX = 120;
        vl.ScrollOffsetY = 333;

        // In content space it stands at the offset down; drawn scrolled, that is the viewport's top,
        // and the 120 across moves it with the rows.
        var head = vl.Header!.Layout.AbsoluteBorderBox;
        Assert.Equal(box.X, head.X);
        Assert.Equal(box.Y + 333, head.Y);
        Assert.Equal(box.Y + 333, CellOf(vl.Header).Layout.AbsoluteBorderBox.Y);

        // A reveal moves it too.
        vl.ScrollIndexIntoView(45);
        Assert.Equal(box.Y + vl.ScrollOffsetY, vl.Header.Layout.AbsoluteBorderBox.Y);
        Assert.True(vl.ScrollOffsetY > 333);
    }

    [Fact]
    public void AnEmptyListStillShowsItsHeader()
    {
        var vl = List(count: 0);

        var host = Assert.Single(vl.Children);
        Assert.IsType<ListHeaderHost>(host);
        Assert.Equal(HeaderHeight, vl.HeaderHeight);
        Assert.Equal(HeaderHeight, vl.ContentHeight);
    }

    [Fact]
    public void TakingTheHeaderAwayGivesTheRowsTheTop()
    {
        var vl = List();
        vl.Header = null;
        Lay(vl);

        Assert.Equal(0, vl.HeaderHeight);
        Assert.DoesNotContain(vl.Children, c => c is ListHeaderHost);
        Assert.Equal(vl.Layout.AbsoluteContentBox.Y, RowOf(vl, 0).Layout.AbsoluteBorderBox.Y);
        Assert.Equal(50 * Row, vl.ContentHeight);
    }

    [Fact]
    public void ARebuildPatchesTheHeaderOnScreen()
    {
        var vl = List();
        var live = vl.Header!;
        var cell = CellOf(live);

        vl.PatchFrom(Make(300, 0, 50, Head("Title")));

        Assert.Same(live, vl.Header);
        Assert.Same(cell, CellOf(vl.Header!));
        Assert.Equal("Title", cell.AccessibleName);
    }

    [Fact]
    public void ColumnFlowHoldsNoHeader()
    {
        var vl = List();
        Assert.Throws<InvalidOperationException>(() => vl.Flow = ListFlow.Columns);

        var columns = VirtualListElement<string>.New().Flow(ListFlow.Columns, 120);
        Assert.Throws<InvalidOperationException>(() => columns.Header = Head());
    }

    // ──── Reveals ────

    [Fact]
    public void ARevealUpPutsTheRowJustBelowTheHeader()
    {
        var vl = List();
        vl.ScrollOffsetY = 1_000;

        vl.ScrollIndexIntoView(10);

        // Row 10 starts at 30 + 400 in content; just below the header is 30 down the viewport.
        Assert.Equal(400, vl.ScrollOffsetY);
    }

    [Fact]
    public void ARevealDownPutsTheRowAtTheBottom()
    {
        var vl = List();

        vl.ScrollIndexIntoView(20);

        // Row 20 ends at 30 + 840: at the viewport's bottom, there being no bar across.
        Assert.Equal(30 + 21 * Row - Viewport, vl.ScrollOffsetY);
    }

    [Fact]
    public void ARevealDownStopsAboveTheHorizontalBar()
    {
        var vl = List(width: 300, rowWidth: 800);

        vl.ScrollIndexIntoView(20);

        Assert.Equal(30 + 21 * Row - (Viewport - BarBand), vl.ScrollOffsetY);
    }

    [Fact]
    public void RevealingAHeaderCellLeavesTheRowsWhereTheyAre()
    {
        var vl = List();
        var row = RowOf(vl, 1);
        vl.ScrollOffsetY = 300;

        vl.ScrollIntoView(CellOf(vl.Header!));

        Assert.Equal(300, vl.ScrollOffsetY);
        Assert.True(vl.InHeader(CellOf(vl.Header!)));
        Assert.False(vl.InHeader(row));
    }

    // ──── Room for the bars (finding 29) ────

    [Fact]
    public void TheLastRowEndsAboveTheHorizontalBarsPressBand()
    {
        var vl = List(width: 300, rowWidth: 800);

        Assert.Equal(HeaderHeight + 50 * Row + BarBand, vl.ContentHeight);
        vl.ScrollOffsetY = 1_000_000;
        Lay(vl);

        float lastBottom = RowOf(vl, 49).Layout.AbsoluteBorderBox.Bottom - vl.ScrollOffsetY;
        Assert.Equal(vl.Layout.AbsoluteContentBox.Bottom - BarBand, lastBottom);
    }

    [Fact]
    public void TheEndOfAWideRowIsLeftOfTheVerticalBar()
    {
        var vl = List(width: 300, rowWidth: 800);

        Assert.Equal(800 + BarBand, vl.ContentWidth);
        vl.ScrollOffsetX = 9_999;
        Assert.Equal(800 + BarBand - 300, vl.ScrollOffsetX);
    }

    [Fact]
    public void ABarThatIsNotThereTakesNoRoom()
    {
        // Rows that fit down: no vertical bar, so nothing at the right; a bar across, so room below.
        var vl = List(width: 300, rowWidth: 800, count: 3);

        Assert.Equal(800, vl.ContentWidth);
        Assert.Equal(HeaderHeight + 3 * Row + BarBand, vl.ContentHeight);
    }

    // ──── Pointer and keyboard ────

    [Fact]
    public void APointOverTheHeaderFindsTheHeader_NotTheRowUnderIt()
    {
        var vl = List();
        vl.ScrollOffsetY = 15;   // row 0 half under the header
        Lay(vl);
        var box = vl.Layout.AbsoluteContentBox;

        var hit = HitTester.HitTest(vl, new Point(box.X + 50, box.Y + 10));

        Assert.Same(CellOf(vl.Header!), hit);
        var below = HitTester.HitTest(vl, new Point(box.X + 250, box.Y + HeaderHeight + 5));
        Assert.NotNull(below);
        Assert.False(vl.InHeader(below!));
    }

    [Fact]
    public void TabMeetsTheHeaderBeforeTheList()
    {
        var root = BoxElement.New();
        root.Box.Width = 300;
        root.Box.Height = Viewport;
        var vl = Make(300, 0, 50, Head());
        vl.IsFocusable = true;
        root.AddChild(vl);
        Lay(root);

        var first = FocusTraversal.FindNext(root, null);
        Assert.Same(CellOf(vl.Header!), first);
        Assert.Same(vl, FocusTraversal.FindNext(root, first));
        Assert.Same(CellOf(vl.Header!), FocusTraversal.FindPrevious(root, vl));
    }

    // ──── Accessibility ────

    private (BoxElement Root, VirtualListElement<string> List) InWindow(int count = 50, float rowWidth = 800)
    {
        var root = BoxElement.New();
        root.Role = AccessibilityRole.Application;
        root.Box.Width = 300;
        root.Box.Height = Viewport;
        var vl = Make(300, rowWidth, count, Head());
        vl.AccessibleName = "files";
        root.AddChild(vl);
        Lay(root);
        return (root, vl);
    }

    [Fact]
    public void TheHeadersNodesComeBeforeTheLists_AndTheListsChildrenAreItsItems()
    {
        var (root, vl) = InWindow();

        var tree = AccessibilityTreeBuilder.Build(root);

        Assert.Equal(2, tree.Children.Count);
        Assert.Equal(AccessibilityRole.ColumnHeader, tree.Children[0].Role);
        var list = tree.Children[1];
        Assert.Equal(vl.Id, list.ElementId);
        Assert.Equal(50, list.Children.Count);
        Assert.All(list.Children, item => Assert.NotEqual(AccessibilityRole.ColumnHeader, item.Role));
    }

    [Fact]
    public void TheHeadersNodesStayAtTheTop_AndMoveAcrossWithTheRows()
    {
        var (root, vl) = InWindow();
        var box = vl.Layout.AbsoluteContentBox;
        vl.ScrollOffsetX = 50;
        vl.ScrollOffsetY = 100;

        var tree = AccessibilityTreeBuilder.Build(root);

        var cell = tree.Children[0].BoundingRect;
        Assert.Equal(box.X - 50, cell.X);
        Assert.Equal(box.Y, cell.Y);
        // The list's own node starts below the header band: a point there is the header's.
        Assert.Equal(box.Y + HeaderHeight, tree.Children[1].BoundingRect.Y);
        // Item 2 ends 30 + 120 - 100 = 50 down, partly below the header; item 1, wholly under it, is
        // out of view.
        Assert.False(tree.Children[1].Children[2].IsOffscreen);
        Assert.True(tree.Children[1].Children[1].IsOffscreen);
    }

    [Fact]
    public void AHeadersCellIsInNoRow()
    {
        var (_, vl) = InWindow();

        Assert.False(AccessibilityTreeBuilder.InItemRow(CellOf(vl.Header!)));
        Assert.False(AccessibilityTreeBuilder.InClosedRow(CellOf(vl.Header!), focused: null));
        Assert.True(AccessibilityTreeBuilder.InItemRow(RowOf(vl, 0).Children[0]));
    }

    [Fact]
    public void AnItemServedOnDemandUnderTheHeaderIsOutOfView()
    {
        var (root, vl) = InWindow(count: 100);
        vl.ScrollOffsetY = 40;

        var tree = AccessibilityTreeBuilder.Build(root, null, 0f, 0f, default, maxEager: 10);
        var list = tree.Children[1];

        Assert.True(list.IsVirtualItemContainer);
        // Item 0 ends 30 + 40 - 40 = 30 down: the header's bottom.
        Assert.True(list.TryGetServedItemBox(0, out _, out bool firstOffscreen));
        Assert.True(firstOffscreen);
        Assert.True(list.TryGetServedItemBox(1, out var second, out bool secondOffscreen));
        Assert.False(secondOffscreen);
        Assert.Equal(vl.Layout.AbsoluteContentBox.Y + HeaderHeight, second.Y);
    }

    // ──── TableView ────

    private sealed record File(string Name, long Size);

    [Fact]
    public void ATablesListOwnsItsHeader_AndItsRowsAreAsWideAsItsColumns()
    {
        var table = new TableView<File>(
        [
            new TableColumn<File> { Id = "name", Header = "Name", Text = f => f.Name, Fill = 1, MinWidth = 80 },
            new TableColumn<File> { Id = "size", Header = "Size", Text = f => f.Size.ToString(), Width = 200 },
            new TableColumn<File> { Id = "kind", Header = "Kind", Text = _ => "File", Width = 150 },
        ], () => { });
        File[] files = [new("a.txt", 1), new("b.txt", 2)];

        var list = table.List(files);

        Assert.Equal(430, table.ColumnsWidth);
        Assert.Equal(430, list.RowWidth);
        Assert.IsType<TableView<File>.HeaderElement>(list.Header);

        table.SetVisible("kind", false);
        Assert.Equal(280, table.List(files).RowWidth);
    }
}
