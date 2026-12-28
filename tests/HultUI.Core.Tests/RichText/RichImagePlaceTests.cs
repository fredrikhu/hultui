using HultUI.Core.RichText;
using Xunit;

namespace HultUI.Core.Tests.RichText;

/// <summary>
/// A picture put in where it was asked for rather than at the caret: the place followed through the edits made
/// meanwhile (<see cref="RichPositions"/>), and the insert that leaves the selection on its text.
/// </summary>
public class RichImagePlaceTests
{
    private static readonly RichImage Cat = new("cat.png", "A cat");

    private static RichEditState State(params string[] paragraphs) =>
        new(new RichDocument(paragraphs.Select(p => RichBlock.Paragraph(p))));

    private static string Show(RichDocument doc) =>
        string.Join("|", doc.Blocks.Select(b => b.Kind == BlockKind.Image ? $"<{b.Image!.Source}>" : b.Text));

    /// <summary>Where <paramref name="at"/> is after <paramref name="edit"/>.</summary>
    private static RichPosition Follow(RichEditState s, RichPosition at, Action edit)
    {
        var before = s.Document;
        edit();
        return RichPositions.Follow(at, before, s.Document, s.Selection.Focus);
    }

    private static RichPosition At(int block, int offset) => new(block, offset);

    // ── Following a place ──

    [Fact]
    public void AnEditBeforeAPlace_MovesIt_AndOneAfterItDoesNot()
    {
        var s = State("one", "two", "three");
        s.Select(RichSelection.Caret(0, 1));
        Assert.Equal(At(1, 2), Follow(s, At(1, 2), () => s.InsertText("x")));
        Assert.Equal(At(2, 2), Follow(s, At(1, 2), () => s.SplitBlock()));
        Assert.Equal(At(1, 2), Follow(s, At(2, 2), () => s.DeleteBackward()));
        s.Select(RichSelection.Caret(2, 5));
        Assert.Equal(At(1, 2), Follow(s, At(1, 2), () => s.SplitBlock()));

        // In its own block.
        s.Select(RichSelection.Caret(1, 1));
        Assert.Equal(At(1, 5), Follow(s, At(1, 2), () => s.InsertText("abc")));
        Assert.Equal(At(1, 1), Follow(s, At(1, 1), () => s.DeleteForward()));
    }

    [Fact]
    public void WhatIsPutInAtAPlace_GoesAfterIt()
    {
        var s = State("ab");
        s.Select(RichSelection.Caret(0, 2));
        Assert.Equal(At(0, 2), Follow(s, At(0, 2), () => s.InsertText("c")));
        Assert.Equal(At(0, 2), Follow(s, At(0, 2), () => s.InsertText("\n\nmore\ntext")));
        s = State("ab");
        s.Select(RichSelection.Caret(0, 2));
        Assert.Equal(At(0, 2), Follow(s, At(0, 2), () => s.SplitBlock()));
        s = State("");
        Assert.Equal(At(0, 0), Follow(s, At(0, 0), () => s.InsertText("typed")));
    }

    [Fact]
    public void AChangeOfFormat_AndAJoin_KeepTheTextAPlaceIsIn()
    {
        var s = State("one", "two");
        s.SelectAll();
        Assert.Equal(At(1, 1), Follow(s, At(1, 1), () => s.SetBlockKind(BlockKind.Quote)));
        s.Select(RichSelection.Caret(1, 0));
        Follow(s, At(0, 0), () => s.DeleteBackward());   // a quote is a paragraph again first
        Assert.Equal(At(0, 4), Follow(s, At(1, 1), () => s.DeleteBackward()));
        Assert.Equal("onetwo", Show(s.Document));
        Assert.Equal(At(1, 1), Follow(s, At(0, 4), () => s.Undo()));
    }

    [Fact]
    public void WhatAPlaceIsInTakenAway_LeavesItWhereThatWas()
    {
        var s = State("one", "two", "three");
        s.Select(At(0, 1), At(2, 2));
        Assert.Equal(At(0, 1), Follow(s, At(1, 2), () => s.DeleteSelection()));
        Assert.Equal("oree", Show(s.Document));

        // A picture it was on, alone and at the document's end.
        s = new RichEditState(new RichDocument([RichBlock.Paragraph("a"), RichBlock.Picture(Cat), RichBlock.Paragraph("b")]));
        s.Select(RichSelection.Caret(1, 0));
        Assert.Equal(At(1, 0), Follow(s, At(1, 0), () => s.DeleteForward()));
        s = new RichEditState(new RichDocument([RichBlock.Paragraph("a"), RichBlock.Picture(Cat)]));
        s.Select(RichSelection.Caret(1, 0));
        Assert.Equal(At(0, 1), Follow(s, At(1, 0), () => s.DeleteForward()));
    }

    /// <summary>In a text of one letter only the caret tells which was typed or taken: held to the arithmetic
    /// of each edit, with undo and redo among them.</summary>
    [Fact]
    public void AmongLetters_ThatAreAllAlike_ThePlaceIsRight()
    {
        var random = new Random(8);
        for (int round = 0; round < 200; round++)
        {
            var s = State(new string('a', random.Next(1, 8)));
            int length = s.Document[0].Text.Length, place = random.Next(length + 1);
            var at = At(0, place);
            for (int step = 0; step < 12; step++)
            {
                int caret = random.Next(length + 1), kind = random.Next(3);
                s.Select(RichSelection.Caret(0, caret));
                if (kind == 0)
                {
                    at = Follow(s, at, () => s.InsertText("a"));
                    if (caret < place) place++;
                    length++;
                }
                else if (kind == 1 && caret > 0)
                {
                    at = Follow(s, at, () => s.DeleteBackward());
                    if (caret <= place) place--;
                    length--;
                }
                else if (kind == 2 && caret < length)
                {
                    at = Follow(s, at, () => s.DeleteForward());
                    if (caret < place) place--;
                    length--;
                }
                Assert.Equal((round, step, At(0, place)), (round, step, at));
            }
        }
    }

    // ── The insert ──

    [Fact]
    public void InsertImageAt_SplitsTheBlock_AndLeavesTheCaretInItsText()
    {
        var s = State("one two", "three");
        s.Select(RichSelection.Caret(1, 3));
        Assert.True(s.InsertImage(Cat, At(0, 4), out var after));
        Assert.Equal("one |<cat.png>|two|three", Show(s.Document));
        Assert.Equal(At(2, 0), after);
        Assert.Equal(RichSelection.Caret(3, 3), s.Selection);

        // One step, on its own: what was typed before it is another.
        Assert.True(s.Undo());
        Assert.Equal("one two|three", Show(s.Document));
        Assert.Equal(RichSelection.Caret(1, 3), s.Selection);
    }

    [Theory]
    [InlineData(0, "<cat.png>|abcd", 1, 0)]
    [InlineData(2, "ab|<cat.png>|cd", 2, 0)]
    [InlineData(4, "abcd|<cat.png>|", 2, 0)]
    public void ACaretAtThePlace_GoesAfterThePicture(int offset, string expected, int block, int caret)
    {
        var s = State("abcd");
        s.Select(RichSelection.Caret(0, offset));
        Assert.True(s.InsertImage(Cat, At(0, offset), out var after));
        Assert.Equal(expected, Show(s.Document));
        Assert.Equal(RichSelection.Caret(block, caret), s.Selection);
        Assert.Equal(s.Selection.Focus, after);
    }

    [Fact]
    public void ASelection_KeepsWhatItHas_FromEitherEnd()
    {
        (RichPosition, RichPosition) After(RichPosition anchor, RichPosition focus)
        {
            var s = State("abcd", "ef");
            s.Select(anchor, focus);
            s.InsertImage(Cat, At(0, 2), out _);
            return (s.Selection.Anchor, s.Selection.Focus);
        }
        Assert.Equal((At(0, 1), At(2, 1)), After(At(0, 1), At(0, 3)));      // round the place: the picture too
        Assert.Equal((At(2, 1), At(0, 1)), After(At(0, 3), At(0, 1)));
        Assert.Equal((At(0, 0), At(0, 2)), After(At(0, 0), At(0, 2)));      // up to it: not the picture
        Assert.Equal((At(0, 2), At(0, 0)), After(At(0, 2), At(0, 0)));
        Assert.Equal((At(2, 0), At(3, 1)), After(At(0, 2), At(1, 1)));      // from it on: nor here
        Assert.Equal((At(3, 1), At(2, 0)), After(At(1, 1), At(0, 2)));
    }

    [Fact]
    public void MarksSetForTheNextLetter_AreKept()
    {
        var s = State("abcd");
        s.Select(RichSelection.Caret(0, 4));
        s.ToggleStyle(InlineStyle.Bold);
        Assert.True(s.InsertImage(Cat, At(0, 0), out _));
        s.InsertText("e");
        Assert.True(s.Document[1].MarksAt(4).Has(InlineStyle.Bold));
    }

    [Fact]
    public void AtAPicture_OrInATable_ItGoesAfterThem()
    {
        var s = new RichEditState(new RichDocument([RichBlock.Picture(new RichImage("a.png")), RichBlock.Paragraph("x")]));
        Assert.True(s.InsertImage(Cat, At(0, 0), out var after));
        Assert.Equal("<a.png>|<cat.png>||x", Show(s.Document));
        Assert.Equal((At(2, 0), RichSelection.Caret(2, 0)), (after, s.Selection));

        s = new RichEditState(new RichDocument(
            [RichBlock.Cell(0, 0, "h"), RichBlock.Cell(0, 1, "i"), RichBlock.Cell(1, 0, "j"), RichBlock.Cell(1, 1, "k"), RichBlock.Paragraph("x")]));
        s.Select(RichSelection.Caret(4, 1));
        Assert.True(s.InsertImage(Cat, At(0, 1), out after));
        Assert.Equal("h|i|j|k|<cat.png>||x", Show(s.Document));
        Assert.Equal((At(5, 0), RichSelection.Caret(6, 1)), (after, s.Selection));

        s.Features = RichTextFeatures.All & ~RichTextFeatures.Images;
        Assert.False(s.InsertImage(Cat, At(4, 0), out _));
    }

    [Fact]
    public void WhatGoesInAtAHeadingsEnd_LeavesBodyTextAfterIt_AsEnterDoes()
    {
        static RichEditState Title(int caret)
        {
            var s = new RichEditState(new RichDocument([RichBlock.Heading(1, "Title")]));
            s.Select(RichSelection.Caret(0, caret));
            return s;
        }

        Action<RichEditState>[] inserts =
            [s => s.InsertImage(Cat), s => s.InsertRule(), s => s.InsertTable(1, 1), s => s.InsertImage(Cat, s.Selection.Focus, out _)];
        foreach (var insert in inserts)
        {
            var s = Title(5);
            insert(s);
            Assert.Equal((BlockKind.Paragraph, 0), (s.Document[2].Kind, s.Document[2].HeadingLevel));

            // The heading's own words stay a heading, on both sides.
            s = Title(2);
            insert(s);
            Assert.Equal((BlockKind.Heading, 1), (s.Document[0].Kind, s.Document[0].HeadingLevel));
            Assert.Equal((BlockKind.Heading, 1), (s.Document[2].Kind, s.Document[2].HeadingLevel));
        }
    }
}
