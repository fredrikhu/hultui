using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// Rows that move in a part of the screen (a scroll in a region, IL, DL, RI) get other rows above them, and a
/// resize does not join them to those. IL and DL inside one line leave it one line. Behind ConPTY a resize joins
/// what the console host joins.
/// </summary>
public class MovedRowsTests
{
    private const string Esc = "\u001b";

    // Seven rows of ten: abcdefghij klmnopqrst uvwxy ABCDEFGHIJ KLMNOPQRST UVWXY end.
    private const string Small = "abcdefghijklmnopqrstuvwxy", Large = "ABCDEFGHIJKLMNOPQRSTUVWXY";
    private const string Text = Small + "\r\n" + Large + "\r\nend";

    private static Terminal Make(string output, int cols = 10, int rows = 14, bool conPty = false)
    {
        var terminal = new Terminal(new TerminalOptions
        {
            Cols = cols, Rows = rows, Scrollback = 50, ReflowCursorLine = true, ResizeAsConPty = conPty,
        });
        // The cursor ends below the text, as in the runs against the console.
        terminal.Write(output + Esc + "[r" + Esc + $"[{Math.Min(12, rows)};1H");
        return terminal;
    }

    private static string All(Terminal t) => string.Join("|",
        Enumerable.Range(0, t.Buffer.Lines.Length).Select(i => t.Buffer.Lines[i]!.TranslateToString(trimRight: true).TrimEnd())).TrimEnd('|');

    private static string Widened(Terminal t, int cols = 60)
    {
        t.Resize(cols, t.Rows);
        return All(t);
    }

    private const string Region = Esc + "[2;5r";

    // ──── The line ends at the edges of what moved ────

    [Theory]
    [InlineData(Region + Esc + "[5;1H\n")]
    [InlineData(Region + Esc + "[5;1H" + Esc + "D")]
    [InlineData(Region + Esc + "[S")]
    public void OneRowUp(string output)
    {
        // klmnopqrst is gone, and there is a blank row before UVWXY.
        Assert.Equal("abcdefghij|uvwxy|ABCDEFGHIJKLMNOPQRST||UVWXY|end", Widened(Make(Text + output)));
    }

    [Theory]
    [InlineData(Region + Esc + "[2;1H" + Esc + "M")]
    [InlineData(Region + Esc + "[T")]
    public void OneRowDown(string output)
    {
        // A blank row after abcdefghij, and KLMNOPQRST is gone.
        Assert.Equal("abcdefghij||klmnopqrstuvwxy|ABCDEFGHIJ|UVWXY|end", Widened(Make(Text + output)));
    }

    [Theory]
    [InlineData(Region + Esc + "[2S", "abcdefghij|ABCDEFGHIJKLMNOPQRST|||UVWXY|end")]
    [InlineData(Region + Esc + "[2T", "abcdefghij|||klmnopqrstuvwxy|UVWXY|end")]
    [InlineData(Region + Esc + "[9S", "abcdefghij|||||UVWXY|end")]
    [InlineData(Region + Esc + "[9T", "abcdefghij|||||UVWXY|end")]
    // From the middle of a line into the next one, its end, its start, and to the end of a region.
    [InlineData(Esc + "[2;1H" + Esc + "[2M", "abcdefghij|" + Large + "|end")]
    [InlineData(Esc + "[2;1H" + Esc + "[3M", "abcdefghij|KLMNOPQRSTUVWXY|end")]
    [InlineData(Esc + "[3;1H" + Esc + "[M", "abcdefghijklmnopqrst|" + Large + "|end")]
    [InlineData(Esc + "[4;1H" + Esc + "[M", Small + "|KLMNOPQRSTUVWXY|end")]
    [InlineData(Esc + "[1;3r" + Esc + "[2;1H" + Esc + "[2M", "abcdefghij|||" + Large + "|end")]
    // Between two lines.
    [InlineData(Esc + "[4;1H" + Esc + "[L", Small + "||" + Large + "|end")]
    public void MoreRows_AndTheRestOfTheScreen(string output, string text)
    {
        Assert.Equal(text, Widened(Make(Text + output)));
    }

    // ──── IL and DL inside one line ────

    [Theory]
    [InlineData(Esc + "[2;1H" + Esc + "[M", "abcdefghijuvwxy|" + Large + "|end")]
    [InlineData(Region + Esc + "[2;1H" + Esc + "[M", "abcdefghijuvwxy|ABCDEFGHIJKLMNOPQRST||UVWXY|end")]
    [InlineData(Esc + "[2;1H" + Esc + "[L0123456789", "abcdefghij0123456789klmnopqrstuvwxy|" + Large + "|end")]
    [InlineData(Esc + "[3;1H" + Esc + "[L", "abcdefghijklmnopqrst          uvwxy|" + Large + "|end")]
    [InlineData(Esc + "[2;1H" + Esc + "[2L", "abcdefghij                    klmnopqrstuvwxy|" + Large + "|end")]
    [InlineData(Region + Esc + "[2;1H" + Esc + "[L", "abcdefghij          klmnopqrstuvwxy|ABCDEFGHIJ|UVWXY|end")]
    // The row that the region's last one pushes out was the middle of the line, too.
    [InlineData(Region + Esc + "[5;1H" + Esc + "[L", Small + "|ABCDEFGHIJ|UVWXY|end")]
    public void RowsTakenOutOfALine_OrPutIntoIt_LeaveItOneLine(string output, string text)
    {
        Assert.Equal(text, Widened(Make(Text + output)));
    }

    [Fact]
    public void ZshEditsALongCommandByWholeRows_AndItStaysOneLine()
    {
        // What zsh 5.9 sends at ten columns, with a shorter way to the second row: ten characters deleted there, then
        // undone. The row it puts back ends with the next row's first character, so that it wraps.
        const string command = "$ echo aaa bbbbbb ccc ddddd eee fff";
        const string typed = "$ e\becho aaa \r" + Esc + "[K\r bbbbbb cc \r" + Esc + "[Kc\rc ddddd ee \r" + Esc + "[Ke\re fff";
        const string delete = Esc + "[2A\r" + Esc + "[M", undo = Esc + "[L bbbbbb ccc" + Esc + "[A\r";
        Assert.Equal(command, Widened(Make(typed)));
        Assert.Equal("$ echo aaac ddddd eee fff", Widened(Make(typed + delete)));
        Assert.Equal(command, Widened(Make(typed + delete + undo)));
    }

    [Fact]
    public void TextThatWrapsAtTheEndOfTheRegion_Joins()
    {
        // The wrap scrolls the region and goes on in its last row. UVWXY below it is another line's.
        Assert.Equal("abcdefghij|uvwxy|ABCDEFGHIJ0123456789xyz|UVWXY|end",
            Widened(Make(Text + Region + Esc + "[5;1H0123456789xyz")));
    }

    [Theory]
    [InlineData(Esc + "[1;5r" + Esc + "[5;1H\n")]
    [InlineData(Esc + "[1;5r" + Esc + "[S")]
    [InlineData(Esc + "[1;1H" + Esc + "[M")]
    public void ALineThatBeginsInTheScrollback(string output)
    {
        // As apt does with its progress bar: a region from the first row on. The rows that leave it are not kept.
        var t = Make("0123456789" + Text + output, rows: 7);
        Assert.Equal(1, t.Buffer.YBase);
        Assert.StartsWith("0123456789|klmnopqrstuvwxy|", Widened(t));
    }

    [Fact]
    public void ARowInsertedAboveTheScreensFirst_IsNotPartOfALineInTheScrollback()
    {
        var t = Make("0123456789" + Text + Esc + "[1;1H" + Esc + "[L", rows: 7);
        Assert.Equal(1, t.Buffer.YBase);
        Assert.StartsWith("0123456789||" + Small + "|", Widened(t));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData(Esc + "[S")]
    [InlineData(Esc + "[3S")]
    public void TheWholeScreen_GoesIntoTheScrollbackAsItIs(string output)
    {
        foreach (var conPty in new[] { false, true })
        {
            var t = Make(Text + output, rows: 7, conPty: conPty);
            Assert.True(t.Buffer.YBase > 0);
            Assert.Equal((conPty, Small + "|" + Large + "|end"), (conPty, Widened(t)));
        }
    }

    [Fact]
    public void ABoxBetweenColumns_LeavesTheRowsAroundItTogether()
    {
        // The columns 1 to 5 of the rows 2 to 5 move, and no row does.
        Assert.Equal("abcdefghijuvwxypqrstABCDE|KLMNOFGHIJ     PQRSTUVWXY|end",
            Widened(Make(Text + Esc + "[?69h" + Esc + "[1;5s" + Region + Esc + "[S" + Esc + "[?69l")));
    }

    // ──── Behind ConPTY ────

    // What Windows' console showed (11, build 26300), with the row its cursor was on: at 10 columns, then 60.
    [Theory]
    [InlineData(Region + Esc + "[5;1H\n", 9, "abcdefghijuvwxy|ABCDEFGHIJKLMNOPQRST||UVWXY|end")]
    [InlineData(Region + Esc + "[S", 7, "abcdefghijuvwxy|ABCDEFGHIJKLMNOPQRST          UVWXY|end")]
    [InlineData(Region + Esc + "[2S", 6, "abcdefghijABCDEFGHIJKLMNOPQRST                    UVWXY|end")]
    [InlineData(Region + Esc + "[9S", 7, "abcdefghij|                    UVWXY|end")]
    [InlineData(Region + Esc + "[2;1H" + Esc + "M", 7, "abcdefghij          klmnopqrstuvwxy|ABCDEFGHIJUVWXY|end")]
    [InlineData(Region + Esc + "[2T", 8, "abcdefghij|klmnopqrstuvwxy|UVWXY|end")]
    [InlineData(Esc + "[2;6r" + Esc + "[T", 6, "abcdefghij          klmnopqrstuvwxy|ABCDEFGHIJKLMNOPQRSTend")]
    [InlineData(Esc + "[1;4r" + Esc + "[4;1H\n", 8, "klmnopqrstuvwxy|ABCDEFGHIJ|          KLMNOPQRSTUVWXY|end")]
    [InlineData(Esc + "[1;5r" + Esc + "[5;1H0123456789xy", 8, "klmnopqrstuvwxy|ABCDEFGHIJ0123456789xy|UVWXY|end")]
    [InlineData(Region + Esc + "[5;1H0123456789xy", 7, "abcdefghijuvwxy|ABCDEFGHIJ0123456789xy        UVWXY|end")]
    [InlineData(Esc + "[2;1H" + Esc + "[2M", 8, "abcdefghij" + Large + "|end")]
    [InlineData(Esc + "[3;1H" + Esc + "[L", 7, "abcdefghijklmnopqrst|uvwxy|" + Large + "|end")]
    [InlineData(Esc + "[1;1H" + Esc + "[L", 6, "          " + Small + "|" + Large + "|end")]
    public void BehindConPty_TheRowsJoinAsInTheConsole(string output, int cursorRow, string text)
    {
        var t = Make(Text + output, conPty: true);
        Assert.Equal(text, Widened(t));
        Assert.Equal(cursorRow, t.Buffer.Y);
    }

    [Theory]
    // abcdefghij and two blank rows are one line: twenty cells, and a row that adds none.
    [InlineData(60, "abcdefghij|" + Large)]
    [InlineData(20, "abcdefghij||ABCDEFGHIJKLMNOPQRST|UVWXY")]
    [InlineData(15, "abcdefghij||ABCDEFGHIJKLMNO|PQRSTUVWXY")]
    [InlineData(5, "abcde|fghij||||ABCDE|FGHIJ|KLMNO|PQRST|UVWXY")]
    public void BehindConPty_ALineThatEndsInABlankRow_KeepsItsRows(int cols, string text)
    {
        var t = Make(Small + "\r\n" + Large + Esc + "[2;3r" + Esc + "[2S", rows: 20, conPty: true);
        Assert.Equal(text, Widened(t, cols));
        Assert.DoesNotContain(Enumerable.Range(0, t.Buffer.Lines.Length),
            row => Enumerable.Range(0, cols).Any(column => t.Buffer.Lines[row]![column].CodePoint < 0));
    }
}
