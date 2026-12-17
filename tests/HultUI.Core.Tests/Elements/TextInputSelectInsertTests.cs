using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Xunit;

namespace HultUI.Core.Tests.Elements;

/// <summary>
/// <see cref="TextInputElement.Select"/> and <see cref="TextInputElement.InsertText"/>: a selection
/// range and an edit made from code, as a rename field selects a name without its extension and an
/// Insert menu types a token. Select clamps and widens to whole surrogate pairs and raises nothing;
/// InsertText is one undo step that raises TextChanged. Both cancel an input method's composition.
/// </summary>
public class TextInputSelectInsertTests
{
    private readonly LayoutEngine _layout = new(new StubMeasureContext());

    private TextInputElement CreateInput(string text, bool focus = true)
    {
        var input = TextInputElement.New(text);
        input.Box.Width = 200;
        input.Box.Height = 32;
        var container = BoxElement.New();
        container.Box.Width = 400;
        container.Box.Height = 400;
        container.AddChild(input);
        StyleResolver.Resolve(container, Theme.Light.ToResolvedStyle());
        _layout.PerformLayout(container, 400, 400);
        if (focus) EventDispatcher.DispatchDirect(new FocusEvent(), input);
        return input;
    }

    [Fact]
    public void Select_SelectsFromAnchorToCaret_AndRaisesNothing()
    {
        var input = CreateInput("report.pdf");
        int changes = 0;
        input.TextChanged = _ => changes++;

        input.Select(0, 6);

        Assert.Equal(0, input.SelectionStart);
        Assert.Equal(6, input.SelectionEnd);
        Assert.Equal(6, input.CursorPosition);
        Assert.Equal("report", input.SelectedText);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void Select_ClampsBothEnds()
    {
        var input = CreateInput("report.pdf");

        input.Select(-3, 100);
        Assert.Equal((0, 10), (input.SelectionStart, input.SelectionEnd));

        input.Select(4, 4);
        Assert.False(input.HasSelection);
        Assert.Equal(4, input.CursorPosition);

        input.Select(1, int.MaxValue);
        Assert.Equal((1, 10), (input.SelectionStart, input.SelectionEnd));
    }

    [Fact]
    public void Select_WithTheCaretBeforeTheAnchor_DrawsTheCaretAtTheLowerEnd()
    {
        var input = CreateInput("hello");

        input.Select(5, 1);

        Assert.Equal(1, input.SelectionStart);
        Assert.Equal(5, input.SelectionEnd);
        Assert.Equal(1, input.CursorPosition);
    }

    [Fact]
    public void Select_WidensOutwardToWholeSurrogatePairs()
    {
        // "a😀b": the pair is at 1..3.
        var input = CreateInput("a😀b");

        input.Select(2, 3);
        Assert.Equal((1, 3), (input.SelectionStart, input.SelectionEnd));
        Assert.Equal(3, input.CursorPosition);

        input.Select(3, 2);
        Assert.Equal((1, 3), (input.SelectionStart, input.SelectionEnd));
        Assert.Equal(1, input.CursorPosition);

        // A caret inside the pair stays a caret, before it, as CursorPosition puts it.
        input.Select(2, 2);
        Assert.False(input.HasSelection);
        Assert.Equal(1, input.CursorPosition);
    }

    [Fact]
    public void Select_EndsTheUndoStep_SoTypingOverItUndoesBackToTheSelection()
    {
        var input = CreateInput("report.pdf");
        input.Select(0, 6);

        EventDispatcher.Dispatch(new TextInputEvent { Text = "x" }, input);
        Assert.Equal("x.pdf", input.Text);

        Assert.True(input.Undo());
        Assert.Equal("report.pdf", input.Text);
        Assert.Equal("report", input.SelectedText);
        Assert.False(input.CanUndo);
    }

    [Fact]
    public void InsertText_AtTheCaret_IsOneUndoStep_AndRaisesTextChangedOnce()
    {
        var input = CreateInput("abcd");
        input.CursorPosition = 2;
        var changes = new List<string>();
        input.TextChanged = changes.Add;

        input.InsertText("[N]");

        Assert.Equal("ab[N]cd", input.Text);
        Assert.Equal(5, input.CursorPosition);
        Assert.Equal(["ab[N]cd"], changes);
        Assert.True(input.Undo());
        Assert.Equal("abcd", input.Text);
    }

    [Fact]
    public void InsertText_OverASelection_ReplacesIt_AndUndoBringsTheSelectionBack()
    {
        var input = CreateInput("abcd");
        input.Select(1, 3);

        input.InsertText("[N]");

        Assert.Equal("a[N]d", input.Text);
        Assert.Equal(4, input.CursorPosition);
        Assert.True(input.Undo());
        Assert.Equal("abcd", input.Text);
        Assert.Equal("bc", input.SelectedText);
    }

    [Fact]
    public void InsertText_IsNeverMergedWithTyping()
    {
        var input = CreateInput("");
        EventDispatcher.Dispatch(new TextInputEvent { Text = "a" }, input);

        input.InsertText("b");
        EventDispatcher.Dispatch(new TextInputEvent { Text = "c" }, input);

        Assert.Equal("abc", input.Text);
        Assert.True(input.Undo());
        Assert.Equal("ab", input.Text);
        Assert.True(input.Undo());
        Assert.Equal("a", input.Text);
    }

    [Fact]
    public void InsertText_WorksOnAFieldWithoutFocus()
    {
        var input = CreateInput("ab", focus: false);

        input.InsertText("c");

        Assert.Equal("abc", input.Text);
    }

    [Fact]
    public void InsertTextAndSelect_CancelAComposition()
    {
        var input = CreateInput("abc");
        var host = new CountingTextInputHost();
        input.TextInputHost = host;

        EventDispatcher.Dispatch(new TextEditingEvent { Text = "ni" }, input);
        input.InsertText("x");
        Assert.False(input.IsComposing);
        Assert.Equal(1, host.ClearCompositionCalls);

        EventDispatcher.Dispatch(new TextEditingEvent { Text = "ni" }, input);
        input.Select(0, 1);
        Assert.False(input.IsComposing);
        Assert.Equal(2, host.ClearCompositionCalls);
    }

    [Fact]
    public void InsertText_RefusesNull()
    {
        var input = CreateInput("abc");

        Assert.Throws<ArgumentNullException>(() => input.InsertText(null!));
    }

    [Fact]
    public void InsertText_EmptyWithNothingSelected_RaisesNothing_AndRecordsNoStep()
    {
        var input = CreateInput("abc");
        int changes = 0;
        input.TextChanged = _ => changes++;

        input.InsertText("");

        Assert.Equal("abc", input.Text);
        Assert.Equal(0, changes);
        Assert.False(input.CanUndo);
    }

    [Fact]
    public void InsertText_EmptyOverASelection_DeletesIt()
    {
        var input = CreateInput("abcd");
        input.Select(1, 3);

        input.InsertText("");

        Assert.Equal("ad", input.Text);
        Assert.Equal(1, input.CursorPosition);
    }

    private sealed class CountingTextInputHost : ITextInputHost
    {
        public int ClearCompositionCalls;
        public void StartTextInput() { }
        public void StopTextInput() { }
        public void SetInputArea(Rect caretRect, int cursorOffset) { }
        public void ClearComposition() => ClearCompositionCalls++;
    }
}
