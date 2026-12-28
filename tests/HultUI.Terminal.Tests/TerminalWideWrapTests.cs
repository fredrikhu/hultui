using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Terminal.Emulation;
using Xunit;

namespace HultUI.Terminal.Tests;

/// <summary>The cell a wide character leaves empty at a row's end when it has no room there: no text for the
/// clipboard, the search, a screen reader or a resize, while a space the program wrote there is.</summary>
public class TerminalWideWrapTests
{
    private const string E = "\x1b";

    /// <summary>The first line's text, as a triple click and Ctrl+C take it.</summary>
    private static string Copied(Term t)
    {
        var (start, end) = t.Controller.LineAt(new TerminalPosition(0, 0));
        return t.Controller.GetText(start, end);
    }

    [Theory]
    [InlineData("abcd東x", "abcd東x")]      // no room for the wide character in the fifth column
    [InlineData("abcd 東x", "abcd 東x")]    // the fifth column holds the program's own space
    [InlineData("東東東東東", "東東東東東")]
    [InlineData("東東 東東 東", "東東 東東 東")]
    [InlineData("abcd👍🏽x", "abcd👍🏽x")]
    public void Text_HasTheProgramsSpaces_AndNoOther(string output, string text)
    {
        using var t = Term.Headless(columns: 5, rows: 6);
        t.Emit(output);
        Assert.Equal(text, Copied(t));
        Assert.Equal(text, t.Controller.ReadLine(0)!.Text);
        Assert.Equal(text, t.Controller.ReadLogicalLines()[0].Text);

        foreach (int columns in new[] { 20, 5, 4, 3, 7, 2, 6, 5 })
        {
            t.Controller.Resize(columns, 6);
            Assert.Equal((columns, text, text, text),
                (columns, Copied(t), t.Controller.ReadLine(0)!.Text, t.Controller.ReadLogicalLines()[0].Text));
        }
    }

    [Fact]
    public void TheScreen_IsWrappedAgain_WithoutTheCell_AndWithTheSpace()
    {
        using var t = Term.Headless(columns: 5, rows: 6);
        t.Emit("abcd東x\r\nabcd 東x");
        Assert.Equal("abcd\n東x\nabcd\n東x", t.Screen());
        t.Controller.Resize(20, 6);
        Assert.Equal("abcd東x\nabcd 東x", t.Screen());
    }

    [Theory]
    [InlineData(E + "[1;1H" + E + "[@")]         // a character inserted
    [InlineData(E + "[1;2H" + E + "[P")]         // one deleted, from the middle of the first
    [InlineData(E + "[1;1H" + E + "[4hx")]       // insert mode
    public void AWideCharacterCutInTwo_IsBlank_AndTheTerminalResizes(string change)
    {
        // Half of one was left in the last column, and one more column threw on the UI thread.
        using var t = Term.Headless(columns: 6, rows: 4);
        t.Emit("東東東" + change);
        foreach (int columns in new[] { 7, 3, 1, 2, 20 }) t.Controller.Resize(columns, 4);
        Assert.Equal(2, t.Screen().Count(c => c == '東'));
    }

    [Fact]
    public void AfterAResize_TheNextCharacterFollowsTheLast()
    {
        using var t = Term.Headless(columns: 6, rows: 4);
        t.Emit("abcdef");                        // the row is full, and the next character wraps
        t.Controller.Resize(6, 5);
        t.Emit("g");
        Assert.Equal("abcdef\ng", t.Screen());
        t.Controller.Resize(7, 5);
        t.Emit("h");
        Assert.Equal("abcdefg\nh", t.Screen());
    }

    [Fact]
    public void WhatWasInTheCell_IsGone()
    {
        using var t = Term.Headless(columns: 5, rows: 6);
        t.Emit("vwxyz\rabcd東");
        Assert.Equal("abcd\n東", t.Screen());
        Assert.Equal("abcd東", Copied(t));
    }

    /// <summary>With something else in the wide character's place the cell is a blank like any other, before and
    /// after a resize.</summary>
    [Fact]
    public void TheCell_IsABlank_OnceTheWideCharacterIsGone()
    {
        using var t = Term.Headless(columns: 5, rows: 6);
        t.Emit($"abcd東{E}[2;1Hxy");
        Assert.Equal("abcd xy", Copied(t));
        Assert.Equal("abcd xy", t.Controller.ReadLogicalLines()[0].Text);
        t.Controller.Resize(20, 6);
        Assert.Equal("abcd xy", t.Screen());
        t.Controller.Resize(4, 6);
        Assert.Equal("abcd xy", Copied(t));
    }

    [Fact]
    public void TheAlternateScreen_IsReadTheSameWay()
    {
        using var t = Term.Headless(columns: 5, rows: 6);
        t.Emit($"{E}[?1049h{E}[Habcd東x");
        Assert.Equal("abcd東x", Copied(t));
        Assert.Equal("abcd東x", t.Controller.ReadLogicalLines()[0].Text);
    }

    [Fact]
    public void Search_FindsWhatRunsAcrossThePlace_AndTintsBothRows()
    {
        using var t = Term.Shown(recording: true);
        int columns = t.Controller.Columns;
        t.Emit(new string('x', columns - 5) + "need東le\r\n" + new string('x', columns - 5) + "need 東le");
        var search = t.Element!.Search;
        search.SetQuery("need東le");
        Assert.Single(search.Hits);

        t.Window.RenderLog.Clear();
        t.Session.PumpFrame(TimeSpan.FromMilliseconds(16), forceRender: true);
        var tints = t.Window.RenderLog.Named("DrawRect").Select(o => o.Args).Where(a => a.EndsWith("#FFBF009E")).ToList();
        var (w, _) = t.Element.CellSize;
        // Four columns at the end of the first row, without the empty one; four at the start of the next.
        Assert.Equal(2, tints.Count);
        Assert.StartsWith($"({Math.Round(t.Element.ScreenContentBox.X + (columns - 5) * w):0},", tints[0]);
        Assert.All(tints, tint => Assert.Matches($" {Math.Round(4 * w) - 1:0}x| {Math.Round(4 * w):0}x| {Math.Round(4 * w) + 1:0}x", tint));

        search.SetQuery("need 東le");
        Assert.Single(search.Hits);
    }

    [Fact]
    public void TheSelectionMode_StepsOverThePlace_AndItsEndStaysAtTheRowsEnd()
    {
        using var t = Term.Shown();
        int columns = t.Controller.Columns;
        t.Emit(new string('x', columns - 2) + "d東le");
        void Press(KeyCode key, KeyModifiers modifiers = 0) => t.Window.PressKey(key, modifiers);

        Press(KeyCode.M, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Press(KeyCode.Home);
        Press(KeyCode.Right, KeyModifiers.Shift);
        Assert.Equal("東", t.Element!.SelectedText);
        Press(KeyCode.Left);
        Press(KeyCode.Left, KeyModifiers.Shift);
        Assert.Equal("d", t.Element.SelectedText);

        // The end of the row, past the empty cell: before the wide character, at another width too.
        Press(KeyCode.Home);
        Press(KeyCode.End, KeyModifiers.Shift);
        string row = new string('x', columns - 2) + "d";
        Assert.Equal(row, t.Element.SelectedText);
        foreach (int width in new[] { 640, 230, 400 })
        {
            t.Window.SetClientSize(width, 300);
            t.Session.PumpFrames(4);
            Assert.Equal(row, t.Element.SelectedText);
        }
    }

    [Fact]
    public void AReader_HearsTheText_AndALinksName_WithoutIt()
    {
        AccessibilityClients.Force = true;
        try
        {
            using var t = Term.Shown();
            var bridge = t.Window.InstallAccessibilityBridge();
            int columns = t.Controller.Columns;
            t.Emit("$ ");
            Settle(t);
            bridge.ClearAnnouncements();

            t.Emit($"\r\n{new string('x', columns - 1)}東\r\n");
            Settle(t);
            Assert.Equal(new string('x', columns - 1) + "東", Assert.Single(bridge.Announcements).Text);

            t.Emit($"{new string('.', columns - 4)}{E}]8;id=a;https://a.test/{E}\\the東docs{E}]8;;{E}\\\r\n"
                + $"{new string('.', columns - 4)}{E}]8;id=b;https://b.test/{E}\\the 東docs{E}]8;;{E}\\");
            Settle(t);
            Assert.Equal(["the東docs", "the 東docs"],
                t.Window.FindByRole(AccessibilityRole.Document)!.Node.Children.Select(l => l.Name));
        }
        finally { AccessibilityClients.Force = null; }

        static void Settle(Term t)
        {
            t.Session.PumpFrame(TerminalElement.ScreenSettle + TimeSpan.FromMilliseconds(50));
            t.Session.PumpFrames(2);
        }
    }
}
