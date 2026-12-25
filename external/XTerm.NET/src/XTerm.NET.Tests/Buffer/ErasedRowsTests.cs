using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// An erase to the end of a wrapped row ends the line there. Behind ConPTY it does not, because Windows'
/// console host keeps the wrap, and which rows join decides the row it has its cursor on after a resize.
/// </summary>
public class ErasedRowsTests
{
    private const string Esc = "\u001b";

    // Seven rows of ten: abcdefghij klmnopqrst uvwxy ABCDEFGHIJ KLMNOPQRST UVWXY end.
    private const string Small = "abcdefghijklmnopqrstuvwxy", Large = "ABCDEFGHIJKLMNOPQRSTUVWXY";
    private const string Text = Small + "\r\n" + Large + "\r\nend";

    private const string Row2 = Esc + "[2;5H", Home = Esc + "[H";

    private static Terminal Make(string output, bool conPty, int rows = 14)
    {
        var terminal = new Terminal(new TerminalOptions
        {
            Cols = 10, Rows = rows, Scrollback = 50, ReflowCursorLine = true, ResizeAsConPty = conPty,
        });
        terminal.Write(output);
        return terminal;
    }

    private static string All(Terminal t) => string.Join("|",
        Enumerable.Range(0, t.Buffer.Lines.Length).Select(i => t.Buffer.Lines[i]!.TranslateToString(trimRight: true).TrimEnd())).TrimEnd('|');

    /// <summary>The text at 60 columns, with the cursor below it at 10, as in the runs against the console.</summary>
    private static (int CursorRow, string Text) Widened(string output, bool conPty)
    {
        var t = Make(Text + output + Esc + "[12;1H", conPty);
        t.Resize(60, t.Rows);
        return (t.Buffer.Y, All(t));
    }

    private static string Blanks(int count) => new(' ', count);

    // What Windows' console showed (11, build 26300), with the row its cursor was on: at 10 columns, then 60.
    public static TheoryData<string, int, string> InTheConsole => new()
    {
        { Row2 + Esc + "[K", 7, "abcdefghijklmn" + Blanks(6) + "uvwxy|" + Large + "|end" },
        { Row2 + Esc + "[?K", 7, "abcdefghijklmn" + Blanks(6) + "uvwxy|" + Large + "|end" },
        { Esc + "[1;5H" + Esc + "[K", 7, "abcd" + Blanks(6) + "klmnopqrstuvwxy|" + Large + "|end" },
        { Esc + "[2;1H" + Esc + "[Kxyz", 7, "abcdefghijxyz" + Blanks(7) + "uvwxy|" + Large + "|end" },
        { Row2 + Esc + "[J", 7, "abcdefghijklmn" },
        { Row2 + Esc + "[?J", 7, "abcdefghijklmn" },
        { Home + Esc + "[J", 7, "" },
        { Home + Esc + "[Jxyz\r\n123", 8, "xyz|123" },
        { Row2 + Esc + "[1J", 7, Blanks(15) + "pqrstuvwxy|" + Large + "|end" },
        { Row2 + Esc + "[?1J", 7, Blanks(15) + "pqrstuvwxy|" + Large + "|end" },
        { Esc + "[5;1H" + Esc + "[1J" + Home + "xyz" + Esc + "[2;1H123", 7, "xyz" + Blanks(7) + "123|" + Blanks(11) + "LMNOPQRSTUVWXY|end" },
        { Esc + "[?2J", 7, "" },
        { Row2 + Esc + "[1\"qPQR" + Esc + "[0\"q" + Esc + "[?2J", 7, Blanks(14) + "PQR" },
        // ED 2 is the one that ends the lines there: it scrolls their rows out of the console's screen.
        { Esc + "[2J" + Home + "xyz" + Esc + "[2;1H123", 11, "xyz|123" },
        { Home + Esc + "[J" + Esc + "[2J" + Home + "xyz" + Esc + "[2;1H123", 11, "xyz|123" },
    };

    [Theory]
    [MemberData(nameof(InTheConsole))]
    public void BehindConPty_TheRowsJoinAsInTheConsole(string output, int cursorRow, string text)
    {
        Assert.Equal((cursorRow, text), Widened(output, conPty: true));
    }

    [Theory]
    [InlineData(Row2 + Esc + "[K", "abcdefghijklmn|uvwxy|" + Large + "|end")]
    [InlineData(Row2 + Esc + "[?K", "abcdefghijklmn|uvwxy|" + Large + "|end")]
    [InlineData(Row2 + Esc + "[1J", "|     pqrstuvwxy|" + Large + "|end")]
    [InlineData(Home + Esc + "[J" + Esc + "[1;1Hxyz" + Esc + "[2;1H123", "xyz|123")]
    [InlineData(Esc + "[?2J" + Esc + "[1;1Hxyz" + Esc + "[2;1H123", "xyz|123")]
    public void Elsewhere_TheLineEnds(string output, string text)
    {
        Assert.Equal(text, Widened(output, conPty: false).Text);
    }

    [Fact]
    public void BehindConPty_AnErasedFirstRow_IsNoPartOfALineInTheScrollback()
    {
        // The console has nothing above its screen that the row could go on from.
        var t = Make(Small + Esc + "[4;1H\n" + Esc + "[2;1H" + Esc + "[1J" + Home + "xyz", conPty: true, rows: 4);
        Assert.Equal(1, t.Buffer.YBase);
        t.Resize(60, 4);
        Assert.StartsWith("abcdefghij|xyz", All(t));
    }

    [Fact]
    public void BehindConPty_TheAlternateScreen_KeepsNoWrapThatWasErased()
    {
        // No screen reflows it, so nothing has to agree, and a copy would only run rows together.
        var t = Make(Esc + "[?1049h" + Small + Esc + "[1;5H" + Esc + "[K", conPty: true);
        Assert.False(t.Buffer.Lines[1]!.IsWrapped);
        Assert.True(t.Buffer.Lines[2]!.IsWrapped);

        // Nor does the next program find the rows of the last one joined.
        t.Write(Esc + "[?1049l" + Esc + "[?1049h");
        Assert.All(Enumerable.Range(0, t.Rows), row => Assert.False(t.Buffer.Lines[row]!.IsWrapped));
    }

    // ──── Blank rows of a line below the cursor, in a smaller window ────

    // Four short lines and one of three rows, of which all is erased or all but its first row.
    private const string Below = "AB\r\nCD\r\nEF\r\nGH\r\n" + Small;
    private const string All3 = Esc + "[5;1H" + Esc + "[J" + Esc + "[4;1H", Last2 = Esc + "[6;1H" + Esc + "[J" + Esc + "[4;1H";

    // What the same console showed at the last size. It wraps the text at the new width first and takes the rows
    // off after that, and each of the two takes a blank row off the end of such a line. The rest go below the
    // cursor, so the text above goes up for them.
    [Theory]
    [InlineData(All3, "7x5", 2, "CD|EF|GH")]
    [InlineData(All3, "7x6", 3, "AB|CD|EF|GH")]
    [InlineData(All3, "6x5", 1, "EF|GH")]
    [InlineData(All3, "10x5", 2, "CD|EF|GH")]
    [InlineData(All3, "10x4", 1, "EF|GH")]
    [InlineData(All3, "20x5", 3, "AB|CD|EF|GH")]
    [InlineData(All3, "10x7 10x6 10x5 10x4", 3, "AB|CD|EF|GH")]
    [InlineData(All3, "7x8 7x5", 2, "CD|EF|GH")]
    [InlineData(Last2, "7x5", 2, "CD|EF|GH|abcdefg|hij")]
    [InlineData(Last2, "6x5", 1, "EF|GH|abcdef|ghij")]
    [InlineData(Last2, "10x5", 2, "CD|EF|GH|abcdefghij")]
    public void BehindConPty_ASmallerWindow_KeepsTheRowsTheConsoleKeeps(string erase, string sizes, int cursorRow, string screen)
    {
        var t = Make(Below + erase, conPty: true, rows: 8);
        foreach (var size in sizes.Split(' '))
            t.Resize(int.Parse(size.Split('x')[0]), int.Parse(size.Split('x')[1]));
        Assert.Equal((cursorRow, screen), (t.Buffer.Y, string.Join("|", Enumerable.Range(0, t.Rows)
            .Select(row => t.Buffer.Lines[t.Buffer.YBase + row]!.TranslateToString(trimRight: true).TrimEnd())).TrimEnd('|')));
    }

    [Fact]
    public void BehindConPty_AResize_LeavesNoCellThatOnlyItKnows()
    {
        // While the lines wrap again, cells that are no text stand for the blank rows and for the cursor. One that
        // stays throws when it is drawn.
        string[] erases = [All3, Last2, Home + Esc + "[J", Home + Esc + "[J" + Esc + "[6;3Hrsx" + Esc + "[8;1H", Esc + "[2;1H" + Esc + "[J" + Esc + "[7;5H"];
        foreach (var erase in erases)
        foreach (var text in new[] { Below, Text, Small + Small + "\r\n" + Large })
        for (var cols = 1; cols <= 25; cols++)
        for (var rows = 1; rows <= 10; rows++)
        {
            var t = Make(text + erase, conPty: true, rows: 8);
            t.Resize(cols, rows);
            for (var row = 0; row < t.Buffer.Lines.Length; row++)
            for (var column = 0; column < cols; column++)
                Assert.True(t.Buffer.Lines[row]![column].CodePoint >= 0, $"{text}{erase} at {cols}x{rows}: row {row}, column {column}");
        }
    }

    // ──── Reverse wraparound reads the same mark ────

    [Theory]
    [InlineData("45", "\b")]
    [InlineData("45", Esc + "[5D")]
    [InlineData("1045", "\b")]
    [InlineData("1045", Esc + "[5D")]
    public void BehindConPty_TheCursorNeverGoesBackToTheRowAbove(string mode, string back)
    {
        // The console has neither mode. Not over a wrap it keeps, and not over one that was erased.
        foreach (var erase in new[] { "", Esc + "[1;5H" + Esc + "[K" })
        {
            var t = Make(Text + Esc + $"[?{mode}h" + erase + Esc + "[2;1H" + back, conPty: true);
            Assert.Equal((erase, 0, 1), (erase, t.Buffer.X, t.Buffer.Y));
        }
    }

    [Fact]
    public void BehindConPty_ABackspaceInAFullRow_IsNotTakenBackByTheMode()
    {
        // With mode 45 the first one only takes back the wrap that is due. The console goes one column left.
        var t = Make(Esc + "[?45h0123456789\bX", conPty: true);
        Assert.Equal("01234567X9", All(t));
    }
}
