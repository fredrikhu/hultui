using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The keyboard's copy of the focused field (docs/design/SOFT-KEYBOARD.md §11). Android's keyboard
/// reads the words before the caret and the caret itself from a copy of the field's text, which held
/// only what the keyboard had typed: a value the app put in was invisible to it, so a held Backspace
/// deleted it a letter at a time (Organizer's command bar on a Galaxy S25). The window now tells the
/// copy the field's text and selection (<see cref="ITextInputHost.SyncTextInput"/>) as input starts and
/// whenever they change other than by the keyboard, and applies the keyboard's edits of the copy back
/// (<see cref="HeadlessWindow.InputMethodEdit"/>).
/// </summary>
public sealed class KeyboardCopyTests
{
    private const int Width = 400, Height = 300;

    /// <summary>A command bar bound to app state, as Organizer's is: tapping an example sets it.</summary>
    private sealed class CommandBar : Component
    {
        public string Command = "";
        public TextInputElement? Built;
        public void Set(string value)
        {
            Command = value;
            MarkDirty();
        }
        public override Element Build() => Flex.Column().Children(
            Built = TextInput.New(Command).OnTextChanged(t => Command = t),
            Button.New("Elsewhere"));
    }

    private static (HeadlessSession Session, TextInputElement Field) Focused(string text)
    {
        var session = HeadlessSession.Create(Width, Height);
        var field = TextInput.New(text);
        session.Window.SetRoot(Flex.Column().Children(field, TextInput.New("other"), Button.New("Elsewhere")));
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();
        return (session, field);
    }

    // ──── What the copy is told ────

    [Fact]
    public void FocusingAField_TellsTheKeyboardItsTextAndCaret_Once()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var field = TextInput.New("hello world");
        session.Window.SetRoot(Flex.Column().Children(field));
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        field.Focus();
        session.PumpFrame();
        session.PumpFrame();

        Assert.Equal([new TextInputSync("hello world", 11, 11)], host.Syncs);
    }

    [Fact]
    public void AValueTheAppSets_WhileTheFieldHasFocus_IsToldToTheKeyboard()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var bar = new CommandBar();
        session.Window.SetRoot(bar.Mount());
        session.PumpFrame();
        var field = bar.Built!;
        field.Focus();
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        Assert.Equal(new TextInputSync("", 0, 0), host.LastSync);

        bar.Set("turn on the lights");   // an example tapped in "Things you can say"
        session.PumpFrame();
        Assert.Equal("turn on the lights", field.Text);
        Assert.Equal(new TextInputSync("turn on the lights", field.CursorPosition, field.CursorPosition), host.LastSync);

        bar.Set("");   // the command ran, and the bar was emptied
        session.PumpFrame();
        Assert.Equal(new TextInputSync("", 0, 0), host.LastSync);
    }

    [Fact]
    public void AClickThatMovesTheCaret_IsToldToTheKeyboard_WithTheSameText()
    {
        var (session, field) = Focused("hello world");
        using var _ = session;
        var host = session.Window.TextInputHost;
        int before = host.Syncs.Count;

        var box = field.WindowBorderBox;
        session.Window.Click(box.X + 2, box.Y + box.Height / 2);   // before the first letter
        session.PumpFrame();

        Assert.Equal(0, field.CursorPosition);
        Assert.Equal(before + 1, host.Syncs.Count);
        Assert.Equal(new TextInputSync("hello world", 0, 0), host.LastSync);
    }

    [Fact]
    public void TheArrowKeysAndASelection_AreToldToTheKeyboard()
    {
        var (session, field) = Focused("hello world");
        using var _ = session;
        var host = session.Window.TextInputHost;

        session.Window.PressKey(KeyCode.Left);
        session.PumpFrame();
        Assert.Equal(new TextInputSync("hello world", 10, 10), host.LastSync);

        session.Window.PressKey(KeyCode.Home, KeyModifiers.Shift);
        session.PumpFrame();
        // The anchor first, then the caret: a selection made backwards starts after it ends, as on Android.
        Assert.Equal(new TextInputSync("hello world", 10, 0), host.LastSync);
    }

    [Fact]
    public void UndoAndAPaste_AreToldToTheKeyboard()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;
        session.Window.TypeText("!");
        session.PumpFrame();

        session.Window.PressKey(KeyCode.Z, KeyModifiers.Ctrl, layoutKey: 'z');
        session.PumpFrame();
        Assert.Equal("hello", field.Text);
        Assert.Equal(new TextInputSync("hello", 5, 5), host.LastSync);

        session.Window.Window.Clipboard!.SetText(" there");
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl, layoutKey: 'v');
        session.PumpFrame();
        Assert.Equal(new TextInputSync("hello there", 11, 11), host.LastSync);
    }

    [Fact]
    public void TypedText_TellsTheKeyboardNothing_ItTypedItItself()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;
        Assert.Equal(new TextInputSync("hello", 5, 5), host.LastSync);
        int before = host.Syncs.Count;

        session.Window.TypeText(" there");
        session.PumpFrame();
        session.Window.CommitText("!");
        session.PumpFrame();

        Assert.Equal("hello there!", field.Text);
        Assert.Equal(before, host.Syncs.Count);
    }

    /// <summary>On Android a hardware key typed while the soft keyboard is down reaches the field past
    /// the keyboard's copy; the keyboard brought back is told the field's text.</summary>
    [Fact]
    public void TextTypedWhileTheKeyboardWasDown_IsToldWhenItComesBack()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;

        host.StopTextInput();   // the system put the keyboard away, as SDL takes Back
        session.Window.TypeText("!");
        session.PumpFrame();
        session.Window.Click(field);   // the keyboard asked for again
        session.PumpFrame();

        Assert.True(host.IsTextInputActive);
        Assert.Equal(new TextInputSync("hello!", 6, 6), host.LastSync);
    }

    [Fact]
    public void FocusMovingToAnotherFieldOfTheSameKind_TellsTheKeyboardThatFieldsText()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;
        var other = (TextInputElement)field.Parent!.Children[1];

        other.Focus();
        session.PumpFrame();

        // A saved task's title started from what the keyboard had typed in another field.
        Assert.Equal(new TextInputSync("other", 5, 5), host.LastSync);
    }

    [Fact]
    public void InputStopping_TellsTheCopyToForgetTheField()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;
        var button = field.Parent!.Children[2];

        session.Window.Click(button);
        session.PumpFrame();

        Assert.False(host.IsTextInputActive);
        Assert.Equal(new TextInputSync(null, 0, 0), host.LastSync);
    }

    [Fact]
    public void APasswordsValue_IsNeverHandedToTheKeyboard_EvenRevealed()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var name = TextInput.New("ada");
        var password = TextInput.New("hunter2").Password();
        session.Window.SetRoot(Flex.Column().Children(name, password));
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        name.Focus();
        session.PumpFrame();
        password.Focus();
        session.PumpFrame();
        Assert.Equal(new TextInputSync(null, 0, 0), host.LastSync);   // the name's text forgotten

        password.Masked = false;   // a reveal toggle
        session.PumpFrame();
        name.Focus();
        session.PumpFrame();
        password.Focus();
        session.PumpFrame();

        Assert.DoesNotContain(host.Syncs, s => s.Text is not null && s.Text.Contains("hunter2"));
        Assert.Equal(new TextInputSync(null, 0, 0), host.LastSync);
    }

    [Fact]
    public void TheRichTextEditor_IsToldNothing_AndTheFieldBeforeItForgotten()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var field = TextInput.New("hello");
        var editor = RichTextEditor.New().Height(80);
        session.Window.SetRoot(Flex.Column().Children(field, editor));
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();

        session.Window.Click(editor);
        session.PumpFrame();

        var host = session.Window.TextInputHost;
        Assert.True(host.IsTextInputActive);
        Assert.Equal([new TextInputSync("hello", 5, 5), new TextInputSync(null, 0, 0)], host.Syncs);
    }

    // ──── The keyboard's edits ────

    [Fact]
    public void TheKeyboardsWordDelete_DeletesTheWordBeforeTheCaret_AndTellsNothingBack()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var bar = new CommandBar();
        session.Window.SetRoot(bar.Mount());
        session.PumpFrame();
        var field = bar.Built!;
        bar.Set("turn on the lights");
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();
        field.CursorPosition = field.Text.Length;
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        Assert.Equal(new TextInputSync("turn on the lights", 18, 18), host.LastSync);
        int told = host.Syncs.Count;

        // A held Backspace: the keyboard deletes the word before its caret, then the next.
        session.Window.InputMethodEdit(12, 18, "", 12, 12);
        session.PumpFrame();
        session.Window.InputMethodEdit(8, 12, "", 8, 8);
        session.PumpFrame();

        Assert.Equal("turn on ", field.Text);
        Assert.Equal("turn on ", bar.Command);   // TextChanged, as for any edit
        Assert.Equal(8, field.CursorPosition);
        Assert.Equal(told, host.Syncs.Count);
        Assert.True(field.Undo());
        Assert.Equal("turn on the lights", field.Text);   // one run of deleting, one undo
    }

    [Fact]
    public void AWordDeleteInTheMiddle_DeletesTheWordBeforeTheCaret_AndNothingElse()
    {
        var (session, field) = Focused("buy milk and bread");
        using var _ = session;
        field.CursorPosition = 12;   // after "and"
        session.PumpFrame();

        session.Window.InputMethodEdit(9, 12, "", 9, 9);
        session.PumpFrame();

        Assert.Equal("buy milk  bread", field.Text);
        Assert.Equal(9, field.CursorPosition);
    }

    [Fact]
    public void ACorrectionAndTheKeyboardsCaretKeys_ReachTheField()
    {
        var (session, field) = Focused("teh");
        using var _ = session;

        session.Window.InputMethodEdit(0, 3, "the ", 4, 4);   // autocorrect at a space
        session.PumpFrame();
        Assert.Equal("the ", field.Text);
        Assert.Equal(4, field.CursorPosition);

        session.Window.InputMethodEdit(0, 0, "", 1, 1);   // the space bar dragged left
        session.PumpFrame();
        Assert.Equal("the ", field.Text);
        Assert.Equal(1, field.CursorPosition);
    }

    [Fact]
    public void AnEditMadeOnTextTheAppReplaced_IsDropped_AndTheCopyToldAgain()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;

        field.Text = "goodbye";   // the app sets another value...
        session.Window.InputMethodEdit(5, 5, "!", 6, 6, baseText: "hello");   // ...as a key on its way lands
        session.PumpFrame();

        Assert.Equal("goodbye", field.Text);   // not "goodb!ye": the offsets were the old text's
        Assert.Equal(new TextInputSync("goodbye", 5, 5), host.LastSync);
    }

    [Fact]
    public void ANewLineTheKeyboardTyped_IsNotPutInAOneLineField_AndTheCopyIsToldAgain()
    {
        var (session, field) = Focused("hello");
        using var _ = session;
        var host = session.Window.TextInputHost;
        int told = host.Syncs.Count;

        // SDL's Java sends the Return key ahead of the text, and SDL never typed text that starts
        // with a control character.
        session.Window.InputMethodEdit(5, 5, "\n", 6, 6);
        session.PumpFrame();

        Assert.Equal("hello", field.Text);
        Assert.Equal(told + 1, host.Syncs.Count);
        Assert.Equal(new TextInputSync("hello", 5, 5), host.LastSync);
    }

    [Fact]
    public void WhatTheKeyboardPutIn_ReachesTheAppAsTypedText_AndAStopKeepsItOut()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var typed = new List<string>();
        bool stop = false;
        var field = TextInput.New("ab");
        session.Window.SetRoot(Flex.Column().Children(field).OnTextInput(e =>
        {
            typed.Add(e.Text);
            if (stop) e.StopPropagation = true;
        }));
        session.PumpFrame();
        field.Focus();
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        session.Window.InputMethodEdit(2, 2, "c", 3, 3);
        session.PumpFrame();
        Assert.Equal("abc", field.Text);
        Assert.Equal(["c"], typed);

        stop = true;
        session.Window.InputMethodEdit(3, 3, "d", 4, 4);
        session.PumpFrame();
        Assert.Equal("abc", field.Text);
        Assert.Equal(new TextInputSync("abc", 3, 3), host.LastSync);
    }

    // ──── The text area ────

    [Fact]
    public void ATextArea_IsToldItsText_TheAppsChanges_AndNotWhatWasTyped()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var area = TextArea.New("alpha\nbravo").Height(100);
        session.Window.SetRoot(Flex.Column().Children(area, Button.New("Elsewhere")));
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        area.Focus();
        session.PumpFrame();
        Assert.Equal([new TextInputSync("alpha\nbravo", 11, 11)], host.Syncs);

        session.Window.TypeText(" charlie");
        session.PumpFrame();
        Assert.Single(host.Syncs);

        area.Text = "delta";
        session.PumpFrame();
        Assert.Equal(new TextInputSync("delta", 5, 5), host.LastSync);

        session.Window.PressKey(KeyCode.Home);
        session.PumpFrame();
        Assert.Equal(new TextInputSync("delta", 0, 0), host.LastSync);
    }

    [Fact]
    public void ATextArea_TakesTheKeyboardsEdits()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var area = TextArea.New("one two\nthree").Height(100);
        session.Window.SetRoot(Flex.Column().Children(area));
        session.PumpFrame();
        area.Focus();
        session.PumpFrame();
        area.Select(7, 7);   // after "two"
        session.PumpFrame();
        var host = session.Window.TextInputHost;
        int told = host.Syncs.Count;

        session.Window.InputMethodEdit(4, 7, "", 4, 4);
        session.PumpFrame();

        Assert.Equal("one \nthree", area.Text);
        Assert.Equal(4, area.CursorPosition);
        Assert.Equal(told, host.Syncs.Count);
    }

    [Fact]
    public void ANewLineTheKeyboardTyped_ReachesATextAreaOnce()
    {
        using var session = HeadlessSession.Create(Width, Height);
        var area = TextArea.New("one").Height(100);
        session.Window.SetRoot(Flex.Column().Children(area));
        session.PumpFrame();
        area.Focus();
        session.PumpFrame();
        var host = session.Window.TextInputHost;

        // SDL's Java: the Return key first, which the area takes as a line break, then the edit,
        // made on the text before it.
        session.Window.PressKey(KeyCode.Enter);
        session.Window.InputMethodEdit(3, 3, "\n", 4, 4);
        session.PumpFrame();

        Assert.Equal("one\n", area.Text);
        Assert.Equal(new TextInputSync("one\n", 4, 4), host.LastSync);
    }
}
