using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The numbers left of a <see cref="TextAreaElement"/>'s lines (docs/ELEMENTS.md §16, "Line numbers"): one for each
/// hard line, at its first row, in room of their own that the text wraps beside; a press on one is about its line.
/// </summary>
public sealed class TextAreaLineNumbersTests
{
    private static (HeadlessSession Session, TextAreaElement Area) Open(string text, Func<TextAreaElement, TextAreaElement>? with = null)
    {
        var session = HeadlessSession.Create(width: 400, height: 300, options: new HeadlessOptions { RecordDrawCalls = true });
        var area = TextArea.New(text).Width(300).Height(160).Padding(4).FontFamily("monospace").FontSize(14);
        area = with is null ? area.LineNumbers() : with(area);
        session.Window.SetRoot(Flex.Column().Padding(10).Children(area));
        area.Select(0, 0);
        session.PumpFrame();
        return (session, area);
    }

    /// <summary>What one frame draws left of the text: each number and the top of its row.</summary>
    private static List<(string Number, float Y, string Colour)> Numbers(HeadlessSession session, TextAreaElement area)
    {
        session.Window.RenderLog.Clear();
        session.PumpFrame(TimeSpan.Zero, forceRender: true);
        var found = new List<(string, float, string)>();
        foreach (var op in session.Window.RenderLog.Named("DrawText"))
        {
            int end = op.Args.LastIndexOf("\" ", StringComparison.Ordinal);
            string text = op.Args[1..end];
            var rect = op.Args[(end + 2)..].Trim('(', '[').Split([',', ')', ']', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (int.TryParse(text, out int _) && Single(rect[0]) < area.Layout.AbsoluteContentBox.X)
                found.Add((text, Single(rect[1]), op.Args[op.Args.IndexOf('#')..].Split(' ')[0]));
        }
        return found;
        static float Single(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void EachLineHasOne_AtItsFirstRow()
    {
        string wrapped = string.Join(' ', Enumerable.Repeat("word", 20));
        var (session, area) = Open($"one\n{wrapped}\n\nfour");
        using var _ = session;
        var numbers = Numbers(session, area);
        Assert.Equal(["1", "2", "3", "4"], numbers.Select(n => n.Number));
        int[] starts = [0, 4, 4 + wrapped.Length + 1, 4 + wrapped.Length + 2];
        Assert.All(starts.Zip(numbers), pair => Assert.Equal(area.CaretBoxAt(pair.First).Y, pair.Second.Y, 1));
        Assert.True(numbers[2].Y - numbers[1].Y > 2 * area.CaretBoxAt(0).Height, "the second line did not wrap");
        // The text starts right of them, and wraps in what is left.
        Assert.InRange(area.CaretBoxAt(0).X - area.Layout.AbsoluteContentBox.X, 20, 50);
        for (int i = 0; i < area.Text.Length; i++) Assert.True(area.CaretBoxAt(i).X <= area.Layout.AbsoluteContentBox.Right);
    }

    /// <summary>Scrolled into the middle of a line that wraps, and past it, the numbers are still their lines'.</summary>
    [Fact]
    public void Scrolled_TheyAreStillTheLines()
    {
        string wrapped = string.Join(' ', Enumerable.Repeat("word", 60));
        var (session, area) = Open(string.Join('\n', Enumerable.Range(1, 40).Select(i => i % 3 == 0 ? wrapped : $"line {i}")));
        using var _ = session;
        float row = area.CaretBoxAt(0).Height;
        foreach (int rows in new[] { 0, 4, 30, 90, 31, 2, 0 })
        {
            area.ScrollOffsetY = rows * row;
            foreach (var (number, y, _) in Numbers(session, area))
            {
                int start = 0;
                for (int line = 1; line < int.Parse(number); line++) start = area.Text.IndexOf('\n', start) + 1;
                Assert.Equal(area.CaretBoxAt(start).Y, y, 1);
            }
        }
    }

    [Fact]
    public void TheFirstNumberIsTheApps_AndTheColumnGrowsWithTheLast()
    {
        var (session, area) = Open("a\nb\nc", a => a.LineNumbers(first: 98));
        using var _ = session;
        Assert.Equal(["98", "99", "100"], Numbers(session, area).Select(n => n.Number));
        float three = area.CaretBoxAt(0).X;
        area.FirstLineNumber = 1;
        Assert.Equal(["1", "2", "3"], Numbers(session, area).Select(n => n.Number));
        float two = area.CaretBoxAt(0).X;
        Assert.InRange(three - two, 6, 11);
        // Room for two digits from the start: the tenth line moves nothing.
        area.Text = string.Join('\n', Enumerable.Range(0, 12));
        session.PumpFrame();
        Assert.Equal(two, area.CaretBoxAt(0).X);
        area.LineNumbers = false;
        session.PumpFrame();
        Assert.Equal(area.Layout.AbsoluteContentBox.X, area.CaretBoxAt(0).X);
        Assert.Empty(Numbers(session, area));
    }

    [Fact]
    public void TheCaretsLine_HasItsNumberInTheTextsColour()
    {
        var (session, area) = Open("a\nb\nc");
        using var _ = session;
        Assert.Single(Numbers(session, area).Select(n => n.Colour).Distinct());
        area.Focus();
        area.Select(2, 2);
        session.PumpFrame();
        var focused = Numbers(session, area);
        Assert.Equal(focused[0].Colour, focused[2].Colour);
        Assert.NotEqual(focused[0].Colour, focused[1].Colour);
    }

    // ──── A press on one ────

    [Fact]
    public void APressOnANumber_SelectsItsLine_AndADragTheLinesItPasses()
    {
        string wrapped = string.Join(' ', Enumerable.Repeat("word", 20));
        var (session, area) = Open($"one\n{wrapped}\nthree\nfour");
        using var _ = session;
        float x = area.Layout.AbsoluteContentBox.X + 5;
        float Row(int at) => area.CaretBoxAt(at).Y + area.CaretBoxAt(at).Height / 2;
        int second = 4, third = second + wrapped.Length + 1, fourth = third + 6;

        // At its last row, where there is no number: the line's all the same.
        session.Window.Click(x, Row(third - 1));
        session.PumpFrame();
        Assert.Equal((second, third), (area.SelectionStart, area.SelectionEnd));
        Assert.Equal(0, area.ScrollOffsetY);

        session.Window.Drag(new Point(x, Row(third)), new Point(x, Row(0)));
        session.PumpFrame();
        Assert.Equal((0, fourth), (area.SelectionStart, area.SelectionEnd));
        // Onto the text, the drag still goes by lines.
        session.Window.Drag(new Point(x, Row(0)), new Point(x + 100, Row(third)));
        session.PumpFrame();
        Assert.Equal((0, fourth), (area.SelectionStart, area.SelectionEnd));

        // With Shift, from where the selection starts.
        session.Window.Click(x, Row(second));
        session.Window.Click(x, Row(fourth), modifiers: KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal((second, area.Text.Length), (area.SelectionStart, area.SelectionEnd));
        // And what is selected takes an indent.
        area.TabIndents();
        session.Window.PressKey(KeyCode.Tab);
        Assert.Equal($"one\n    {wrapped}\n    three\n    four", area.Text);
    }

    /// <summary>A press on the text after one on a number is a press on the text again.</summary>
    [Fact]
    public void APressOnTheText_IsAPressOnTheText()
    {
        var (session, area) = Open("one two\nthree");
        using var _ = session;
        var box = area.Layout.AbsoluteContentBox;
        var at = area.CaretBoxAt(5);
        session.Window.Click(box.X + 5, at.Y + 5);
        session.AdvanceTime(TimeSpan.FromSeconds(1));
        session.Window.Click(at.X + 1, at.Y + 5);
        session.PumpFrame();
        Assert.Equal((5, 5), (area.SelectionStart, area.SelectionEnd));
        session.AdvanceTime(TimeSpan.FromSeconds(1));
        session.Window.DoubleClick(at.X + 1, at.Y + 5);
        session.PumpFrame();
        Assert.Equal("two", area.SelectedText);
    }

    [Fact]
    public void TheArrowIsOverTheNumbers_AndTheBeamOverTheText()
    {
        var (session, area) = Open("one\ntwo");
        using var _ = session;
        var box = area.Layout.AbsoluteContentBox;
        session.Window.MoveMouse(box.X + 5, box.Y + 5);
        Assert.Equal(Core.Styling.CursorType.Default, session.Window.LastCursor);
        session.Window.MoveMouse(box.X + 100, box.Y + 5);
        Assert.Equal(Core.Styling.CursorType.Text, session.Window.LastCursor);
        session.Window.MoveMouse(box.X + 5, box.Y + 5);
        Assert.Equal(Core.Styling.CursorType.Default, session.Window.LastCursor);
    }

    /// <summary>Scrolled sideways, the text goes under the numbers' edge and they stay.</summary>
    [Fact]
    public void WithoutWrapping_TheyStayWhenTheTextScrolls()
    {
        var (session, area) = Open("one\n" + new string('x', 200) + "\nthree", a => a.LineNumbers().WordWrap(false));
        using var _ = session;
        float left = area.CaretBoxAt(0).X;
        var before = Numbers(session, area);
        area.ScrollOffsetX = 100;
        Assert.Equal(before, Numbers(session, area));
        Assert.Equal(left - 100, area.CaretBoxAt(0).X, 2);
        // Clipped to right of them.
        Assert.Contains(session.Window.RenderLog.Named("PushClip"), op => op.Args.Contains(FormattableString.Invariant($"{left:0.##}")));
        // And the numbers take the press there, whatever is under them.
        session.Window.Click(area.Layout.AbsoluteContentBox.X + 5, area.CaretBoxAt(0).Y + 5);
        Assert.Equal((0, 4), (area.SelectionStart, area.SelectionEnd));
    }

    /// <summary>They are not text: a reader reads the lines without them, at where the lines are.</summary>
    [Fact]
    public void AReader_HearsTheTextWithoutThem()
    {
        var (session, area) = Open("one\ntwo");
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        session.PumpFrame();
        var node = All(bridge.CurrentTree!).Single(n => n.ElementId == area.Id);
        Assert.Equal("one\ntwo", node.Text!.Text);
        Assert.Equal(area.CaretBoxAt(5).X, Assert.Single(node.Text.RangeBounds(5, 6)).X, 1);
        static IEnumerable<AccessibilityNode> All(AccessibilityNode n) => n.Children.SelectMany(All).Prepend(n);
    }

    /// <summary>A rebuild that says it all again changes nothing, and one that says something else does.</summary>
    [Fact]
    public void APatch_CarriesThem()
    {
        var (session, area) = Open("one\ntwo");
        using var _ = session;
        static TextAreaElement Next() => TextArea.New("one\ntwo").Width(300).Height(160);
        area.PatchFrom(Next().LineNumbers(first: 7).WordWrap(false).TabIndents("  ").KeepsIndent());
        session.PumpFrame();
        Assert.Equal(["7", "8"], Numbers(session, area).Select(n => n.Number));
        Assert.Equal((false, true, "  ", true), (area.WordWrap, area.TabIndents, area.Indent, area.KeepsIndent));
        area.PatchFrom(Next());
        Assert.Equal((true, false, null, false, false), (area.WordWrap, area.TabIndents, area.Indent, area.KeepsIndent, area.LineNumbers));
    }
}
