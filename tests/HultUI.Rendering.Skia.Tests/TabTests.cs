using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Text;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A tab is blank, <see cref="TextMeasure.TabSpaces"/> spaces wide. Fonts have no glyph for one, so it was
/// drawn as the box of a missing character, one box wide: code indented with tabs had a row of boxes in
/// front and hardly any indent.
/// </summary>
public class TabTests
{
    private static readonly ResolvedInheritedStyle Sans = new(
        FontFamily: "sans-serif", FontSize: 16f, FontWeight: FontWeight.Regular,
        TextColor: Color.Black, TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    private static readonly string FourSpaces = new(' ', TextMeasure.TabSpaces);

    public static TheoryData<string, TextDirection, bool> Ways
    {
        get
        {
            var data = new TheoryData<string, TextDirection, bool>();
            foreach (string family in new[] { "sans-serif", FontFamilies.Monospace })
            foreach (var direction in new[] { TextDirection.Ltr, TextDirection.Rtl })
            foreach (bool spanned in new[] { false, true })
                data.Add(family, direction, spanned);
            return data;
        }
    }

    private static TextPipeline NewPipeline() => new(new SkiaFontCollection(), new SkiaTextShaper());

    private static TextLayout Lay(TextPipeline pipeline, string text, ResolvedInheritedStyle style, bool spanned, int bold = 1) =>
        pipeline.Layout(text, style, float.PositiveInfinity, null, TextOverflow.Clip,
            spanned ? [new TextSpan(0, bold, Color.Red, Weight: FontWeight.Bold)] : null);

    [Theory]
    [MemberData(nameof(Ways))]
    public void ATabIsAsWideAsItsSpaces_WhereverItStands(string family, TextDirection direction, bool spanned)
    {
        var style = Sans with { FontFamily = family, TextDirection = direction };
        var pipeline = NewPipeline();
        // Indenting, inside a word, after one, several, and between words of the other direction.
        foreach (string text in new[] { "x\ty", "x\t\ty", "x y\tz", "\tx", "\t\t\treturn;", "שלום\tעולם", "אב\tx" })
        {
            float tabs = Lay(pipeline, text, style, spanned).Lines[0].Width;
            // The bold span is the first character: all of a tab's spaces.
            float spaces = Lay(pipeline, text.Replace("\t", FourSpaces), style, spanned,
                text[0] == '\t' ? TextMeasure.TabSpaces : 1).Lines[0].Width;
            Assert.Equal(spaces, tabs, 0.05f);
        }
    }

    [Fact]
    public void ATabIsOneBlankGlyph_InTheFaceOfTheText()
    {
        var fonts = new SkiaFontCollection();
        var pipeline = new TextPipeline(fonts, new SkiaTextShaper());
        var face = fonts.Resolve(Sans.FontFamily, Sans.FontWeight, Sans.FontSlant);
        uint space = Assert.Single(Assert.Single(pipeline.Layout(" ", Sans, float.PositiveInfinity, null).Lines[0].Runs).Glyphs).GlyphId;

        // No other face is asked for it, so the line stays one run.
        var run = Assert.Single(pipeline.Layout("a\tb", Sans, float.PositiveInfinity, null).Lines[0].Runs);
        Assert.Same(face, run.Font);
        Assert.Equal(3, run.Glyphs.Length);
        Assert.Equal(space, run.Glyphs[1].GlyphId);
        Assert.Equal(run.Glyphs[1].X + run.Glyphs[1].Advance, run.Glyphs[2].X, 0.01f);
    }

    [Fact]
    public void AMarkAfterATab_IsNotTakenForTheTab()
    {
        // The mark shares the tab's cluster; only the tab is as wide as its spaces.
        var pipeline = NewPipeline();
        float alone = pipeline.MeasureWidth("\t", Sans);
        float marked = pipeline.MeasureWidth("\t\u0301", Sans);
        Assert.True(marked < alone * 1.9f, $"a tab is {alone} wide, with a mark {marked}");
    }

    [Theory]
    [InlineData(TextDirection.Ltr)]
    [InlineData(TextDirection.Rtl)]
    public void NothingIsDrawnForATab(TextDirection direction)
    {
        var style = Sans with { TextDirection = direction, TextAlign = TextAlign.Left, FontSize = 24f };
        Assert.Equal(0, Ink("\t\t", style));
        Assert.Equal(Ink("x" + FourSpaces + "y", style), Ink("x\ty", style));
        Assert.True(Ink("x\ty", style) > 20, "the letters were not drawn");
    }

    private static int Ink(string text, ResolvedInheritedStyle style)
    {
        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(300, 60, 1f);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(300, 60, 1f, Color.White);
        ctx.DrawText(text, new Rect(0, 0, 300, 60), style, TextOverflow.Clip, null, null);
        ctx.EndFrame();
        surface.Present();
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);
        int inked = 0;
        for (int y = 0; y < 60; y++)
            for (int x = 0; x < 300; x++)
                if (pixels[y * rowBytes + x * 4 + 1] < 200) inked++;
        return inked;
    }
}
