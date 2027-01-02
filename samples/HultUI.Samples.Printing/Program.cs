using System.Globalization;
using HultUI;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;

// Printing, and a PDF of several pages: a report made for the page, with a table that goes over several of them under its
// own header, and the window as it is. docs/PRINTING.md.

using var app = new Application("HultUI - Printing", 760, 600);
app.SetRoot(new PrintPage(app.PrimaryWindow).Mount());
app.Run();

internal sealed record Line(int Number, string Name, int Quantity, decimal Price)
{
    public decimal Sum => Quantity * Price;
}

internal sealed partial class PrintPage : Component
{
    private static readonly string[] Names = ["Pine shelf", "Oak table", "Desk lamp", "Linen curtain", "Wool rug", "Coat hook"];

    private static readonly Line[] Lines =
    [
        .. Enumerable.Range(1, 70).Select(n => new Line(n, $"{Names[n % Names.Length]}, size {n % 5 + 1}", n * 7 % 9 + 1, 12.5m * (n % 11 + 1))),
    ];

    private readonly Window _window;
    private readonly TableView<Line> _table;

    [Reactive] public partial string Status { get; set; }
    /// <summary>Counts the table's changes: a sort, a column's width.</summary>
    [Reactive] public partial int Changes { get; set; }

    public PrintPage(Window window)
    {
        _window = window;
        Status = "";
        _table = new TableView<Line>(
        [
            new TableColumn<Line> { Id = "number", Header = "No.", Width = 60, Align = ColumnAlign.End, Text = l => l.Number.ToString(CultureInfo.CurrentCulture) },
            new TableColumn<Line> { Id = "name", Header = "Article", Fill = 1, Text = l => l.Name,
                Compare = (a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCulture) },
            new TableColumn<Line> { Id = "quantity", Header = "Quantity", Width = 100, Align = ColumnAlign.End,
                Text = l => l.Quantity.ToString(CultureInfo.CurrentCulture) },
            new TableColumn<Line> { Id = "sum", Header = "Sum", Width = 110, Align = ColumnAlign.End,
                Text = l => l.Sum.ToString("N2", CultureInfo.CurrentCulture), Compare = (a, b) => a.Sum.CompareTo(b.Sum) },
        ], () => Changes++);
    }

    public override Element Build()
    {
        _ = Changes;   // the table as it is now
        return Flex.Column(gap: 16).Padding(24).Height(Dimension.Percent(100)).Children(
            Text.New("Order 1042").Heading(1).FontSize(26f).FontWeight(FontWeight.Bold),
            Flex.Row(gap: 8).AlignItems(AlignItems.Center).Children(
                Button.New("Print…").Enabled(_window.CanPrint).OnClick(_ => Print(Report())),
                Button.New("Print this window…", ButtonVariant.Secondary).Enabled(_window.CanPrint).OnClick(_ => Print(null)),
                Button.New("Save as PDF…", ButtonVariant.Secondary).OnClick(_ => Save()),
                Text.New(Status).FontSize(13f).FlexShrink(1)),
            Flex.Column().FlexGrow(1).MinHeight(0).Children(
                _table.Header(),
                _table.Body(Lines).FlexGrow(1)));
    }

    /// <summary>What goes on paper: not what the window shows, but made of the same parts.</summary>
    private Element Report() =>
        Flex.Column(gap: 16).Children(
            Text.New("Order 1042").Heading(1).FontSize(26f).FontWeight(FontWeight.Bold),
            Text.New("Every line of the order, in the order the table is sorted by. The table's header is drawn again on each page, "
                + "a row is never cut in two, and the sum stays together with its heading."),
            _table.ForPages(Lines),
            Flex.Column(gap: 4).KeepTogether().Padding(16).BorderWidth(1).BorderColor(Color.FromHex("#94A3B8")).CornerRadius(8).Children(
                Text.New("To pay").Heading(2).FontWeight(FontWeight.SemiBold),
                Text.New(Lines.Sum(l => l.Sum).ToString("N2", CultureInfo.CurrentCulture)).FontSize(22f)));

    private static readonly PageSetup Pages = new()
    {
        Header = page => page.IsFirst ? null : Box.New().Padding(new Thickness(0, 0, 12, 0)).Children(Text.New("Order 1042").FontSize(11f)),
        Footer = page => Flex.Row().JustifyContent(JustifyContent.FlexEnd).Padding(new Thickness(12, 0, 0, 0))
            .Children(Text.New($"Page {page.Number} of {page.Count}").FontSize(11f)),
    };

    private async void Print(Element? content)
    {
        try
        {
            Status = await _window.Print(content, new PrintOptions { Title = "Order 1042", Pages = Pages }) ? "Sent to the printer." : "Not printed.";
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        Console.WriteLine(Status);
    }

    private async void Save()
    {
        try
        {
            if (await _window.FileDialogs.SaveFileAsync("Order 1042.pdf") is not { } path) return;
            await _window.SavePdf(path, Report(), new PdfOptions { Title = "Order 1042", Pages = Pages });
            Status = "Saved.";
        }
        catch (Exception e)
        {
            Status = e.Message;
        }
        Console.WriteLine(Status);
    }
}
