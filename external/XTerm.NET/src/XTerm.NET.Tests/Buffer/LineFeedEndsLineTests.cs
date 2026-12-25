using System.Text;
using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// A program that writes over a wrapped line and goes on with a line feed has written lines of its own, and a
/// resize does not join them. A shell that only moves inside its wrapped input line with one has not.
/// </summary>
public class LineFeedEndsLineTests
{
    private const string Esc = "\u001b";
    private const string Wide = "\u6771";

    // Three rows of ten: abcdefghij klmnopqrst uvwxy.
    private const string Letters = "abcdefghijklmnopqrstuvwxy";

    private static Terminal Make(string output, int cols = 10, int rows = 8, bool conPty = false)
    {
        var terminal = new Terminal(new TerminalOptions
        {
            Cols = cols, Rows = rows, Scrollback = 50, ReflowCursorLine = true, ResizeAsConPty = conPty,
        });
        terminal.Write(output);
        return terminal;
    }

    private static string Text(Terminal t) => string.Join("\n",
        Enumerable.Range(0, t.Buffer.Lines.Length).Select(i => t.Buffer.Lines[i]!.TranslateToString(trimRight: true).TrimEnd())).TrimEnd('\n');

    private static string Widened(Terminal t, int cols = 60)
    {
        t.Resize(cols, t.Rows);
        return Text(t);
    }

    // ──── Text after a line feed ────

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r\v")]
    [InlineData("\r\f")]
    [InlineData("\r" + Esc + "D")] // IND
    [InlineData(Esc + "E")]        // NEL
    [InlineData("\n\r")]
    [InlineData("\r\n" + Esc + "[31m")]
    public void TextAfterALineFeed_IsALineOfItsOwn(string feed)
    {
        foreach (var conPty in new[] { false, true })
        {
            var t = Make(Letters + Esc + "[Hab" + feed + "cd", conPty: conPty);
            Assert.Equal((conPty, "abcdefghij\ncdmnopqrstuvwxy"), (conPty, Widened(t)));
        }
    }

    [Theory]
    [InlineData("cd", "cdmnopqrstuvwxy")]
    [InlineData(Wide, Wide + "mnopqrstuvwxy")]
    [InlineData("\tcd", "klmnopqrcduvwxy")]          // a line that begins with a tab
    [InlineData(Esc + "[4hcd", "cdklmnopqruvwxy")]   // insert mode: a character at a time
    public void WhateverWritesTheText(string text, string line)
    {
        Assert.Equal("abcdefghij\n" + line, Widened(Make(Letters + Esc + "[Hab\r\n" + text)));
    }

    [Fact]
    public void TextWrittenAsBytes()
    {
        var t = Make(Letters);
        t.Write(Encoding.UTF8.GetBytes(Esc + "[Hab\r\ncd"));
        Assert.Equal("abcdefghij\ncdmnopqrstuvwxy", Widened(t));
    }

    [Fact]
    public void ASizedBlock()
    {
        // OSC 66. A row with one is not reflowed, so the mark itself is read.
        var t = Make(Letters + Esc + "[Hab\r\n" + Esc + "]66;w=2;cd" + Esc + "\\");
        Assert.False(t.Buffer.Lines[1]!.IsWrapped);
        Assert.True(t.Buffer.Lines[2]!.IsWrapped);
    }

    [Fact]
    public void AnEmptyLineBefore()
    {
        // The second row was left as it was: it still continues the first.
        Assert.Equal("abcdefghijklmnopqrst\ncdwxy", Widened(Make(Letters + Esc + "[Hab\r\n\r\ncd")));
    }

    [Fact]
    public void FullRows()
    {
        // The wrap that is due after a full row is not taken: the line feed goes to the next row.
        Assert.Equal("0123456789\n0123456789\nxywxy",
            Widened(Make(Letters + Esc + "[H0123456789\r\n0123456789\r\nxy")));
    }

    [Fact]
    public void ANarrowerScreen_WrapsEachByItself()
    {
        var t = Make(Letters + Esc + "[Hab\r\ncd");
        t.Resize(6, 8);
        Assert.Equal("abcdef\nghij\ncdmnop\nqrstuv\nwxy", Text(t));
    }

    // ──── What still joins ────

    [Theory]
    [InlineData(Letters)]
    [InlineData(Letters + Esc + "[H" + Letters)]                 // written again, from its start
    [InlineData(Letters + Esc + "[2;1Hklmnopqrstuvwxy")]          // or from its second row
    [InlineData(Letters + Esc + "[2A\r\n" + Esc + "[A\r" + Letters)] // after a line feed that led to nothing
    public void TextThatWrapsByItself_Joins(string output)
    {
        foreach (var conPty in new[] { false, true })
        {
            if (conPty && output.Contains('\n')) continue;
            Assert.Equal((conPty, Letters), (conPty, Widened(Make(output, conPty: conPty))));
        }
    }

    // What bash 5.3 (readline 8.3) sent at 20 columns for the line below, three rows with its prompt. It
    // moves up with CUU and down with a line feed for each row.
    private const string Typed = "$ : abcdefghijklmnopqrstuvwxyz0123456789ABCDEFG";
    private const string Home = Esc + "[A" + Esc + "[A\r" + Esc + "[C" + Esc + "[C";
    private const string Down = "\r\n\r\n\r";

    [Theory]
    [InlineData("the End key", Home + Down + Esc + "[7C", Typed)]
    [InlineData("the End key, and more text", Home + Down + Esc + "[7CHIJ", Typed + "HIJ")]
    [InlineData("Enter on the first row", Home + Down + "\r\n" + Esc + "[?2004l\r", Typed)]
    [InlineData("a character put in, and Enter",
        Home + Esc + "[6CZefghijklmnopqrstuvwxyz0123456789" + Esc + "[1@A" + Esc + "[A" + Esc + "[A" + Esc + "[7C" + Down + "\r\n",
        "$ : abcdZefghijklmnopqrstuvwxyz0123456789ABCDEFG")]
    [InlineData("a character put in on the second row, after a word's move to it",
        Home + Esc + "[16C\r\n\r" + Esc + "[8CZyz0123456789" + Esc + "[1@A",
        "$ : abcdefghijklmnopqrstuvwxZyz0123456789ABCDEFG")]
    public void AShellThatMovesInItsInputLine_LeavesItOneLine(string what, string sent, string line)
    {
        Assert.Equal((what, line), (what, Widened(Make(Typed + sent, cols: 20))));
    }

    [Fact]
    public void TheFirstTextDecides()
    {
        // Text put in further on, and then at the row's start: an edit of the line, not a line of its own.
        Assert.Equal("abcdefghij" + "XlmnoYqrst" + "uvwxy",
            Widened(Make(Letters + Esc + "[H\r\n" + Esc + "[5CY\rX")));
        // Text elsewhere comes first: the cursor has not come to the row by the line feed any more.
        Assert.Equal("aYcdefghijXlmnopqrstuvwxy",
            Widened(Make(Letters + Esc + "[H\r\n" + Esc + "[1;2HY" + Esc + "[2;1HX")));
    }

    // ──── A line feed that scrolls ────

    [Theory]
    [InlineData("\n")]
    [InlineData(Esc + "D")]
    public void ARowBelowTheRegionThatScrolls_DoesNotContinueTheEmptyRow(string feed)
    {
        foreach (var conPty in new[] { false, true })
        {
            // The line is on the rows 1 to 3; the region ends at the second, whose text goes up.
            var t = Make(Letters + Esc + "[1;2r" + Esc + "[2;1H" + feed, conPty: conPty);
            Assert.Equal((conPty, "klmnopqrst\n\nuvwxy"), (conPty, Text(t)));
            Assert.Equal((conPty, "klmnopqrst\n\nuvwxy"), (conPty, Widened(t)));
        }
    }

    [Fact]
    public void ALineFeedInsideColumns_LeavesTheRowsAroundThemTogether()
    {
        // Margins in the columns 4 to 7: what is written there is a box's text, and the box's start is no
        // row's start.
        var t = Make(Letters + Esc + "[?69h" + Esc + "[4;7s" + Esc + "[1;4HAB\r\nCD" + Esc + "[?69l");
        Assert.Equal("abcABfghijklmCDpqrstuvwxy", Widened(t));
    }

    // ──── Behind ConPTY ────

    [Theory]
    [InlineData("\n")]
    [InlineData(Esc + "D")]
    [InlineData(Esc + "E")]
    public void BehindConPty_EveryLineFeedEndsTheLine(string feed)
    {
        // The console host ends the line with the line feed itself, whatever comes after it.
        var t = Make(Letters + Esc + "[2A\r" + feed, conPty: true);
        Assert.Equal("abcdefghij\nklmnopqrstuvwxy", Widened(t));
        Assert.Equal((0, 1), (t.Buffer.X, t.Buffer.Y));
    }
}
