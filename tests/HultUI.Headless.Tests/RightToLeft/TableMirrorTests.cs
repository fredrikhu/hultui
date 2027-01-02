using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

/// <summary>A table from right to left: its columns go on to the left, the held ones stay on the right, and
/// an edge is dragged, or a key pressed, the other way.</summary>
public class TableMirrorTests
{
    private sealed record Entry(string Name, int Size);

    private sealed class Page : Component
    {
        private readonly bool _wide;
        public readonly TableView<Entry> Table;
        public readonly List<Entry> Entries = Enumerable.Range(0, 300).Select(i => new Entry($"name {i * 7 % 300}", i * 31 % 1000)).ToList();

        public Page(bool wide)
        {
            _wide = wide;
            Table = new TableView<Entry>(
            [
                new TableColumn<Entry> { Id = "name", Header = "Name", Width = 90, MinWidth = 40, Frozen = true, Text = e => e.Name,
                    Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) },
                new TableColumn<Entry> { Id = "size", Header = "Size", Width = 80, MinWidth = 40, Align = ColumnAlign.End,
                    Text = e => $"{e.Size} B", Compare = (a, b) => a.Size.CompareTo(b.Size) },
                wide ? new TableColumn<Entry> { Id = "kind", Header = "Kind", Width = 220, Text = _ => "File" }
                    : new TableColumn<Entry> { Id = "kind", Header = "Kind", Fill = 1, Text = _ => "File" },
                new TableColumn<Entry> { Id = "where", Header = "Where", Width = 110, MinWidth = 40, Align = ColumnAlign.Center, Text = _ => "here" },
            ], MarkDirty);
        }

        public override Element Build() => _wide ? Table.List(Entries).Width(360).Height(240)
            : Flex.Column(gap: 0).Width(360).Height(240).Children(Table.Header(), Table.Body(Entries).FlexGrow(1));
    }

    private static void Same(bool wide, Action<MirrorHand, Page> act)
    {
        Page page = null!;
        MirrorCheck.Same(() => (page = new Page(wide)).Mount(), hand => act(hand, page), width: 360, height: 240);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void ATable(bool wide) => Same(wide, (hand, page) =>
    {
        hand.Look("as it opens");
        hand.Click(130, 10);
        hand.Look("sorted by a column");
        hand.Click(50, 100);
        hand.Look("a row pressed");
        var list = LayoutProbe.Descendants<VirtualListElement<Entry>>(hand.Root).Single();
        hand.Wheel(200, 120, 0, -3);
        hand.Wheel(200, 120, -2, 0);
        hand.Look("scrolled", list.ScrollOffsetX, list.ScrollOffsetY);
        Assert.Equal(wide, list.ScrollOffsetX > 0);
        hand.Move(130, 100);
    });

    [Theory]
    [InlineData(false, "size")] [InlineData(true, "size")] [InlineData(false, "where")]
    public void AColumnsEdge_IsDragged(bool wide, string column) => Same(wide, (hand, page) =>
    {
        float before = page.Table.WidthOf(page.Table.Column(column)!);
        var grip = LayoutProbe.Descendants<TableView<Entry>.GripElement>(hand.Root)
            .Single(g => g.Parent!.AutomationId == "column-" + column);
        var at = hand.BoxOf(grip);
        hand.Drag(at.X + at.Width / 2, 10, at.X + at.Width / 2 + 24, 10);
        float after = page.Table.WidthOf(page.Table.Column(column)!);
        // Past a column that fills, the edge dragged is the one the column starts at.
        Assert.Equal(before + (column == "where" ? -24 : 24), after);
        hand.Look("24 to the end", after);
    });

    [Fact]
    public void TheKeys_MakeAColumnWider_TheWayItGoes() => Same(wide: true, (hand, page) =>
    {
        hand.Press(KeyCode.Tab);
        hand.Press(KeyCode.Tab);
        hand.Press(KeyCode.Right, KeyModifiers.Ctrl);
        float wider = page.Table.WidthOf(page.Table.Column("size")!);
        Assert.Equal(100, wider);
        hand.Press(KeyCode.Left, KeyModifiers.Ctrl);
        hand.Press(KeyCode.Left, KeyModifiers.Ctrl);
        hand.Look("narrower", wider, page.Table.WidthOf(page.Table.Column("size")!));
    });

    /// <summary>What a reader finds of a cell, when it asks: in no tree, so not in what the others compare.</summary>
    [Theory]
    [InlineData(0f)] [InlineData(70f)] [InlineData(5000f)]
    public void AReadersCells(float scrolled) => Same(wide: true, (hand, page) =>
    {
        var list = LayoutProbe.Descendants<VirtualListElement<Entry>>(hand.Root).Single();
        list.ScrollOffsetX = scrolled;
        hand.Session.PumpFrames(2);
        var tree = AccessibilityTreeBuilder.Build(hand.Root, null);
        var table = Find(tree)!;
        var said = new List<string>();
        for (int column = 0; column < 4; column++)
        {
            Assert.True(table.TryGetCellBox(3, column, out var box, out bool offscreen));
            float from = hand.X(box.X), to = hand.X(box.Right);
            said.Add($"{MathF.Min(from, to):0.0}+{box.Width:0.0} {box.Y:0.0} {offscreen}");
        }
        for (float x = 5; x < 360; x += 10) said.Add($"{table.ColumnAt(3, hand.X(x))}");
        hand.Look("cells", said.ToArray());

        static AccessibilityNode? Find(AccessibilityNode node) => node.Role == AccessibilityRole.Table ? node
            : node.Children.Select(Find).FirstOrDefault(n => n is not null);
    });
}
