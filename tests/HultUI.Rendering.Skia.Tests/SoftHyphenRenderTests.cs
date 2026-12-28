using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Text;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// The hyphen of a line broken at a soft hyphen is on the screen, in its word's colour. (HultUI.Text.Tests
/// has where lines break and what they keep, SoftHyphenTests, over a face of one width.)
/// </summary>
public class SoftHyphenRenderTests
{
    private const string Text = "inter\u00ADnational";

    private static readonly ResolvedInheritedStyle Style = new(
        FontFamily: "sans-serif", FontSize: 24f, FontWeight: FontWeight.Regular,
        TextColor: Color.Black, TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    public static TheoryData<TextDirection, bool> Ways => new()
    {
        { TextDirection.Ltr, false }, { TextDirection.Ltr, true }, { TextDirection.Rtl, false }, { TextDirection.Rtl, true },
    };

    [Theory]
    [MemberData(nameof(Ways))]
    public void TheHyphenIsDrawn_AfterItsWord(TextDirection direction, bool spanned)
    {
        var style = Style with { TextDirection = direction, TextAlign = TextAlign.Left };
        // Red from "er" through the soft hyphen, bold: the hyphen is the word's.
        TextSpan[]? spans = spanned ? [new TextSpan(3, 3, Color.Red, Weight: FontWeight.Bold)] : null;
        var pipeline = new TextPipeline(new SkiaFontCollection(), new SkiaTextShaper());
        float letters = pipeline.Layout(Text[..5], style, float.PositiveInfinity, null, TextOverflow.Clip, spans).Size.Width;
        float whole = pipeline.Layout(Text, style, float.PositiveInfinity, null, TextOverflow.Clip, spans).Size.Width;
        var line = pipeline.Layout(Text, style, whole - 1f, null, TextOverflow.Clip, spans).Lines[0];
        Assert.True(line.Width > letters + 2f, $"the line is {line.Width} wide, its letters {letters}");

        using var surface = new SkiaRasterRenderSurface();
        surface.Resize(300, 100, 1f);
        var ctx = surface.RenderContext;
        ctx.BeginFrame(300, 100, 1f, Color.White);
        ctx.DrawText(Text, new Rect(0, 0, whole - 1f, 100), style, TextOverflow.Clip, null, spans);
        ctx.EndFrame();
        surface.Present();
        var pixels = surface.ReadPixels(out _, out _, out int rowBytes);

        // Ink right of the letters on the first line, all of it above the baseline, and in the colour of the word.
        int inked = 0;
        for (int y = 0; y < (int)line.Height; y++)
        for (int x = (int)MathF.Ceiling(letters) + 1; x < 300; x++)
        {
            var (r, g, b) = (pixels[y * rowBytes + x * 4], pixels[y * rowBytes + x * 4 + 1], pixels[y * rowBytes + x * 4 + 2]);
            if (r == 255 && g == 255 && b == 255) continue;
            inked++;
            Assert.True(y < line.Ascent, $"ink at {x},{y}, under the baseline at {line.Ascent}");
            Assert.True(!spanned || Math.Max(r, b) > g + 20 || g > 200, $"{r},{g},{b} at {x},{y} is not the word's red");
        }
        Assert.True(inked >= 4, $"only {inked} pixels right of the word");
    }
}
