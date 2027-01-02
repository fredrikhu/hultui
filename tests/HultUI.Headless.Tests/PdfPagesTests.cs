using System.Text.RegularExpressions;
using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Core.Rendering;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Tests.Shared;
using Xunit;

namespace HultUI.Headless.Tests;

using Canvas = HultUI.Core.Builders.Canvas;
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <see cref="Window.SavePdf"/> with <see cref="PdfOptions.Pages"/>: what goes on which page. The sheets here have room for
/// 300 by 200 units of content, and every row is 20 tall, so a page holds ten.
/// </summary>
public sealed class PdfPagesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), "hultui-pages-" + Guid.NewGuid().ToString("N") + ".pdf");
    private readonly HeadlessSession _session = HeadlessSession.Create(500, 400);
    private static readonly PageSetup Small = new() { Paper = new PaperSize(400, 300), Margins = new Thickness(50) };

    public PdfPagesTests() => _session.Window.SetRoot(Text.New("The app"));

    public void Dispose()
    {
        _session.Dispose();
        File.Delete(_path);
    }

    private PdfFile Save(Element? content, PageSetup? setup = null, PdfOptions? options = null)
    {
        _session.PumpUntilCompleted(_session.Window.Window.SavePdf(_path, content, (options ?? new PdfOptions()) with { Pages = setup ?? Small }));
        return new PdfFile(File.ReadAllBytes(_path));
    }

    private static Element Row(string text, float height = 20) => Box.New().Height(height).FlexShrink(0).Children(Text.New(text).FontSize(12));
    private static Element[] Rows(int count, string name = "r") => [.. Enumerable.Range(1, count).Select(i => Row($"{name}{i}."))];
    private static string Names(int from, int to, string name = "r") => string.Concat(Enumerable.Range(from, to - from + 1).Select(i => $"{name}{i}."));

    // ──── Right to left ────

    [Fact]
    public void InARightToLeftApp_ThePageAndItsHeader_StartOnTheRight()
    {
        _session.Application.LayoutDirection = LayoutDirection.Rtl;
        Element first = Box.New().Width(50).Height(20), header = Box.New().Width(50).Height(20);

        Save(Flex.Row().Children(first, Row("second")), Small with { Header = _ => Flex.Row().Children(header) });

        Assert.Equal(250, first.Layout.AbsoluteBorderBox.X);   // of 300
        Assert.Equal(250, header.Layout.AbsoluteBorderBox.X);
    }

    /// <summary>An element of the window that is narrower than the page.</summary>
    [Theory]
    [InlineData(LayoutDirection.Ltr)] [InlineData(LayoutDirection.Rtl)]
    public void WhatTheWindowShows_StandsAtTheSideItsLinesStartOn(LayoutDirection direction)
    {
        _session.Application.LayoutDirection = direction;
        var narrow = Box.New().Width(100).Height(20).Background(Color.FromHex("#102030"));
        _session.Window.SetRoot(Flex.Column().AlignItems(AlignItems.FlexStart).Children(narrow));
        _session.PumpFrame();

        // "s 0 0 s x y cm", and the box as "x y width height re".
        var placed = Regex.Match(Save(narrow).PageCommands[0], @"^(\S+) 0 0 \1 (\S+) \S+ cm\s.*?^(\S+) 0 100 20 re$", RegexOptions.Multiline | RegexOptions.Singleline);
        float N(int group) => float.Parse(placed.Groups[group].Value, CultureInfo.InvariantCulture);
        Assert.Equal(direction == LayoutDirection.Ltr ? 50 : 250, N(2) / N(1) + N(3));   // the page's content goes from 50 to 350
    }

    // ──── Sheets ────

    [Fact]
    public void Rows_GoOnToTheNextPage_AndNoneIsCut()
    {
        var pdf = Save(Flex.Column().Children(Rows(25)));

        Assert.Equal((300f, 225f), pdf.PageSize);   // 400 by 300 units
        Assert.Equal([Names(1, 10), Names(11, 20), Names(21, 25)], pdf.PageTexts);
    }

    [Fact]
    public void TheSheet_IsTheRegionsPaper_OrTheOneGiven_OnItsSide()
    {
        var local = PaperSize.Local;
        var pdf = Save(Text.New("One"), new PageSetup());
        Assert.Equal(local.Width * 0.75f, pdf.PageSize.Width, 0.5f);
        Assert.Equal(local.Height * 0.75f, pdf.PageSize.Height, 0.5f);

        pdf = Save(Text.New("One"), new PageSetup { Paper = PaperSize.A4, Landscape = true });
        Assert.Equal(841.89f, pdf.PageSize.Width, 0.5f);
        Assert.Equal(595.28f, pdf.PageSize.Height, 0.5f);

        Assert.Equal(PaperSize.Letter, PaperSize.Of(new("US")));
        Assert.Equal(PaperSize.A4, PaperSize.Of(new("SE")));
    }

    [Fact]
    public void ContentExactlyAPageTall_IsOnePage()
    {
        Assert.Equal(1, Save(Flex.Column().Children(Rows(10))).PageCount);
        Assert.Equal(1, Save(Flex.Column().MinHeight(Small.ContentSize.Height).Children(Row("short"))).PageCount);
        // Nothing but a gap is left for a second.
        Assert.Equal(1, Save(Flex.Column().Padding(new Thickness(0, 0, 60, 0)).Children([.. Rows(10), Box.New().Height(100)])).PageCount);
    }

    [Fact]
    public void AGapAcrossThePagesEnd_IsNotCarriedOver()
    {
        // 8 rows are 160 and the gap 60: the rest starts at the top of the second page, which then holds ten rows.
        var pdf = Save(Flex.Column(gap: 60).Children(Flex.Column().Children(Rows(8, "a")), Flex.Column().Children(Rows(11, "b"))));
        Assert.Equal([Names(1, 8, "a"), Names(1, 10, "b"), "b11."], pdf.PageTexts);
    }

    // ──── What stays whole ────

    [Fact]
    public void ABoxThatFitsOnAPage_IsMovedWhole()
    {
        var chart = Canvas.New(ctx => ctx.DrawText("chart", new Point(0, 0), Color.Black, 12)).Height(100).FlexShrink(0);
        var pdf = Save(Flex.Column().Children([.. Rows(6), chart, Row("after")]));
        Assert.Equal([Names(1, 6), "chartafter"], pdf.PageTexts);
    }

    [Fact]
    public void ASmallCard_StaysWhole_AndALargeOneIsSplitWithItsPadding()
    {
        // 40 tall and a quarter of a page is 50.
        var chip = Box.New().Padding(10).Background(Color.Red).FlexShrink(0).Children(Row("chip"));
        Assert.Equal([Names(1, 9), "chip"], Save(Flex.Column().Children([.. Rows(9), chip])).PageTexts);

        // Ten rows with 10 of padding are 220: nine fit under the padding, and the last has the padding under it.
        var card = Box.New().Padding(10).Background(Color.Red).Children(Rows(10));
        var pdf = Save(card);
        Assert.Equal([Names(1, 9), "r10."], pdf.PageTexts);
        Assert.All(pdf.PageCommands, page => Assert.Contains("1 0 0 rg", page));
    }

    [Fact]
    public void KeepTogether_MovesAGroup_UnlessItIsTallerThanAPage()
    {
        Element Group(int rows, bool? keep)
        {
            var group = Flex.Column().Children(Rows(rows, "g"));
            group.KeepTogether = keep;
            return Flex.Column().Children([.. Rows(6), group]);
        }

        Assert.Equal([Names(1, 6) + Names(1, 4, "g"), Names(5, 7, "g")], Save(Group(7, null)).PageTexts);
        Assert.Equal([Names(1, 6), Names(1, 7, "g")], Save(Group(7, true)).PageTexts);
        Assert.Equal([Names(1, 6) + Names(1, 4, "g"), Names(5, 12, "g")], Save(Group(12, true)).PageTexts);
    }

    [Fact]
    public void AHeading_IsNotTheLastOnItsPage()
    {
        Element Page(Element heading) => Flex.Column().Children([.. Rows(9), heading, .. Rows(3, "s")]);

        Assert.Equal([Names(1, 9) + "Title", Names(1, 3, "s")], Save(Page(Row("Title"))).PageTexts);
        Assert.Equal([Names(1, 9), "Title" + Names(1, 3, "s")], Save(Page(Row("Title").Heading(2))).PageTexts);
        Assert.Equal([Names(1, 9), "Title" + Names(1, 3, "s")], Save(Page(Row("Title").KeepWithNext())).PageTexts);
        // In a component, and followed by another heading.
        Assert.Equal([Names(1, 8), "TitlePart" + Names(1, 3, "s")],
            Save(Flex.Column().Children([.. Rows(8), new ComponentHost(new Titled()), Row("Part").Heading(3), .. Rows(3, "s")])).PageTexts);
    }

    private sealed class Titled : Component
    {
        public override Element Build() => Row("Title").Heading(2);
    }

    [Fact]
    public void AHeadingWithNothingAfterIt_StaysWhereItIs() =>
        Assert.Equal([Names(1, 9) + "End"], Save(Flex.Column().Children([.. Rows(9), Row("End").Heading(2)])).PageTexts);

    // ──── Where pages start ────

    [Fact]
    public void StartsPage_StartsOne_ButNotAnEmptyOne()
    {
        var pdf = Save(Flex.Column(gap: 30).Children(
            Row("cover").StartsPage(),
            Flex.Column().Children(Row("one").StartsPage(), Row("more")),
            Row("two").StartsPage()));
        Assert.Equal(["cover", "onemore", "two"], pdf.PageTexts);
    }

    // ──── Text ────

    [Fact]
    public void AParagraph_IsSplitBetweenLines_AndLeavesNoLineAlone()
    {
        string[] lines = [.. Enumerable.Range(1, 12).Select(i => $"line{i}.")];
        var text = () => Text.New(string.Join('\n', lines)).FontSize(12);
        var alone = Save(text(), Small with { Paper = new PaperSize(400, 2000) });
        Assert.Equal(1, alone.PageCount);

        for (int above = 120; above < 200; above += 4)
        {
            var pages = Save(Flex.Column().Children(Box.New().Height(above).Background(Color.Red).FlexShrink(0), text())).PageTexts;
            Assert.Equal(string.Concat(lines), string.Concat(pages));
            foreach (var page in pages) Assert.NotEqual(1, page.Count(c => c == '.'));
        }
    }

    [Fact]
    public void ALongParagraph_IsOnAsManyPagesAsItTakes_EachLineOnce()
    {
        string[] lines = [.. Enumerable.Range(1, 60).Select(i => $"line{i}.")];
        foreach (var spans in (TextSpan[]?[])[null, [new TextSpan(0, 400, Color.Red)]])
        {
            var text = Text.New(string.Join('\n', lines)).FontSize(12);
            if (spans is not null) text.Spans = spans;
            var pdf = Save(text);
            Assert.InRange(pdf.PageCount, 4, 7);
            Assert.Equal(string.Concat(lines), string.Concat(pdf.PageTexts));
        }
    }

    [Fact]
    public void ATextAreaAndARichDocument_AreSplitBetweenTheirLines()
    {
        string[] lines = [.. Enumerable.Range(1, 40).Select(i => $"line{i}.")];
        var area = Save(Flex.Column().Children(new TextAreaElement { Text = string.Join('\n', lines), GrowsWithContent = true }));
        Assert.True(area.PageCount > 2);
        Assert.Equal(string.Concat(lines), string.Concat(area.PageTexts));

        var blocks = lines.Select(l => RichBlock.Paragraph(l)).ToList();
        blocks.Insert(20, RichBlock.Heading(2, "Middle"));
        var editor = new RichTextEditorElement { Document = new RichDocument([.. blocks]), AutoHeight = (0, float.PositiveInfinity) };
        var rich = Save(Flex.Column().Children(editor));
        Assert.True(rich.PageCount > 2);
        Assert.Equal(string.Concat(blocks.Select(b => b.Text)), string.Concat(rich.PageTexts));
        Assert.DoesNotContain(rich.PageTexts, page => page.EndsWith("Middle"));
    }

    // ──── Side by side ────

    [Fact]
    public void ColumnsSideBySide_AreSplitEachOnTheirOwn()
    {
        Element Column(string name, int rows, float height) => Flex.Column().Width(140)
            .Children([.. Enumerable.Range(1, rows).Select(i => Row($"{name}{i}.", height))]);

        // 30 tall, a page has the words of seven; 20 tall, of ten.
        var pdf = Save(Flex.Column().Children(Flex.Row().Children(Column("a", 8, 30), Column("b", 14, 20)), Row("after")));

        Assert.Equal([Names(1, 7, "a") + Names(1, 10, "b"), "a8." + Names(11, 14, "b") + "after"], pdf.PageTexts);
    }

    [Fact]
    public void AGridsRows_AreNotSplit_UnlessTheyAreLarge()
    {
        var grid = Grid.Of("100 200");
        string three = "x1.\nx2.\nx3.";
        for (int i = 0; i < 12; i++)
        {
            grid.AddChild(Text.New($"a{i}.").FontSize(12).GridCell(i, 0));
            grid.AddChild(Text.New($"{three}b{i}.").FontSize(12).GridCell(i, 1));
        }
        var pages = Save(grid).PageTexts;
        Assert.True(pages.Count > 1);
        for (int i = 0; i < 12; i++) Assert.Single(pages, p => p.Contains($"a{i}.x1.x2.x3.b{i}."));
    }

    // ──── Tables ────

    private sealed record Item(string Name, string Price);

    [Fact]
    public void ATablesHeader_IsAtTheTopOfEachOfItsPages()
    {
        var table = Flex.Column().Children([Row("HEAD").RepeatOnPages(), .. Rows(24)]);
        var pdf = Save(Flex.Column().Children(Row("Intro"), table, Row("after")));

        Assert.Equal(["IntroHEAD" + Names(1, 8), Names(9, 17) + "HEAD", Names(18, 24) + "after" + "HEAD"], pdf.PageTexts);
    }

    [Fact]
    public void ATableViewsRows_ArePutOnPages_UnderItsHeader()
    {
        var items = Enumerable.Range(1, 30).Select(i => new Item($"Item{i}.", $"{i}:-")).ToList();
        var table = new TableView<Item>(
        [
            new TableColumn<Item> { Id = "name", Header = "Name", Fill = 1, Text = i => i.Name },
            new TableColumn<Item> { Id = "price", Header = "Price", Width = 80, Text = i => i.Price },
        ], () => { });

        var pages = Save(table.ForPages(items)).PageTexts;

        Assert.True(pages.Count > 2);
        Assert.All(pages, page => Assert.Contains("Price", page));
        string all = string.Concat(pages);
        Assert.All(items, item => Assert.Equal(all.IndexOf(item.Name), all.LastIndexOf(item.Name)));
        Assert.StartsWith("Item1.1:-", pages[0].Replace("NamePrice", ""));
        // A row's cells are on one page.
        Assert.All(items, item => Assert.Single(pages, page => page.Contains(item.Name) && page.Contains(item.Name + item.Price)));
    }

    /// <summary>The table on screen keeps its own header: a screen reader is told of a sort from it.</summary>
    [Fact]
    public void ATableForPages_LeavesTheOneOnScreenAlone_AndIsInItsSort()
    {
        var items = new List<Item> { new("B", "2"), new("A", "1"), new("C", "3") };
        var table = new TableView<Item>([new TableColumn<Item> { Id = "name", Header = "Name", Fill = 1, Text = i => i.Name, Compare = (a, b) => string.CompareOrdinal(a.Name, b.Name) }], () => { });
        table.SortBy("name");
        var header = table.Header();
        _session.Window.SetRoot(Flex.Column().Children(header, table.Body(items).FlexGrow(1)));
        _session.PumpFrames(2);

        Assert.EndsWith("ABC", Save(table.ForPages(items)).Text);
        _session.Window.GetByRole(HultUI.Core.Accessibility.AccessibilityRole.ColumnHeader).Click();
        _session.PumpFrame();
        Assert.EndsWith("CBA", Save(table.ForPages(items)).Text);
        Assert.EndsWith("BAC", Save(table.ForPages(items, sort: false)).Text);
    }

    [Fact]
    public void AShareOfAHeightWithoutEnd_IsAnError()
    {
        var table = new TableView<Item>([new TableColumn<Item> { Id = "name", Header = "Name", Fill = 1, Text = i => i.Name }], () => { });
        var save = _session.Window.Window.SavePdf(_path, Flex.Column().Children(table.Row(new("A", "1"))), new PdfOptions { Pages = Small });
        _session.PumpFrame();
        Assert.Contains("Give that a height", save.Exception!.GetBaseException().Message);
    }

    // ──── Headers and footers ────

    [Fact]
    public void AHeaderAndAFooter_TakeTheirRoom_AndKnowHowManyPagesThereAre()
    {
        var pdf = Save(Flex.Column().Children(Rows(17)), Small with
        {
            Header = page => page.IsFirst ? null : Row("Report"),
            Footer = page => Row($"{page.Number}/{page.Count}"),
        });
        // Nine rows on the first page and eight on the second.
        Assert.Equal([Names(1, 9) + "1/2", Names(10, 17) + "Report2/2"], pdf.PageTexts);
    }

    [Fact]
    public void AFooterOnTheLastPageOnly_GetsItsRoomThere()
    {
        var pdf = Save(Flex.Column().Children(Rows(19)), Small with { Footer = page => page.IsLast ? Row("Total", 40) : null });
        // With a footer the second page has room for eight of the nine rows, and as the last but one it has none.
        Assert.Equal([Names(1, 10), Names(11, 19), "Total"], pdf.PageTexts);
        pdf = Save(Flex.Column().Children(Rows(18)), Small with { Footer = page => page.IsLast ? Row("Total", 40) : null });
        Assert.Equal([Names(1, 10), Names(11, 18) + "Total"], pdf.PageTexts);
    }

    [Fact]
    public void NoRoomForContent_IsAnError()
    {
        var window = _session.Window.Window;
        foreach (var setup in (PageSetup[])[Small with { Margins = new Thickness(200) }, Small with { Header = _ => Row("x", 250) }])
        {
            var save = window.SavePdf(_path, Text.New("x"), new PdfOptions { Pages = setup });
            _session.PumpFrame();
            Assert.IsType<InvalidOperationException>(save.Exception!.GetBaseException());
        }
    }

    // ──── What the window shows ────

    [Fact]
    public void WhatTheWindowShows_IsSplitToo_MadeSmallerToFit_AndStaysAsItWas()
    {
        var list = Flex.Column().Width(600).Children(Rows(25));
        _session.Window.SetRoot(ScrollView.New().Children(list));
        _session.PumpFrames(2);
        var before = list.Children.Select(c => c.Layout).ToList();
        int told = 0;
        list.On<HultUI.Core.Events.LayoutChangedEvent>(_ => told++);
        _session.PumpFrame();
        told = 0;

        var pdf = Save(list);

        // 600 wide on 300: half the size, twenty rows on a page.
        Assert.Equal([Names(1, 20), Names(21, 25)], pdf.PageTexts);
        Assert.Equal(before, list.Children.Select(c => c.Layout));
        Assert.Equal(0, told);
    }

    [Fact]
    public void AWidthOfItsOwn_IsMadeToFitThePage()
    {
        var pdf = Save(Flex.Column().Children(Rows(25)), options: new PdfOptions { Width = 600 });
        Assert.Equal([Names(1, 20), Names(21, 25)], pdf.PageTexts);
    }

    [Fact]
    public void ManyPages_AreAllThere()
    {
        var pdf = Save(Flex.Column().Children(Rows(1000)));
        Assert.Equal(100, pdf.PageCount);
        Assert.Equal(Names(991, 1000), pdf.PageTexts[^1]);
    }
}
