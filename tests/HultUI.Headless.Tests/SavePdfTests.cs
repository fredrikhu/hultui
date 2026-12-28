using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Styling;
using HultUI.Tests.Shared;
using Xunit;

namespace HultUI.Headless.Tests;

using Canvas = HultUI.Core.Builders.Canvas;
using Text = HultUI.Core.Builders.Text;

/// <summary>
/// <see cref="Window.SavePdf"/>: the window's content, an element of it, or content made for the page,
/// as one page of PDF. What is in a page is tested with <c>SkiaPdf</c> in HultUI.Rendering.Skia.Tests.
/// </summary>
public sealed class SavePdfTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "hultui-savepdf-" + Guid.NewGuid().ToString("N"));
    private string PathOf(string name) => Path.Combine(_dir, name);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (DirectoryNotFoundException) { }
    }

    private static HeadlessSession Session(Element root)
    {
        var session = HeadlessSession.Create(400, 300, scale: 1.5f);
        session.Window.SetRoot(root);
        session.PumpFrames(2);
        return session;
    }

    private PdfFile Save(HeadlessSession session, Element? content = null, PdfOptions? options = null)
    {
        string path = PathOf("page.pdf");
        session.PumpUntilCompleted(session.Window.Window.SavePdf(path, content, options));
        Assert.False(File.Exists(path + ".partial"));
        return new PdfFile(File.ReadAllBytes(path));
    }

    // "0.2 0.4 0.6 rg" as Skia writes a fill's colour.
    private static bool Fills(PdfFile pdf, Color c) => pdf.Commands.Contains($"{Part(c.R)} {Part(c.G)} {Part(c.B)} rg");
    private static string Part(byte b) => b == 255 ? "1" : b == 0 ? "0" : (b / 255f).ToString(".####", System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void WithoutContent_ThePageIsTheWindowsContent_WhateverTheDisplaysScale()
    {
        using var session = Session(Flex.Column(gap: 8).Children(Text.New("First"), Text.New("Second")));
        session.Window.Window.ShowOverlay(Text.New("A menu"), 10, 10);
        session.PumpFrame();

        var pdf = Save(session, options: new PdfOptions { Title = "Two lines", Author = "Ada" });

        Assert.Equal((300f, 225f), pdf.PageSize);   // 400 by 300 layout units
        Assert.Equal("FirstSecond", pdf.Text);
        Assert.Contains("/Title (Two lines)", pdf.Info);
        Assert.Contains("/Author (Ada)", pdf.Info);
        Assert.True(Fills(pdf, session.Application.Theme.Background));
    }

    [Fact]
    public void AnElement_IsAPageOfItsOwnSize_WithWhatWasJustChanged()
    {
        var label = Text.New("Old");
        var card = Box.New().Width(120).Height(48).Children(label);
        using var session = Session(Flex.Column().Padding(new Thickness(30)).Children(Text.New("Above"), card));

        label.Content = "New";
        card.Width(160);
        var pdf = Save(session, card);

        Assert.Equal((120f, 36f), pdf.PageSize);
        Assert.Equal("New", pdf.Text);
    }

    [Fact]
    public void AScrollViewsContent_IsAllOfIt_AndTheViewTheRowsInSight()
    {
        var rows = Flex.Column().Children([.. Enumerable.Range(0, 100).Select(i => Text.New($"Row {i}.").Height(20))]);
        var view = ScrollView.New().Height(100).Children(rows);
        using var session = Session(Flex.Column().Children(view));

        var all = Save(session, rows);
        Assert.Equal(1500f, all.PageSize.Height);
        Assert.Equal(1, all.PageCount);
        Assert.StartsWith("Row 0.Row 1.", all.Text);
        Assert.EndsWith("Row 98.Row 99.", all.Text);

        var seen = Save(session, view);
        Assert.Equal(75f, seen.PageSize.Height);
        Assert.DoesNotContain("Row 9.", seen.Text);
    }

    private sealed class Report(Signal<string> name) : Component
    {
        public int Builds, Mounts, Unmounts;
        public override Element Build()
        {
            Builds++;
            return Flex.Column().Children(Text.New($"Report for {name.Value}"), Box.New().Height(300));
        }
        protected internal override void OnMount() => Mounts++;
        protected internal override void OnUnmount() => Unmounts++;
    }

    [Fact]
    public void ContentMadeForThePage_IsLaidOutAtItsWidth_InItsTheme_AndLetGoAfter()
    {
        using var session = Session(Text.New("The app"));
        session.Application.Theme = Theme.Dark;
        session.PumpFrame();
        var name = new Signal<string>("Ada");
        var report = new Report(name);

        var pdf = Save(session, new ComponentHost(report), new PdfOptions { Width = 480, Theme = Theme.Light });

        Assert.Equal(360f, pdf.PageSize.Width);
        Assert.InRange(pdf.PageSize.Height, 225f, 260f);   // the box and a line of text
        Assert.Equal("Report for Ada", pdf.Text);
        Assert.True(Fills(pdf, Theme.Light.Background));
        Assert.Equal((1, 1), (report.Mounts, report.Unmounts));
        int builds = report.Builds;
        name.Value = "Grace";
        session.PumpFrame();
        Assert.Equal(builds, report.Builds);
    }

    [Fact]
    public void ContentMadeForThePage_IsA4Wide_AndCanFillTheSheet()
    {
        using var session = Session(Text.New("The app"));

        var pdf = Save(session, Flex.Column().MinHeight(PdfOptions.A4Height).Children(Text.New("Short")),
            new PdfOptions { Background = Color.FromHex("#336699") });

        // 210 by 297 mm.
        Assert.Equal(595.28f, pdf.PageSize.Width, 0.5f);
        Assert.Equal(841.89f, pdf.PageSize.Height, 0.5f);
        Assert.True(Fills(pdf, Color.FromHex("#336699")));
    }

    [Fact]
    public void AMinimizedWindow_WritesItsPage()
    {
        using var session = Session(Text.New("Minimized"));
        session.Window.Minimized = true;
        Assert.Equal("Minimized", Save(session).Text);
    }

    [Fact]
    public void SeveralPagesAskedForAtOnce_AreEachWritten_WhenOneFails()
    {
        bool broken = false;
        var bad = Canvas.New(_ => { if (broken) throw new InvalidDataException("no data"); }).Width(40).Height(40);
        var good = Text.New("Good");
        using var session = Session(Flex.Column().Children(good, bad));
        var window = session.Window.Window;

        broken = true;
        var failing = window.SavePdf(PathOf("bad.pdf"), bad);
        var working = window.SavePdf(PathOf("good.pdf"), good);
        // The window draws the same element after the pages, and has nobody to tell.
        Assert.Throws<InvalidDataException>(() => session.PumpFrame());
        broken = false;
        session.PumpUntilCompleted(working);

        Assert.IsType<InvalidDataException>(failing.Exception!.GetBaseException());
        Assert.False(File.Exists(PathOf("bad.pdf")));
        Assert.Equal("Good", new PdfFile(File.ReadAllBytes(PathOf("good.pdf"))).Text);
    }

    [Fact]
    public void AnElementABuildTookOut_IsNotSaved()
    {
        var gone = Text.New("Going");
        var root = Flex.Column().Children(gone, Text.New("Staying"));
        using var session = Session(root);

        var save = session.Window.Window.SavePdf(PathOf("gone.pdf"), gone);
        root.RemoveChild(gone);
        session.PumpFrame();

        Assert.IsType<InvalidOperationException>(save.Exception!.GetBaseException());
    }

    [Fact]
    public void APageNeverDrawn_FailsWhenTheWindowCloses()
    {
        var session = Session(Text.New("Closing"));
        var window = session.Window.Window;
        var save = window.SavePdf(PathOf("never.pdf"));
        session.Dispose();
        Assert.IsType<ObjectDisposedException>(save.Exception!.GetBaseException());
        Assert.Throws<ObjectDisposedException>(() => { _ = window.SavePdf(PathOf("after.pdf")); });
    }

    [Fact]
    public void WhatCannotBeSaved_IsRefusedAtOnce()
    {
        var shown = Text.New("Shown");
        using var session = Session(Flex.Column().Children(shown));
        var window = session.Window.Window;
        var child = Text.New("Child");
        _ = Flex.Column().Children(child);

        Assert.Throws<ArgumentException>(() => { _ = window.SavePdf(""); });
        Assert.Throws<ArgumentException>(() => { _ = window.SavePdf(PathOf("a.pdf"), child); });
        Assert.Throws<ArgumentException>(() => { _ = window.SavePdf(PathOf("a.pdf"), shown, new PdfOptions { Width = 100 }); });
        Assert.Throws<ArgumentException>(() => { _ = window.SavePdf(PathOf("a.pdf"), options: new PdfOptions { Theme = Theme.Dark }); });
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = window.SavePdf(PathOf("a.pdf"), Text.New("New"), new PdfOptions { Width = 0 }); });
    }
}
