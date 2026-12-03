using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// <see cref="TableColumn{T}.Frozen"/> in a table that scrolls sideways
/// (<see cref="TableView{T}.List"/>): the frozen columns stay at the start in the header and every
/// row, filled so the cells scrolled under them are hidden, with a rule after the last; the list's
/// selection reaches them; a resize or a hidden frozen column moves the ones after it.
/// </summary>
public sealed class TableViewFrozenTests
{
    private sealed record Entry(string Name, string Date);

    private static readonly Color Fill = new(250, 250, 235), Rule = new(20, 20, 20),
        HeaderFill = new(200, 210, 220), Red = new(255, 0, 0), Page = new(255, 255, 255);
    private static readonly RowHighlight Chosen = new(new Color(0, 0, 255, 128));
    private const float HeaderHeight = 28f, RowHeight = 28f;

    /// <summary>Two frozen columns, 100 and 80 wide, then three of 200: a red cell, and two
    /// empty ones. The third row is selected.</summary>
    private sealed class Table : Component
    {
        public readonly TableView<Entry> View;
        private readonly Entry[] _entries = Enumerable.Range(0, 50).Select(i => new Entry($"f{i}", "26")).ToArray();

        public Table() => View = new TableView<Entry>(
        [
            new TableColumn<Entry> { Id = "name", Header = "N", Width = 100, Frozen = true, Text = e => e.Name },
            new TableColumn<Entry> { Id = "date", Header = "D", Width = 80, Frozen = true, Text = e => e.Date },
            new TableColumn<Entry> { Id = "size", Header = "S", Width = 200,
                Cell = _ => Box.New().Height(20f).FlexGrow(1).Background(Red) },
            new TableColumn<Entry> { Id = "kind", Header = "K", Width = 200, Text = _ => "" },
            new TableColumn<Entry> { Id = "notes", Header = "M", Width = 200, Text = _ => "" },
        ], MarkDirty);

        public override Element Build() =>
            View.List(_entries).SelectionHighlight(Chosen).SelectedIndex(2).FlexGrow(1);
    }

    private sealed class Fixture : IDisposable
    {
        public readonly HeadlessSession Session = HeadlessSession.Create(400, 300);
        public readonly Table Table = new();
        public readonly ComponentHost Host;

        public Fixture()
        {
            Session.Application.Theme = Theme.Light.With(new TableTheme
            {
                FrozenBackground = Fill, Divider = Rule, HeaderBackground = HeaderFill,
            });
            Host = Table.Mount();
            Session.Window.SetRoot(Flex.Column().FlexGrow(1).Background(Page).Children(Host));
            Session.PumpFrames(2);
        }

        public VirtualListElement<Entry> List => LayoutProbe.Descendants<VirtualListElement<Entry>>(Host).Single();

        public TableView<Entry>.HeaderCellElement HeaderCell(int i) =>
            LayoutProbe.Descendants<TableView<Entry>.HeaderCellElement>(Host)[i];

        /// <summary>Every realized row's cell in column <paramref name="i"/>.</summary>
        public IEnumerable<Element> RowCells(int i) =>
            List.Children.OfType<TableView<Entry>.RowElement>().Select(r => r.Children[i]);

        public void ScrollTo(float x)
        {
            List.ScrollOffsetX = x;
            Session.PumpFrames(2);
        }

        public Color PixelAt(float x, float y)
        {
            using var image = Session.Window.CapturePixels();
            using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
            var c = bitmap.GetPixel((int)x, (int)y);
            return new Color(c.Red, c.Green, c.Blue);
        }

        public float Left => List.WindowContentBox.X;
        public float HeaderY => List.WindowContentBox.Y + HeaderHeight / 2;
        public float RowY(int index) => List.WindowContentBox.Y + HeaderHeight + index * RowHeight + RowHeight / 2;

        public void Dispose() => Session.Dispose();
    }

    private static void AssertNear(Color expected, Color actual)
    {
        Assert.InRange(actual.R, expected.R - 3, expected.R + 3);
        Assert.InRange(actual.G, expected.G - 3, expected.G + 3);
        Assert.InRange(actual.B, expected.B - 3, expected.B + 3);
    }

    [Fact]
    public void FrozenColumns_StayAtTheStart_InTheHeaderAndEveryRow()
    {
        using var f = new Fixture();
        f.ScrollTo(200);
        float left = f.List.ScreenContentBox.X;

        Assert.Equal(left, f.HeaderCell(0).ScreenBorderBox.X, 0.5f);
        Assert.Equal(left + 100, f.HeaderCell(1).ScreenBorderBox.X, 0.5f);
        Assert.Equal(left + 180 - 200, f.HeaderCell(2).ScreenBorderBox.X, 0.5f);
        Assert.NotEmpty(f.RowCells(0));
        Assert.All(f.RowCells(0), c => Assert.Equal(left, c.ScreenBorderBox.X, 0.5f));
        Assert.All(f.RowCells(1), c => Assert.Equal(left + 100, c.ScreenBorderBox.X, 0.5f));
    }

    [Fact]
    public void TheCellsScrolledUnderThem_AreHidden_AndARuleEndsTheLast()
    {
        using var f = new Fixture();
        f.ScrollTo(200);   // the red cells, 180 to 380 across, are at -20 to 180: under both

        Assert.Equal(Fill, f.PixelAt(f.Left + 90, f.RowY(0)));
        Assert.Equal(Fill, f.PixelAt(f.Left + 170, f.RowY(0)));
        Assert.Equal(HeaderFill, f.PixelAt(f.Left + 90, f.HeaderY));
        // The rule, from the header down the rows.
        Assert.Equal(Rule, f.PixelAt(f.Left + 179, f.HeaderY));
        Assert.Equal(Rule, f.PixelAt(f.Left + 179, f.RowY(0)));
        Assert.Equal(Rule, f.PixelAt(f.Left + 179, f.RowY(4)));
        Assert.NotEqual(Rule, f.PixelAt(f.Left + 99, f.RowY(0)));
    }

    [Fact]
    public void TheListsSelection_ReachesTheFrozenCells()
    {
        using var f = new Fixture();
        f.ScrollTo(200);

        // Half the highlight's blue over the frozen fill.
        var over = new Color(
            (byte)(Fill.R * 127 / 255), (byte)(Fill.G * 127 / 255), (byte)((Fill.B * 127 + 255 * 128) / 255));
        AssertNear(over, f.PixelAt(f.Left + 90, f.RowY(2)));
        AssertNear(over, f.PixelAt(f.Left + 170, f.RowY(2)));
        Assert.Equal(Fill, f.PixelAt(f.Left + 90, f.RowY(3)));
    }

    [Fact]
    public void AFrozenColumnResizedOrHidden_MovesTheFrozenOnesAfterIt()
    {
        using var f = new Fixture();
        f.ScrollTo(200);
        float left = f.List.ScreenContentBox.X;

        f.Table.View.SetWidth("name", 150);
        f.Session.PumpFrames(2);
        Assert.Equal(left + 150, f.HeaderCell(1).ScreenBorderBox.X, 0.5f);
        Assert.All(f.RowCells(1), c => Assert.Equal(left + 150, c.ScreenBorderBox.X, 0.5f));

        f.Table.View.SetVisible("name", false);
        f.Session.PumpFrames(2);
        Assert.Equal(left, f.HeaderCell(0).ScreenBorderBox.X, 0.5f);
        Assert.All(f.RowCells(0), c => Assert.Equal(left, c.ScreenBorderBox.X, 0.5f));
        Assert.Equal(Rule, f.PixelAt(f.Left + 79, f.RowY(0)));
    }
}
