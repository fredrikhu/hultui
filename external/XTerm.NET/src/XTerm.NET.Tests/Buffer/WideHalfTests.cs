using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// A wide character that is cut in two becomes blanks. Half of one left in a row broke the next resize:
/// the first half in the last column counts as two columns, which is one more than the row has.
/// </summary>
public class WideHalfTests
{
    private const string Esc = "\u001b";
    private const string Wide = "\u6771";

    private static Terminal Make(string output, int cols, int rows = 4, bool reflowCursorLine = true)
    {
        var terminal = new Terminal(new TerminalOptions { Cols = cols, Rows = rows, Scrollback = 50, ReflowCursorLine = reflowCursorLine });
        terminal.Write(output);
        return terminal;
    }

    private static string Row(Terminal t, int row) => t.Buffer.Lines[row]!.TranslateToString(trimRight: true);

    /// <summary>The columns of each row that hold half a wide character.</summary>
    private static string Halves(Terminal t)
    {
        var found = new List<string>();
        for (var y = 0; y < t.Buffer.Lines.Length; y++)
        {
            var line = t.Buffer.Lines[y]!;
            for (var x = 0; x < t.Cols; x++)
            {
                if (line[x].Width == 2 && (x + 1 >= t.Cols || line[x + 1].Width != 0)) found.Add($"first at {x},{y}");
                if (line[x].Width == 0 && (x == 0 || line[x - 1].Width != 2)) found.Add($"second at {x},{y}");
            }
        }
        return string.Join("; ", found);
    }

    [Theory]
    [InlineData("[1;1H", "[@", " " + Wide + Wide)]           // the last one is pushed over the edge
    [InlineData("[1;2H", "[@", "   " + Wide)]                // opened in the middle of the first
    [InlineData("[1;4H", "[2@", Wide)]
    [InlineData("[1;1H", "[P", " " + Wide + Wide)]           // the first half goes, the second is a blank
    [InlineData("[1;2H", "[P", " " + Wide + Wide)]
    [InlineData("[1;2H", "[2P", "  " + Wide)]                // two characters cut
    [InlineData("[1;1H", "[4hx", "x" + Wide + Wide)]         // insert mode
    [InlineData("[1;2H", "[4hx", " x " + Wide)]
    [InlineData("[1;2H", "[4h" + Wide, " " + Wide + " " + Wide)]
    [InlineData("[1;2H", "[4l" + Wide, " " + Wide + " " + Wide)]   // written over one and a half
    public void WhatCutsAWideCharacter_LeavesBlanks(string cursor, string change, string row)
    {
        var t = Make(Wide + Wide + Wide + Esc + cursor + Esc + change, cols: 6);
        Assert.Equal("", Halves(t));
        Assert.Equal(row, Row(t, 0).TrimEnd());

        foreach (var cols in new[] { 7, 20, 3, 2, 5, 6 })
        {
            t.Resize(cols, 4);
            Assert.Equal((cols, ""), (cols, Halves(t)));
        }
    }

    [Fact]
    public void InsideMargins_TheCharacterAtEachEdge_IsCut()
    {
        // Columns 2 to 5 of 8: the edges run through the first and the third wide character.
        var t = Make($"{Wide}{Wide}{Wide}{Wide}{Esc}[?69h{Esc}[2;5s{Esc}[1;2H{Esc}[@", cols: 8);
        Assert.Equal("", Halves(t));
        Assert.Equal($"   {Wide} {Wide}", Row(t, 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHalfThatIsThereAnyway_DoesNotStopAResize(bool reflowCursorLine)
    {
        // A scroll inside left and right margins copies cells and still leaves one.
        var t = Make($"\r\nabcd{Esc}[1;1H", cols: 6, reflowCursorLine: reflowCursorLine);
        t.Buffer.Lines[1]![5] = new XTerm.Buffer.BufferCell(Wide, 2, XTerm.Buffer.AttributeData.Default);
        t.Resize(12, 4);
        Assert.Equal("abcd", Row(t, 1).TrimEnd());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALineThatIsCutShort_LosesTheWholeCharacter(bool reflowCursorLine)
    {
        // Without its reflow the cursor's line is cut at the new width, here through the second character.
        var t = Make($"{Wide}{Wide}", cols: 6, reflowCursorLine: reflowCursorLine);
        t.Resize(3, 4);
        Assert.Equal("", Halves(t));
        t.Resize(8, 4);
        Assert.Equal(reflowCursorLine ? $"{Wide}{Wide}" : Wide, Row(t, 0));
    }

    [Theory]
    [InlineData("a" + Wide + "b")]
    [InlineData(Wide + Wide)]
    [InlineData(Wide)]
    public void OneColumn_AndBack_KeepsTheText(string output)
    {
        var t = Make(output, cols: 6);
        foreach (var cols in new[] { 1, 6, 1, 2, 1, 3, 6 })
            t.Resize(cols, 4);
        Assert.Equal(output, Row(t, 0));

        // Written at one column, where there is no room for the second half at all.
        t = Make("", cols: 6);
        t.Resize(1, 4);
        t.Write(output);
        t.Resize(2, 4);
        t.Resize(6, 4);
        Assert.Equal(output, string.Concat(Enumerable.Range(0, t.Buffer.Lines.Length).Select(i => Row(t, i).Trim())));
        Assert.Equal("", Halves(t));
    }

    [Theory]
    [InlineData(2, "ax b")]                // over the first half: the second is a blank
    [InlineData(3, "a" + Wide + "xb")]     // over the row of the second: the character has it still
    public void OneColumn_WithOneHalfOverwritten_Widens(int row, string text)
    {
        var t = Make($"a{Wide}b", cols: 6, rows: 8);
        t.Resize(1, 8);
        t.Write($"{Esc}[{row};1Hx");
        t.Resize(2, 8);
        t.Resize(6, 8);
        Assert.Equal("", Halves(t));
        Assert.Equal(text, Row(t, 0));
    }
}
