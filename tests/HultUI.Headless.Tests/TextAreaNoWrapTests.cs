using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A <see cref="TextAreaElement"/> that does not wrap (docs/ELEMENTS.md §16, "Lines that do not wrap"): a hard
/// line is one row however long it is, and the area scrolls sideways to its end.
/// </summary>
public sealed class TextAreaNoWrapTests
{
    private const string Mono = "monospace";

    private static string Lines(int count, int length) =>
        string.Join("\n", Enumerable.Range(0, count).Select(i => $"{i} ".PadRight(length, (char)('a' + i % 26))));

    private static (HeadlessSession Session, TextAreaElement Area) Open(string text, string family = Mono, bool focus = true,
        Action<TextAreaElement>? with = null, HeadlessOptions? options = null)
    {
        var session = HeadlessSession.Create(width: 400, height: 300, options: options ?? new());
        var area = TextArea.New(text).WordWrap(false).Width(300).Height(120).Padding(4).FontFamily(family).FontSize(14);
        with?.Invoke(area);
        session.Window.SetRoot(Flex.Column().Padding(10).Children(area));
        if (focus) area.Focus();
        area.Select(0, 0);
        session.PumpFrame();
        return (session, area);
    }

    private static void Press(HeadlessSession session, KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        session.Window.PressKey(key, modifiers);
        session.PumpFrame();
    }

    private static Rect Caret(TextAreaElement area) => area.CaretBoxAt(area.CursorPosition);

    [Fact]
    public void ALineIsOneRow_AndTheAreaScrollsToItsEnd()
    {
        var (session, area) = Open(Lines(3, 200));
        using var _ = session;
        Assert.Equal(Caret(area).Height * 2, area.CaretBoxAt(area.Text.Length).Y - area.CaretBoxAt(0).Y, 2);

        area.ScrollOffsetX = float.MaxValue;
        session.PumpFrame();
        var box = area.Layout.AbsoluteContentBox;
        var end = area.CaretBoxAt(200);
        Assert.InRange(end.Right, box.X, box.Right);
        Assert.True(area.ScrollOffsetX > 500, $"scrolled only {area.ScrollOffsetX}");

        // Turned on again, it wraps, and is at the left.
        area.WordWrap(true);
        session.PumpFrame();
        Assert.Equal(0, area.ScrollOffsetX);
        Assert.True(area.CaretBoxAt(area.Text.Length).Y - area.CaretBoxAt(0).Y > end.Height * 8);
    }

    [Theory]
    [InlineData(Mono)]
    [InlineData("sans-serif")]
    public void TheCaretIsFollowed_SidewaysToo(string family)
    {
        var (session, area) = Open(Lines(30, 120), family);
        using var _ = session;
        var box = area.Layout.AbsoluteContentBox;

        void Shown(string after)
        {
            var caret = Caret(area);
            Assert.True(caret.X >= box.X - 0.01f && caret.Right <= box.Right + 0.01f, $"after {after} the caret is at {caret.X}..{caret.Right} in {box.X}..{box.Right}");
            Assert.True(caret.Y >= box.Y - 0.01f && caret.Bottom <= box.Bottom + 0.01f, $"after {after} the caret is at {caret.Y}..{caret.Bottom} in {box.Y}..{box.Bottom}");
        }

        Press(session, KeyCode.End); Shown("End");
        Assert.True(area.ScrollOffsetX > 0);
        for (int i = 0; i < 60; i++) Press(session, KeyCode.Left);
        Shown("Left");
        Press(session, KeyCode.Home); Shown("Home");
        Assert.Equal(0, area.ScrollOffsetX);
        Press(session, KeyCode.End, KeyModifiers.Ctrl); Shown("Ctrl+End");
        // The last row is not under the bar along the bottom.
        Assert.True(Caret(area).Bottom <= box.Bottom - area.ScrollbarWidth + 0.01f);
        session.Window.TypeText(new string('w', 30));
        session.PumpFrame(); Shown("typing");
        Press(session, KeyCode.Enter); Shown("Enter");
        Assert.Equal(0, area.ScrollOffsetX);
    }

    /// <summary>Where a click lands is where the caret is drawn, scrolled or not, and the click itself does not
    /// scroll the text from under the pointer.</summary>
    [Theory]
    [InlineData(Mono, 300)]
    [InlineData("sans-serif", 300)]
    [InlineData(Mono, 30_000)]
    public void AClick_PutsTheCaretUnderThePointer(string family, int length)
    {
        var (session, area) = Open(Lines(3, length), family);
        using var _ = session;
        foreach (float scroll in new[] { 0f, 333f, 1_000f })
        {
            area.ScrollOffsetX = scroll;
            session.PumpFrame();
            float before = area.ScrollOffsetX;
            var box = area.Layout.AbsoluteContentBox;
            foreach (float x in new[] { 20f, 141f, 260f })
            {
                session.Window.Click(box.X + x, box.Y + Caret(area).Height * 1.5f);
                session.PumpFrame();
                session.AdvanceTime(TimeSpan.FromSeconds(1));
                Assert.Equal(before, area.ScrollOffsetX);
                Assert.Equal(1, area.Text.AsSpan(0, area.CursorPosition).Count('\n'));
                Assert.InRange(Caret(area).X - box.X - x, -8f, 8f);
            }
        }
    }

    /// <summary>Of a long line only what shows is drawn and shaped; where it is, and the caret and the selection on
    /// it, are as if all of it were.</summary>
    [Fact]
    public void OfALongLine_WhatShowsIsDrawn()
    {
        string text = string.Join(' ', Enumerable.Range(1_000, 4_000));   // 20,000 characters, no part twice
        var (session, area) = Open(text, options: new HeadlessOptions { RecordDrawCalls = true });
        using var _ = session;
        area.Select(15_000, 15_010);
        session.PumpFrame();
        session.Window.RenderLog.Clear();
        session.PumpFrame(TimeSpan.Zero, forceRender: true);

        string drawn = session.Window.RenderLog.Ops.Single(op => op.Name == "DrawText").Args;
        Assert.True(drawn.Length < 1_500, $"{drawn.Length} characters drawn of a line of 20,000");
        float advance = (area.CaretBoxAt(15_010).X - area.CaretBoxAt(15_000).X) / 10;
        Assert.InRange(advance, 6f, 11f);
        Assert.Equal(15_000 * advance, area.CaretBoxAt(15_000).X - area.CaretBoxAt(0).X, 0);

        // What is drawn at the caret is the text at the caret: its rect starts as far left of it as its
        // characters are before it.
        int from = text.IndexOf(drawn[1..60], StringComparison.Ordinal);
        float x = float.Parse(drawn[(drawn.IndexOf("\" ", StringComparison.Ordinal) + 2)..].TrimStart('(', '[').Split(',')[0], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(from > 14_000, $"drawn from {from}");
        Assert.Equal(area.CaretBoxAt(from).X, x, 0);
    }

    [Fact]
    public void AnEdit_ChangesHowFarItScrolls()
    {
        var (session, area) = Open("short\n" + new string('x', 100) + "\nshort");
        using var _ = session;
        area.ScrollOffsetX = float.MaxValue;
        float hundred = area.ScrollOffsetX;
        area.Select(6, 6 + 50);
        Press(session, KeyCode.Delete);
        area.ScrollOffsetX = float.MaxValue;
        Assert.InRange(area.ScrollOffsetX, 1, hundred - 200);
        area.Select(6, 6 + 50);
        Press(session, KeyCode.Delete);
        area.ScrollOffsetX = float.MaxValue;
        Assert.Equal(0, area.ScrollOffsetX);
    }

    /// <summary>An edit works out the lines it touched and keeps the rest. After each of many, undone ones among them,
    /// the rows, the numbers' room and how far the area scrolls are those of an area that got the text at once;
    /// wrapped, with line numbers, as well.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterManyEdits_ItIsAsIfTheTextWereNew(bool wrap)
    {
        using var session = HeadlessSession.Create(width: 700, height: 300);
        TextAreaElement Area(string text) => TextArea.New(text).WordWrap(wrap).LineNumbers().TabIndents("  ").KeepsIndent()
            .Width(300).Height(120).FontFamily(Mono).FontSize(14);
        var rng = new Random(11);
        string Piece() => rng.Next(6) switch
        {
            0 => "\n",
            1 => new string('x', rng.Next(1, 90)),
            2 => "    ",
            3 => "några ord åt sidan ",
            4 => "a\nbb\n" + new string('y', rng.Next(1, 3_000)) + "\n\n",
            _ => "word ",
        };
        var area = Area(string.Concat(Enumerable.Range(0, 300).Select(_ => Piece())));
        var row = Flex.Row(gap: 20).Children(area);
        session.Window.SetRoot(row);
        area.Focus();
        session.PumpFrame();

        for (int edit = 0; edit < 150; edit++)
        {
            int at = rng.Next(area.Text.Length + 1);
            area.Select(at, Math.Min(area.Text.Length, at + (rng.Next(3) == 0 ? rng.Next(400) : 0)));
            switch (rng.Next(7))
            {
                case 0: Press(session, KeyCode.Enter); break;
                case 1: Press(session, KeyCode.Tab); break;
                case 2: Press(session, KeyCode.Tab, KeyModifiers.Shift); break;
                case 3: Press(session, KeyCode.Backspace); break;
                case 4: Press(session, KeyCode.Z, KeyModifiers.Ctrl); break;
                default: session.Window.CommitText(Piece()); session.PumpFrame(); break;
            }

            var fresh = Area(area.Text);
            row.AddChild(fresh);
            session.PumpFrame();
            (area.ScrollOffsetX, area.ScrollOffsetY) = (fresh.ScrollOffsetX, fresh.ScrollOffsetY) = (float.MaxValue, float.MaxValue);
            Assert.Equal((fresh.ScrollOffsetX, fresh.ScrollOffsetY), (area.ScrollOffsetX, area.ScrollOffsetY));
            for (int k = 0; k < 20; k++)
            {
                int offset = rng.Next(area.Text.Length + 1);
                Rect mine = area.CaretBoxAt(offset), its = fresh.CaretBoxAt(offset);
                Assert.Equal(its.X - fresh.Layout.AbsoluteContentBox.X, mine.X - area.Layout.AbsoluteContentBox.X, 1);
                Assert.Equal(its.Y, mine.Y, 1);
            }
            row.RemoveChild(fresh);
        }
    }

    // ──── The wheel, the bars, a finger, the middle button ────

    [Fact]
    public void TheWheelScrollsSideways_AndIsHandedOnAtTheEnd()
    {
        var (session, area) = Open(Lines(30, 120));
        using var _ = session;
        session.Window.Wheel(150, 60, 0, -1, KeyModifiers.Shift);
        session.PumpFrame();
        Assert.Equal(area.ScrollSpeed, area.ScrollOffsetX);
        Assert.Equal(0, area.ScrollOffsetY);
        session.Window.Wheel(150, 60, 1, 0);
        session.PumpFrame();
        Assert.NotEqual(area.ScrollSpeed, area.ScrollOffsetX);
        session.Window.Wheel(150, 60, 0, -1);
        session.PumpFrame();
        Assert.Equal(area.ScrollSpeed, area.ScrollOffsetY);
    }

    [Fact]
    public void TheBarAlongTheBottom_IsDragged()
    {
        var (session, area) = Open(Lines(30, 120));
        using var _ = session;
        var box = area.Layout.AbsoluteContentBox;
        float y = box.Bottom - area.ScrollbarWidth / 2;
        Assert.True(area.IsPointOverScrollbar(new Point(box.X + 10, y)));
        session.Window.Drag(new Point(box.X + 10, y), new Point(box.X + 90, y));
        session.PumpFrame();
        Assert.True(area.ScrollOffsetX > 80, $"dragged to {area.ScrollOffsetX}");
        Assert.Equal(0, area.ScrollOffsetY);
        Assert.Equal(0, area.CursorPosition);

        // The one down the side still is.
        float x = box.Right - area.ScrollbarWidth / 2;
        float before = area.ScrollOffsetX;
        session.Window.Drag(new Point(x, box.Y + 5), new Point(x, box.Y + 40));
        session.PumpFrame();
        Assert.True(area.ScrollOffsetY > 0);
        Assert.Equal(before, area.ScrollOffsetX);

        // Lines that fit have no bar, and a press there is a press on the text.
        area.Text = "a\nb";
        session.PumpFrame();
        Assert.False(area.IsPointOverScrollbar(new Point(box.X + 10, y)));
    }

    /// <summary>A finger pans it both ways, with the focus in it as well: a sideways drag moves the caret only where
    /// there is nothing to scroll to.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFingerPansSideways(bool focus)
    {
        var (session, area) = Open(Lines(30, 120), focus: focus);
        using var _ = session;
        session.Window.Swipe(new Point(200, 60), new Point(80, 60), TimeSpan.FromMilliseconds(600));
        session.PumpFrame();
        Assert.True(area.ScrollOffsetX > 60, $"panned to {area.ScrollOffsetX}");
        Assert.Equal(0, area.CursorPosition);
    }

    /// <summary>Rows that are all in view, and too wide: there is something to scroll to, and the page around the
    /// area still gets the up and down.</summary>
    [Fact]
    public void WideButNotTall_ItTakesTheMiddleButton()
    {
        var (session, area) = Open(Lines(2, 120), focus: false);
        using var _ = session;
        Assert.True(area.CanAutoScroll);
        Assert.True(area.ScrollBy(25, 0));
        Assert.Equal(25, area.ScrollOffsetX);
        Assert.False(area.ScrollBy(0, 25));
        Assert.Equal(0, area.ScrollOffsetY);
    }

    [Fact]
    public void AViewersArrows_ScrollIt()
    {
        var (session, area) = Open(Lines(30, 120), with: a => a.ReadOnly());
        using var _ = session;
        area.IsFocusable = true;
        area.Focus();
        Press(session, KeyCode.Right);
        Press(session, KeyCode.Right);
        Assert.Equal(2 * area.ScrollSpeed, area.ScrollOffsetX);
        Press(session, KeyCode.Left);
        Assert.Equal(area.ScrollSpeed, area.ScrollOffsetX);
        Press(session, KeyCode.Down);
        Assert.True(area.ScrollOffsetY > 0);
        Press(session, KeyCode.Home);
        Assert.Equal((0f, 0f), (area.ScrollOffsetX, area.ScrollOffsetY));
    }

    /// <summary>A find bar's match far along a line is brought into view, with some of what follows it.</summary>
    [Fact]
    public void AMatchFarAlongALine_IsScrolledTo()
    {
        var (session, area) = Open(Lines(30, 500), focus: false);
        using var _ = session;
        int match = area.Text.IndexOf('\n') * 20 + 400;
        area.ScrollOffsetIntoView(match);
        session.PumpFrame();
        var box = area.Layout.AbsoluteContentBox;
        var at = area.CaretBoxAt(match);
        Assert.InRange(at.X, box.X, box.Right - 80);
        Assert.InRange(at.Bottom, box.Y, box.Bottom);
    }

    // ──── The rest of it ────

    /// <summary>One that grows with its text has room for the bar from the start: a line typed past the edge moves
    /// nothing below it, and the last row is never under the bar.</summary>
    [Fact]
    public void AGrowingArea_HasRoomForTheBar()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var area = TextArea.New("one\ntwo").WordWrap(false).GrowsWithContent().Width(200).Padding(4).FontFamily(Mono).FontSize(14);
        session.Window.SetRoot(Flex.Column().Padding(10).AlignItems(Core.Layout.AlignItems.FlexStart).Children(area));
        area.Focus();
        session.PumpFrame();
        float height = area.Layout.AbsoluteBorderBox.Height;
        Press(session, KeyCode.End);
        session.Window.TypeText(new string('x', 60));
        session.PumpFrame();
        Assert.Equal(height, area.Layout.AbsoluteBorderBox.Height);
        Assert.Equal(0, area.ScrollOffsetY);
        Assert.True(area.CaretBoxAt(area.Text.Length).Bottom <= area.Layout.AbsoluteContentBox.Bottom - area.ScrollbarWidth + 0.01f);
    }

    /// <summary>A screen reader's boxes are the drawn ones, scrolled sideways, for a short row and a long.</summary>
    [Theory]
    [InlineData(300)]
    [InlineData(5_000)]
    public void AReadersBoxes_AreWhereTheTextIs(int length)
    {
        var (session, area) = Open(Lines(3, length));
        using var _ = session;
        var bridge = session.Window.InstallAccessibilityBridge();
        area.ScrollOffsetX = 700;
        session.PumpFrame();
        session.PumpFrame();
        var text = All(bridge.CurrentTree!).Single(node => node.ElementId == area.Id).Text!;
        int at = length + 1 + 120;
        var box = Assert.Single(text.RangeBounds(at, at + 1));
        var caret = area.CaretBoxAt(at);
        Assert.Equal(caret.X, box.X, 0);
        Assert.Equal(caret.Y, box.Y, 0);
        Assert.Equal(area.CaretBoxAt(at + 1).X - caret.X, box.Width, 0);
        Assert.Equal(caret.Height, box.Height, 0);
        // And the character there is the one it says it is at.
        Assert.Equal(at, text.OffsetAt(new Point(box.X + box.Width / 2, box.Y + box.Height / 2)));
    }

    private static IEnumerable<AccessibilityNode> All(AccessibilityNode node) => node.Children.SelectMany(All).Prepend(node);

}
