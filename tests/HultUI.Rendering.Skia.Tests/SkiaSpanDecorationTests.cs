using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// Span-level text decorations (stage 1 of docs/plans/12-rich-text-spans.md).
/// Differential pixel tests: the same text is drawn with and without the
/// decorated span, and the difference must exist and be confined to the span's
/// character range — robust across fonts and platforms, since no absolute glyph
/// geometry is assumed.
/// </summary>
public class SkiaSpanDecorationTests
{
    private static readonly ResolvedInheritedStyle Style = new(
        FontFamily: "sans-serif", FontSize: 16f, FontWeight: FontWeight.Regular,
        TextColor: Color.Black, TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    [Fact]
    public void UnderlineSpan_AddsInkOnlyUnderTheSpanRange() =>
        AssertDecorationConfinedToSpan(TextDecoration.Underline);

    [Fact]
    public void LineThroughSpan_AddsInkOnlyAcrossTheSpanRange() =>
        AssertDecorationConfinedToSpan(TextDecoration.LineThrough);

    [Fact]
    public void DottedUnderlineSpan_AddsInkOnlyUnderTheSpanRange() =>
        AssertDecorationConfinedToSpan(TextDecoration.DottedUnderline);

    /// <summary>Dots, not a line: along the row it draws in, the ink stops and starts again.</summary>
    [Fact]
    public void DottedUnderline_LeavesGapsAlongItsRow()
    {
        const string text = "0123456789";
        var plain = Draw(text, TextDecoration.None, out _, out _);
        var dotted = Draw(text, TextDecoration.DottedUnderline, out float x0, out float x1);

        int bestRow = -1, bestCount = 0;
        for (int y = 0; y < 60; y++)
        {
            int count = 0;
            for (int x = 0; x < 300; x++)
                if (Differs(plain, dotted, x, y)) count++;
            if (count > bestCount) (bestRow, bestCount) = (y, count);
        }

        int dots = 0;
        bool inDot = false;
        for (int x = (int)x0; x <= (int)x1; x++)
        {
            bool ink = Differs(plain, dotted, x, bestRow);
            if (ink && !inDot) dots++;
            inDot = ink;
        }
        Assert.True(dots >= 3, $"the dotted underline's row has {dots} separate runs of ink");
    }

    /// <summary>Underline wins: with both set, the solid line alone is drawn.</summary>
    [Fact]
    public void UnderlineAndDottedUnderline_DrawTheSolidLineOnly()
    {
        const string text = "0123456789";
        var solid = Draw(text, TextDecoration.Underline, out _, out _);
        var both = Draw(text, TextDecoration.Underline | TextDecoration.DottedUnderline, out _, out _);

        Assert.Equal(solid, both);
    }

    /// <summary>Whole pixels wherever the run starts: at a font size whose rule is one pixel thick,
    /// with the text at a quarter and at half a pixel, every pixel the dots touch is fully red, and
    /// the row still has gaps.</summary>
    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.5f)]
    public void DottedUnderline_DrawsWholePixelDots_AtAFractionalStart(float originX)
    {
        var style = Style with { FontSize = 12f };
        const string text = "0123456789";
        // Red text both times, so only the dots differ.
        var plain = Draw(text, style, originX, [new TextSpan(0, 10, Color.Red, default, TextDecoration.None)]);
        var dotted = Draw(text, style, originX, [new TextSpan(0, 10, Color.Red, default, TextDecoration.DottedUnderline)]);

        int inked = 0, partial = 0;
        for (int y = 0; y < 60; y++)
            for (int x = 0; x < 300; x++)
            {
                if (!Differs(plain, dotted, x, y)) continue;
                int i = (y * 300 + x) * 4;
                inked++;
                // Red over white: a whole pixel has no green left.
                if (dotted[i + 1] > 8) partial++;
            }
        Assert.True(inked > 10, $"only {inked} pixels inked");
        Assert.Equal(0, partial);
    }

    /// <summary>Two dotted spans side by side draw what one span over both draws: the dots keep one
    /// grid, so two escapes in a row meet with neither a double dot nor a double gap.</summary>
    [Fact]
    public void AdjacentDottedSpans_DrawAsOne()
    {
        const string text = "0123456789";
        var one = Draw(text, Style, 0.3f, [new TextSpan(3, 4, Color.Red, default, TextDecoration.DottedUnderline)]);
        var two = Draw(text, Style, 0.3f,
        [
            new TextSpan(3, 1, Color.Red, default, TextDecoration.DottedUnderline),
            new TextSpan(4, 3, Color.Red, default, TextDecoration.DottedUnderline),
        ]);

        Assert.Equal(one, two);
    }

    private static byte[] Draw(string text, ResolvedInheritedStyle style, float originX, TextSpan[] spans)
    {
        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(300, 60, 1f);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(300, 60, 1f, Color.White);
        ctx.DrawText(text, new Rect(originX, 0, 280, 40), style, TextOverflow.Clip, null, spans);
        ctx.EndFrame();
        surface.Present();
        return surface.ReadPixels(out _, out _, out _);
    }

    private static bool Differs(byte[] a, byte[] b, int x, int y)
    {
        int i = (y * 300 + x) * 4;
        return a[i] != b[i] || a[i + 1] != b[i + 1] || a[i + 2] != b[i + 2];
    }

    private static void AssertDecorationConfinedToSpan(TextDecoration decoration)
    {
        const string text = "0123456789";
        var plain = Draw(text, TextDecoration.None, out _, out _);
        var decorated = Draw(text, decoration, out float spanX0, out float spanX1);

        int changed = 0, outside = 0;
        for (int i = 0; i < plain.Length; i += 4)
        {
            if (plain[i] == decorated[i] && plain[i + 1] == decorated[i + 1]
                && plain[i + 2] == decorated[i + 2])
                continue;
            changed++;
            int x = i / 4 % 300;
            // A hair of antialiasing tolerance on either side of the range.
            if (x < spanX0 - 1.5f || x > spanX1 + 1.5f) outside++;
        }

        Assert.True(changed > 0, $"{decoration} drew nothing at all");
        Assert.True(outside == 0,
            $"{decoration} changed {outside} of {changed} pixels outside the span's x-range");
    }

    private static byte[] Draw(string text, TextDecoration decoration, out float spanX0, out float spanX1)
    {
        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(300, 60, 1f);

        var spans = new[] { new TextSpan(3, 4, Color.Red, default, decoration) };
        var ctx = surface.RenderContext;
        ctx.BeginFrame(300, 60, 1f, Color.White);
        ctx.DrawText(text, new Rect(0, 0, 280, 40), Style, TextOverflow.Clip, null, spans);
        ctx.EndFrame();
        surface.Present();

        spanX0 = surface.MeasureContext.MeasureText(text[..3], Style, 280, null).Width;
        spanX1 = surface.MeasureContext.MeasureText(text[..7], Style, 280, null).Width;
        return surface.ReadPixels(out _, out _, out _);
    }
}
