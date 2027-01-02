using HultUI.Core.Accessibility;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests.RightToLeft;

/// <summary>One-line text fields from right to left. Text in Latin letters keeps its own order in one and
/// begins at the right, so the whole field is not its own mirror image; what stands round the text is, and a
/// Hebrew text in it is what the same number of letters is from left to right.</summary>
public class FieldMirrorTests : IDisposable
{
    public void Dispose() => AccessibilityClients.Force = null;

    // The same letters one by one are as wide, and a Hebrew line is laid out from the right.
    private const string Hebrew = "שלום לכולם", Long = "הקבצים שהשתנו מאז הגיבוי האחרון מופיעים כאן";

    private static (HeadlessSession Session, T Field) Show<T>(T field, LayoutDirection direction = LayoutDirection.Rtl) where T : Element
    {
        var session = HeadlessSession.Create(400, 300);
        session.Application.LayoutDirection = direction;
        session.Window.SetRoot(Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(field));
        session.PumpFrames(2);
        return (session, field);
    }

    private static Rect Content(Element e)
    {
        var (box, laid, inside) = (e.WindowBorderBox, e.Layout.AbsoluteBorderBox, e.Layout.AbsoluteContentBox);
        return new Rect(box.X + inside.X - laid.X, box.Y + inside.Y - laid.Y, inside.Width, inside.Height);
    }

    [Fact]
    public void AnEmptyField_ItsPlaceholder_AndItsCaret() => MirrorCheck.Same(
        () => Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(
            TextInput.New().PlaceholderText("Search the library").Width(200), TextInput.New("2.4 MB").Width(160)),
        hand =>
        {
            hand.Look("as built");
            hand.Click(60, 30);
            hand.Look("its caret");
        });

    [Fact]
    public void AHebrewText_BeginsAtTheRight_AndTheCaretGoesOnToTheLeft()
    {
        var (session, field) = Show(TextInput.New(Hebrew).Width(200));
        using var _ = session;
        var inside = Content(field);

        // A click at either end of it, and past it.
        session.Window.Click(inside.Right - 1, inside.Y + 8);
        session.PumpFrame();
        Assert.Equal(0, field.CursorPosition);
        Assert.Equal(inside.Right, field.CaretBoxAt(0).Right, 0.6f);
        session.Window.Click(inside.X + 2, inside.Y + 8);
        session.PumpFrame();
        Assert.Equal(Hebrew.Length, field.CursorPosition);

        // The keys go by the screen: Right back to the start, Left on, and a word at a time.
        session.Window.PressKey(KeyCode.Home);
        session.Window.PressKey(KeyCode.Left);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(2, field.CursorPosition);
        session.Window.PressKey(KeyCode.Right);
        Assert.Equal(1, field.CursorPosition);
        session.Window.PressKey(KeyCode.Left, KeyModifiers.Ctrl);
        Assert.Equal(Hebrew.IndexOf(' ') + 1, field.CursorPosition);
        session.Window.PressKey(KeyCode.Right, KeyModifiers.Ctrl);
        Assert.Equal(0, field.CursorPosition);

        // A selection given up with Left goes to its left end, which is the text's.
        session.Window.PressKey(KeyCode.End, KeyModifiers.Shift);
        session.Window.PressKey(KeyCode.Left);
        Assert.Equal(Hebrew.Length, field.CursorPosition);
    }

    [Theory]
    [InlineData(Long)]
    [InlineData("https://example.com/a/very/long/address/that/does/not/fit")]
    public void ALongText_ScrollsToItsCaret(string text)
    {
        var (session, field) = Show(TextInput.New(text).Width(120));
        using var _ = session;
        field.Focus();
        var inside = Content(field);
        foreach (var key in (KeyCode[])[KeyCode.End, KeyCode.Home, KeyCode.End])
        {
            session.Window.PressKey(key);
            session.PumpFrames(2);
            var caret = field.CaretBoxAt(field.CursorPosition);
            Assert.InRange(caret.X, inside.X - 0.5f, inside.Right + 0.5f - caret.Width);
            // And a click on it puts it where it is.
            int at = field.CursorPosition;
            session.Window.Click(caret.X + (at == 0 == (text == Long) ? caret.Width - 0.1f : 0.1f), inside.Y + 8);
            session.PumpFrame();
            Assert.Equal(at, field.CursorPosition);
        }
    }

    /// <summary>A space at the end of a Hebrew line is at its left, and the caret after it is seen.</summary>
    [Fact]
    public void ASpaceTypedAtTheEnd_MovesTheCaretOn()
    {
        var (session, field) = Show(TextInput.New("שלום").Width(200));
        using var _ = session;
        field.Focus();
        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();
        float before = field.CaretBoxAt(4).X;
        session.Window.TypeText(" ");
        session.PumpFrame();
        Assert.Equal(5, field.CursorPosition);
        Assert.InRange(field.CaretBoxAt(5).X, before - 12, before - 1);
        Assert.Equal(Content(field).Right, field.CaretBoxAt(0).Right, 0.6f);
    }

    /// <summary>A reader is told the boxes of the letters where they are drawn.</summary>
    [Theory]
    [InlineData(Hebrew, 200)] [InlineData(Long, 120)] [InlineData("2.4 MB", 200)]
    public void WhatAReaderIsTold_IsWhereTheLettersAre(string text, int width)
    {
        AccessibilityClients.Force = true;
        var (session, field) = Show(TextInput.New(text).Width(width));
        using var _ = session;
        field.Focus();
        session.PumpFrames(2);
        var source = ((IVersionedAccessibleTextSource)field.AccessibleTextSource!).CurrentVersion.Text;
        source.RangeBounds(0, 1);
        session.PumpFrames(2);
        source = ((IVersionedAccessibleTextSource)field.AccessibleTextSource!).CurrentVersion.Text;
        bool rtl = text != "2.4 MB";
        for (int i = 0; i < text.Length; i++)
        {
            var box = Assert.Single(source.RangeBounds(i, i + 1));
            float caret = field.CaretBoxAt(i).Right;   // at the boundary, in a right-to-left field
            Assert.Equal(caret, rtl ? box.Right : box.X, 0.1f);
        }
    }

    /// <summary>The handles of a selection hang away from it: its start's on the right of a Hebrew one.</summary>
    [Fact]
    public void TheHandlesOfASelection_HangAwayFromIt()
    {
        var (session, field) = Show(TextInput.New(Hebrew).Width(200));
        using var _ = session;
        var inside = Content(field);
        session.Window.TouchDown(1, inside.Right - 10, inside.Y + 8);
        session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
        session.Window.TouchUp(1);
        session.PumpFrames(2);
        Assert.True(field.HasSelection);
        var handles = session.Window.Window.TouchHandleBoxes();
        var (start, end) = (field.CaretBoxAt(field.SelectionStart), field.CaretBoxAt(field.SelectionEnd));
        Assert.True(start.X > end.X);
        Assert.Equal(start.Right, handles[0].X, 0.5f);
        Assert.Equal(end.X, handles[1].Right, 0.5f);
    }

    [Fact]
    public void AComboBox_ItsButtonAndItsList() => MirrorCheck.Same(
        () => Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(
            new ComboBoxElement { Placeholder = "Any branch", ShowsDropButton = true, History = ["main", "release", "feature"] }.Width(200)),
        hand =>
        {
            hand.Look("as built");
            hand.Click(205, 30);
            hand.Press(KeyCode.Down);
            hand.Look("open");
        });

    [Fact]
    public void TheCommandPalette() => MirrorCheck.Same(
        () => Box.New().Width(600).Height(400),
        hand =>
        {
            var palette = new CommandPalette(() =>
            [
                new PaletteCommand("Open a file", () => { }) { Group = "Files", Keys = "Ctrl+O", Detail = "From this folder" },
                new PaletteCommand("Close every tab", () => { }) { Group = "Tabs" },
            ]) { Footer = "Files and commands", SearchIcon = () => Box.New().Size(12, 12).Background(Color.Gray) };
            palette.Open(hand.Window.Window);
            hand.Look("open");
            hand.Press(KeyCode.Down);
            hand.Look("the next", palette.SelectedIndex);
        }, width: 600, height: 400);

    [Fact]
    public void AFieldWithALabelAHintAndAnError() => MirrorCheck.Same(
        () => Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(
            Field.New("Email address", TextInput.New("").PlaceholderText("you@example.com")).Required().Hint("Used only to sign in").Width(240),
            Field.New(Checkbox.New(false, "I agree")).Error("Needed to go on")),
        hand => hand.Look("as built"));
}
