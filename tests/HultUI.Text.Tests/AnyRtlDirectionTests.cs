using HultUI.Core.Layout;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Text.Tests;

/// <summary><see cref="TextDirection.AnyRtl"/>, a right-to-left layout's text: from right to left with one
/// letter of such a script in it, wherever that is, and with none in its own order. A size, a path and a
/// product's name keep theirs, and a Hebrew sentence that starts with one does not take it from it.</summary>
public class AnyRtlDirectionTests
{
    [Theory]
    [InlineData("2.4 MB", false)]
    [InlineData("/home/user/file.txt", false)]
    [InlineData("-5 °C", false)]
    [InlineData("Save as...", false)]
    [InlineData("", false)]
    [InlineData("...", false)]
    // Digits, points and marks are in those scripts' blocks, and no letters.
    [InlineData("\u0661\u0662", false)]
    [InlineData("a\u060C b", false)]
    // An Arabic culture's date, whose marks say that it is read from the right.
    [InlineData("2\u200F/1\u200F/2027", true)]
    [InlineData("\u061C-5", true)]
    [InlineData("\u05E9\u05DC\u05D5\u05DD", true)]
    [InlineData("HultUI \u05D4\u05D5\u05EA\u05E7\u05DF", true)]
    [InlineData("3 \u0645\u0644\u0641\u0627\u062A", true)]
    [InlineData("a\uFB1Db", true)]
    // Adlam, outside the first plane, and a face, which is there too.
    [InlineData("x \U0001E900", true)]
    [InlineData("x \U0001F600", false)]
    public void OneLetterMakesIt(string text, bool rightToLeft)
    {
        Assert.Equal(rightToLeft, RtlText.Has(text));
        if (text.Length == 0) return;
        Assert.Equal(rightToLeft, BidiAnalyzer.Levels(text, TextDirection.AnyRtl).RtlParagraph);
    }

    /// <summary>Whatever its letters, a line starts on the right in a right-to-left layout.</summary>
    [Theory]
    [InlineData("2.4 MB", TextAlign.Start, 1f)] [InlineData("2.4 MB", TextAlign.End, 0f)]
    [InlineData("2.4 \u05D0", TextAlign.Start, 1f)] [InlineData("2.4 \u05D0", TextAlign.End, 0f)]
    [InlineData("2.4 \u05D0", TextAlign.Center, 0.5f)]
    [InlineData("2.4 \u05D0", TextAlign.Left, 0f)] [InlineData("2.4 MB", TextAlign.Right, 1f)]
    public void ItsLinesStartOnTheRight(string text, TextAlign align, float before)
    {
        var fonts = new WidthChangeEquivalenceTests.TwoFonts(negativeDescent: false);
        var pipeline = new TextPipeline(fonts, new EvenShaper());
        var style = new ResolvedInheritedStyle(FontFamily: "TestFont", FontSize: 16f, FontWeight: FontWeight.Regular,
            TextColor: new(0, 0, 0, 255), TextDirection: TextDirection.AnyRtl, Cursor: CursorType.Default)
        {
            TextAlign = align, LayoutDirection = LayoutDirection.Rtl,
        };
        var paragraph = pipeline.LayoutParagraph(text, style, 400f, null);
        Assert.Equal((400f - paragraph.Lines[0].Width) * before, paragraph.LineLeft(0), 0.01f);
    }

    /// <summary>Every glyph 7 wide.</summary>
    private sealed class EvenShaper : ITextShaper
    {
        public ShapedRun Shape(string text, IResolvedFont font, float fontSize, bool rtl = false) =>
            new(text, font, fontSize, text.Length * 7f, [.. Enumerable.Range(0, text.Length)
                .Select(i => new GlyphPosition(text[rtl ? text.Length - 1 - i : i], i * 7f, 0, 7f))]);
    }
}
