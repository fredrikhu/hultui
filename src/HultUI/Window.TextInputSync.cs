using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI;

/// <summary>
/// The focused field's text and selection, for an input method that keeps a copy of them
/// (<see cref="Core.Platform.ITextInputHost.SyncTextInput"/>, docs/design/SOFT-KEYBOARD.md §11).
/// Android's keyboard reads its words and its caret from SDL's copy, which held only what the
/// keyboard typed: a value the app set was invisible to it, so a held Backspace deleted it a letter
/// at a time, and a caret the user moved never reached it. The copy is told the field's text as
/// input starts for it and after any pass in which the text or the selection changed other than by
/// the keyboard's own edits; those edits come back as <see cref="InputEvent.InputMethodEditInput"/>,
/// applied to the field whole, and only to the text they were made on.
/// </summary>
public sealed partial class Window
{
    // The field whose text the input method was last told; null while it is told nothing (no input,
    // or a target whose text is not handed over).
    private IInputMethodText? _syncTarget;
    // What the input method's copy holds, as far as the window knows: what it was last told, with the
    // keyboard's own edits since. Null text: it was told nothing.
    private string? _syncedText;
    private int _syncedAnchor, _syncedCaret;
    // Text was typed into the sync target other than through the copy since it was last told (a key's
    // text, which on Android comes past the copy while the keyboard is down): a start tells it again.
    private bool _syncTyped;
    // An edit the window could not apply: the copy is not what the window takes it to be, and is told
    // the field's text again after the pass, whatever it holds.
    private bool _syncStale;
    /// <summary>
    /// The field whose text the input method is told, for the key target that armed input
    /// (<see cref="ResolveTextInput"/>): a framework text field or text area that hands its text over
    /// (<see cref="IInputMethodText.InputMethodText"/>: never a password). Null for anything else, which
    /// leaves the input method to what it typed itself.
    /// </summary>
    private static IInputMethodText? SyncTargetFor(Element? target) =>
        target is IInputMethodText { InputMethodText: not null } field ? field : null;

    /// <summary>
    /// From <see cref="ResolveTextInput"/> once input is armed for <paramref name="target"/>: the input
    /// method is told the target's text (or nothing) when the target is new, when the text or selection
    /// changed, and when input was started now (<paramref name="started"/>: a keyboard brought back,
    /// whose connection reads what it was told) after text was typed past the copy.
    /// </summary>
    private void SyncTextInputOnStart(Element? target, bool started)
    {
        var field = SyncTargetFor(target);
        bool moved = !ReferenceEquals(field, _syncTarget);
        _syncTarget = field;
        TellTextInput(force: moved || (started && _syncTyped));
    }

    /// <summary>Once per pass, after rendering (<see cref="Application"/>): the field's text or
    /// selection changed since the input method was told, by the app, undo, a paste, a tap or a key,
    /// and it is told again. Its own edits changed what it holds already, and tell nothing.</summary>
    internal void UpdateTextInputSync()
    {
        if (_armedTextInput is null || _textInputStopPending) return;
        // A field masked while it has the focus hands over nothing from then on.
        if (_syncTarget is { InputMethodText: null }) _syncTarget = null;
        TellTextInput(force: false);
    }

    /// <summary>Tells the input method the sync target's text and selection when they differ from what
    /// its copy holds, an edit was refused, or <paramref name="force"/>; with no target, nothing, where
    /// the copy was told some field's text.</summary>
    private void TellTextInput(bool force)
    {
        string? text = _syncTarget?.InputMethodText;
        int anchor = 0, caret = 0;
        if (text is null)
        {
            // A copy told nothing holds only what the keyboard typed, as before: nothing to say.
            if (_syncedText is null && !_syncStale) return;
        }
        else
        {
            anchor = _syncTarget!.InputMethodAnchor;
            caret = _syncTarget.InputMethodCaret;
            if (!force && !_syncStale && anchor == _syncedAnchor && caret == _syncedCaret
                && (ReferenceEquals(text, _syncedText) || text == _syncedText))
                return;
        }
        _syncStale = false;
        _syncTyped = false;
        _syncedText = text;
        _syncedAnchor = anchor;
        _syncedCaret = caret;
        TextInputHost.SyncTextInput(text, anchor, caret);
    }

    /// <summary>Input stopped (<see cref="ApplyPendingTextInputStop"/>): a copy told a field's text is
    /// told to forget it, so another field's keyboard never starts from this one's text.</summary>
    private void ForgetTextInputSync()
    {
        _syncTarget = null;
        TellTextInput(force: false);
    }

    /// <summary>The input method typed text of its own into the sync target (a desktop input method's
    /// commit, a key's text): its copy, if it keeps one, has it already.</summary>
    private void NoteTypedIntoSyncTarget(Element? target)
    {
        if (_syncTarget is not { } field || !ReferenceEquals(target, field) || _syncStale) return;
        _syncTyped = true;
        _syncedText = field.InputMethodText;
        _syncedAnchor = field.InputMethodAnchor;
        _syncedCaret = field.InputMethodCaret;
    }

    /// <summary>
    /// The input method's edit of its copy, applied to the field it was told of, only where the field
    /// still holds the text the edit was made on and the keys still go to it. Otherwise (the app set
    /// another value meanwhile, the focus moved) it is dropped and the copy told again after the pass.
    /// </summary>
    private void HandleInputMethodEdit(InputEvent.InputMethodEditInput edit)
    {
        // Text committed: whatever the input method composed is done.
        _composing = false;
        if (!TryApplyInputMethodEdit(edit)) _syncStale = true;
    }

    private bool TryApplyInputMethodEdit(InputEvent.InputMethodEditInput edit)
    {
        var target = KeyTarget();
        if (_syncTarget is not { } field || !ReferenceEquals(target, field)) return false;
        if (field.InputMethodText is not { } text || !IsBaseOf(text, edit)) return false;
        if (edit.Start < 0 || edit.End < edit.Start || edit.End > text.Length) return false;

        // SDL never typed text that starts with a control character (SDL_SendKeyboardText): a new line
        // reached the field only as the Return key, which SDL's Java sends ahead of the text, and which a
        // text area takes as a line break and a one-line field as its submit. So is it here.
        string inserted = edit.Text.Length > 0 && (edit.Text[0] < ' ' || edit.Text[0] == '\x7f') ? "" : edit.Text;

        // Under an open context menu the keys are the menu's, typed text too (the TextInputInput case).
        if (_contextMenuElement is not null)
        {
            if (inserted.Length > 0)
            {
                char typed = ContextMenuElement.TypedChar(inserted);
                if (typed != '\0')
                    DeepestContextMenu!.HandleTypedKey(typed, alt: false, Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                ShowMenuMnemonics();
            }
            return false;
        }

        // What the keyboard put in reaches the app as typed text, as before; a handler that stops it
        // keeps it out, and the copy is told the field's text again.
        if (inserted.Length > 0)
        {
            var typedEvent = new TextInputEvent { Text = inserted, IsInputMethodEdit = true };
            EventDispatcher.Dispatch(typedEvent, target);
            if (typedEvent.StopPropagation) return false;
            // A handler that changed the value made the edit's offsets wrong.
            if (field.InputMethodText is not { } now || (!ReferenceEquals(now, text) && now != text)) return false;
        }

        field.ApplyInputMethodEdit(edit.Start, edit.End, inserted, edit.SelectionStart, edit.SelectionEnd);
        // The copy holds the edit as the keyboard made it. Where the field took it otherwise (a control
        // character left out, a selection kept off a surrogate pair's middle) the pass's end tells it.
        _syncedText = string.Concat(text.AsSpan(0, edit.Start), edit.Text, text.AsSpan(edit.End));
        _syncedAnchor = edit.SelectionStart;
        _syncedCaret = edit.SelectionEnd;
        return true;
    }

    private static bool IsBaseOf(string text, InputEvent.InputMethodEditInput edit) =>
        text.Length == edit.BaseLength && InputEvent.InputMethodEditInput.JavaHash(text) == edit.BaseHash;
}
