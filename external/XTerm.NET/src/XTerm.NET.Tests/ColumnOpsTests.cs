using XTerm.Options;

namespace XTerm.Tests;

/// <summary>DECIC, DECDC, DECBI, DECFI -- columns sliding sideways within the scrolling region.</summary>
public class ColumnOpsTests
{
    private const string Esc = "\u001b";

    private static Terminal NewTerminal(int cols = 10, int rows = 5) =>
        new(new TerminalOptions { Cols = cols, Rows = rows });

    private static string Row(Terminal t, int row, int count)
    {
        var line = t.Buffer.Lines[row]!;
        return string.Concat(Enumerable.Range(0, count)
            .Select(i => string.IsNullOrEmpty(line[i].Content) ? " " : line[i].Content));
    }

    [Fact]
    public void Insert_opens_blanks_at_the_cursor_on_every_region_row()
    {
        var terminal = NewTerminal();
        terminal.Write($"abcdef\r\nABCDEF{Esc}[1;2H{Esc}[2'}}");

        Assert.Equal("a  bcde", Row(terminal, 0, 7));
        Assert.Equal("A  BCDE", Row(terminal, 1, 7));
    }

    [Fact]
    public void Delete_pulls_the_region_leftward_and_blanks_the_tail()
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"abcdef{Esc}[1;2H{Esc}[2'~");

        Assert.Equal("adef  ", Row(terminal, 0, 6));
    }

    [Fact]
    public void Column_ops_do_nothing_for_a_cursor_outside_the_region()
    {
        var terminal = NewTerminal();
        terminal.Write($"abcdef{Esc}[?69h{Esc}[3;5s{Esc}[1;1H{Esc}[1'}}");

        Assert.Equal("abcdef", Row(terminal, 0, 6));
    }

    [Fact]
    public void Back_index_at_the_left_margin_slides_the_region_right()
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"abcdef{Esc}[1;1H{Esc}6");

        Assert.Equal(" abcde", Row(terminal, 0, 6));
        Assert.Equal(0, terminal.Buffer.X);           // the cursor stays put
    }

    [Fact]
    public void Forward_index_at_the_right_margin_slides_the_region_left()
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"abcdef{Esc}[1;6H{Esc}9");

        Assert.Equal("bcdef ", Row(terminal, 0, 6));
    }

    [Fact]
    public void Forward_index_outside_the_margins_just_moves()
    {
        // DEC STD 070: outside the pane, DECFI is a motion, and may pass the pane it was never in.
        var terminal = NewTerminal();
        terminal.Write($"{Esc}[?69h{Esc}[3;5s{Esc}[1;6H{Esc}9");

        Assert.Equal(6, terminal.Buffer.X);
    }

    /// <summary>
    /// A full row leaves the cursor one past its last column. xterm, VTE and Windows' console act on the last
    /// column then, in every row of the region, and leave the wrap due.
    /// </summary>
    [Theory]
    [InlineData("'}")]
    [InlineData("'~")]
    [InlineData("2'}")]
    [InlineData("2'~")]
    public void Column_ops_right_after_a_full_row_act_on_its_last_column(string command)
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"abcdef\r\nABCDEF{Esc}[{command}");

        Assert.Equal("abcde ", Row(terminal, 0, 6));
        Assert.Equal("ABCDE ", Row(terminal, 1, 6));
        Assert.True(terminal.Buffer.PendingWrap);

        terminal.Write("xyz");
        Assert.Equal("ABCDE ", Row(terminal, 1, 6));
        Assert.Equal("xyz   ", Row(terminal, 2, 6));
    }

    [Theory]
    [InlineData("'}")]
    [InlineData("'~")]
    public void Column_ops_with_a_wrap_due_act_on_the_right_margin(string command)
    {
        var terminal = NewTerminal();
        terminal.Write($"0123456789{Esc}[?69h{Esc}[2;6s{Esc}[1;2Habcde{Esc}[{command}xyz");

        Assert.Equal("0abcd 6789", Row(terminal, 0, 10));
        Assert.Equal(" xyz  ", Row(terminal, 1, 6));
    }

    [Theory]
    [InlineData("'}")]
    [InlineData("'~")]
    public void Column_ops_with_a_wrap_due_leave_no_half_of_a_wide_character(string command)
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"abcd\u6771{Esc}[{command}");

        Assert.Equal("abcd  ", Row(terminal, 0, 6));
        Assert.Equal(1, terminal.Buffer.Lines[0]!.GetWidth(4));
        Assert.Equal(1, terminal.Buffer.Lines[0]!.GetWidth(5));
    }

    /// <summary>What the slide leaves of a wide character is all of it or none.</summary>
    [Theory]
    [InlineData("ab\u6771cd", "[1;4H", "['}", "ab   c")]    // the cursor on its second half
    [InlineData("ab\u6771cd", "[1;4H", "['~", "ab cd ")]
    [InlineData("abc\u6771d", "[1;1H", "[2'}", "  abc ")]   // pushed half over the right edge
    [InlineData("a\u6771bcd", "[1;1H", "[2'~", " bcd  ")]   // the first of its columns deleted
    [InlineData("a\u6771bcd", "[1;1H", "['}", " a\u6771 bc")]  // moved whole
    [InlineData("abcd\u6771", "[1;1H", "6", " abcd ")]       // DECBI
    [InlineData("\u6771abcd", "[1;6H", "9", " abcd ")]       // DECFI
    public void A_slide_leaves_no_half_of_a_wide_character(string text, string at, string command, string expected)
    {
        var terminal = NewTerminal(cols: 6);
        terminal.Write($"{text}{Esc}{at}{Esc}{command}");

        Assert.Equal(expected, Row(terminal, 0, 6));
        for (var col = 0; col < 6; col++)
            if (terminal.Buffer.Lines[0]!.GetWidth(col) == 2)
                Assert.Equal(0, terminal.Buffer.Lines[0]!.GetWidth(col + 1));
            else if (terminal.Buffer.Lines[0]!.GetWidth(col) == 0)
                Assert.Equal(2, terminal.Buffer.Lines[0]!.GetWidth(col - 1));
    }
}
