using System.Runtime.CompilerServices;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Printing;
using HultUI.Core.Styling;
using HultUI.Tests.Shared;
using Xunit;

namespace HultUI.Headless.Tests;

using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <see cref="Window.Print"/> with the headless print dialog: what the pages are for the paper the user picks, and what the
/// app hears (docs/PRINTING.md).
/// </summary>
public sealed class PrintTests : IDisposable
{
    private readonly HeadlessSession _session = HeadlessSession.Create(500, 400);

    public PrintTests() => _session.Window.SetRoot(Flex.Column().Children(Text.New("On screen")));

    public void Dispose() => _session.Dispose();

    private static BoxElement Row(int n) => Flex.Column().Height(20).Children(Text.New($"r{n}.").FontSize(10));

    private static BoxElement Rows(int count) => Flex.Column().Children([.. Enumerable.Range(1, count).Select(Row)]);

    private static string Names(int first, int last) => string.Concat(Enumerable.Range(first, last - first + 1).Select(n => $"r{n}."));

    // 300 × 200 between the margins: ten rows.
    private static readonly PageSetup Small = new() { Paper = new PaperSize(400, 300), Margins = new Thickness(50) };

    private bool Print(Element? content, PrintOptions? options = null)
    {
        var print = _session.Window.Window.Print(content, options);
        _session.PumpUntilCompleted(print);
        return print.Result;
    }

    private PdfFile Printed => new(_session.Window.Printer.Printed[^1].Pdf);

    [Fact]
    public void AfterPrinting_NothingKeepsTheContent()
    {
        var content = PrintOnce();
        _session.PumpFrames(2);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Assert.False(content.IsAlive);

        [MethodImpl(MethodImplOptions.NoInlining)]
        WeakReference PrintOnce()
        {
            var rows = Rows(100);
            _session.Window.Printer.EnqueuePrintAfterPreviews(PaperSize.A4, PaperSize.Letter);
            Assert.True(Print(rows, new PrintOptions { Pages = Small with { Footer = p => Text.New($"{p.Number}/{p.Count}") } }));
            return new WeakReference(rows);
        }
    }

    [Fact]
    public void WhatTheUserPrints_IsSplitOverPages_AndNamedAfterTheWindow()
    {
        _session.Window.Window.Title = "Invoices";
        _session.Window.Printer.EnqueuePrint();

        Assert.True(_session.Window.Window.CanPrint);
        Assert.True(Print(Rows(25), new PrintOptions { Pages = Small with { Footer = p => Text.New($"{p.Number}/{p.Count}").FontSize(10) } }));

        var printout = Assert.Single(_session.Window.Printer.Printed);
        Assert.Equal("Invoices", printout.Title);
        Assert.Equal(3, printout.PageCount);
        Assert.StartsWith(Names(1, 9), Printed.PageTexts[0]);
        Assert.EndsWith("3/3", Printed.PageTexts[2]);
    }

    [Fact]
    public void WithNothingScripted_TheUserCancels()
    {
        Assert.False(Print(Rows(3)));
        Assert.Equal(1, _session.Window.Printer.OpenCount);
        Assert.Empty(_session.Window.Printer.Printed);
    }

    [Fact]
    public void AnotherPaper_SplitsItAnew_AndWhatThePrinterCannotReach_IsLeftEmpty()
    {
        _session.Window.Printer.EnqueuePrintAfterPreviews(new PaperSize(400, 300), new PaperSize(300, 400));
        Assert.True(Print(Rows(25), new PrintOptions { Title = "Job", Pages = Small }));

        Assert.Equal(new PaperSize(300, 400), _session.Window.Printer.Printed[^1].Paper);
        Assert.Equal([Names(1, 15), Names(16, 25)], Printed.PageTexts);
        Assert.Equal((225f, 300f), Printed.PageSize);

        // 120 at the bottom in place of 50.
        _session.Window.Printer.EnqueuePrint(unprintable: new Thickness(10, 10, 120, 10));
        Assert.True(Print(Rows(8), new PrintOptions { Pages = Small }));
        Assert.Equal([Names(1, 6), Names(7, 8)], Printed.PageTexts);
    }

    [Fact]
    public void Landscape_IsWhatTheDialogStartsWith()
    {
        _session.Window.Printer.EnqueuePrint();
        Print(Rows(1), new PrintOptions { Pages = new PageSetup { Landscape = true } });
        Assert.Equal(new PaperSize(PaperSize.A4.Height, PaperSize.A4.Width), _session.Window.Printer.Printed[^1].Paper);
    }

    /// <summary>Android's print screen covers the app, which is then in the background and draws nothing.</summary>
    [Fact]
    public void InTheBackground_ThePagesAreMade()
    {
        _session.EnterBackground();
        _session.Window.Printer.EnqueuePrintAfterPreviews(PaperSize.A4, new PaperSize(400, 300));
        Assert.True(Print(Rows(25), new PrintOptions { Pages = Small }));
        Assert.Equal(3, Printed.PageCount);
    }

    /// <summary>A dark app prints black on white, and a dark part of its window as it is.</summary>
    [Fact]
    public void OnPaper_NothingIsFilled_AndWhatIsMadeForIt_IsLight()
    {
        _session.Application.Theme = Theme.Dark;
        _session.PumpFrame();
        _session.Window.Printer.EnqueuePrint();
        Print(Flex.Column().Children(Text.New("Made for it")), new PrintOptions { Pages = Small });
        Assert.DoesNotContain(" re\nf", Printed.Commands);
        Assert.DoesNotContain("1 1 1 rg", Printed.Commands);

        _session.Window.Printer.EnqueuePrint();
        Print(null, new PrintOptions { Pages = Small });
        Assert.Contains(" re\nf", Printed.Commands);
        Assert.Equal("On screen", Printed.Text);

        _session.Window.Printer.EnqueuePrint();
        Print(Flex.Column().Children(Text.New("x")), new PrintOptions { Pages = Small, Background = Color.White });
        Assert.Contains("1 1 1 rg", Printed.Commands);
    }

    [Fact]
    public void ContentMadeForThePages_IsUnmounted_WhenTheDialogIsDone()
    {
        var made = new Watched();
        made.Children(Row(1));
        _session.Window.Printer.EnqueuePrintAfterPreviews(PaperSize.A4, PaperSize.A5, PaperSize.Letter);
        Print(made, new PrintOptions { Pages = Small });
        Assert.Equal((1, 1), (made.Mounted, made.Unmounted));
        Print(made);   // cancelled, and never made
        Assert.Equal((1, 1), (made.Mounted, made.Unmounted));
    }

    private sealed class Watched : BoxElement
    {
        public int Mounted, Unmounted;

        protected override void OnMounted()
        {
            base.OnMounted();
            Mounted++;
        }

        protected override void OnUnmounted()
        {
            base.OnUnmounted();
            Unmounted++;
        }
    }

    [Fact]
    public void ASecondDialog_WhileOneIsOpen_IsNotOpened()
    {
        _session.Window.Printer.EnqueuePrint();
        var window = _session.Window.Window;
        var first = window.Print(Rows(1));
        Assert.False(window.Print(Rows(1)).Result);
        _session.PumpUntilCompleted(first);
        Assert.True(first.Result);
        Assert.Equal(1, _session.Window.Printer.OpenCount);

        Assert.False(Print(Rows(1)));   // and then another is
        Assert.Equal(2, _session.Window.Printer.OpenCount);
    }

    [Fact]
    public void WhatGoesWrong_IsTheTasks()
    {
        var window = _session.Window.Window;
        _session.Window.Printer.EnqueueFailure(new IOException("Out of toner."));
        var print = window.Print(Rows(1));
        _session.PumpUntil(() => print.IsCompleted);
        Assert.Equal("Out of toner.", print.Exception!.GetBaseException().Message);

        _session.Window.Printer.EnqueuePrint();
        print = window.Print(Rows(1), new PrintOptions { Pages = Small with { Margins = new Thickness(200) } });
        _session.PumpUntil(() => print.IsCompleted);
        Assert.IsType<InvalidOperationException>(print.Exception!.GetBaseException());

        _session.Window.Printer.IsAvailable = false;
        Assert.False(window.CanPrint);
        Assert.Throws<NotSupportedException>(() => { _ = window.Print(Rows(1)); });
        Assert.Throws<ArgumentException>(() => { _ = window.Print(null, new PrintOptions { Width = 100 }); });
    }

    [Fact]
    public void AWindowThatCloses_TakesItsPrintoutAlong()
    {
        var session = HeadlessSession.Create(500, 400);
        session.Window.SetRoot(Text.New("Closing"));
        session.Window.Printer.EnqueuePrint();
        var print = session.Window.Window.Print(Rows(1));
        session.Dispose();
        Assert.IsType<ObjectDisposedException>(print.Exception!.GetBaseException());
    }
}
