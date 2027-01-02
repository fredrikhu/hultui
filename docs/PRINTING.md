# Printing

`Window.Print` shows the system's print dialog and prints what you give it on the printer and the paper the user picks: what
the window shows, one element of it, or content made for paper. Text and lines go to the printer as text and lines, not as a
picture, so they are as sharp as the printer.

```csharp
if (window.CanPrint)
{
    bool printed = await window.Print();                // the window's content
    bool report = await window.Print(new ComponentHost(new ReportPage(order)), new PrintOptions
    {
        Title = $"Order {order.Number}",
        Pages = new PageSetup { Footer = page => Text.New($"Page {page.Number} of {page.Count}") },
    });
}
```

The task answers true once the system has the pages, and false when the user cancelled. It fails with what went wrong, such as a
range of pages none of which is there, or when the window closes first. Windows asks for the name of a PDF before the app can
tell, so such a range leaves an empty file there. What happens at the printer after that (no paper, a jam) is the system's to tell.

Call it on the UI thread. The window stays alive while the dialog is open. A second call while it is open answers false.

`samples/HultUI.Samples.Printing` prints an order of three pages, and its own window.

## How the content is split over pages

As in a PDF of several pages: a line of text, a table's row and a card are not cut in two, a heading stays with what follows,
and a table's header is drawn again on each page. [Saving a PDF](PDF.md#several-pages) has the rules and how to change them
(`StartsPage`, `KeepTogether`, `KeepWithNext`, `RepeatOnPages`, `TableView.ForPages`), and the header and the footer.

Content made for paper is laid out for the paper the user picks, and again when they pick another, so a landscape page
gets wider columns and not a smaller picture of the upright one. An element the window shows keeps the size it has there, and is made
smaller where it is too wide.

| `PrintOptions` | |
|---|---|
| `Title` | What the job is called in the dialog and the printer's queue. The window's title if you give none. |
| `Pages` | The margins, the header and the footer. Its `Paper` and `Landscape` are what the dialog starts with; the user has the last word. No margin is smaller than what the printer cannot print on. |
| `Width` | The width content made for paper is laid out at, and then made to fit between the margins. |
| `Theme` | For content made for paper. The app's, or the light theme where the app is dark. |
| `Background` | What the whole sheet is filled with. Nothing if you give none: the paper is there, and it costs no ink. |

An element shown in a dark window is printed as it is, with the window's background behind it, as its text is light. To print
dark text on white, make the content for paper.

## Where there is a print dialog

`Window.CanPrint` tells. Hide or disable the command where it is false, or offer [a PDF](PDF.md) instead. `Print` throws
`NotSupportedException` there.

| | The dialog | A preview |
|---|---|---|
| Windows 10 and later | Windows' own, also in a WinForms host | In the dialog |
| Linux | The desktop's, through `org.freedesktop.portal.Print`: GNOME's, Plasma's, or GTK's on other desktops. It works in a Flatpak. | No: the dialog comes before the pages |
| Android | Android's print screen | In it |
| Godot, and Linux without the portal | None | |

The first `CanPrint` on Linux asks the portal and waits up to a quarter of a second for it.

Copies, both sides, colour and the order of the pages are the system's to do, and it shows what the printer can do of them. A range of
pages works on all of them; the preview on Windows goes on showing every page. The
scale in the Linux dialog splits the content anew: smaller text, and fewer pages.

Each page is made when the dialog asks for it, for the paper picked then. So an element the window shows is printed as it is at
that moment, not as it was when `Print` was called. Content made for paper is mounted once and unmounted when the dialog is done.

On Android the print screen covers the app, which is then in the background. The pages are made there all the same.
On a new device no printer is picked, and Android shows its Print button once the user picks one, or "Save as PDF".

## In a test

A headless window has a stand-in for the dialog. It cancels unless the test says what the user does:

```csharp
session.Window.Printer.EnqueuePrint(PaperSize.Letter);
session.PumpUntilCompleted(page.PrintOrder());   // the app's own, which awaits window.Print

var printout = Assert.Single(session.Window.Printer.Printed);
Assert.Equal("Order 1042", printout.Title);
Assert.Equal(3, printout.PageCount);
```

`printout.Pdf` is the document the system would have been given. `EnqueuePrintAfterPreviews` has the user try several papers,
`EnqueueCancel` and `EnqueueFailure` are what they say, and `IsAvailable = false` is a system without a dialog.

## How it works

Every system gets the same PDF, made by `Window.SavePdf`'s renderer (`PageSource`) in the window's next frame, without
drawing in the window. `IPrinting` is the seam: `PrintJob.MakePages` can be called from any thread, as often as the user picks
another paper.

- **Windows** (`WindowsPrinting`): `Windows.Graphics.Printing` for a desktop window. Windows' own PDF reader (`Windows.Data.Pdf`)
  draws the preview, and the pages for the printer as Direct2D commands, which keeps text as text. It is drawn on the
  processor, so a graphics driver has no part in it.
- **Linux** (`LinuxPrinting`): the portal's `PreparePrint` shows the dialog, and its `Print` takes the finished file. The portals leave the range of
  pages and the scale to the app, so the pages are made that way.
- **Android** (`AndroidPrinting`): a `PrintDocumentAdapter` that writes the whole PDF. The print screen takes the pages it needs.
