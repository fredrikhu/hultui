using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Tests.Shared;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A page of PDF drawn through the window's renderer (<see cref="SkiaPdf"/>), read back with
/// <see cref="PdfFile"/>: its size, its text as a reader copies it, and what goes into the file.
/// </summary>
public class SkiaPdfTests
{
    private static readonly string FontFile = Path.Combine(AppContext.BaseDirectory, "Fonts", "DejaVuSans.ttf");

    private static readonly ResolvedInheritedStyle Style = StyleResolver.DefaultStyle with { FontFamily = "DejaVu Sans" };

    private static SkiaTextServices Services()
    {
        var text = new SkiaTextServices();
        text.Register(SKTypeface.FromFile(FontFile));
        return text;
    }

    private static byte[] Bytes(Action<IRenderContext> draw, float width = 400, float height = 200, Color? background = null)
    {
        using var text = Services();
        using var data = SkiaPdf.Page(text.MeasureContext, new Size(width, height), background ?? Color.White, draw);
        return data.ToArray();
    }

    private static PdfFile Page(Action<IRenderContext> draw, float width = 400, float height = 200) => new(Bytes(draw, width, height));

    private static Action<IRenderContext> Line(string text, params TextSpan[] spans) => ctx =>
        ctx.DrawText(text, new Rect(10, 10, 380, 40), Style, TextOverflow.Clip, 1, spans);

    [Fact]
    public void ALayoutUnit_IsANinetySixthOfAnInch()
    {
        var pdf = Page(ctx => ctx.DrawRect(new Rect(0, 0, 96, 96), Color.Black), width: 960, height: 480);

        Assert.Equal(1, pdf.PageCount);
        Assert.Equal((720f, 360f), pdf.PageSize);   // 10 by 5 inches
    }

    [Fact]
    public void APageTooLongForAcrobat_IsMadeSmallerAsAWhole()
    {
        var pdf = Page(Line("The top of it"), width: 800, height: 40_000);

        Assert.Equal(SkiaPdf.LongestSide, pdf.PageSize.Height, 1f);
        Assert.Equal(SkiaPdf.LongestSide / 50f, pdf.PageSize.Width, 1f);
        Assert.Equal("The top of it", pdf.Text);
    }

    [Theory]
    [InlineData(0f, 10f)]
    [InlineData(10f, float.PositiveInfinity)]
    [InlineData(float.NaN, 10f)]
    public void APageWithoutASize_IsRefused(float width, float height) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Page(_ => { }, width, height));

    [Fact]
    public void Text_IsCopiedAsItWasWritten()
    {
        const string Text = "An affine “flight”, Åäö ½ of fifty";
        Assert.Equal(Text, Page(Line(Text)).Text);
    }

    [Fact]
    public void RightToLeftText_IsCopiedInReadingOrder()
    {
        const string Text = "مرحبا بالعالم";
        Assert.Equal(Text.Replace(" ", ""), Page(Line(Text)).Text.Replace(" ", ""));
    }

    /// <summary>The hyphen drawn where a line breaks at a soft hyphen is not in the word: a reader that is
    /// told so joins the word again. One that was typed is.</summary>
    [Theory]
    [InlineData("inter\u00ADnational", false)]
    [InlineData("inter\u00ADnational", true)]
    [InlineData("inter\u2010national", false)]
    [InlineData("inter\u2010national", true)]
    [InlineData("inter-national", false)]
    public void AWordBrokenAtAHyphen_IsCopiedAsItWasWritten(string word, bool coloured)
    {
        TextSpan[]? spans = coloured ? [new TextSpan(0, 3, Color.Red), new TextSpan(3, 3, Color.Blue)] : null;
        using var text = Services();
        float width = text.Pipeline.Layout("national", Style, float.PositiveInfinity, null, TextOverflow.Clip).Lines[0].Width + 1f;
        Assert.Equal(2, text.Pipeline.Layout(word, Style, width, null, TextOverflow.Clip).Lines.Count);

        var pdf = Page(ctx => ctx.DrawText(word, new Rect(10, 10, width, 80), Style, TextOverflow.Clip, null, spans));
        var paragraph = Page(ctx => ctx.DrawParagraph(ctx.LayoutParagraph(word, Style, width, spans), new Point(10, 10)));

        Assert.Equal(word, pdf.Text);
        Assert.Equal(word, paragraph.Text);
    }

    [Fact]
    public void ACanvasesOwnText_IsTextToo()
    {
        var pdf = Page(ctx => ctx.CreateCanvasContext(new Rect(0, 0, 200, 40)).DrawText("Axis 42", new Point(4, 4), Color.Black, 12));
        Assert.Equal("Axis 42", pdf.Text);
    }

    /// <summary>On a screen a glyph near the edge of a coloured stretch is drawn for both stretches under
    /// a clip. In a file each is there once, or a copied line has its letters twice.</summary>
    [Fact]
    public void ALineInSeveralColours_HasEachCharacterOnce()
    {
        const string Code = "public static int Main(string[] args) => 0;";
        var red = Color.FromHex("#EF4444");
        var spans = Enumerable.Range(0, Code.Length / 3).Select(i => new TextSpan(i * 3, 2, i % 2 == 0 ? red : Color.FromHex("#2563EB")));

        Assert.Equal(Code, Page(Line(Code, [.. spans])).Text);
    }

    /// <summary>A panned line of code can have thousands of stretches off screen. They are left out, and
    /// every letter that shows is there.</summary>
    [Fact]
    public void ALineInSeveralColours_PannedUnderAClip_HasTheLettersThatShow()
    {
        string code = string.Concat(Enumerable.Range(0, 100).Select(i => (char)('A' + i % 26)));
        var red = Color.FromHex("#EF4444");
        var spans = Enumerable.Range(0, code.Length / 2).Select(i => new TextSpan(i * 2, 1, red));
        var clip = new Rect(100, 0, 100, 60);
        using var text = Services();
        var glyphs = text.Pipeline.Layout(code, Style, float.PositiveInfinity, 1, TextOverflow.Clip).Lines[0].Runs[0].Glyphs;
        const float Left = -150;
        int first = Array.FindIndex(glyphs, g => Left + g.X + g.Advance > clip.X);
        int last = Array.FindLastIndex(glyphs, g => Left + g.X < clip.Right);

        string shown = Page(ctx =>
        {
            ctx.PushClip(clip);
            ctx.DrawText(code, new Rect(Left, 10, 5000, 40), Style, TextOverflow.Clip, 1, [.. spans]);
            ctx.Pop();
        }).Text;

        Assert.Contains(code[first..(last + 1)], shown);
        Assert.Contains(shown, code);
        Assert.InRange(shown.Length, last + 1 - first, last + 1 - first + 12);
    }

    /// <summary>A canvas that shows the time draws other digits the second time than those its font was
    /// cut down to. They are drawn with the whole font, not left blank.</summary>
    [Fact]
    public void TextThatDiffersInTheSecondDrawing_IsDrawnAllTheSame()
    {
        int drawn = 0;
        var pdf = Page(ctx => Line(drawn++ == 0 ? "12:00" : "12:34")(ctx));

        Assert.Equal((2, "12:34"), (drawn, pdf.Text));
        using var data = SKData.CreateCopy(Assert.Single(pdf.FontFiles));
        using var embedded = SKTypeface.FromData(data);
        using var font = new SKFont(embedded, 100);
        using var whole = SKTypeface.FromFile(FontFile);
        foreach (ushort glyph in whole.GetGlyphs("34"))
        {
            using var path = font.GetGlyphPath(glyph);
            Assert.False(path is null || path.IsEmpty);
        }
    }

    /// <summary>The whole face is 760 KB. SkiaSharp's Skia embeds it whole: without the subsetter, one
    /// word makes a file of 390 KB.</summary>
    [Fact]
    public void AFont_HasOnlyTheGlyphsThePageUses()
    {
        Assert.Null(FontSubset.Missing);
        byte[] bytes = Bytes(Line("Hello"));

        // Glyphs keep their numbers, so the tables with an entry a glyph keep their length: they pack to little.
        Assert.InRange(bytes.Length, 1, 20_000);
        byte[] font = Assert.Single(new PdfFile(bytes).FontFiles);
        using var data = SKData.CreateCopy(font);
        using var embedded = SKTypeface.FromData(data);
        using var whole = SKTypeface.FromFile(FontFile);
        using var cutFont = new SKFont(embedded, 100);
        using var wholeFont = new SKFont(whole, 100);
        foreach (ushort glyph in wholeFont.GetGlyphs("Helo"))
        {
            using var kept = cutFont.GetGlyphPath(glyph);
            using var was = wholeFont.GetGlyphPath(glyph);
            Assert.Equal(was.Bounds, kept.Bounds);
        }
        using var unused = cutFont.GetGlyphPath(wholeFont.GetGlyphs("Q")[0]);
        Assert.True(unused is null || unused.IsEmpty);
    }

    /// <summary>A report of 100 pages has its font once, with what any of its pages uses.</summary>
    [Fact]
    public void SeveralPages_EachHaveTheirSize_AndShareOneFont()
    {
        using var text = Services();
        using var document = new SkiaPdfDocument(text.MeasureContext, title: "Report");
        using var data = document.Write(
        [
            new SkiaPdfPage(new Size(400, 200), Color.White, Line("Hello")),
            new SkiaPdfPage(new Size(200, 400), Color.Transparent, Line("Quay")),
        ]);
        var pdf = new PdfFile(data.ToArray());

        Assert.Equal(["Hello", "Quay"], pdf.PageTexts);
        Assert.Single(pdf.FontFiles);
        Assert.Contains("f\n", pdf.PageCommands[0]);
        Assert.DoesNotContain(" re\nf\n", pdf.PageCommands[1]);
    }

    /// <summary>The fonts are cut for one set of pages.</summary>
    [Fact]
    public void ADocument_IsWrittenOnce_AndHasAPage()
    {
        using var text = Services();
        using var document = new SkiaPdfDocument(text.MeasureContext);
        Assert.Throws<ArgumentOutOfRangeException>(() => document.Write([]));
        using (document.Write([new SkiaPdfPage(new Size(400, 200), Color.White, Line("Once"))])) { }
        Assert.Throws<InvalidOperationException>(() => document.Write([new SkiaPdfPage(new Size(400, 200), Color.White, Line("Twice"))]));
    }

    [Fact]
    public void ATransparentPage_IsNotFilled()
    {
        Assert.DoesNotContain(" re\n", new PdfFile(Bytes(_ => { }, background: Color.Transparent)).Commands);
        Assert.Contains("f\n", new PdfFile(Bytes(_ => { }, background: Color.FromHex("#112233"))).Commands);
    }

    /// <summary>A borrowed frame's bytes are the source's again once the page is drawn, and may change.</summary>
    [Fact]
    public void AFrameSource_IsInTheFileAsItWasWhenDrawn()
    {
        var source = new ScribblingSource();
        var pdf = Page(ctx => ctx.DrawImage(source, new Rect(0, 0, 8, 8), ImageFit.Fill));

        Assert.Equal(0, source.Borrowed);
        Assert.Contains(pdf.Pictures, p => p.Length == 4 * 4 * 3 && p.All(b => b == ScribblingSource.Value));
    }

    private sealed unsafe class ScribblingSource : IPixelImageSource
    {
        public const byte Value = 90;
        private readonly byte[] _pixels = GC.AllocateArray<byte>(4 * 4 * 4, pinned: true);
        public int Borrowed;
        public Size IntrinsicSize => new(4, 4);
        public bool IsLoaded => true;
        public string? AlternateText { get; set; }
        public long Version => 1;

        public bool TryAcquire(out PixelFrame frame)
        {
            Borrowed++;
            Array.Fill(_pixels, Value);
            for (int i = 3; i < _pixels.Length; i += 4) _pixels[i] = 255;
            frame = new PixelFrame((nint)System.Runtime.CompilerServices.Unsafe.AsPointer(ref _pixels[0]), 4, 4, 16, PixelFormat.Rgba8888, 0);
            return true;
        }

        public void Release(in PixelFrame frame)
        {
            Borrowed--;
            Array.Clear(_pixels);
        }
    }

    /// <summary>A video's sink settles on the first surface that draws it. A page drawn before the window
    /// must not settle it on pixels: the window's video would be copied through memory ever after.</summary>
    [Fact]
    public void AGpuSource_IsLeftOut_AndNotDecided()
    {
        using var pixels = new PixelFrameSink();
        using var sink = new GpuFrameSink(pixels, new NoFrames());
        var pdf = Page(ctx =>
        {
            ctx.DrawImage(sink, new Rect(0, 0, 8, 8), ImageFit.Fill);
            ctx.DrawImage(sink, new Rect(0, 0, 8, 8), new Rect(0, 0, 4, 4), ImageSampling.Nearest);
        });
        Assert.Empty(pdf.Pictures);
        Assert.Equal(GpuSinkMode.Undecided, sink.Mode);
    }

    private sealed class NoFrames : IGpuFrameRenderer
    {
        public void OnModeDecided(GpuSinkMode mode) { }
        public void PrepareGL(Func<string, nint> getProcAddress) { }
        public bool TryGetFrameSize(out int width, out int height) { width = height = 0; return false; }
        public bool RendersBottomUp => false;
        public bool Render(Func<string, nint> getProcAddress, in GpuFrameTarget target, int width, int height) => false;
        public void ReleaseGL() { }
    }
}
