# Saving a PDF

`Window.SavePdf` writes one page of PDF: what the window shows, one element of it, or content made for the page.
Text and shapes stay text and shapes, so the page is sharp at any size and its text can be searched and copied. A word
broken at a soft hyphen is told to be one word.

```csharp
await window.SavePdf("report.pdf");          // the window's content
await window.SavePdf("chart.pdf", chart);    // one element of it
```

Call it on the UI thread. The page is drawn in the window's next frame, after its layout, so it has what you just
changed, also when the window is minimized. The task completes once the file is written, whole, in place of any there
was. If the file cannot be written, the task fails with the reason.

## What the page is

| You pass | The page |
|---|---|
| Nothing | The window's content, at the window's size. What is open over it (dialogs, menus, tooltips) is left out. |
| An element the window shows | The element as it is laid out there, on a page of its size. |
| An element in no window | Content made for the page: laid out at `PdfOptions.Width`, on a page as tall as it comes out. |

A layout unit is 1/96 inch, as in CSS, whatever the display's scale: a box 96 wide is an inch on paper.

**A scroll view is the part in view.** Pass its content element to get all of it. A `VirtualListElement` makes only the
rows in view, so make a plain column of its items for the page instead.

## A page made for paper

Content made for the page doesn't have to be on screen, and it can have a theme of its own, such as a light one from an app
that is dark:

```csharp
async Task ExportInvoice(Window window, Order order)
{
    var path = await window.FileDialogs.SaveFileAsync($"Invoice {order.Number}.pdf", filters: [new("PDF", "pdf")]);
    if (path is null) return;
    await window.SavePdf(path, new ComponentHost(new InvoicePage(order)), new PdfOptions
    {
        Title = $"Invoice {order.Number}",
        Theme = Theme.Light,
    });
}

sealed class InvoicePage(Order order) : Component
{
    public override Element Build() =>
        Flex.Column().Padding(56).Gap(12).MinHeight(PdfOptions.A4Height).Children(
            Text.New($"Invoice {order.Number}").FontSize(28),
            Text.New(order.Customer),
            Flex.Column().Gap(6).Children([.. order.Lines.Select(line =>
                Flex.Row().JustifyContent(JustifyContent.SpaceBetween).Children(
                    Text.New($"{line.Count} × {line.Name}"),
                    Text.New($"{line.Count * line.Price:0.00}")))]),
            Text.New($"Total {order.Total:0.00}").FontWeight(FontWeight.Bold));
}
```

The page is as wide as A4 (`PdfOptions.A4Width`) unless you give a `Width`. `MinHeight(PdfOptions.A4Height)` fills the
sheet when the content is shorter. The content is mounted for the page and unmounted once it is drawn. It is drawn once,
so what it shows has to be there from the start: a picture that is still loading is left out.

| `PdfOptions` | |
|---|---|
| `Title`, `Author` | The document's own. A reader shows the title in its title bar. |
| `Background` | What the page is filled with. The theme's background if you give none; `Color.Transparent` for no fill. |
| `Width`, `Theme` | For content made for the page. An element the window shows keeps the window's, and giving it these throws. |

## What it does not do

- **Page breaks.** There is one page, however long. Acrobat opens none longer than 200 inches (19,200 units), so a longer
  one is made smaller as a whole.
- **Printing.** There is no print dialog. The user prints the file from the program that opens it.
- **Videos and web pages drawn by the graphics card.** They are left out, and their place stays empty.
- **Structure for screen readers.** The text can be read, but the file has no tags for headings, lists or tables, so it
  does not meet PDF/UA. Where that is required, give the same content in another form too.
- **Links and form fields.** They are drawn, and cannot be clicked or filled in.

## Size and time

Only the characters the page uses are put in the file, not whole fonts, and pictures go in without loss. An SVG file goes in as
shapes, its text as outlines, which cannot be searched; its blurs, its other filters and its patterns are pictures at 288 dots to the inch. A GIF is the frame it shows. The Fluent
sample's pages are 50 to 157 KB each, and drawing one held the UI thread for 14 to 45 ms on a 4-core cloud machine. A font whose licence flags
forbid cutting it down goes in whole.
