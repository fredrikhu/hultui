using HultUI.Core.Primitives;

namespace HultUI.Core.Platform;

/// <summary>
/// Platform hook used by focused text inputs to drive the OS IME.
/// The currently focused element calls <see cref="SetInputArea"/> whenever
/// the caret moves so the OS can position its candidate window, and
/// <see cref="ClearComposition"/> on blur so in-flight preedits are cancelled.
/// </summary>
public interface ITextInputHost
{
    /// <summary>
    /// Enables OS text input routing for the window. Must be paired with
    /// <see cref="StopTextInput"/> when focus leaves text-editable elements —
    /// otherwise the IME stays armed and dead keys / IME-toggle hotkeys are
    /// consumed even over non-text UI (notably on Windows IMM/TSF).
    /// </summary>
    void StartTextInput();

    /// <summary>
    /// Enables text input for a field of <paramref name="kind"/>. Called again with the other
    /// kind while input is on, it switches: focus moving from a password field to an ordinary
    /// one, or a focused field masked or revealed. The default ignores the kind, for a host
    /// with nothing to tell its platform.
    /// </summary>
    void StartTextInput(TextInputKind kind) => StartTextInput();

    /// <summary>
    /// Enables text input for a field of <paramref name="kind"/> that takes several lines (a text
    /// area, the rich text editor) or one (<paramref name="multiline"/> false). A phone's keyboard
    /// shows a new-line key for the first and its action key for the second. The default ignores
    /// the lines, for a host whose platform has no such keyboard.
    /// </summary>
    void StartTextInput(TextInputKind kind, bool multiline) => StartTextInput(kind);

    /// <summary>
    /// Disables OS text input routing for the window.
    /// </summary>
    void StopTextInput();

    /// <summary>
    /// Reports the caret rectangle (in window logical coordinates) to the OS IME.
    /// <paramref name="cursorOffset"/> is the cursor's horizontal offset inside the rect.
    /// </summary>
    void SetInputArea(Rect caretRect, int cursorOffset);

    /// <summary>
    /// Cancels any in-progress IME composition. Called when focus leaves a
    /// text input while a preedit is active.
    /// </summary>
    void ClearComposition();

    /// <summary>
    /// Tells an input method that keeps a copy of the field's text the field's text and selection.
    /// Android's keyboard reads the words before the caret, the caret itself and the start of a
    /// sentence from such a copy; told nothing, it knows only what it typed, so a value the app set
    /// or a caret the user moved never reached it (docs/design/SOFT-KEYBOARD.md §11).
    /// <para>The window calls it as text input starts for a field and whenever the field's value or
    /// selection changes in any other way than by the input method's own edits: the app setting the
    /// value, undo, a paste, a tap or the arrow keys moving the caret. The offsets are UTF-16 units into
    /// <paramref name="text"/>: <paramref name="selectionStart"/> is where the selection was started
    /// (its anchor) and <paramref name="selectionEnd"/> the caret, so the start is after the end for a
    /// selection made backwards, as on Android. Both are the caret for no selection.</para>
    /// <para><paramref name="text"/> is null for a target whose text the window does not hand over: a
    /// password, a field with atomic runs, the rich text editor, a terminal, a web view, and when input
    /// stops. The input method then keeps only what it typed itself, as before.</para>
    /// <para>The default does nothing, for a platform whose input method asks the app for the text.</para>
    /// </summary>
    void SyncTextInput(string? text, int selectionStart, int selectionEnd) { }
}
