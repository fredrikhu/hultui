using System.Text;
using XTerm.Options;

namespace XTerm.Tests.Buffer;

/// <summary>
/// <see cref="TerminalOptions.ResizeAsConPty"/>: after a resize the cursor is on the row Windows' console
/// host has it on. The rows here were read from the host itself.
/// </summary>
public class ConPtyResizeTests
{
    private const string Esc = "\u001b";

    private static Terminal Make(string output, int cols, int rows, bool conPty = true, int scrollback = 1000)
    {
        var terminal = new Terminal(new TerminalOptions
        {
            Cols = cols, Rows = rows, Scrollback = scrollback, ReflowCursorLine = true, ResizeAsConPty = conPty,
        });
        terminal.Write(output);
        return terminal;
    }

    /// <summary>Thirty lines and a prompt, which is more than any screen here has rows for.</summary>
    private static string Lines(int fill = 0) => string.Concat(Enumerable.Range(1, 30)
        .Select(i => $"line {i} " + (fill == 0 ? "of the output" : new string((char)('a' + i % 26), fill)) + "\r\n")) + "PS> ";

    /// <summary>The whole buffer, a wrapped line as one.</summary>
    private static string Text(Terminal t)
    {
        var text = new StringBuilder();
        for (var i = 0; i < t.Buffer.Lines.Length; i++)
        {
            var line = t.Buffer.Lines[i]!;
            if (i > 0 && !line.IsWrapped)
                text.Append('\n');
            text.Append(line.TranslateToString(trimRight: i + 1 == t.Buffer.Lines.Length || !t.Buffer.Lines[i + 1]!.IsWrapped));
        }
        return text.ToString().TrimEnd('\n', ' ');
    }

    private static string Row(Terminal t, int row) => t.Buffer.Lines[t.Buffer.YBase + row]!.TranslateToString(trimRight: true).TrimEnd();

    /// <summary>Resizes through "columns x rows" sizes and gives the cursor's row after each.</summary>
    private static int[] CursorRows(Terminal t, params (int Cols, int Rows)[] sizes) => [.. sizes.Select(size =>
    {
        t.Resize(size.Cols, size.Rows);
        return t.Buffer.Y;
    })];

    [Fact]
    public void Taller_PutsTheNewRowsBelow_AndBringsNoneBack()
    {
        var t = Make(Lines(), 40, 10);
        t.Resize(40, 15);
        Assert.Equal((4, 9), (t.Buffer.X, t.Buffer.Y));
        Assert.Equal("line 22 of the output", Row(t, 0));
        Assert.All(Enumerable.Range(10, 5), row => Assert.Equal("", Row(t, row)));

        t.Write("abc\r\nnext");
        Assert.Equal("PS> abc", Row(t, 9));
        Assert.Equal("next", Row(t, 10));
        Assert.StartsWith("line 1 of the output\nline 2 of", Text(t));
    }

    [Fact]
    public void Wider_MovesTheCursorUp_AsTheWrappedLinesOnTheScreenJoin()
    {
        var t = Make(Lines(), 16, 10);
        t.Resize(40, 10);
        Assert.Equal((4, 5), (t.Buffer.X, t.Buffer.Y));

        t = Make(Lines(fill: 50), 40, 12);
        t.Resize(60, 12);
        Assert.Equal((4, 6), (t.Buffer.X, t.Buffer.Y));
    }

    [Fact]
    public void ThereAndBack_LeavesTheCursorWhereTheHostHasIt()
    {
        Assert.Equal([4, 4], CursorRows(Make(Lines(), 40, 12), (40, 5), (40, 12)));
        Assert.Equal([11, 6], CursorRows(Make(Lines(), 40, 12), (16, 12), (40, 12)));
    }

    /// <summary>
    /// The host has lost the first rows of the line at the top of its screen, and wraps the rest of that line
    /// by itself. The number of rows it takes is not the whole line's, all the way through a drag.
    /// </summary>
    [Fact]
    public void ALineCutAtTheTopOfTheScreen_TakesTheRowsItTakesInTheHost()
    {
        var t = Make(Lines(fill: 50), 40, 12);
        Assert.Equal([10, 8, 6, 5, 5, 4, 3, 2],
            CursorRows(t, (38, 11), (33, 9), (27, 7), (22, 6), (27, 8), (35, 10), (44, 13), (60, 15)));
        Assert.Equal(Text(Make(Lines(fill: 50), 40, 12)), Text(t));
    }

    /// <summary>The host resizes its main screen once, as the program ends, and then restores the row that was saved.</summary>
    [Fact]
    public void AFullScreenProgram_LeavesTheMainScreenAlone_UntilItEnds()
    {
        var t = Make(Lines() + $"{Esc}[?1049h{Esc}[Hfull screen", 40, 12);
        t.Resize(40, 4);
        t.Resize(20, 6);
        t.Resize(40, 12);
        t.Write($"{Esc}[?1049l");
        Assert.Equal((4, 11), (t.Buffer.X, t.Buffer.Y));
        Assert.Equal("line 20 of the output", Row(t, 0));

        t.Write($"{Esc}[?1049h{Esc}[Hfull screen");
        t.Resize(50, 16);
        t.Write($"{Esc}[?1049lX");
        Assert.Equal((5, 11), (t.Buffer.X, t.Buffer.Y));
        Assert.Equal((50, 16), (t.Buffer.Cols, t.Buffer.Rows));
        Assert.Equal("PS> X", Row(t, 11));
    }

    [Fact]
    public void AFullScreenProgram_EndedByAReset_LeavesAMainScreenOfTheRightSize()
    {
        var t = Make(Lines() + $"{Esc}[?1049h", 40, 12);
        t.Resize(50, 16);
        t.Write($"{Esc}cX");
        Assert.Equal((50, 16), (t.Buffer.Cols, t.Buffer.Rows));
        Assert.Equal("X", Row(t, 0));
    }

    [Fact]
    public void AScrolledUpView_StaysThere_AndOneAtTheBottomFollows()
    {
        var t = Make(Lines(), 40, 10);
        t.Resize(40, 15);
        Assert.Equal(t.Buffer.YBase, t.Buffer.YDisp);

        t = Make(Lines(), 40, 10);
        t.ScrollLines(-5);
        var top = t.Buffer.YDisp;
        t.Resize(40, 15);
        Assert.Equal(top, t.Buffer.YDisp);
    }

    /// <summary>The blank rows of a taller screen take the place of the oldest text, not of rows on the screen.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(15)]
    public void AFullBuffer_DropsItsOldestRows_AndSaysHowMany(int scrollback)
    {
        foreach (var (cols, rows) in new[] { (40, 15), (16, 10), (12, 15), (40, 4), (60, 12) })
        {
            var t = Make(Lines(), 40, 10, scrollback: scrollback);
            var before = Text(t);
            var length = t.Buffer.Lines.Length;
            var trimmed = 0;
            t.Buffer.Trimmed += n => trimmed += n;
            t.Resize(cols, rows);
            Assert.Equal(t.Buffer.YBase + rows, t.Buffer.Lines.Length);
            Assert.True(t.Buffer.YBase <= scrollback);
            Assert.EndsWith(Text(t), before);
            Assert.EndsWith("line 30 of the output\nPS>", Text(t));
            var blank = rows - 1 - t.Buffer.Y;
            if (cols == 40)
                Assert.Equal(length, t.Buffer.Lines.Length - blank + trimmed);
        }
    }

    /// <summary>Any output through any sizes: every line is still there, with the cursor after the last.</summary>
    [Fact]
    public void ThroughAnySizes_NoTextIsLost_AndTheNextCharacterFollowsTheLast()
    {
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var output = new StringBuilder();
            for (var i = random.Next(30); i >= 0; i--)
            {
                for (var length = random.Next(3) == 0 ? random.Next(90) : random.Next(15); length > 0; length--)
                    output.Append(random.Next(8) == 0 ? '\u6771' : (char)('a' + random.Next(26)));
                if (i > 0)
                    output.Append("\r\n");
            }
            var t = Make(output.ToString(), random.Next(2, 40), random.Next(1, 14));
            for (var i = 0; i < 8; i++)
            {
                t.Resize(random.Next(2, 40), random.Next(1, 14));
                Assert.Equal(t.Buffer.YBase + t.Rows, t.Buffer.Lines.Length);
            }
            t.Write("X");
            t.Resize(200, 20);
            Assert.Equal((seed, output.Replace("\r", "").Append('X').ToString().TrimStart('\n')), (seed, Text(t).TrimStart('\n')));
        }
    }

    [Fact]
    public void Off_RowsComeBackFromTheScrollback()
    {
        Assert.False(new TerminalOptions().ResizeAsConPty);
        Assert.Equal([14], CursorRows(Make(Lines(), 40, 10, conPty: false), (40, 15)));
        Assert.Equal([9], CursorRows(Make(Lines(), 16, 10, conPty: false), (40, 10)));
        Assert.Equal([4, 11], CursorRows(Make(Lines(), 40, 12, conPty: false), (40, 5), (40, 12)));
    }
}
