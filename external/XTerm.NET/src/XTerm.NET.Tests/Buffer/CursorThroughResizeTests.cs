using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// After a resize the next character goes where it would have gone without it, and every row of text is
/// still there.
/// </summary>
public class CursorThroughResizeTests
{
    private const string Esc = "\u001b";
    private const string Wide = "\u6771";

    private static Terminal Make(string output, int cols, int rows, bool reflowCursorLine = true)
    {
        var terminal = new Terminal(new TerminalOptions { Cols = cols, Rows = rows, Scrollback = 50, ReflowCursorLine = reflowCursorLine });
        terminal.Write(output);
        return terminal;
    }

    private static string Text(Terminal t) => string.Join("\n",
        Enumerable.Range(0, t.Buffer.Lines.Length).Select(i => t.Buffer.Lines[i]!.TranslateToString(trimRight: true).TrimEnd())).TrimEnd('\n');

    private static (int X, int Y) Cursor(Terminal t) => (t.Buffer.X, t.Buffer.Y);

    // ──── A wrap that is due ────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHeightChange_KeepsTheWrapThatIsDue(bool reflowCursorLine)
    {
        var t = Make("abcde", cols: 5, rows: 4, reflowCursorLine);
        t.Resize(5, 6);
        t.Resize(5, 3);
        t.Write("f");
        Assert.Equal("abcde\nf", Text(t));
        Assert.True(t.Buffer.Lines[1]!.IsWrapped);
    }

    [Theory]
    [InlineData("abcdef", 6, "abcdefX")]
    [InlineData(Wide + Wide + Wide, 6, Wide + Wide + Wide + "X")]
    [InlineData("ab" + Wide, 4, "ab" + Wide + "X")]
    public void AWidthChange_PutsTheNextCharacterAfterTheLast(string output, int cols, string whole)
    {
        foreach (var other in new[] { 2, 3, 4, 5, 7, 12 })
        {
            var t = Make(output, cols, rows: 6);
            t.Resize(other, 6);
            t.Write("X");
            t.Resize(20, 6);
            Assert.Equal((other, whole), (other, Text(t)));

            t = Make(output, cols, rows: 6);
            t.Resize(other, 6);
            t.Resize(cols, 6);
            t.Write("X");
            t.Resize(20, 6);
            Assert.Equal((other, whole), (other, Text(t)));
        }
    }

    [Fact]
    public void AWiderScreen_HasNoWrapDue()
    {
        var t = Make("abcde", cols: 5, rows: 4);
        t.Resize(8, 4);
        Assert.Equal((5, 0), Cursor(t));
        t.Write("fghi");
        Assert.Equal("abcdefgh\ni", Text(t));
    }

    // ──── Blanks before the cursor ────

    [Theory]
    [InlineData(8, 0, 1)]     // the space is the last column: the cursor's cell is on the next row
    [InlineData(7, 1, 1)]
    [InlineData(6, 2, 1)]
    [InlineData(4, 0, 2)]
    [InlineData(9, 8, 0)]
    public void TheCursorAfterAPromptsSpace_KeepsItsDistance(int cols, int x, int y)
    {
        // Where Windows' console host has it too, which ConPTY's programs are told.
        var t = Make("PS C:\\> ", cols: 20, rows: 6);
        t.Resize(cols, 6);
        Assert.Equal((x, y), Cursor(t));
        t.Write("dir");
        t.Resize(20, 6);
        Assert.Equal("PS C:\\> dir", Text(t));
    }

    [Fact]
    public void TheCursorOnTheCellAWideCharacterLeft_GoesWithTheCharacter()
    {
        var t = Make($"abcd{Wide}{Esc}[1;5H", cols: 5, rows: 4);
        t.Resize(10, 4);
        Assert.Equal((4, 0), Cursor(t));
    }

    // ──── Rows ────

    [Fact]
    public void ANarrowing_KeepsARowOfBlanksThatHasTextToCome()
    {
        // At three columns the wide character goes to the next row, and the one it was on has two spaces
        // left. That row was dropped as an empty one, and the character became a part of the line above.
        var t = Make($"a\r\nb\r\n  {Wide}{Esc}[1;1H", cols: 4, rows: 3);
        t.Resize(3, 3);
        Assert.Equal($"a\nb\n\n{Wide}", Text(t));
        t.Resize(4, 3);
        Assert.Equal($"a\nb\n  {Wide}", Text(t));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ANarrowing_KeepsTextBelowTheCursor(bool reflowCursorLine)
    {
        var t = Make($"one two\r\nthree four\r\nfive{Esc}[1;1H", cols: 10, rows: 3, reflowCursorLine);
        t.Resize(5, 3);
        t.Resize(10, 3);
        Assert.Equal("one twothree fourfive", Text(t).Replace("\n", ""));
    }

    [Fact]
    public void TextThatGrowsBelowTheCursor_DoesNotTakeItsLineOffTheScreen()
    {
        var t = Make($"abcdefgh\r\nijklmnop{Esc}[1;3H", cols: 5, rows: 3);
        t.Resize(3, 3);
        t.Write("X");
        t.Resize(10, 3);
        Assert.Equal("abcdefgX\nijklmnop", Text(t));
    }

    [Theory]
    [InlineData(5, 3)]   // shorter
    [InlineData(2, 6)]   // narrower
    public void RowsBelowTheScreen_AreGone_OnceItScrolls(int cols, int rows)
    {
        var t = Make($"aa\r\nbb\r\nccc\r\nddd\r\neee\r\nfff{Esc}[1;1H", cols: 5, rows: 6);
        t.Resize(cols, rows);
        Assert.Contains("f", Text(t));
        t.Write($"{Esc}[{rows};1H\r\nZ");
        Assert.Equal("Z", t.Buffer.Lines[t.Buffer.YBase + rows - 1]!.TranslateToString(trimRight: true));
        Assert.Equal(t.Buffer.YBase + rows, t.Buffer.Lines.Length);
    }

    [Theory]
    [InlineData("[J")]
    [InlineData("[2J")]
    public void RowsBelowTheScreen_AreGone_OnceItIsCleared(string clear)
    {
        var t = Make($"a\r\nb\r\nc\r\nd\r\ne\r\nf{Esc}[1;1H", cols: 5, rows: 6);
        t.Resize(5, 3);
        t.Write(Esc + clear);
        t.Resize(5, 6);
        Assert.Equal("", Text(t));
    }

    [Fact]
    public void RowsBelowTheScreen_ComeBack_WithTheirRoom()
    {
        var t = Make($"a\r\nb\r\nc\r\nd\r\ne\r\nf{Esc}[1;1H", cols: 5, rows: 6);
        t.Resize(5, 3);
        t.Resize(5, 6);
        Assert.Equal("a\nb\nc\nd\ne\nf", Text(t));
    }

    [Fact]
    public void NoColumns_IsNoEndlessReflow()
    {
        var t = Make("abc", cols: 5, rows: 3);
        t.Resize(0, 3);
        t.Resize(5, 3);
        Assert.Equal((0, 0), Cursor(t));
    }

    // ──── The saved cursor ────

    [Theory]
    [InlineData(4, 5)]
    [InlineData(3, 4)]
    [InlineData(20, 2)]
    [InlineData(2, 9)]
    public void AfterAFullScreenProgram_ThePromptGoesOn(int cols, int rows)
    {
        var t = Make($"one\r\n$ vim{Esc}[?1049h{Esc}[2;2Hthe file", cols: 8, rows: 5);
        t.Resize(cols, rows);
        t.Resize(8, 5);
        t.Write($"{Esc}[?1049lX");
        Assert.Equal("one\n$ vimX", Text(t));
    }

    [Fact]
    public void AfterAFullScreenProgram_OnAScreenTooShortForItsRow_ThePromptGoesOn()
    {
        // The saved row was past the last line of the buffer, and the next character threw.
        var t = Make($"$ view{Esc}[?1049h", cols: 2, rows: 8);
        t.Resize(2, 2);
        t.Write($"{Esc}[?1049lX");
        t.Resize(8, 2);
        Assert.Equal("$ viewX", Text(t));
    }

    [Fact]
    public void ASavedWrap_IsStillDue()
    {
        var t = Make($"abcde{Esc}7", cols: 5, rows: 4);
        t.Resize(5, 6);
        t.Write($"{Esc}8f");
        Assert.Equal("abcde\nf", Text(t));
    }

    [Fact]
    public void ASavedCursorBelowTheScreen_IsOnItsLastRow()
    {
        var t = Make($"{Esc}[6;3H{Esc}7{Esc}[1;1H", cols: 8, rows: 6);
        t.Resize(8, 3);
        t.Write($"{Esc}8X");
        Assert.Equal((3, 2), Cursor(t));
    }
}
