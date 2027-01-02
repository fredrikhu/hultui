using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Text.Tests;

/// <summary>
/// The white space a line ends in takes no room (it hangs, as in CSS): it does not decide whether the
/// word before it fits, never starts the next line, and belongs to the line it follows, so every
/// character is still on a line. Counted, a word that fitted went to the next line for its space, a
/// word alone was cut from its space ("Requestable" over " 3 (2013)"), and a paragraph laid out again
/// at the width it had measured broke once more than its box had room for. The three break passes —
/// plain, styled and direction-aware — are held to the same.
/// </summary>
public class HangingSpaceTests
{
    public enum Pass { Plain, Styled, Bidi, StyledBidi }

    public static TheoryData<Pass> Passes => [.. Enum.GetValues<Pass>()];

    private static readonly ResolvedInheritedStyle Style = new(
        FontFamily: "TestFont", FontSize: 16f, FontWeight: FontWeight.Regular,
        TextColor: new(0, 0, 0, 255), TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    private static TextPipeline NewPipeline(float charWidth = 10f) =>
        new(new StubFontCollection(charWidth), new StubTextShaper());

    // Every char is charWidth wide in every pass: the spans only change the weight, and a
    // right-to-left paragraph sends the same text down the direction-aware pass.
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

    private static string[] Rows(string text, TextLayout layout) =>
        layout.Lines.Select(l => text.Substring(l.Start, l.Length)).ToArray();

    [Theory]
    [MemberData(nameof(Passes))]
    public void AWordThatFitsWithoutItsSpace_StaysOnItsLine(Pass pass)
    {
        // "a bb" is 40, with its space 50.
        const string text = "a bb cc";
        var layout = Lay(NewPipeline(), pass, text, 45f);
        Assert.Equal(["a bb ", "cc"], Rows(text, layout));
        Assert.Equal([40f, 20f], layout.Lines.Select(l => l.Width));
        Assert.Equal([4, 2], layout.Lines.Select(l => l.DrawnLength));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AWordAloneOnItsLine_IsNotCutFromItsSpace(Pass pass)
    {
        // Each word fills the line, and its space does not fit: the space used to start the next line.
        const string text = "wide word fits";
        var layout = Lay(NewPipeline(), pass, text, 40f);
        Assert.Equal(["wide ", "word ", "fits"], Rows(text, layout));
        Assert.All(layout.Lines, l => Assert.Equal(40f, l.Width));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AWordTooLongForALine_IsCut_AndItsLastPieceKeepsItsSpace(Pass pass)
    {
        const string text = "abcdefgh ij";
        Assert.Equal(["abcd", "efgh ", "ij"], Rows(text, Lay(NewPipeline(), pass, text, 40f)));
        // The last piece has room for its space and what follows.
        const string more = "abcdef gh";
        Assert.Equal(["abcde", "f gh"], Rows(more, Lay(NewPipeline(), pass, more, 50f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AllTheWhiteSpaceAtTheBreakHangs(Pass pass)
    {
        // However much of it there is, and whatever it is: spaces, an ideographic space, a tab
        // after a space (a break opportunity between them).
        foreach (string space in new[] { "   ", "      ", "\u3000", " \t", " \t \t" })
        {
            string text = "wide" + space + "word" + space;
            var layout = Lay(NewPipeline(), pass, text, 42f);
            Assert.Equal(["wide" + space, "word" + space], Rows(text, layout));
            Assert.All(layout.Lines, l => Assert.Equal(40f, l.Width));
        }
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void WhiteSpaceAtTheStart_IsALineOfItsOwn_WhereItsWordDoesNotFitAfterIt(Pass pass)
    {
        const string text = "      word";
        var layout = Lay(NewPipeline(), pass, text, 40f);
        Assert.Equal(["      ", "word"], Rows(text, layout));
        Assert.Equal([0f, 40f], layout.Lines.Select(l => l.Width));
        // After a newline too; and a line of nothing else is one line, however narrow the box.
        const string lines = "ab\n    \ncd";
        Assert.Equal(["ab", "    ", "cd"], Rows(lines, Lay(NewPipeline(), pass, lines, 20f)));
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void AParagraph_LaidOutAtItsOwnWidth_BreaksWhereItDid(Pass pass)
    {
        // What a box that takes its text's width does: the text measured at the width offered, then
        // laid out in the width it measured. Widths that are not binary fractions too, whose sums
        // differ in the last bits with the order they are added in, and the same width back from a
        // box's padding added and taken off.
        string[] texts =
        [
            "Requestable 3 of them today",
            "Play trailer, then resume from where you stopped last time",
            "one  two   three    four",
            "a bb ccc dddd eeeee ffffff ggggggg hhhhhhhh",
            "supercalifragilistic and short",
            "ends in spaces   ",
            "first line\nsecond line that is longer\n\nlast",
        ];
        int wrapped = 0;
        foreach (var (charWidth, letterSpacing) in new[] { (10f, 0f), (7.3f, 0f), (6.7f, 0.4f), (13.333f, 0.1f) })
        {
            var pipeline = NewPipeline(charWidth);
            foreach (string text in texts)
            for (float offered = charWidth * 2; offered < charWidth * (text.Length + 2); offered += 3.1f)
            {
                var first = Lay(pipeline, pass, text, offered, letterSpacing: letterSpacing);
                if (first.Lines.Count > 1) wrapped++;
                foreach (float own in new[] { first.Size.Width, (first.Size.Width + 12f) - 12f, (first.Size.Width + 33.3f) - 33.3f })
                {
                    var again = Lay(pipeline, pass, text, own, letterSpacing: letterSpacing);
                    Assert.True(Rows(text, first).SequenceEqual(Rows(text, again)),
                        $"\"{text}\" at {offered} ({charWidth} + {letterSpacing} a char): [{string.Join('|', Rows(text, first))}] "
                        + $"is {first.Size.Width:R} wide; laid out at {own:R}: [{string.Join('|', Rows(text, again))}]");
                    Assert.Equal(first.Size.Height, again.Size.Height);
                }
            }
        }
        Assert.True(wrapped > 100, $"only {wrapped} layouts wrapped");
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void EveryCharacterIsOnALine_AndNoLineOverflowsOrStartsWithTheSpaceBeforeIt(Pass pass)
    {
        const string text = "  the quick  brown-fox jumps\u3000over \t the lazydogandruns   on ";
        var pipeline = NewPipeline();
        for (float width = 10f; width < 620f; width += 5f)
        {
            var layout = Lay(pipeline, pass, text, width);
            int at = 0;
            foreach (var line in layout.Lines)
            {
                Assert.Equal(at, line.Start);
                Assert.True(line.Length > 0);
                Assert.True(line.Start == 0 || !char.IsWhiteSpace(text[line.Start]),
                    $"width {width}: line \"{text.Substring(line.Start, line.Length)}\"");
                if (layout.Lines.Count > 1) Assert.True(line.Width <= width, $"width {width}: a line of {line.Width}");
                at = line.Start + line.Length;
            }
            Assert.Equal(text.Length, at);
        }
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void TextThatFitsButForTheSpaceItEndsIn_IsNotTruncated(Pass pass)
    {
        // One line: "ab cd" is 50, and the text with its spaces 70.
        const string text = "ab cd  ";
        foreach (int? maxLines in new int?[] { 1, 2 })
        {
            var layout = Lay(NewPipeline(), pass, text, 52f, maxLines, TextOverflow.Ellipsis);
            Assert.Equal("ab cd", string.Concat(Assert.Single(layout.Lines).Runs.Select(r => r.Text)));
        }
        // Text that does not fit is.
        var cut = Lay(NewPipeline(), pass, text, 42f, 1, TextOverflow.Ellipsis);
        Assert.EndsWith("…", string.Concat(Assert.Single(cut.Lines).Runs.Select(r => r.Text)));
    }

    [Theory]
    [InlineData(TextDirection.Ltr)]
    [InlineData(TextDirection.Rtl)]
    public void AStyleThatStartsAnywhere_InAWordOrInTheWhiteSpaceAfterIt_BreaksNoLineElsewhere(TextDirection direction)
    {
        const string text = "wide   word  fits";
        for (int start = 0; start < text.Length; start++)
        for (int length = 1; start + length <= text.Length; length++)
        {
            var layout = NewPipeline().Layout(text, Style with { TextDirection = direction }, 40f, null, TextOverflow.Clip,
                [new TextSpan(start, length, Color.Black, Weight: FontWeight.Bold)]);
            Assert.Equal(["wide   ", "word  ", "fits"], Rows(text, layout));
            Assert.All(layout.Lines, l => Assert.Equal(40f, l.Width));
        }
    }

    [Theory]
    [MemberData(nameof(Passes))]
    public void ALineNarrowerThanNothing_TakesTheNextWord_AndNoTextIsLost(Pass pass)
    {
        // Letter spacing of -12 makes "ab " -6 wide, a capital 28: a word too wide for the line comes after it on
        // its line, and is not cut as the first of a line is, from where it starts.
        const string text = "ab WWW ab WWW";
        var pipeline = new TextPipeline(new StubFontCollection(10f), new WideCapitals());
        var layout = Lay(pipeline, pass, text, 50f, letterSpacing: -12f);
        Assert.Equal("ab WWW ", Rows(text, layout)[0]);
        Assert.Equal(text, string.Concat(Rows(text, layout)));
    }

    // StubTextShaper, but a capital four characters wide.
    private sealed class WideCapitals : ITextShaper
    {
        public ShapedRun Shape(string text, IResolvedFont font, float fontSize, bool rtl = false)
        {
            var glyphs = new GlyphPosition[text.Length];
            float x = 0;
            for (int i = 0; i < text.Length; i++)
            {
                float advance = char.IsUpper(text[i]) ? 40f : 10f;
                glyphs[i] = new GlyphPosition(text[i], x, 0, advance);
                x += advance;
            }
            return new ShapedRun(text, font, fontSize, x, glyphs);
        }
    }

    [Theory]
    [InlineData(Pass.Plain)]
    [InlineData(Pass.Bidi)]
    public void AKeptWrap_HoldsFromItsWidestLine_ToTheNextWordWithoutItsSpace(Pass pass)
    {
        // "aa bb" is 50 and "ccc dd" 60, and "aa bb ccc" 90: from 60 up to 90, these two lines.
        const string text = "aa bb ccc dd";
        var pipeline = NewPipeline();
        var style = pass == Pass.Bidi ? Style with { TextDirection = TextDirection.Rtl } : Style;
        var kept = pipeline.Layout(text, style, 70f, null);
        Assert.Equal(["aa bb ", "ccc dd"], Rows(text, kept));
        Assert.True(pipeline.KeptWrapRange(text, style, null, out float from, out float below));
        const float Tolerance = TextPipeline.OneLineFitTolerance;
        Assert.Equal((60f - Tolerance, 90f - Tolerance), (from, below));
        Assert.Same(kept, pipeline.Layout(text, style, 60f, null));
        Assert.Same(kept, pipeline.Layout(text, style, 89.9f, null));
        Assert.Equal(["aa bb ccc ", "dd"], Rows(text, pipeline.Layout(text, style, 90f, null)));

        // Its last segment with its space after it is no part of what it needs.
        const string spaced = "aaaa bb ccccc";
        var narrow = pipeline.Layout(spaced, style, 85f, null);
        Assert.Equal(["aaaa bb ", "ccccc"], Rows(spaced, narrow));
        Assert.True(pipeline.KeptWrapRange(spaced, style, null, out from, out below));
        Assert.Equal((70f - Tolerance, 130f - Tolerance), (from, below));
        Assert.Same(narrow, pipeline.Layout(spaced, style, 70f, null));
    }

    [Theory]
    [InlineData("אב  ", TextDirection.Auto, -20f, 20f)]
    [InlineData("אב  ", TextDirection.Ltr, 40f, 20f)]
    [InlineData("ab  ", TextDirection.Rtl, -20f, 0f)]
    [InlineData("ab אב  ", TextDirection.Auto, 70f, 0f)]
    public void ALineLaidOutAtNoWidth_HasTheSpaceItEndsIn_PastItsEnd(string text, TextDirection direction, float end, float start)
    {
        // A text field's line: its caret stands after a space typed at the end, and no word has moved.
        var pipeline = NewPipeline();
        var style = Style with { TextDirection = direction };
        float words = 10f * text.TrimEnd().Length;
        for (int again = 0; again < 2; again++)
        {
            var layout = pipeline.Layout(text, style, float.PositiveInfinity, 1);
            var line = Assert.Single(layout.Lines);
            Assert.Equal((words, words), (layout.Size.Width, line.Width));
            Assert.Equal((start, end), (line.CaretXAt(0), line.CaretXAt(text.Length)));
            Assert.Equal(text.Length, line.OffsetAtX(end));
            // Off the ends of the line: the boundary there.
            Assert.Equal(text.Length, line.OffsetAtX(end < 0 ? -100f : 200f));
            // With a width it is another line, its space hanging: neither is taken for the other.
            var wrapped = Assert.Single(pipeline.Layout(text, style, 1_000f, null).Lines);
            Assert.Equal((words, text.TrimEnd().Length), (wrapped.Width, wrapped.DrawnLength));
        }
    }

    [Theory]
    [InlineData("אב cd", 200f, 0)]
    [InlineData("אב cd", -100f, 3)]
    [InlineData("ab גד", 200f, 3)]
    [InlineData("ab גד", -100f, 0)]
    public void OffTheEndsOfALine_IsTheBoundaryThere(string text, float x, int offset)
    {
        var line = Assert.Single(NewPipeline().Layout(text, Style with { TextDirection = TextDirection.Auto }, float.PositiveInfinity, 1).Lines);
        Assert.Equal(offset, line.OffsetAtX(x));
    }

    [Fact]
    public void ARightToLeftLine_HasNoGapAtItsLeft_ForTheSpaceItEndsIn()
    {
        // The space a right-to-left line ends in is at its left: the line is its word's width, and
        // the word starts at 0.
        const string text = "אב גד";
        var layout = NewPipeline().Layout(text, Style with { TextDirection = TextDirection.Auto }, 25f, null);
        Assert.Equal(["אב ", "גד"], Rows(text, layout));
        Assert.All(layout.Lines, l => Assert.Equal((20f, 0f), (l.Width, Assert.Single(l.Runs).OffsetX)));
    }
}
