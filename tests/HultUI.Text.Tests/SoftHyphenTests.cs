using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Text.Tests;

/// <summary>
/// A line that breaks at a soft hyphen (U+00AD) is drawn with a hyphen there: text used to break at one
/// and draw nothing, so "auto|matic" read as two words. The hyphen stands in the soft hyphen's own
/// place, so the line's offsets are the text's, and it takes room: a line ends at a soft hyphen only
/// where the hyphen fits. A soft hyphen anywhere else shows nothing. The three break passes — plain,
/// styled and direction-aware — are held to the same.
/// </summary>
public class SoftHyphenTests
{
    public enum Pass { Plain, Styled, Bidi, StyledBidi }

    public static TheoryData<Pass> Passes => [.. Enum.GetValues<Pass>()];

    private const char Shy = '\u00AD';

    private static readonly ResolvedInheritedStyle Style = new(
        FontFamily: "TestFont", FontSize: 16f, FontWeight: FontWeight.Regular,
        TextColor: new(0, 0, 0, 255), TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    private static TextPipeline NewPipeline() => new(new StubFontCollection(), new ZeroWidthShy());

    // As HangingSpaceTests: every char is 10 wide in every pass, a soft hyphen nothing.
    private static TextLayout Lay(TextPipeline pipeline, Pass pass, string text, float width, int? maxLines = null,
        TextOverflow overflow = TextOverflow.Clip, float letterSpacing = 0f)
    {
        var style = Style with { LetterSpacing = letterSpacing };
        if (pass is Pass.Bidi or Pass.StyledBidi) style = style with { TextDirection = TextDirection.Rtl };
        TextSpan[]? spans = pass is Pass.Styled or Pass.StyledBidi
            ? [new TextSpan(0, Math.Max(1, text.Length / 2), Color.Black, Weight: FontWeight.Bold)]
            : null;
        return pipeline.Layout(text, style, width, maxLines, overflow, spans);
    }

    // What each line draws, a soft hyphen that shows nothing as "~".
    private static string[] Drawn(TextLayout layout) => layout.Lines
        .Select(l => string.Concat(l.Runs.Select(r => r.Text)).Replace(Shy, '~')).ToArray();

    [Theory]
    [MemberData(nameof(Passes))]
    public void ALineBrokenAtASoftHyphen_IsDrawnWithAHyphen_InItsPlace(Pass pass)
    {
        const string text = "auto\u00ADmatic car";
        var layout = Lay(NewPipeline(), pass, text, 55f);
        Assert.Equal(["auto\u2010", "matic", "car"], Drawn(layout));
        Assert.Equal([50f, 50f, 30f], layout.Lines.Select(l => l.Width));
        Assert.Equal(50f, layout.Size.Width);
        // Every offset is the text's: the hyphen is the soft hyphen's.
        Assert.Equal([(0, 5, 5), (5, 6, 5), (11, 3, 3)], layout.Lines.Select(l => (l.Start, l.Length, l.DrawnLength)));
        var line = layout.Lines[0];
        Assert.Equal((40f, 50f), (line.CaretXAt(4), line.CaretXAt(5)));
        Assert.Equal(new VisualRange(40f, 50f), Assert.Single(line.VisualRanges(4, 5)));
        Assert.Equal((4, 5), (line.OffsetAtX(41f), line.OffsetAtX(49f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void ASoftHyphenWhereNoLineBreaks_ShowsNothing(Pass pass)
    {
        // Inside a line, before a newline and at the text's end.
        const string text = "auto\u00ADmatic\u00AD\ncar\u00AD";
        var layout = Lay(NewPipeline(), pass, text, 200f);
        Assert.Equal(["auto~matic~", "car~"], Drawn(layout));
        Assert.Equal([90f, 30f], layout.Lines.Select(l => l.Width));
        // Before the space the line breaks at.
        const string spaced = "auto\u00AD matic";
        Assert.Equal(["auto~", "matic"], Drawn(Lay(NewPipeline(), pass, spaced, 55f)));
        // Where one line is cut off, which is no break.
        Assert.Equal(["auto~"], Drawn(Lay(NewPipeline(), Pass.Plain, "auto\u00ADmatic", 45f, maxLines: 1)));
        Assert.Equal(["auto~…"], Drawn(Lay(NewPipeline(), pass, "auto\u00ADmatic", 55f, 1, TextOverflow.Ellipsis)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void TheHyphenHasToFit_OrTheLineBreaksBeforeIt(Pass pass)
    {
        // "a auto" is 60 and with its hyphen 70: from there the line ends in it, below it after "a".
        const string text = "a auto\u00ADmatic";
        Assert.Equal(["a auto\u2010", "matic"], Drawn(Lay(NewPipeline(), pass, text, 70f)));
        Assert.Equal(["a", "auto\u2010", "matic"], Drawn(Lay(NewPipeline(), pass, text, 69f)));
        // At another soft hyphen before it: "coop" fits 45, "coop-" does not, "co-" does.
        const string twice = "co\u00ADop\u00ADera";
        Assert.Equal(["co\u2010", "op\u2010", "era"], Drawn(Lay(NewPipeline(), pass, twice, 45f)));
        Assert.Equal(["co~op\u2010", "era"], Drawn(Lay(NewPipeline(), pass, twice, 50f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void WithNoRoomForTheHyphen_AndNowhereElseToBreak_NoneIsDrawn(Pass pass)
    {
        // "auto" fits 45 and "auto-" does not: the letters stay whole and in the box.
        var layout = Lay(NewPipeline(), pass, "auto\u00ADmate", 45f);
        Assert.Equal(["auto~", "mate"], Drawn(layout));
        Assert.All(layout.Lines, l => Assert.Equal(40f, l.Width));
        // The same after a piece of a word cut between characters.
        Assert.Equal(["abcd", "efgh~", "ij"], Drawn(Lay(NewPipeline(), pass, "abcdefgh\u00ADij", 40f)));
        Assert.Equal(["abcd", "ef\u2010", "ghij"], Drawn(Lay(NewPipeline(), pass, "abcdef\u00ADghij", 40f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void TheLastLineOfSeveral_KeepsItsHyphen_WhereTheTextIsClipped(Pass pass)
    {
        const string text = "auto\u00ADmatic\u00ADally";
        Assert.Equal(["auto\u2010", "matic\u2010"], Drawn(Lay(NewPipeline(), pass, text, 60f, maxLines: 2)));
        // Truncated, the line ends in the ellipsis instead.
        Assert.Equal(["auto\u2010", "matic~…"], Drawn(Lay(NewPipeline(), pass, text, 60f, 2, TextOverflow.Ellipsis)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void LetterSpacing_IsTheHyphensToo(Pass pass)
    {
        var layout = Lay(NewPipeline(), pass, "auto\u00ADmatic", 61f, letterSpacing: 2f);
        Assert.Equal(["auto\u2010", "matic"], Drawn(layout));
        Assert.Equal([60f, 60f], layout.Lines.Select(l => l.Width));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AtEveryWidth_NoLineOverflows_NoTextIsLost_AndItsOwnWidthBreaksItTheSame(Pass pass)
    {
        const string text = "The inter\u00ADnation\u00ADal\u00ADiza\u00ADtion of soft\u00ADware, co\u00ADop\u00ADer\u00ADa\u00ADtive\u00AD.\nEnd\u00AD";
        var pipeline = NewPipeline();
        int hyphens = 0;
        for (float width = 10f; width < 460f; width += 3.7f)
        {
            var layout = Lay(pipeline, pass, text, width);
            int at = 0;
            foreach (var line in layout.Lines)
            {
                if (at < text.Length && text[at] == '\n') at++;
                Assert.Equal(at, line.Start);
                Assert.True(line.Length > 0 && line.Width <= width, $"width {width}: {line.Length} characters, {line.Width} wide");
                at = line.Start + line.Length;
                string drawn = string.Concat(line.Runs.Select(r => r.Text));
                bool hyphened = drawn.EndsWith('\u2010');
                if (hyphened) hyphens++;
                Assert.Equal(text.Substring(line.Start, line.DrawnLength), hyphened ? drawn[..^1] + Shy : drawn);
                // Its runs come to the width it was broken by.
                Assert.Equal(line.Width, line.Runs.Sum(r => r.Width));
            }
            Assert.Equal(text.Length, at);
            Assert.Equal(Drawn(layout), Drawn(Lay(pipeline, pass, text, layout.Size.Width)));
        }
        Assert.True(hyphens > 100, $"only {hyphens} hyphens");
    }

    [Theory]
    [InlineData(Pass.Plain)]
    [InlineData(Pass.Bidi)]
    public void AKeptWrap_HoldsWhereTheHyphenDoes(Pass pass)
    {
        const string text = "a auto\u00ADmatic";
        const float Tolerance = TextPipeline.OneLineFitTolerance;
        var style = pass == Pass.Bidi ? Style with { TextDirection = TextDirection.Rtl } : Style;
        var pipeline = NewPipeline();
        // "a auto-" is 70 and "a automatic" 110: from the one up to the other, these two lines.
        var kept = pipeline.Layout(text, style, 80f, null);
        Assert.Equal(["a auto\u2010", "matic"], Drawn(kept));
        Assert.True(pipeline.KeptWrapRange(text, style, null, out float from, out float below));
        Assert.Equal((70f - Tolerance, 110f - Tolerance), (from, below));
        // Below, where "a auto" still fits (60) and the hyphen does not: three.
        var three = pipeline.Layout(text, style, 65f, null);
        Assert.Equal(["a", "auto\u2010", "matic"], Drawn(three));
        Assert.True(pipeline.KeptWrapRange(text, style, null, out from, out below));
        Assert.Equal((60f - Tolerance, 70f - Tolerance), (from, below));
    }

    [Fact]
    public void MinContentWidth_HasRoomForTheHyphen()
    {
        TextSpan[] bold = [new TextSpan(0, 3, Color.Black, Weight: FontWeight.Bold)];
        foreach (var spans in new TextSpan[]?[] { null, bold })
        {
            var pipeline = NewPipeline();
            Assert.Equal(60f, pipeline.MinContentWidth("inter\u00ADnal", Style, spans));
            Assert.Equal(["inter\u2010", "nal"], Drawn(pipeline.Layout("inter\u00ADnal", Style, 60f, null, TextOverflow.Clip, spans)));
            // Where no line breaks at it, none.
            Assert.Equal(50f, pipeline.MinContentWidth("inter\u00AD", Style, spans));
            Assert.Equal(50f, pipeline.MinContentWidth("inter\u00AD\nnal", Style, spans));
        }
    }

    [Fact]
    public void InRightToLeftText_TheHyphenIsAtTheLeft()
    {
        // Arabic: after a Hebrew letter ICU may break no line at a soft hyphen (UAX #14, LB21a).
        const string text = "ابتث\u00ADجحخ";
        var layout = NewPipeline().Layout(text, Style with { TextDirection = TextDirection.Auto }, 55f, null);
        Assert.Equal(["ابتث\u2010", "جحخ"], Drawn(layout));
        var line = layout.Lines[0];
        Assert.Equal(50f, line.Width);
        Assert.All(line.Runs, r => Assert.True(r.IsRtl));
        Assert.Equal([10f, 0f], line.Runs.Select(r => r.OffsetX));
        Assert.Equal((50f, 10f, 0f), (line.CaretXAt(0), line.CaretXAt(4), line.CaretXAt(5)));
    }

    [Theory]
    [InlineData(TextDirection.Ltr)]
    [InlineData(TextDirection.Rtl)]
    public void TheHyphenHasTheStyleOfItsWord(TextDirection direction)
    {
        const string text = "auto\u00ADmatic";
        var style = Style with { TextDirection = direction };
        // A span through the soft hyphen, and one that ends before it.
        foreach (var (length, size) in new[] { (5, 24f), (4, 16f) })
        {
            var layout = NewPipeline().Layout(text, style, 55f, null, TextOverflow.Clip,
                [new TextSpan(0, length, Color.Black, FontSize: 24f)]);
            var hyphen = layout.Lines[0].Runs[^1];
            Assert.Equal(("\u2010", size), (hyphen.Text, hyphen.FontSize));
        }
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AFaceWithoutTheHyphen_DrawsTheHyphenMinus(Pass pass)
    {
        var pipeline = new TextPipeline(new NoHyphenFonts(), new ZeroWidthShy());
        Assert.Equal(["auto-", "matic"], Drawn(Lay(pipeline, pass, "auto\u00ADmatic", 55f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void LaidOutAgain_TheLineAndItsHyphenAreTheSame(Pass pass)
    {
        // From the second layout on, the styled and the BiDi path keep a string's lines by their range:
        // the same range with and without the hyphen are two lines.
        const string text = "auto\u00ADmatic car";
        var pipeline = NewPipeline();
        for (int round = 0; round < 3; round++)
        {
            Assert.Equal(["auto\u2010", "matic", "car"], Drawn(Lay(pipeline, pass, text, 55f + round)));
            Assert.Equal("auto~", Drawn(Lay(pipeline, pass, text, 45f + round))[0]);
        }
    }

    // 10 px a character; a soft hyphen has no width, as HarfBuzz shapes it.
    private sealed class ZeroWidthShy : ITextShaper
    {
        public ShapedRun Shape(string text, IResolvedFont font, float fontSize, bool rtl = false)
        {
            var glyphs = new GlyphPosition[text.Length];
            float x = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[rtl ? text.Length - 1 - i : i];   // visual order
                float advance = c == Shy ? 0f : 10f;
                glyphs[i] = new GlyphPosition(c, x, 0, advance);
                x += advance;
            }
            return new ShapedRun(text, font, fontSize, x, glyphs);
        }
    }

    private sealed class NoHyphenFonts : IFontCollection
    {
        private readonly Face _face = new();
        public IResolvedFont Resolve(string familyName, FontWeight weight, FontSlant slant) => _face;
        public IResolvedFont? MatchCharacter(int codepoint, FontWeight weight, FontSlant slant) => null;

        private sealed class Face : IResolvedFont
        {
            public string FamilyName => "NoHyphen";
            public float Ascent => -0.8f;
            public float Descent => 0.2f;
            public float Leading => 0f;
            public float LineHeight => 1f;
            public object NativeHandle => this;
            public bool HasGlyph(int codepoint) => codepoint != 0x2010;
            public void Dispose() { }
        }
    }
}
