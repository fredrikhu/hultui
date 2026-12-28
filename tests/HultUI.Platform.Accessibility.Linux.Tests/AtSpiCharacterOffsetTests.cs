using System.Text;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Platform.Accessibility.Linux.Tests;

/// <summary>
/// AT-SPI counts characters (Unicode code points), where the text counts UTF-16 units: an emoji is one
/// character and two units. Each offset a client gave or got after an emoji was one too high, and Orca,
/// which adds the lengths of Python strings to them, had its braille caret beside the character.
/// </summary>
public class AtSpiCharacterOffsetTests
{
    /// <summary>One cell of 8 pixels for each UTF-16 unit, 16 for an emoji's two, on lines of 16.</summary>
    private sealed class Cells : AccessibleTextGeometry
    {
        public override Rect CharacterBounds(AccessibleText text, int offset)
        {
            int line = text.LineAt(offset);
            int next = offset >= text.LineEnd(line) ? offset : text.NextCharacter(offset);
            return new Rect((offset - text.LineStart(line)) * 8, line * 16, (next - offset) * 8, 16);
        }

        // Any boundary, also the one inside an emoji, as the fields' nearest boundary may be.
        public override int OffsetAt(AccessibleText text, Point point) =>
            point.Y < 0 ? -1 : text.LineStart((int)(point.Y / 16)) + (int)(point.X / 8);
    }

    //                                characters: a😀b=0..3, blank=3, 👍=4, 🏽=5, c=6, \n=7, d=8, 😀=9, end=10
    private const string Words = "a😀b 👍🏽c\nd😀";
    private static readonly Rune[] Characters = [.. Words.EnumerateRunes()];

    private static AccessibleText Text(int caret = -1, int start = -1, int end = -1) =>
        new(Words, caret, start, end, new Cells());

    private static int Units(int character) => Characters.Take(character).Sum(r => r.Utf16SequenceLength);

    private static string Slice(int start, int end) => string.Concat(Characters[start..end]);

    [Fact]
    public void TheCountAndTheCaret_AreInCharacters()
    {
        Assert.Equal(Characters.Length, AtSpiText.CharacterCount(Text()));
        Assert.Equal(-1, AtSpiText.CaretOffset(Text()));
        for (int at = 0; at <= Characters.Length; at++)
        {
            Assert.Equal(at, AtSpiText.CaretOffset(Text(caret: Units(at))));
            Assert.Equal((Units(at), Units(at)), AtSpiText.SetCaretOffset(Text(), at));
        }
        Assert.Equal(1, AtSpiText.CaretOffset(Text(caret: 2)));   // between an emoji's units: at the emoji
        // Past the end stays past it, for the element to clamp.
        for (int at = Characters.Length + 1; at < 2 * Words.Length; at++)
            Assert.True(AtSpiText.SetCaretOffset(Text(), at).Caret > Words.Length, $"{at}");
        Assert.Equal(int.MaxValue, AtSpiText.SetCaretOffset(Text(), int.MaxValue).Caret);
    }

    [Fact]
    public void TextOfOneUnitACharacter_HasTheSameOffsets()
    {
        var text = new AccessibleText("東京 abc", caret: 4, selectionStart: 1, selectionEnd: 4);
        Assert.Empty(text.SurrogatePairs);
        Assert.Equal((6, 4, (1, 4)), (AtSpiText.CharacterCount(text), AtSpiText.CaretOffset(text), AtSpiText.GetSelection(text, 0)));
        Assert.Equal((5, 5), AtSpiText.SetCaretOffset(text, 5));
    }

    [Fact]
    public void EveryRangeOfText_IsTheOneAClientCounts()
    {
        var text = Text();
        for (int start = 0; start <= Characters.Length; start++)
        {
            for (int end = start; end <= Characters.Length; end++)
                Assert.Equal(Slice(start, end), AtSpiText.GetText(text, start, end));
            Assert.Equal(Slice(start, Characters.Length), AtSpiText.GetText(text, start, -1));
            Assert.Equal(Slice(start, Characters.Length), AtSpiText.GetText(text, start, int.MaxValue));
        }
        Assert.Equal("", AtSpiText.GetText(text, int.MaxValue, int.MaxValue));
    }

    [Fact]
    public void EachCharacter_IsWhole_AndWhereAClientCountsIt()
    {
        var text = Text();
        for (int at = 0; at < Characters.Length; at++)
        {
            Assert.Equal(Characters[at].Value, AtSpiText.GetCharacterAtOffset(text, at));
            Assert.Equal((Slice(at, at + 1), at, at + 1), AtSpiText.GetStringAtOffset(text, at, AtSpiConstants.GranularityChar));
        }
        for (int past = Characters.Length; past < 2 * Words.Length; past++)
            Assert.Equal(0, AtSpiText.GetCharacterAtOffset(text, past));
        Assert.Equal(0, AtSpiText.GetCharacterAtOffset(text, -1));
    }

    [Fact]
    public void WordsLinesAndParagraphs_StartAndEndAtCharacters()
    {
        var text = Text();
        Assert.Equal(("a", 0, 1), AtSpiText.GetStringAtOffset(text, 0, AtSpiConstants.GranularityWord));
        Assert.Equal(("b ", 2, 4), AtSpiText.GetStringAtOffset(text, 2, AtSpiConstants.GranularityWord));
        Assert.Equal(("a😀b 👍🏽c\n", 0, 8), AtSpiText.GetStringAtOffset(text, 7, AtSpiConstants.GranularityLine));
        Assert.Equal(("d😀", 8, 10), AtSpiText.GetStringAtOffset(text, 8, AtSpiConstants.GranularityLine));
        Assert.Equal(("d😀", 8, 10), AtSpiText.GetStringAtOffset(text, 10, AtSpiConstants.GranularityParagraph));

        Assert.Equal(("d😀", 8, 10), AtSpiText.GetTextRelative(text, 7, AtSpiConstants.BoundaryLineStart, 1));
        Assert.Equal(("a😀b 👍🏽c\n", 0, 8), AtSpiText.GetTextRelative(text, 8, AtSpiConstants.BoundaryLineStart, -1));
        Assert.Equal(("👍", 4, 5), AtSpiText.GetTextRelative(text, 5, AtSpiConstants.BoundaryChar, -1));
        Assert.Equal(("c", 6, 7), AtSpiText.GetTextRelative(text, 5, AtSpiConstants.BoundaryChar, 1));
        Assert.Equal(("", 10, 10), AtSpiText.GetTextRelative(text, 9, AtSpiConstants.BoundaryLineStart, 1));
    }

    [Fact]
    public void Extents_AreTheCharactersAClientNames_AndAPointsCharacterIsTheOneItCounts()
    {
        var text = Text();
        // b, after an emoji: the fourth cell.
        Assert.Equal((24, 0, 8, 16), AtSpiText.GetCharacterExtents(text, 2, 1f));
        Assert.Equal((8, 16, 16, 16), AtSpiText.GetCharacterExtents(text, 9, 1f));
        Assert.Equal((24, 16, 0, 16), AtSpiText.GetCharacterExtents(text, 10, 1f));   // where a caret stands at the end
        for (int past = 11; past < 2 * Words.Length; past++)
            Assert.Equal(default, AtSpiText.GetCharacterExtents(text, past, 1f));
        // "b 👍🏽"
        Assert.Equal((24, 0, 48, 16), AtSpiText.GetRangeExtents(text, 2, 6, 1f));
        Assert.Equal((0, 16, 24, 16), AtSpiText.GetRangeExtents(text, 8, -1, 1f));

        Assert.Equal(2, AtSpiText.GetOffsetAtPoint(text, 25, 4, 1f));
        Assert.Equal(1, AtSpiText.GetOffsetAtPoint(text, 9, 4, 1f));
        Assert.Equal(1, AtSpiText.GetOffsetAtPoint(text, 17, 4, 1f));    // the emoji's second half is the emoji
        Assert.Equal(9, AtSpiText.GetOffsetAtPoint(text, 9, 20, 1f));
        Assert.Equal(-1, AtSpiText.GetOffsetAtPoint(text, 9, -1, 1f));
    }

    [Fact]
    public void ASelection_IsToldInCharacters_AndTakenInThem()
    {
        var selected = Text(caret: Units(6), start: Units(2), end: Units(6));
        Assert.Equal((2, 6), AtSpiText.GetSelection(selected, 0));
        Assert.Equal((0, 0), AtSpiText.GetSelection(selected, 1));

        // What the text's element is asked for is in its own units.
        Assert.Equal((Units(4), Units(7)), AtSpiText.SetSelection(selected, 0, 4, 7));
        Assert.Equal((Units(4), Words.Length), AtSpiText.SetSelection(selected, 0, 4, -1));
        Assert.Equal((Units(9), Units(2)), AtSpiText.AddSelection(Text(), 9, 2));
        Assert.Equal((Units(6), Units(6)), AtSpiText.RemoveSelection(selected, 0));
    }

    private static (string? Style, int Start, int End) StyleRun(AccessibleText text, int offset)
    {
        var (attributes, start, end) = AtSpiText.GetAttributeRun(text, offset, includeDefaults: true);
        return (attributes.FirstOrDefault(a => a.Name == "paragraph-style").Value, start, end);
    }

    /// <summary>A rich text's headings, after a picture whose words have an emoji.</summary>
    [Fact]
    public void AHeadingsRun_StartsAndEndsAtCharacters()
    {
        var doc = new RichDocument([RichBlock.Picture(new RichImage("a.png", "🐈 cat")), RichBlock.Heading(1, "😀 Hi"), RichBlock.Paragraph("Body")]);
        var text = AccessibilityTreeBuilder.Build(RichTextEditorElement.New(doc)).CurrentText!;
        Assert.Equal((null, 0, 6), StyleRun(text, 5));
        Assert.Equal(("Heading 1", 6, 11), StyleRun(text, 6));
        Assert.Equal(("Heading 1", 6, 11), StyleRun(text, 10));
        Assert.Equal((null, 11, 15), StyleRun(text, 11));
        Assert.Equal((null, 0, Characters.Length), StyleRun(Text(), 2));   // no formatting: one run
    }

    /// <summary>Two emoji can share their first unit (😀 and 😁) or their second (😀 and 🨀): a change of one to
    /// the other is told whole, never as half a character, which D-Bus cannot carry.</summary>
    [Fact]
    public void AChangeOfOneEmojiToAnother_IsWholeCharacters()
    {
        Assert.Equal(((1, "😀"), (1, "😁")), Difference("a😀b", "a😁b"));
        Assert.Equal(((1, "😀"), (1, "🨀")), Difference("a😀b", "a🨀b"));
        Assert.Equal((null, (1, "😁")), Difference("a😀b", "a😁😀b"));
        Assert.Equal(((3, "x"), (3, "yz")), Difference("😀b😀x", "😀b😀yz"));
        Assert.Equal((null, (2, "😀")), Difference("😀😀", "😀😀😀"));
        Assert.Equal(((1, "😀"), null), Difference("a😀", "a"));
        Assert.Equal(2, AtSpiText.CharacterCount("😀x"));   // the length a change is told with
    }

    private static ((int Offset, string Text)? Deleted, (int Offset, string Text)? Inserted) Difference(string before, string after) =>
        AtSpiText.Difference(before, after, AccessibleText.FindSurrogatePairs(after));

    /// <summary>Half a pair on its own is one character: D-Bus sends it as one, the replacement character.</summary>
    [Fact]
    public void HalfAPairOnItsOwn_IsOneCharacter()
    {
        var text = new AccessibleText("\ud83d-\ude00-😀x");
        Assert.Equal("x", AtSpiText.GetText(text, 5, 6));
        Assert.Equal("-😀", AtSpiText.GetText(text, 3, 5));
        Assert.Equal(6, AtSpiText.CharacterCount(text));
        Assert.Equal(1, AtSpiText.CharacterCount("\ud83d"));
    }
}
