using System.Globalization;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;
using HultUI.Core.Styling;
using Xunit;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI.Headless.Tests;

/// <summary>
/// Touch text editing (docs/design/SOFT-KEYBOARD.md §4): a long press or a double tap selects a
/// word and shows two handles and the edit bar; a handle's drag moves its end; a tap shows the
/// insertion handle for a while; a tap elsewhere, typing or the mouse put them away; a pan still
/// scrolls and keeps the selection. For the text input, the text area and the rich text editor.
/// </summary>
public sealed class TouchTextEditingTests
{
    private const string Words = "alpha bravo charlie";   // bravo is 6..11, charlie 12..19

    private static (HeadlessSession Session, TextInputElement Field, ButtonElement Other) Started()
    {
        var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        var other = Button.New("Elsewhere");
        // The button well below the field: the edit bar opens under a field this near the top,
        // and a tap on the button must not land on it.
        session.Window.SetRoot(Flex.Column(gap: 120).Padding(20).Children(field, other));
        session.PumpFrame();
        return (session, field, other);
    }

    private static Window W(HeadlessSession s) => s.Window.Window;

    /// <summary>Where character <paramref name="index"/> of the field's text is, in the window: the
    /// middle of the caret before it, as the field lays it out. Read with the field's selection
    /// set and then put back.</summary>
    private static Point AtIndex(HeadlessSession session, Element field, int index)
    {
        var text = (ITouchTextEditing)field;
        switch (field)
        {
            case TextInputElement input:
            {
                // TextInput has no selection setter: the keyboard moves its caret.
                input.Focus();
                session.Window.PressKey(KeyCode.Home);
                for (int i = 0; i < index; i++) session.Window.PressKey(KeyCode.Right);
                break;
            }
            case TextAreaElement area: area.Select(index, index); break;
        }
        session.PumpFrame();
        var (_, caret) = text.TouchCaretBoxes()!.Value;
        var box = field.WindowBorderBox;
        var laid = field.Layout.AbsoluteBorderBox;
        return new Point(caret.X + box.X - laid.X, caret.Y + caret.Height / 2 + box.Y - laid.Y);
    }

    private static void LongPressAt(HeadlessSession session, Point at)
    {
        session.Window.TouchDown(1, at.X, at.Y);
        session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
        session.Window.TouchUp(1);
        session.PumpFrame();
    }

    private static Point Centre(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    private static List<string> BarLabels(HeadlessSession session) =>
        W(session).TouchEditBar is { } bar
            ? bar.Children.Select(b => b.Children.OfType<TextElement>().Single().Content).ToList()
            : [];

    private static void TapBarItem(HeadlessSession session, string label)
    {
        var bar = W(session).TouchEditBar ?? throw new InvalidOperationException("no edit bar");
        var item = bar.Children.Single(b => b.Children.OfType<TextElement>().Single().Content == label);
        var c = Centre(item.WindowBorderBox);
        session.Window.Tap(c.X, c.Y);
        session.PumpFrame();
    }

    /// <summary>A long press on "bravo", with the frame after it pumped.</summary>
    private static void SelectBravo(HeadlessSession session, TextInputElement field)
    {
        var at = AtIndex(session, field, 8);
        LongPressAt(session, at);
    }

    // ──── Selecting ────

    [Fact]
    public void ALongPressOnAWord_SelectsIt_WithTwoHandlesAndTheEditBar_AndNoContextMenu()
    {
        var (session, field, _) = Started();
        using var _s = session;

        SelectBravo(session, field);

        Assert.Equal("bravo", field.SelectedText);
        Assert.Same(field, W(session).FocusedElement);
        Assert.Equal(2, W(session).TouchHandleCount);
        Assert.Equal(["Cut", "Copy", "Select All"], BarLabels(session));   // nothing on the clipboard: no Paste
        Assert.Empty(session.Window.OverlayContents.OfType<ContextMenuElement>());
    }

    [Fact]
    public void TheHandles_SitUnderTheSelectionsEnds_AndAreDrawnInThePrimaryColour()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var start = AtIndex(session, field, 6);
        var end = AtIndex(session, field, 11);
        SelectBravo(session, field);

        var boxes = W(session).TouchHandleBoxes();

        Assert.Equal(2, boxes.Count);
        Assert.Equal(start.X, boxes[0].Right, 1f);    // the start's square corner on its caret
        Assert.Equal(end.X, boxes[1].X, 2f);          // the end's, past the caret's width
        Assert.True(boxes[0].Y > start.Y && boxes[1].Y > end.Y, "the handles hang below the line");
        using var image = session.Window.CapturePixels();
        using var bitmap = SkiaSharp.SKBitmap.FromImage(image);
        var c = Centre(boxes[1]);
        var pixel = bitmap.GetPixel((int)c.X, (int)c.Y);
        var primary = session.Application.Theme.Primary;
        Assert.Equal((primary.R, primary.G, primary.B), (pixel.Red, pixel.Green, pixel.Blue));
    }

    [Fact]
    public void ADoubleTap_SelectsTheWord_WithHandlesAndTheBar()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var at = AtIndex(session, field, 8);

        session.Window.Tap(at.X, at.Y);
        session.PumpFrame(TimeSpan.FromMilliseconds(100));
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();

        Assert.Equal("bravo", field.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        Assert.NotNull(W(session).TouchEditBar);
    }

    // ──── The bar ────

    [Fact]
    public void TheBarsCopy_CopiesTheWord_KeepsTheFocusAndSelection_AndPutsTheHandlesAway()
    {
        var (session, field, _) = Started();
        using var _s = session;
        SelectBravo(session, field);

        TapBarItem(session, "Copy");

        Assert.Equal("bravo", session.Window.Clipboard.Text);
        Assert.Same(field, W(session).FocusedElement);
        Assert.Equal("bravo", field.SelectedText);
        Assert.Equal(0, W(session).TouchHandleCount);
        Assert.Null(W(session).TouchEditBar);
    }

    [Fact]
    public void TheBarsSelectAll_SelectsEverything_AndShowsTheHandlesAgain()
    {
        var (session, field, _) = Started();
        using var _s = session;
        SelectBravo(session, field);

        TapBarItem(session, "Select All");

        Assert.Equal(Words, field.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        Assert.NotNull(W(session).TouchEditBar);
    }

    [Fact]
    public void TheBarsCut_TakesTheWordOut()
    {
        var (session, field, _) = Started();
        using var _s = session;
        SelectBravo(session, field);

        TapBarItem(session, "Cut");

        Assert.Equal("alpha  charlie", field.Text);
        Assert.Equal("bravo", session.Window.Clipboard.Text);
        Assert.Equal(0, W(session).TouchHandleCount);
    }

    [Fact]
    public void TheBar_SitsAboveTheSelection()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        session.Window.SetRoot(Flex.Column().Padding(new Thickness(150, 20, 20, 20)).Children(field));
        session.PumpFrame();
        SelectBravo(session, field);

        var bar = W(session).TouchEditBar!;
        session.PumpFrame();

        Assert.True(bar.WindowBorderBox.Bottom <= field.WindowContentBox.Y + 1,
            $"the bar ends at {bar.WindowBorderBox.Bottom}, over the field's text at {field.WindowContentBox.Y}");
    }

    [Fact]
    public void TheBar_GoesBelowTheHandles_WhereThereIsNoRoomAbove()
    {
        var (session, field, _) = Started();   // the field 20 from the window's top
        using var _s = session;
        SelectBravo(session, field);

        var bar = W(session).TouchEditBar!;
        session.PumpFrame();

        var handle = W(session).TouchHandleBoxes()[1];
        Assert.True(bar.WindowBorderBox.Y >= handle.Bottom, $"the bar starts at {bar.WindowBorderBox.Y}, over the handle to {handle.Bottom}");
    }

    // ──── The handles ────

    [Fact]
    public void DraggingTheEndHandle_ExtendsTheSelection_AndTheBarComesBack()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var to = AtIndex(session, field, Words.Length);
        SelectBravo(session, field);
        var handle = Centre(W(session).TouchHandleBoxes()[1]);
        var endCaret = AtIndexOfSelectionEnd(session, field);

        session.Window.TouchDown(1, handle.X, handle.Y);
        Assert.Null(W(session).TouchEditBar);   // put away while the handle moves
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.TouchMove(1, handle.X + (to.X - endCaret.X + 4) * i / 5f, handle.Y);
        }
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("bravo charlie", field.SelectedText);
        Assert.NotNull(W(session).TouchEditBar);
        Assert.Empty(session.Window.OverlayContents.OfType<ContextMenuElement>());
    }

    /// <summary>The selection's end caret, in the window, without moving the selection.</summary>
    private static Point AtIndexOfSelectionEnd(HeadlessSession session, Element field)
    {
        var (_, caret) = ((ITouchTextEditing)field).TouchCaretBoxes()!.Value;
        var box = field.WindowBorderBox;
        var laid = field.Layout.AbsoluteBorderBox;
        return new Point(caret.X + box.X - laid.X, caret.Y + caret.Height / 2 + box.Y - laid.Y);
    }

    [Fact]
    public void DraggingTheStartHandle_MovesTheStart()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var to = AtIndex(session, field, 0);
        SelectBravo(session, field);
        var handle = Centre(W(session).TouchHandleBoxes()[0]);
        var startCaret = AtIndex(session, field, 6);
        SelectBravo(session, field);

        session.Window.TouchDown(1, handle.X, handle.Y);
        session.Window.TouchMove(1, handle.X - 20, handle.Y);
        session.Window.TouchMove(1, handle.X + (to.X - startCaret.X) - 2, handle.Y);
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("alpha bravo", field.SelectedText);
    }

    [Fact]
    public void AHandle_NeverCollapsesTheSelection()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var start = AtIndex(session, field, 6);
        SelectBravo(session, field);
        var handle = Centre(W(session).TouchHandleBoxes()[1]);
        var endCaret = AtIndexOfSelectionEnd(session, field);

        session.Window.TouchDown(1, handle.X, handle.Y);
        session.Window.TouchMove(1, handle.X - 20, handle.Y);
        session.Window.TouchMove(1, handle.X - (endCaret.X - start.X), handle.Y);   // onto the start
        session.PumpFrame();

        Assert.True(field.HasSelection, "a handle dragged onto the other end keeps a selection");
        Assert.Equal(2, W(session).TouchHandleCount);
        session.Window.TouchUp(1);
    }

    [Fact]
    public void ATap_PlacesTheCaret_AndShowsTheInsertionHandle_ForAWhile()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var at = AtIndex(session, field, 8);
        session.Window.PressKey(KeyCode.End);

        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();

        Assert.False(field.HasSelection);
        Assert.Equal(8, field.SelectionStart);
        Assert.Equal(1, W(session).TouchHandleCount);
        Assert.Null(W(session).TouchEditBar);

        session.PumpFrame(TimeSpan.FromSeconds(4.5));

        Assert.Equal(0, W(session).TouchHandleCount);
    }

    [Fact]
    public void ATapOnTheInsertionHandle_OffersPasteAndSelectAll()
    {
        var (session, field, _) = Started();
        using var _s = session;
        session.Window.Clipboard.Text = "pasted";
        var at = AtIndex(session, field, 8);
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        var handle = Centre(Assert.Single(W(session).TouchHandleBoxes()));

        session.Window.Tap(handle.X, handle.Y);
        session.PumpFrame();

        Assert.Equal(["Paste", "Select All"], BarLabels(session));
        TapBarItem(session, "Paste");
        Assert.Equal("alpha brpastedavo charlie", field.Text);
    }

    /// <summary>A long press past the text's end puts the caret there with the bar for Paste, as an
    /// Android EditText does; on the last word it still selects it. It selected the last word, and
    /// nothing could be pasted after it (a Galaxy S25).</summary>
    [Fact]
    public void ALongPressPastTheTextsEnd_PutsTheCaretThere_AndOffersPaste()
    {
        var (session, field, _) = Started();
        using var _s = session;
        session.Window.Clipboard.Text = "!";
        var end = AtIndex(session, field, Words.Length);

        LongPressAt(session, new Point(end.X + 30, end.Y));

        Assert.Equal("", field.SelectedText);
        Assert.Equal(Words.Length, field.CursorPosition);
        Assert.Equal(1, W(session).TouchHandleCount);
        Assert.Equal(["Paste", "Select All"], BarLabels(session));
        TapBarItem(session, "Paste");
        Assert.Equal(Words + "!", field.Text);

        LongPressAt(session, AtIndex(session, field, 15));
        Assert.Equal("charlie", field.SelectedText);
    }

    [Fact]
    public void InATextArea_ALongPressPastALinesEndOrBelowTheText_PutsTheCaretThere()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var area = TextArea.New(Words + "\nsecond line").Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(area));
        session.PumpFrame();
        session.Window.Clipboard.Text = "!";
        area.Focus();
        var firstEnd = AtIndex(session, area, Words.Length);
        var lastEnd = AtIndex(session, area, area.Text.Length);

        LongPressAt(session, new Point(firstEnd.X + 30, firstEnd.Y));
        Assert.Equal("", area.SelectedText);
        Assert.Equal(["Paste", "Select All"], BarLabels(session));
        TapBarItem(session, "Paste");
        Assert.Equal(Words + "!\nsecond line", area.Text);

        LongPressAt(session, new Point(lastEnd.X - 20, lastEnd.Y + 40));   // under the last line
        Assert.Equal("", area.SelectedText);
        Assert.Equal(1, W(session).TouchHandleCount);

        LongPressAt(session, AtIndex(session, area, area.Text.Length - 2));
        Assert.Equal("line", area.SelectedText);
    }

    [Fact]
    public void InTheRichTextEditor_ALongPressPastTheTextsEnd_PutsTheCaretThere()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var editor = RichTextEditor.New().Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(editor));
        session.PumpFrame();
        editor.Focus();
        session.Window.TypeText(Words);
        session.PumpFrame();
        var end = AtIndexOfSelectionEnd(session, editor);

        LongPressAt(session, new Point(end.X + 30, end.Y));

        Assert.Equal("", editor.State.SelectedText);
        Assert.Equal(1, W(session).TouchHandleCount);
        Assert.Contains("Select All", BarLabels(session));
    }

    /// <summary>A finger dragged sideways on the focused field moves its caret and selects nothing,
    /// as Android's cursor drag from anywhere; the insertion handle shows after. It selected, as a
    /// mouse's drag does (a Galaxy S25).</summary>
    [Fact]
    public void ASidewaysDragOnTheFocusedField_MovesTheCaret_AndSelectsNothing()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var from = AtIndex(session, field, 2);
        var to = AtIndex(session, field, 15);

        session.Window.TouchDown(1, from.X, from.Y);
        // Inside the touch slop first, as a finger starts: the field alone hears it.
        session.Window.TouchMove(1, from.X + PointerState.TouchSlop - 1, from.Y);
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.TouchMove(1, from.X + (to.X - from.X) * i / 5f, from.Y);
        }
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("", field.SelectedText);
        Assert.Equal(15, field.CursorPosition);
        Assert.Equal(1, W(session).TouchHandleCount);
    }

    /// <summary>After a long press selects a word, the finger, still down, grows the selection a
    /// word at a time either way, as Android's does; the bar comes back at the lift. It stayed the
    /// one word (a Galaxy S25).</summary>
    [Fact]
    public void AfterALongPress_MovingTheFinger_GrowsTheSelectionAWordAtATime()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var bravo = AtIndex(session, field, 8);
        var charlie = AtIndex(session, field, 15);
        var alpha = AtIndex(session, field, 2);

        session.Window.TouchDown(1, bravo.X, bravo.Y);
        session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
        Assert.Equal("bravo", field.SelectedText);
        session.Window.TouchMove(1, charlie.X, charlie.Y);
        session.PumpFrame();
        Assert.Equal("bravo charlie", field.SelectedText);
        Assert.Null(W(session).TouchEditBar);   // away while it changes
        session.Window.TouchMove(1, alpha.X, alpha.Y);
        session.PumpFrame();
        Assert.Equal("alpha bravo", field.SelectedText);
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("alpha bravo", field.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        Assert.Contains("Copy", BarLabels(session));
    }

    [Fact]
    public void InATextArea_ASidewaysDragMovesTheCaret_AndALongPressDragGrowsByWords()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var area = TextArea.New(Words + "\nsecond line").Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(area));
        session.PumpFrame();
        area.Focus();
        var from = AtIndex(session, area, 2);
        var to = AtIndex(session, area, 15);

        session.Window.TouchDown(1, from.X, from.Y);
        session.Window.TouchMove(1, from.X + PointerState.TouchSlop - 1, from.Y);
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.TouchMove(1, from.X + (to.X - from.X) * i / 5f, from.Y);
        }
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Equal("", area.SelectedText);
        Assert.Equal(15, area.CursorPosition);

        var bravo = AtIndex(session, area, 8);
        var second = AtIndex(session, area, Words.Length + 3);
        session.Window.TouchDown(1, bravo.X, bravo.Y);
        session.PumpFrame(TimeSpan.FromSeconds(HultUI.Window.LongPressSeconds + 0.1));
        session.Window.TouchMove(1, second.X, second.Y);
        session.PumpFrame();
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Equal("bravo charlie\nsecond", area.SelectedText);
    }

    [Fact]
    public void InTheRichTextEditor_ASidewaysDragMovesTheCaret_AndSelectsNothing()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var editor = RichTextEditor.New().Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(editor));
        session.PumpFrame();
        editor.Focus();
        session.Window.TypeText(Words);
        session.PumpFrame();
        var to = AtIndexOfSelectionEnd(session, editor);   // the end: 19
        session.Window.PressKey(KeyCode.Home);
        for (int i = 0; i < 2; i++) session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        var from = AtIndexOfSelectionEnd(session, editor);

        session.Window.TouchDown(1, from.X, from.Y);
        session.Window.TouchMove(1, from.X + PointerState.TouchSlop - 1, from.Y);
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.TouchMove(1, from.X + (to.X - from.X) * i / 5f, from.Y);
        }
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("", editor.State.SelectedText);
        Assert.Equal(Words.Length, editor.State.Selection.Focus.Offset);
    }

    [Fact]
    public void DraggingTheInsertionHandle_MovesTheCaret()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var to = AtIndex(session, field, 2);
        var at = AtIndex(session, field, 8);
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        var handle = Centre(Assert.Single(W(session).TouchHandleBoxes()));

        session.Window.TouchDown(1, handle.X, handle.Y);
        session.Window.TouchMove(1, handle.X - 20, handle.Y);
        session.Window.TouchMove(1, handle.X - (at.X - to.X), handle.Y);
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.False(field.HasSelection);
        Assert.Equal(2, field.SelectionStart);
        Assert.Equal(1, W(session).TouchHandleCount);   // shown again for a while
    }

    // ──── Putting them away ────

    [Fact]
    public void ATapElsewhere_PutsTheHandlesAndTheBarAway()
    {
        var (session, field, other) = Started();
        using var _s = session;
        SelectBravo(session, field);

        // The tap has to miss the bar, which opens below a field this near the top. With the
        // button just under it, a font a little wider (Linux's) put the bar's Select all where the
        // tap went, and the handles came back for the whole text.
        var bar = W(session).TouchEditBar!.WindowBorderBox;
        var tap = Centre(other.WindowBorderBox);
        Assert.False(bar.Contains(tap), $"the tap at {tap} is on the bar {bar}");
        session.Window.Tap(other);
        session.PumpFrame();

        Assert.Equal(0, W(session).TouchHandleCount);
        Assert.Null(W(session).TouchEditBar);
    }

    [Fact]
    public void Typing_PutsThemAway()
    {
        var (session, field, _) = Started();
        using var _s = session;
        SelectBravo(session, field);

        session.Window.TypeText("x");
        session.PumpFrame();

        Assert.Equal("alpha x charlie", field.Text);
        Assert.Equal(0, W(session).TouchHandleCount);
        Assert.Null(W(session).TouchEditBar);
    }

    [Fact]
    public void Typing_PutsTheInsertionHandleAway()
    {
        var (session, field, _) = Started();
        using var _s = session;
        var at = AtIndex(session, field, 8);
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(1, W(session).TouchHandleCount);

        session.Window.TypeText("x");
        session.PumpFrame();

        Assert.Equal(0, W(session).TouchHandleCount);
    }

    [Fact]
    public void TheMouse_PutsThemAway_AndARightClickStillOpensTheContextMenu()
    {
        var (session, field, _) = Started();
        using var _s = session;
        SelectBravo(session, field);

        session.Window.Click(field, MouseButton.Right);
        session.PumpFrame();

        Assert.Equal(0, W(session).TouchHandleCount);
        Assert.Single(session.Window.OverlayContents.OfType<ContextMenuElement>());
    }

    [Fact]
    public void APanOnThePage_ScrollsIt_KeepsTheSelectionAndItsHandles_AndTheBarComesBackAfter()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        // Rows above the field, so the scroll leaves it in view.
        var rows = new List<Element> { TextB.New("Top 0").Height(30f).FlexShrink(0), TextB.New("Top 1").Height(30f).FlexShrink(0), TextB.New("Top 2").Height(30f).FlexShrink(0), field };
        for (int i = 0; i < 20; i++) rows.Add(TextB.New($"Row {i}").Height(30f).FlexShrink(0));
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Padding(10).Children(rows.ToArray()));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        session.PumpFrame();
        SelectBravo(session, field);
        var handleBefore = W(session).TouchHandleBoxes()[1];

        session.Window.Swipe(new Point(200, 250), new Point(200, 210), TimeSpan.FromMilliseconds(800));
        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        session.PumpFrame();

        Assert.Equal("bravo", field.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        var handleAfter = W(session).TouchHandleBoxes()[1];
        Assert.Equal(handleBefore.Y - scroll.ScrollOffsetY, handleAfter.Y, 1f);   // they went with the text
        Assert.NotNull(W(session).TouchEditBar);
    }

    // ──── The focus, under a finger on empty space ────

    [Fact]
    public void ATapOnEmptySpace_StillClearsTheFocus_AndStopsTheKeyboard()
    {
        var (session, field, _) = Started();
        using var _s = session;
        session.Window.Tap(field);
        Assert.Same(field, W(session).FocusedElement);

        session.Window.Tap(380, 280);   // the root's empty corner
        session.PumpFrame();

        Assert.Null(W(session).FocusedElement);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void ATapOnABoxThatFocusesAField_LeavesTheFocusThere_AndTheKeyboardUp()
    {
        // The tap's click comes at the release, before the release clears the focus of a press on
        // nothing focusable: a box that set a field's value and focused it (Organizer's examples) had
        // the focus taken away again, and the keyboard with it (a Galaxy S25, 2026-12-13).
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        var command = TextInput.New().Width(320);
        var example = Box.New().Width(120).Height(40).Children(TextB.New("Example"));
        example.OnClick(_ =>
        {
            command.Text = "buy milk";
            command.Focus();
        });
        session.Window.SetRoot(Flex.Column(gap: 40).Padding(20).Children(field, command, example));
        session.PumpFrame();
        session.Window.Tap(field);
        Assert.Same(field, W(session).FocusedElement);

        session.Window.Tap(example);
        session.PumpFrame();

        Assert.Same(command, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal("buy milk", session.Window.TextInputHost.LastSync?.Text);   // the keyboard's copy
    }

    [Fact]
    public void AScrollStartingOnEmptySpace_KeepsTheFocusAndTheKeyboard()
    {
        // A finger on the page under a field is a scroll as often as a tap: the focus, and a
        // phone's keyboard with it, waits for the release to know which.
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        var rows = new List<Element> { field };
        for (int i = 0; i < 20; i++) rows.Add(TextB.New($"Row {i}").Height(30f).FlexShrink(0));
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Padding(10).Children(rows.ToArray()));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        session.PumpFrame();
        session.Window.Tap(field);

        session.Window.Swipe(new Point(200, 250), new Point(200, 200), TimeSpan.FromMilliseconds(800));
        session.PumpFrame();

        Assert.True(scroll.ScrollOffsetY > 20);
        Assert.Same(field, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
    }

    // ──── The focus, under a finger on something focusable (SOFT-KEYBOARD.md §14) ────

    /// <summary>A page that scrolls, with two fields and a button near its top: rows above them, so
    /// a swipe's scroll leaves them in view.</summary>
    private static (HeadlessSession Session, ScrollViewElement Scroll, TextInputElement First, TextInputElement Second, ButtonElement Send) ScrollingForm()
    {
        var session = HeadlessSession.Create(width: 400, height: 300);
        var first = TextInput.New(Words).Width(320);
        var second = TextInput.New("second").Width(320);
        var send = Button.New("Send");
        var rows = new List<Element>();
        for (int i = 0; i < 3; i++) rows.Add(TextB.New($"Top {i}").Height(30f).FlexShrink(0));
        rows.AddRange([first, second, send]);
        for (int i = 0; i < 20; i++) rows.Add(TextB.New($"Row {i}").Height(30f).FlexShrink(0));
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Padding(10).Children(rows.ToArray()));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        session.PumpFrame();
        return (session, scroll, first, second, send);
    }

    /// <summary>An upward swipe from the middle of <paramref name="from"/>, the page following it, and
    /// the time for its fling to stop: a finger that lands on a fling stops it and taps nothing.</summary>
    private static void SwipeUpFrom(HeadlessSession session, Element from)
    {
        var at = Centre(from.WindowBorderBox);
        session.Window.Swipe(at, new Point(at.X, at.Y - 60), TimeSpan.FromMilliseconds(800));
        session.PumpFrame(TimeSpan.FromSeconds(2));
        session.PumpFrame();
    }

    [Fact]
    public void AScrollStartingOnAField_FocusesNothing_AndBringsNoKeyboard()
    {
        // Android focuses a field at the tap's release: a scroll that starts on one takes the press
        // first. Focused at the press, the field brought its keyboard up under every such scroll.
        var (session, scroll, _, second, _) = ScrollingForm();
        using var _s = session;

        SwipeUpFrom(session, second);

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Null(W(session).FocusedElement);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal(0, session.Window.TextInputHost.StartCount);
    }

    [Fact]
    public void AScrollStartingOnAnotherField_LeavesTheFocusAndTheKeyboardWhereTheyWere()
    {
        var (session, scroll, first, second, _) = ScrollingForm();
        using var _s = session;
        session.Window.Tap(first);
        session.PumpFrame();

        SwipeUpFrom(session, second);

        Assert.True(scroll.ScrollOffsetY > 20);
        Assert.Same(first, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void AScrollStartingOnAButton_LeavesTheFieldItsFocusAndItsKeyboard()
    {
        var (session, scroll, first, _, send) = ScrollingForm();
        using var _s = session;
        session.Window.Tap(first);
        session.PumpFrame();

        SwipeUpFrom(session, send);

        Assert.True(scroll.ScrollOffsetY > 20);
        Assert.Same(first, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void AScrollStartingOnTheFocusedField_AsksForNoKeyboardAgain()
    {
        // A press on the focused field asks for its keyboard again (Back put it away); a scroll
        // from there does not, as Android's does not.
        var (session, scroll, first, _, _) = ScrollingForm();
        using var _s = session;
        session.Window.Tap(first);
        session.PumpFrame();
        int starts = session.Window.TextInputHost.StartCount;

        SwipeUpFrom(session, first);

        Assert.True(scroll.ScrollOffsetY > 20);
        Assert.Same(first, W(session).FocusedElement);
        Assert.Equal(starts, session.Window.TextInputHost.StartCount);

        session.Window.Tap(first);   // the tap still does
        session.PumpFrame();
        Assert.Equal(starts + 1, session.Window.TextInputHost.StartCount);
    }

    [Fact]
    public void ATapOnAField_FocusesItAtTheRelease_NotThePress()
    {
        var (session, _, first, _, _) = ScrollingForm();
        using var _s = session;
        var at = Centre(first.WindowBorderBox);

        session.Window.TouchDown(1, at.X, at.Y);
        session.PumpFrame();
        Assert.Null(W(session).FocusedElement);
        Assert.False(session.Window.TextInputHost.IsTextInputActive);

        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Same(first, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
        Assert.Equal(1, W(session).TouchHandleCount);   // and the insertion handle, as before
    }

    [Fact]
    public void APressHandlerThatMovesTheFocus_KeepsItsMove_AtTheTap()
    {
        // The mouse's press focuses, then the press's handlers run: a handler's move wins. The tap's
        // move, made later, must not undo it.
        var (session, _, _, second, send) = ScrollingForm();
        using var _s = session;
        send.OnPointerDown(_ => second.Focus());

        session.Window.Tap(send);
        session.PumpFrame();

        Assert.Same(second, W(session).FocusedElement);
        Assert.True(session.Window.TextInputHost.IsTextInputActive);
    }

    [Fact]
    public void ALongPress_StillFocusesWhatItHeld()
    {
        var (session, _, first, _, send) = ScrollingForm();
        using var _s = session;
        int held = 0;
        send.OnLongPress(_ => held++);
        session.Window.Tap(first);
        session.PumpFrame();

        LongPressAt(session, Centre(send.WindowBorderBox));

        Assert.Equal(1, held);
        Assert.Same(send, W(session).FocusedElement);
    }

    [Fact]
    public void APressThatCapturesThePointer_FocusesAtThePress()
    {
        // No scroll comes of a press a handler captured: its focus moves at once, as the mouse's does.
        var (session, _, first, _, send) = ScrollingForm();
        using var _s = session;
        send.OnPointerDown(e => e.CapturePointer());
        session.Window.Tap(first);
        session.PumpFrame();
        var at = Centre(send.WindowBorderBox);

        session.Window.TouchDown(1, at.X, at.Y);
        session.PumpFrame();
        Assert.Same(send, W(session).FocusedElement);

        session.Window.TouchMove(1, at.X, at.Y - 60);
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Same(send, W(session).FocusedElement);
    }

    // ──── Controls that focused themselves at a press ────

    /// <summary>A page that scrolls with a focused field at its top and <paramref name="control"/>
    /// under it.</summary>
    private static (HeadlessSession Session, ScrollViewElement Scroll, TextInputElement Field) PageWith(Element control)
    {
        var session = HeadlessSession.Create(width: 400, height: 300);
        var field = TextInput.New(Words).Width(320);
        var rows = new List<Element>();
        for (int i = 0; i < 3; i++) rows.Add(TextB.New($"Top {i}").Height(30f).FlexShrink(0));
        rows.AddRange([field, control]);
        for (int i = 0; i < 20; i++) rows.Add(TextB.New($"Row {i}").Height(30f).FlexShrink(0));
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Padding(10).Children(rows.ToArray()));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        session.PumpFrame();
        session.Window.Tap(field);
        session.PumpFrame(TimeSpan.FromSeconds(5));   // the tap's insertion handle goes, out of a finger's way
        session.PumpFrame();
        return (session, scroll, field);
    }

    public static TheoryData<string> SelfFocusingControls => ["time", "number", "slider", "calendar"];

    private static Element MakeControl(string kind) => kind switch
    {
        "time" => TimePicker.New(new TimeOnly(10, 30)).Width(200),
        "number" => NumericUpDown.New(5, 0, 10).Width(Dimension.Px(160)),
        "slider" => Slider.New(50).Width(300),
        _ => MonthCalendar.New(new DateOnly(2026, 12, 14)),
    };

    [Theory]
    [MemberData(nameof(SelfFocusingControls))]
    public void AScrollStartingOnAControl_LeavesTheFieldItsFocusAndItsKeyboard(string kind)
    {
        // The time picker and the number box want the digits keyboard: a scroll that started on one
        // focused it at the press and brought the keyboard up for it.
        var control = MakeControl(kind);
        var (session, scroll, field) = PageWith(control);
        using var _s = session;
        // On the control's left part: the number box's buttons are on its right.
        var box = control.WindowBorderBox;
        var at = new Point(box.X + 12, box.Y + Math.Min(box.Height / 2, 20));

        session.Window.Swipe(at, new Point(at.X, at.Y - 60), TimeSpan.FromMilliseconds(800));
        session.PumpFrame(TimeSpan.FromSeconds(2));
        session.PumpFrame();

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Same(field, W(session).FocusedElement);
        Assert.Equal(TextInputKind.Text, session.Window.TextInputHost.Kind);
    }

    [Theory]
    [MemberData(nameof(SelfFocusingControls))]
    public void ATapOnAControl_StillFocusesIt(string kind)
    {
        var control = MakeControl(kind);
        var (session, _, _) = PageWith(control);
        using var _s = session;
        var box = control.WindowBorderBox;

        session.Window.Tap(box.X + 12, box.Y + Math.Min(box.Height / 2, 20));
        session.PumpFrame();

        Assert.Same(control, W(session).FocusedElement);
    }

    [Fact]
    public void ASidewaysDragOfASlider_FocusesIt()
    {
        var slider = Slider.New(50).Width(300);
        var (session, _, _) = PageWith(slider);
        using var _s = session;
        var at = Centre(slider.WindowBorderBox);

        session.Window.Swipe(at, new Point(at.X + 80, at.Y), TimeSpan.FromMilliseconds(400));
        session.PumpFrame();

        Assert.True(slider.Value > 50, $"the thumb moved to {slider.Value}");
        Assert.Same(slider, W(session).FocusedElement);
    }

    // ──── Controls that acted at a press (SOFT-KEYBOARD.md §15) ────

    /// <summary>An upward swipe from <paramref name="at"/>, the page following it, and the time for its
    /// fling to stop: a finger that lands on a fling stops it and taps nothing.</summary>
    private static void SwipeUpFrom(HeadlessSession session, Point at)
    {
        session.Window.Swipe(at, new Point(at.X, at.Y - 60), TimeSpan.FromMilliseconds(800));
        session.PumpFrame(TimeSpan.FromSeconds(2));
        session.PumpFrame();
    }

    [Fact]
    public void AScrollStartingOnTheAmPmItIsOn_LeavesIt_AndATapStillSwingsIt()
    {
        // A finger's tap on the AM/PM segment the time picker is on swings it; its press did, so a
        // scroll that started there swung it too.
        var picker = TimePicker.New(new TimeOnly(14, 30));
        picker.Culture = CultureInfo.InvariantCulture;
        picker.Use12Hour = true;
        var (session, scroll, _) = PageWith(picker);
        using var _s = session;
        Point AmPm() { var b = picker.WindowBorderBox; return new Point(b.Right - 8, b.Y + b.Height / 2); }
        var at = AmPm();
        session.Window.Tap(at.X, at.Y);   // onto the AM/PM segment
        session.PumpFrame();
        Assert.Equal(TimePickerElement.Segment.Meridiem, picker.ActiveSegment);
        Assert.Equal(new TimeOnly(14, 30), picker.Value);   // a tap that picks the segment swings nothing

        SwipeUpFrom(session, AmPm());

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Equal(new TimeOnly(14, 30), picker.Value);
        at = AmPm();
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(new TimeOnly(2, 30), picker.Value);
    }

    /// <summary>The number box's up button, in the window.</summary>
    private static Point UpButtonOf(Element box)
    {
        var b = box.WindowBorderBox;
        return new Point(b.Right - 8, b.Y + b.Height * 0.25f);
    }

    [Fact]
    public void AScrollStartingOnTheNumberBoxsButton_StepsNothing_AndATapStepsOnce()
    {
        var box = NumericUpDown.New(5, 0, 100).Width(Dimension.Px(160));
        int changes = 0;
        box.Changed(_ => changes++);
        var (session, scroll, _) = PageWith(box);
        using var _s = session;

        SwipeUpFrom(session, UpButtonOf(box));

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Equal(5, box.Value);
        Assert.Equal(0, changes);
        var at = UpButtonOf(box);
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame(TimeSpan.FromSeconds(1));   // a tap starts no repeat
        Assert.Equal(6, box.Value);
        Assert.Same(box, W(session).FocusedElement);
    }

    [Fact]
    public void AFingerHeldOnTheNumberBoxsButton_StepsAndRepeats_AndItsLiftStepsNoMore()
    {
        // Held still past the repeat's delay, the press is no scroll: it steps, and repeats, as a
        // mouse's held press does from the start.
        var box = NumericUpDown.New(5, 0, 100).Width(Dimension.Px(160));
        var (session, _, _) = PageWith(box);
        using var _s = session;
        var at = UpButtonOf(box);

        session.Window.TouchDown(1, at.X, at.Y);
        session.PumpFrame(TimeSpan.FromSeconds(0.2));
        Assert.Equal(5, box.Value);   // not yet: it may be a scroll starting
        session.PumpFrame(TimeSpan.FromSeconds(0.5));
        double held = box.Value;
        Assert.True(held > 6, $"held, it stepped to {held}");
        session.Window.TouchUp(1);
        session.PumpFrame(TimeSpan.FromSeconds(1));

        Assert.Equal(held, box.Value);
    }

    [Fact]
    public void AScrollStartingOnTheDatePicker_LeavesItsCalendarClosed_AndATapOpensIt()
    {
        var picker = DatePicker.New(new DateOnly(2026, 12, 14)).Width(200);
        var (session, scroll, _) = PageWith(picker);
        using var _s = session;

        SwipeUpFrom(session, Centre(picker.WindowBorderBox));

        // Opened at the press, the calendar took the page's scroll as well.
        Assert.False(picker.IsOpen);
        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        session.Window.Tap(picker);
        session.PumpFrame();
        Assert.True(picker.IsOpen);
        Assert.Same(picker, W(session).FocusedElement);

        session.Window.Tap(picker);   // the press closes it, and the tap opens nothing again
        session.PumpFrame();
        Assert.False(picker.IsOpen);
    }

    /// <summary>A day in the month calendar's first week, and the middle of its next-month arrow: the
    /// grid is centred in the calendar, as its default theme lays it out.</summary>
    private static (Point Day, Point NextMonth) CalendarSpots(Element calendar)
    {
        var theme = new CalendarTheme();
        var b = calendar.WindowBorderBox;
        float gridWidth = 7 * theme.CellWidth;
        float left = theme.Padding.Left + Math.Max(0f, b.Width - theme.Padding.Left - theme.Padding.Right - gridWidth) / 2f;
        float headerY = b.Y + theme.Padding.Top + theme.HeaderHeight / 2f;
        var day = new Point(b.X + b.Width / 2f, headerY + theme.HeaderHeight / 2f + theme.WeekdayHeight + 12f);
        return (day, new Point(b.X + left + gridWidth - theme.CellWidth / 2f, headerY));
    }

    [Fact]
    public void AScrollStartingOnACalendarsDay_PicksNothing_AndATapPicksIt()
    {
        var calendar = MonthCalendar.New(new DateOnly(2026, 12, 14));
        var (session, scroll, _) = PageWith(calendar);
        using var _s = session;

        SwipeUpFrom(session, CalendarSpots(calendar).Day);

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Equal(new DateOnly(2026, 12, 14), calendar.SelectedDate);
        var day = CalendarSpots(calendar).Day;
        session.Window.Tap(day.X, day.Y);
        session.PumpFrame();
        Assert.NotNull(calendar.SelectedDate);   // a day of the first week: not the 14th
        Assert.True(calendar.SelectedDate!.Value.Day < 8 || calendar.SelectedDate.Value.Month == 11,
            $"the tap picked {calendar.SelectedDate}");
    }

    [Fact]
    public void AScrollStartingOnACalendarsMonthArrow_TurnsNothing_AndATapTurnsIt()
    {
        var calendar = MonthCalendar.New(new DateOnly(2026, 12, 14));
        var (session, scroll, _) = PageWith(calendar);
        using var _s = session;
        Assert.Equal(new DateOnly(2026, 12, 1), calendar.DisplayMonth);

        SwipeUpFrom(session, CalendarSpots(calendar).NextMonth);

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Equal(new DateOnly(2026, 12, 1), calendar.DisplayMonth);
        var arrow = CalendarSpots(calendar).NextMonth;
        session.Window.Tap(arrow.X, arrow.Y);
        session.PumpFrame();
        Assert.Equal(new DateOnly(2027, 1, 1), calendar.DisplayMonth);
    }

    [Fact]
    public void AScrollStartingOnTheComboBoxsChevron_LeavesItsListShut_AndATapOpensIt()
    {
        var combo = ComboBox.New("").Width(200);
        combo.History = ["alpha", "bravo"];
        var (session, scroll, _) = PageWith(combo);
        using var _s = session;
        Point Chevron() { var b = combo.WindowBorderBox; return new Point(b.Right - 10, b.Y + b.Height / 2); }

        SwipeUpFrom(session, Chevron());

        Assert.False(combo.IsOpen);
        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        var at = Chevron();
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.True(combo.IsOpen);
    }

    /// <summary>A finger pressed at <paramref name="at"/>, slid <paramref name="dx"/> sideways and
    /// lifted there.</summary>
    private static void PressSlideAndLift(HeadlessSession session, Point at, float dx)
    {
        session.Window.TouchDown(1, at.X, at.Y);
        session.PumpFrame(TimeSpan.FromMilliseconds(50));
        for (int i = 1; i <= 5; i++)
        {
            session.Window.TouchMove(1, at.X + dx * i / 5f, at.Y);
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
        }
        session.Window.TouchUp(1);
        session.PumpFrame();
    }

    [Fact]
    public void AScrollStartingOnTheDropdown_LeavesItShut_AndItsItemRunsAtTheLiftOnIt()
    {
        var dropdown = Dropdown.New(["One", "Two", "Three"], 0).Width(200);
        var (session, scroll, _) = PageWith(dropdown);
        using var _s = session;

        SwipeUpFrom(session, Centre(dropdown.WindowBorderBox));

        Assert.False(dropdown.IsOpen);
        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        session.Window.Tap(dropdown);
        session.PumpFrame();
        Assert.True(dropdown.IsOpen);

        // A finger that lands on the wrong item slides off it, and nothing is picked.
        Point Three() { var l = dropdown.OpenList!.WindowBorderBox; return new Point(l.X + 20, l.Y + l.Height * 0.85f); }
        var list = dropdown.OpenList!.WindowBorderBox;
        PressSlideAndLift(session, Three(), list.Width + 40);
        Assert.Equal(0, dropdown.SelectedIndex);
        Assert.True(dropdown.IsOpen);

        var three = Three();
        session.Window.Tap(three.X, three.Y);
        session.PumpFrame();
        Assert.Equal(2, dropdown.SelectedIndex);
        Assert.False(dropdown.IsOpen);
    }

    [Fact]
    public void AFingerThatSlidesOffAMenuItem_RunsNothing_AndATapRunsIt()
    {
        var chosen = new List<string>();
        var button = Button.New("Options").ContextMenu(
        [
            new ContextMenuItem { Label = "Rename", Action = () => chosen.Add("rename") },
            new ContextMenuItem { Label = "Delete", Action = () => chosen.Add("delete") },
        ]);
        var (session, _, _) = PageWith(button);
        using var _s = session;
        session.Window.LongPress(button);
        session.PumpFrame(TimeSpan.FromSeconds(1));
        var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Single();
        Point Delete() { var m = menu.WindowBorderBox; return new Point(m.X + 20, m.Y + m.Height * 0.75f); }

        PressSlideAndLift(session, Delete(), menu.WindowBorderBox.Width + 40);
        Assert.Empty(chosen);
        Assert.Contains(menu, session.Window.OverlayContents);

        var at = Delete();
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(["delete"], chosen);
    }

    // The mouse acts at the press, as before: only a finger's press may be a scroll starting.

    /// <summary>The mouse pressed at <paramref name="at"/>, a frame, and <paramref name="atThePress"/>
    /// checked before the release; then the release, a frame, and <paramref name="atTheRelease"/>.</summary>
    private static void MousePressAndRelease(HeadlessSession session, Point at, Action atThePress, Action atTheRelease)
    {
        session.Window.MouseDown(at.X, at.Y);
        session.PumpFrame();
        atThePress();
        session.Window.MouseUp(at.X, at.Y);
        session.PumpFrame();
        atTheRelease();
    }

    /// <summary>A mouse press at <paramref name="at"/>, taken back by letting go at <paramref name="off"/>.</summary>
    private static void MousePressAndSlideOff(HeadlessSession session, Point at, Point off)
    {
        session.Window.MouseDown(at.X, at.Y);
        session.PumpFrame();
        session.Window.MoveMouse(off.X, off.Y);
        session.PumpFrame();
        session.Window.MouseUp(off.X, off.Y);
        session.PumpFrame();
    }

    // A press that chooses acts at the release, and one let go elsewhere chooses nothing (WCAG 2.5.2).
    // Opening a list is no choice: it is at the press, and another press shuts it.

    [Fact]
    public void TheMouse_TurnsACalendarsMonth_AndPicksItsDay_AtTheRelease()
    {
        var calendar = MonthCalendar.New(new DateOnly(2026, 12, 14));
        var (session, _, _) = PageWith(calendar);
        using var _s = session;
        var (december, january) = (new DateOnly(2026, 12, 1), new DateOnly(2027, 1, 1));
        var (day, nextMonth) = CalendarSpots(calendar);
        var first = calendar.SelectedDate;

        MousePressAndSlideOff(session, nextMonth, day);
        Assert.Equal((december, first), (calendar.DisplayMonth, calendar.SelectedDate));
        MousePressAndRelease(session, nextMonth,
            () => Assert.Equal(december, calendar.DisplayMonth),
            () => Assert.Equal(january, calendar.DisplayMonth));

        // Let go on another day: neither is picked.
        MousePressAndSlideOff(session, day, new Point(day.X + new CalendarTheme().CellWidth, day.Y));
        Assert.Equal(first, calendar.SelectedDate);
        MousePressAndRelease(session, day,
            () => Assert.Equal(first, calendar.SelectedDate),
            () => Assert.NotEqual(first, calendar.SelectedDate));
    }

    [Fact]
    public void TheMouse_TakesAComboBoxsRow_AtTheRelease()
    {
        var combo = ComboBox.New("").Width(200);
        combo.History = ["alpha", "bravo"];
        var (session, _, _) = PageWith(combo);
        using var _s = session;
        var b = combo.WindowBorderBox;
        session.Window.Click(b.Right - 10, b.Y + b.Height / 2);
        session.PumpFrame();
        var list = session.Window.OverlayContents.OfType<ComboListElement>().Single().WindowBorderBox;
        var row = new Point(list.X + 20, list.Y + list.Height * 0.75f);

        MousePressAndSlideOff(session, row, new Point(row.X, list.Y + list.Height * 0.25f));
        Assert.Equal((true, "", true), (combo.IsOpen, combo.Text, combo.IsFocused));
        MousePressAndRelease(session, row,
            () => Assert.Equal((true, "", true), (combo.IsOpen, combo.Text, combo.IsFocused)),
            () => Assert.Equal((false, "bravo", true), (combo.IsOpen, combo.Text, combo.IsFocused)));
    }

    [Fact]
    public void TheMouse_OpensTheComboBoxsList_AtTheChevronsPress()
    {
        var combo = ComboBox.New("").Width(200);
        combo.History = ["alpha", "bravo"];
        var (session, _, _) = PageWith(combo);
        using var _s = session;
        var b = combo.WindowBorderBox;

        MousePressAndRelease(session, new Point(b.Right - 10, b.Y + b.Height / 2),
            () => Assert.True(combo.IsOpen),
            () => Assert.True(combo.IsOpen));   // the release shuts it no more
    }

    [Fact]
    public void TheMouse_OpensTheDropdown_AtThePress_AndPicksItsItem_AtTheRelease()
    {
        var dropdown = Dropdown.New(["One", "Two", "Three"], 0).Width(200);
        var (session, _, _) = PageWith(dropdown);
        using var _s = session;

        MousePressAndRelease(session, Centre(dropdown.WindowBorderBox),
            () => Assert.True(dropdown.IsOpen),
            () => Assert.True(dropdown.IsOpen));   // the release shuts it no more

        var list = dropdown.OpenList!.WindowBorderBox;
        MousePressAndRelease(session, new Point(list.X + 20, list.Y + list.Height * 0.85f),
            () => Assert.Equal((0, true), (dropdown.SelectedIndex, dropdown.IsOpen)),
            () => Assert.Equal((2, false), (dropdown.SelectedIndex, dropdown.IsOpen)));
    }

    [Fact]
    public void TheMouse_RunsAMenuItem_AtTheRelease()
    {
        var chosen = new List<string>();
        var button = Button.New("Options").ContextMenu(
        [
            new ContextMenuItem { Label = "Rename", Action = () => chosen.Add("rename") },
            new ContextMenuItem { Label = "Delete", Action = () => chosen.Add("delete") },
        ]);
        var (session, _, _) = PageWith(button);
        using var _s = session;
        session.Window.Click(button, MouseButton.Right);
        session.PumpFrame();
        var menu = session.Window.OverlayContents.OfType<ContextMenuElement>().Single();
        var m = menu.WindowBorderBox;

        var delete = new Point(m.X + 20, m.Y + m.Height * 0.75f);
        MousePressAndSlideOff(session, delete, new Point(delete.X, m.Y + m.Height * 0.25f));   // another item
        MousePressAndSlideOff(session, delete, new Point(m.Right + 30, delete.Y));             // off the menu
        Assert.Empty(chosen);
        Assert.Single(session.Window.OverlayContents.OfType<ContextMenuElement>());
        // A finger beside the menu, level with the item it pressed: its lift goes to the menu still.
        session.Window.TouchDown(1, delete.X, delete.Y);
        session.Window.TouchMove(1, m.Right + 30, delete.Y);
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Empty(chosen);

        MousePressAndRelease(session, delete,
            () => Assert.Empty(chosen),
            () => Assert.Equal(["delete"], chosen));   // it ran once
    }

    public static TheoryData<string> TextControls => ["input", "area", "rich"];

    private static Element MakeTextControl(string kind) => kind switch
    {
        "input" => TextInput.New(Words).Width(320),
        "area" => TextArea.New(Words).Width(320).Height(60),
        _ => RichTextEditor.New(new RichDocument([RichBlock.Paragraph(Words)])).Width(320).Height(60),
    };

    private static int CaretOf(Element control) => control switch
    {
        TextInputElement input => input.CursorPosition,
        TextAreaElement area => area.CursorPosition,
        RichTextEditorElement rich => rich.State.Selection.Focus.Offset,
        _ => throw new ArgumentException(control.GetType().Name),
    };

    private static string SelectedTextOf(Element control) => control switch
    {
        TextInputElement input => input.SelectedText,
        TextAreaElement area => area.SelectedText,
        RichTextEditorElement rich => rich.State.SelectedText,
        _ => throw new ArgumentException(control.GetType().Name),
    };

    /// <summary>Where character <paramref name="index"/> of the control's text is, from its border
    /// box's corner: the caret is put there to read it.</summary>
    private static Point OffsetOfIndex(HeadlessSession session, Element control, int index)
    {
        switch (control)
        {
            case RichTextEditorElement rich: rich.State.Select(RichSelection.Caret(0, index)); break;
            default: AtIndex(session, control, index); break;
        }
        session.PumpFrame();
        var at = AtIndexOfSelectionEnd(session, control);
        var box = control.WindowBorderBox;
        return new Point(at.X - box.X, at.Y - box.Y);
    }

    private static Point Plus(Rect box, Point offset) => new(box.X + offset.X, box.Y + offset.Y);

    [Theory]
    [MemberData(nameof(TextControls))]
    public void AScrollStartingOnTheFocusedText_LeavesItsCaret_AndATapStillPlacesIt(string kind)
    {
        // A finger's press put the caret under it, so a scroll that started on the focused field
        // moved its caret, and told the keyboard so. Android places it at the tap.
        var control = MakeTextControl(kind);
        var (session, scroll, _) = PageWith(control);
        using var _s = session;
        session.Window.Tap(control);
        session.PumpFrame(TimeSpan.FromSeconds(5));   // the tap's insertion handle goes, out of a finger's way
        session.PumpFrame();
        Assert.Same(control, W(session).FocusedElement);
        var bravo = OffsetOfIndex(session, control, 8);
        session.Window.PressKey(KeyCode.End);
        session.PumpFrame();
        Assert.Equal(Words.Length, CaretOf(control));
        var host = session.Window.TextInputHost;
        int syncs = host.Syncs.Count;

        SwipeUpFrom(session, Plus(control.WindowBorderBox, bravo));

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.Equal(Words.Length, CaretOf(control));
        Assert.Equal(syncs, host.Syncs.Count);
        Assert.Same(control, W(session).FocusedElement);

        var at = Plus(control.WindowBorderBox, bravo);
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal(8, CaretOf(control));
        if (control is IInputMethodText) Assert.Equal(8, host.LastSync?.SelectionEnd);
        Assert.Equal(1, W(session).TouchHandleCount);

        session.PumpFrame(TimeSpan.FromMilliseconds(100));   // a double tap still takes the word
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.Equal("bravo", SelectedTextOf(control));
    }

    [Fact]
    public void ASidewaysDragOnAFieldWithASelection_MovesTheCaretAlone()
    {
        // The press put the caret under the finger, which dropped the selection before the drag
        // moved the caret on. The press leaves it now, as it may be a scroll starting: the drag drops
        // it itself, or it moved the selection's end.
        var (session, field, _) = Started();
        using var _s = session;
        var from = AtIndex(session, field, 2);
        var to = AtIndex(session, field, 5);
        LongPressAt(session, AtIndex(session, field, 15));
        Assert.Equal("charlie", field.SelectedText);

        session.Window.TouchDown(1, from.X, from.Y);
        session.Window.TouchMove(1, from.X + PointerState.TouchSlop - 1, from.Y);
        for (int i = 1; i <= 5; i++)
        {
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.TouchMove(1, from.X + (to.X - from.X) * i / 5f, from.Y);
        }
        session.Window.TouchUp(1);
        session.PumpFrame();

        Assert.Equal("", field.SelectedText);
        Assert.Equal(5, field.CursorPosition);
        Assert.Equal(1, W(session).TouchHandleCount);
    }

    [Fact]
    public void AScrollStartingOnATasksBox_LeavesItUnticked_AndATapTicksIt()
    {
        var editor = RichTextEditor.New(new RichDocument([RichBlock.Of(BlockKind.TaskItem, "do it")])).Width(320).Height(60);
        var (session, scroll, _) = PageWith(editor);
        using var _s = session;
        var indent = session.Application.Theme.RichText.IndentWidth;
        // The box sits in the marker column, centred on the first line.
        Point Box()
        {
            var content = editor.WindowContentBox;
            return new Point(content.X + indent / 2 - 2, content.Y + editor.ResolvedInherited.FontSize * 0.6f);
        }

        SwipeUpFrom(session, Box());

        Assert.True(scroll.ScrollOffsetY > 20, $"the page scrolled {scroll.ScrollOffsetY}");
        Assert.False(editor.Document[0].Checked);
        var at = Box();
        session.Window.Tap(at.X, at.Y);
        session.PumpFrame();
        Assert.True(editor.Document[0].Checked);
    }

    // ──── The other controls ────

    [Fact]
    public void InATextArea_ALongPressSelectsTheWord_AndAHandleExtendsIt()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var area = TextArea.New("first line\nalpha bravo charlie").Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(area));
        session.PumpFrame();
        area.Focus();
        var to = AtIndex(session, area, 11 + Words.Length);
        var at = AtIndex(session, area, 11 + 8);

        LongPressAt(session, at);

        Assert.Equal("bravo", area.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        var handle = Centre(W(session).TouchHandleBoxes()[1]);
        var endCaret = AtIndexOfSelectionEnd(session, area);
        session.Window.TouchDown(1, handle.X, handle.Y);
        session.Window.TouchMove(1, handle.X + 20, handle.Y);
        session.Window.TouchMove(1, handle.X + (to.X - endCaret.X) + 4, handle.Y);
        session.Window.TouchUp(1);
        session.PumpFrame();
        Assert.Equal("bravo charlie", area.SelectedText);
    }

    [Fact]
    public void InTheRichTextEditor_ALongPressSelectsTheWord_WithHandlesAndTheBar()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var editor = RichTextEditor.New().Width(320).Height(120);
        session.Window.SetRoot(Flex.Column().Padding(20).Children(editor));
        session.PumpFrame();
        editor.Focus();
        session.Window.TypeText(Words);
        session.PumpFrame();
        session.Window.PressKey(KeyCode.Home);
        for (int i = 0; i < 8; i++) session.Window.PressKey(KeyCode.Right);
        session.PumpFrame();
        var at = AtIndexOfSelectionEnd(session, editor);

        LongPressAt(session, at);

        Assert.Equal("bravo", editor.State.SelectedText);
        Assert.Equal(2, W(session).TouchHandleCount);
        Assert.Contains("Copy", BarLabels(session));
    }

    [Fact]
    public void AFieldInAScrolledPage_SelectsTheWordUnderTheFinger()
    {
        // The finger is mapped through the area's drawn place: a page scrolled 100 down puts the
        // area's layout 100 below where it is drawn, and which line is under the finger is the
        // height's to say.
        using var session = HeadlessSession.Create(width: 400, height: 300);
        var rows = new List<Element>();
        for (int i = 0; i < 6; i++) rows.Add(TextB.New($"Row {i}").Height(30f).FlexShrink(0));
        var field = TextArea.New("first line\n" + Words).Width(320).Height(80).FlexShrink(0);
        rows.Add(field);
        for (int i = 0; i < 10; i++) rows.Add(TextB.New($"After {i}").Height(30f).FlexShrink(0));
        var scroll = ScrollView.Vertical().FlexGrow(1);
        scroll.Children(Flex.Column(gap: 4).Padding(10).Children(rows.ToArray()));
        session.Window.SetRoot(Flex.Column().Height(Dimension.Percent(100)).Children(scroll));
        session.PumpFrame();
        scroll.ScrollOffsetY = 100;
        session.PumpFrame();
        field.Focus();
        var at = AtIndex(session, field, 11 + 14);   // in "charlie", on the second line

        LongPressAt(session, at);

        Assert.Equal("charlie", field.SelectedText);
        Assert.Equal(100, scroll.ScrollOffsetY, 0.5f);
    }

    [Fact]
    public void AnOnLongPressHandlerAroundAField_StillWins()
    {
        using var session = HeadlessSession.Create(width: 400, height: 300);
        int held = 0;
        var field = TextInput.New(Words).Width(320);
        var row = Box.New().Padding(10).Children(field);
        row.OnLongPress(_ => held++);
        session.Window.SetRoot(Flex.Column().Children(row));
        session.PumpFrame();

        session.Window.LongPress(field);
        session.PumpFrame();

        Assert.Equal(1, held);
        Assert.False(field.HasSelection);
        Assert.Equal(0, W(session).TouchHandleCount);
    }
}
