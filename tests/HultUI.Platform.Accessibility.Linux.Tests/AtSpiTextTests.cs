using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using HultUI.Platform.Accessibility.Linux;
using Xunit;

namespace HultUI.Platform.Accessibility.Linux.Tests;

/// <summary>Seam A1 on Linux: AT-SPI's Text answers over an element's text, and the
/// insert/delete a change is told as. No bus: the answers are plain functions.</summary>
public class AtSpiTextTests
{
    private sealed class Grid : AccessibleTextGeometry
    {
        public override Rect CharacterBounds(AccessibleText text, int offset)
        {
            int line = text.LineAt(offset);
            int column = offset - text.LineStart(line);
            return new Rect(10 + column * 8, 20 + line * 16, offset >= text.LineEnd(line) ? 0 : 8, 16);
        }

        public override int OffsetAt(AccessibleText text, Point point)
        {
            int line = (int)((point.Y - 20) / 16);
            if (point.Y < 20 || line >= text.LineCount) return -1;
            return Math.Clamp(text.LineStart(line) + (int)((point.X - 10) / 8), text.LineStart(line), text.LineEnd(line));
        }
    }

    private static readonly AccessibleText Screen = new("$ ls -la\nfile.txt\n$ ", caret: 20, geometry: new Grid());

    [Fact]
    public void Units_AreCharactersWordsAndLines()
    {
        Assert.Equal(("l", 2, 3), AtSpiText.GetStringAtOffset(Screen, 2, AtSpiConstants.GranularityChar));
        Assert.Equal(("ls ", 2, 5), AtSpiText.GetStringAtOffset(Screen, 3, AtSpiConstants.GranularityWord));
        Assert.Equal(("file.txt\n", 9, 18), AtSpiText.GetStringAtOffset(Screen, 12, AtSpiConstants.GranularityLine));
        // A paragraph is a line in text that does not wrap.
        Assert.Equal(("file.txt\n", 9, 18), AtSpiText.GetStringAtOffset(Screen, 12, AtSpiConstants.GranularityParagraph));
        // In text that does, a line is what is drawn and a paragraph what a newline ends.
        var wrapped = new AccessibleText("one two\nthree", lineStarts: [0, 4]);
        Assert.Equal(("one ", 0, 4), AtSpiText.GetStringAtOffset(wrapped, 1, AtSpiConstants.GranularityLine));
        Assert.Equal(("one two\n", 0, 8), AtSpiText.GetStringAtOffset(wrapped, 1, AtSpiConstants.GranularityParagraph));
        Assert.Equal("ls -la", AtSpiText.GetText(Screen, 2, 8));
        Assert.Equal("$ ", AtSpiText.GetText(Screen, 18, -1));
    }

    private static (string? Style, int Start, int End) StyleRun(AccessibleText text, int offset)
    {
        var (attributes, start, end) = AtSpiText.GetAttributeRun(text, offset, includeDefaults: true);
        return (attributes.FirstOrDefault(a => a.Name == "paragraph-style").Value, start, end);
    }

    /// <summary>A heading's paragraph has the name of its style, in the app's language, as LibreOffice's
    /// has; the text up to the next heading has none, and text with no formatting is one run.</summary>
    [Fact]
    public void AHeading_IsARunWithAParagraphStyle()
    {
        var doc = new RichDocument([RichBlock.Heading(1, "Meeting"), RichBlock.Paragraph("Body"), RichBlock.Heading(2, "Next")]);
        var text = AccessibilityTreeBuilder.Build(RichTextEditorElement.New(doc)).CurrentText!;
        Assert.Equal(("Heading 1", 0, 8), StyleRun(text, 0));
        Assert.Equal((null, 8, 13), StyleRun(text, 9));
        Assert.Equal(("Heading 2", 13, 17), StyleRun(text, 17));
        Assert.Equal(("Heading 1", 0, 8), StyleRun(text, -1));   // -1 is the start, as elsewhere here
        Assert.Equal((null, 0, Screen.Length), StyleRun(Screen, 12));
        Assert.Empty(AtSpiText.GetAttributeRun(Screen, 12, includeDefaults: true).Attributes);
        Assert.Empty(AtSpiText.GetDefaultAttributes(Screen));
        Assert.Null(AtSpiText.GetAttributeValue(Screen, 12, "weight"));
    }

    /// <summary>The names and values are GTK's, which are what Orca knows: a size in points, a colour as three
    /// numbers. Without the defaults, a run has only what sets it apart from a plain paragraph.</summary>
    [Fact]
    public void AMarkedRun_HasItsFontAndColours_AsGtkNamesThem()
    {
        var doc = new RichDocument(
        [
            RichBlock.Paragraph("a bold word", new RichSpan(2, 4, new RichMarks(InlineStyle.Bold | InlineStyle.Italic))),
            RichBlock.Paragraph("red", new RichSpan(0, 3, new RichMarks(InlineStyle.Strike, Color: new Color(200, 16, 32), Highlight: new Color(255, 240, 0)))),
            RichBlock.Of(BlockKind.BulletItem, "item"),
        ]);
        var editor = RichTextEditorElement.New(doc).Style(new TextInputStyle { Background = Color.White })
            .FontFamily("Inter, sans-serif").FontSize(16).TextColor(new Color(17, 34, 51));
        StyleResolver.Resolve(editor, Theme.Light);
        var text = AccessibilityTreeBuilder.Build(editor).CurrentText!;

        (string, string)[] plain =
        [
            ("family-name", "Inter"), ("size", "12"), ("weight", "400"), ("style", "normal"), ("underline", "none"),
            ("strikethrough", "false"), ("fg-color", "17,34,51"), ("bg-color", "255,255,255"),
            ("justification", "left"),
        ];
        Assert.Equal(plain, AtSpiText.GetDefaultAttributes(text));
        Assert.Equal((0, 2), RunOf(text, 0, defaults: true, plain));
        Assert.Equal((0, 2), RunOf(text, 0, defaults: false));
        Assert.Equal((2, 6), RunOf(text, 3, defaults: false, ("weight", "700"), ("style", "italic")));
        Assert.Equal((6, 12), RunOf(text, 11, defaults: false));   // with the line break after it
        Assert.Equal((12, 16), RunOf(text, 12, defaults: false,
            ("strikethrough", "true"), ("fg-color", "200,16,32"), ("bg-color", "255,240,0")));
        Assert.Equal((16, 20), RunOf(text, 16, defaults: false, ("paragraph-style", "Bulleted list")));

        Assert.Equal("700", AtSpiText.GetAttributeValue(text, 3, "weight"));
        Assert.Equal("400", AtSpiText.GetAttributeValue(text, 8, "weight"));   // a default asked for by name is told
        Assert.Null(AtSpiText.GetAttributeValue(text, 3, "paragraph-style"));
    }

    private static (int Start, int End) RunOf(AccessibleText text, int offset, bool defaults, params (string, string)[] expected)
    {
        var (attributes, start, end) = AtSpiText.GetAttributeRun(text, offset, defaults);
        Assert.Equal(expected, attributes);
        return (start, end);
    }

    [Fact]
    public void BeforeAndAfter_AreTheNeighbouringUnits()
    {
        Assert.Equal(("$ ls -la\n", 0, 9), AtSpiText.GetTextRelative(Screen, 12, AtSpiConstants.BoundaryLineStart, -1));
        Assert.Equal(("$ ", 18, 20), AtSpiText.GetTextRelative(Screen, 12, AtSpiConstants.BoundaryLineStart, 1));
        Assert.Equal(("", 0, 0), AtSpiText.GetTextRelative(Screen, 3, AtSpiConstants.BoundaryLineStart, -1));
    }

    [Fact]
    public void Extents_AreDevicePixels_AndAPointFindsItsCharacter()
    {
        Assert.Equal((15, 30, 12, 24), AtSpiText.GetCharacterExtents(Screen, 0, 1.5f));
        // file.txt on line 1: x 10..74, y 36..52.
        Assert.Equal((10, 36, 64, 16), AtSpiText.GetRangeExtents(Screen, 9, 17, 1f));
        Assert.Equal(11, AtSpiText.GetOffsetAtPoint(Screen, 27 * 3 / 2, 40 * 3 / 2, 1.5f));
        Assert.Equal('$', AtSpiText.GetCharacterAtOffset(Screen, 0));
        Assert.Equal(0x1D400, AtSpiText.GetCharacterAtOffset(new AccessibleText("𝐀"), 0));
    }

    [Fact]
    public void AChange_IsOneDeletionAndOneInsertion_WhereTheTextsDiffer()
    {
        Assert.Equal((null, (4, "X")), AtSpiText.Difference("$ ls", "$ lsX", []));
        Assert.Equal(((2, "ls"), null), AtSpiText.Difference("$ ls", "$ ", []));
        Assert.Equal(((2, "a"), (2, "bc")), AtSpiText.Difference("$ a!", "$ bc!", []));
        Assert.Equal((null, null), AtSpiText.Difference("same", "same", []));
    }

    [Fact]
    public void AnObjectWithText_OffersTheTextInterface_AndAStringValueIsNotAValueInterface()
    {
        var root = BoxElement.New();
        var input = TextInputElement.New();
        input.Text = "hello";
        root.AddChild(input);
        var tree = AccessibilityTreeBuilder.Build(root);
        var acc = AtSpiAccessible.From(tree.Children[0], isWindow: false, AtSpiConstants.WindowPath, 0, 1f);
        Assert.DoesNotContain(AtSpiConstants.ValueInterface, acc.Interfaces);
    }
}
