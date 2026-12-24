using XTerm.Buffer;
using XTerm.Options;
using XTerm.Search;

namespace XTerm.Tests.Buffer;

/// <summary>
/// The cell a wide character leaves at the end of a row when it has no room there: empty, so that it
/// can be told from a space the program wrote, and no part of the line's text.
/// </summary>
public class WrapGapTests
{
    private const string Esc = "\u001b";
    private const string Wide = "\u6771";

    private static Terminal Make(string output, int cols = 5)
    {
        var terminal = new Terminal(new TerminalOptions { Cols = cols, Rows = 10, Scrollback = 50, ReflowCursorLine = true });
        terminal.Write(output);
        return terminal;
    }

    private static string Row(Terminal t, int row) => t.Buffer.Lines[row]!.TranslateToString(trimRight: true);

    [Fact]
    public void AWideCharacterWithNoRoom_LeavesAnEmptyCell_InTheCurrentColours()
    {
        var t = Make($"{Esc}[41mabcd{Wide}");
        var cell = t.Buffer.Lines[0]![4];

        Assert.True(cell.IsWrapGap());
        Assert.False(cell.IsSpace());
        Assert.Equal(t.Buffer.Lines[0]![3].Attributes, cell.Attributes);
        Assert.True(BufferReflow.EndsInWrapGap(t.Buffer.Lines[0]!, t.Buffer.Lines[1], 5));
        Assert.Equal("abcd ", t.Buffer.Lines[0]!.TranslateToString());
    }

    [Fact]
    public void ASpaceTheProgramWrote_IsNone()
    {
        var t = Make($"abcd {Wide}");
        Assert.True(t.Buffer.Lines[0]![4].IsSpace());
        Assert.False(BufferReflow.EndsInWrapGap(t.Buffer.Lines[0]!, t.Buffer.Lines[1], 5));
    }

    [Fact]
    public void TheCell_KeepsNothingOfWhatWasThere()
    {
        // A character, a link over it, and the second half of a wide character.
        var t = Make($"{Esc}]8;;https://a.test/{Esc}\\vwxyz{Esc}]8;;{Esc}\\{Esc}[1;5H{Wide}");
        Assert.True(t.Buffer.Lines[0]![4].IsWrapGap());
        Assert.False(t.Buffer.Lines[0]!.TryGetLinkAt(4, out _));
        Assert.True(t.Buffer.Lines[0]!.TryGetLinkAt(3, out _));

        t = Make($"abc{Wide}{Esc}[1;5H{Wide}");
        Assert.True(t.Buffer.Lines[0]![3].IsSpace());
        Assert.True(t.Buffer.Lines[0]![4].IsWrapGap());
    }

    [Fact]
    public void AWrapInsideTheMargins_LeavesTheCellAlone()
    {
        // Columns 2 to 5 of 10: the row below continues the box, not the line.
        var t = Make($"{Esc}[1;1H0123456789{Esc}[?69h{Esc}[2;5s{Esc}[1;5H{Wide}", cols: 10);
        Assert.Equal("0123456789", Row(t, 0));
        Assert.Equal(" " + Wide, Row(t, 1));
    }

    [Theory]
    [InlineData("abcd" + Wide + "x")]
    [InlineData("abcd " + Wide + "x")]
    [InlineData(Wide + Wide + " " + Wide + Wide + Wide + Wide + " " + Wide)]
    public void AReflow_DropsTheCell_AndKeepsTheSpace(string output)
    {
        var t = Make(output);
        foreach (var cols in new[] { 30, 5, 4, 7, 3, 2, 6, 30 })
        {
            t.Resize(cols, 10);
            var text = "";
            var row = 0;
            do
            {
                var line = t.Buffer.Lines[row]!;
                var next = t.Buffer.Lines[row + 1];
                text += line.TranslateToString(false, 0, BufferReflow.EndsInWrapGap(line, next, cols) ? cols - 1 : cols);
            }
            while (t.Buffer.Lines[++row]!.IsWrapped);
            Assert.Equal((cols, output), (cols, text.TrimEnd()));
        }
        Assert.Equal(output, Row(t, 0));
    }

    [Fact]
    public void WithTheWideCharacterOverwritten_TheCellIsABlank()
    {
        var t = Make($"abcd{Wide}{Esc}[2;1Hxy");
        Assert.False(BufferReflow.EndsInWrapGap(t.Buffer.Lines[0]!, t.Buffer.Lines[1], 5));
        t.Resize(20, 10);
        Assert.Equal("abcd xy", Row(t, 0));
    }

    [Theory]
    [InlineData("abcd" + Wide, Esc + "[2;1Hxy")]        // another character took the wide one's place
    [InlineData("_abcd" + Wide, Esc + "[1;1H" + Esc + "[P", 6)]   // the cell moved along the row
    public void ACellThatBecameABlank_IsNeverLeftOutAgain(string output, string change, int cols = 5)
    {
        var t = Make(output + change, cols);
        t.Resize(10, 10);
        t.Write($"{Esc}[1;6H{Wide}{Esc}[K");
        Assert.Equal($"abcd {Wide}", Row(t, 0));

        // The blank is the row's last cell now, before a wide character that wraps.
        t.Resize(5, 10);
        Assert.False(BufferReflow.EndsInWrapGap(t.Buffer.Lines[0]!, t.Buffer.Lines[1], 5));
        t.Resize(10, 10);
        Assert.Equal($"abcd {Wide}", Row(t, 0));
    }

    [Fact]
    public void Search_AndSelection_LeaveTheCellOut()
    {
        var t = Make($"abcd{Wide}x\r\nabcd {Wide}x\r\nabcd{Wide}{Esc}[6;1Hxy");
        using var search = new BufferSearch(t);
        // One match each, which is one run on each of its two rows.
        Assert.Equal(2, search.Find($"d{Wide}x"));
        Assert.Equal(2, search.Find($"d {Wide}x"));
        Assert.Equal(2, search.Find("d xy"));

        t.Selection.SelectAll();
        Assert.StartsWith($"abcd{Wide}x", t.Selection.GetSelectionText());
        Assert.Contains($"abcd {Wide}x", t.Selection.GetSelectionText());
    }
}
