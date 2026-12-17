namespace HultUI.Core.Elements;

/// <summary>
/// A field whose text and selection the window hands an input method that keeps its own copy of
/// them (Android's keyboard), and whose edits of that copy it applies (docs/design/SOFT-KEYBOARD.md
/// §11). <see cref="TextInputElement"/> and <see cref="TextAreaElement"/>.
/// </summary>
internal interface IInputMethodText
{
    /// <summary>The value as the input method is told it; null when it is not told: a masked value,
    /// which the keyboard is never handed, and a value drawn through atomic runs, whose shown text is
    /// not the value.</summary>
    string? InputMethodText { get; }

    /// <summary>Where the selection was started, a UTF-16 offset into <see cref="InputMethodText"/>.</summary>
    int InputMethodAnchor { get; }

    /// <summary>The caret, a UTF-16 offset into <see cref="InputMethodText"/>.</summary>
    int InputMethodCaret { get; }

    /// <summary>
    /// The input method's edit: [<paramref name="start"/>, <paramref name="end"/>) becomes
    /// <paramref name="text"/>, one step undo takes back, told through <c>TextChanged</c>; then the
    /// selection is <paramref name="anchor"/> to <paramref name="caret"/>, kept off the middle of a
    /// surrogate pair. Offsets are checked by the window against the value.
    /// </summary>
    void ApplyInputMethodEdit(int start, int end, string text, int anchor, int caret);
}
