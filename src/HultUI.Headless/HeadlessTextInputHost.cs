using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI.Headless;

/// <summary>
/// Records the IME/text-input requests a focused text element makes, so tests
/// can assert the framework armed and disarmed OS text input correctly —
/// there is no real IME headless.
/// </summary>
public sealed class HeadlessTextInputHost : ITextInputHost
{
    /// <summary>True between StartTextInput and StopTextInput — i.e. while a text-editable element has focus.</summary>
    public bool IsTextInputActive { get; private set; }

    /// <summary>The caret rectangle most recently reported for IME candidate-window placement.</summary>
    public Rect? LastInputArea { get; private set; }

    /// <summary>Number of times an in-flight composition was cancelled (focus left a text input mid-preedit).</summary>
    public int CompositionClearCount { get; private set; }

    /// <summary>The kind of field the most recent start was for.</summary>
    public TextInputKind Kind { get; private set; }

    /// <summary>Whether the most recent start was for a field of several lines (a text area, the
    /// rich text editor), for which a phone's keyboard shows a new-line key.</summary>
    public bool Multiline { get; private set; }

    /// <summary>How many times text input was started, switches between kinds included.</summary>
    public int StartCount { get; private set; }

    /// <summary>How many times text input was stopped.</summary>
    public int StopCount { get; private set; }

    public void StartTextInput() => StartTextInput(TextInputKind.Text, multiline: false);

    public void StartTextInput(TextInputKind kind) => StartTextInput(kind, multiline: false);

    public void StartTextInput(TextInputKind kind, bool multiline)
    {
        IsTextInputActive = true;
        Kind = kind;
        Multiline = multiline;
        StartCount++;
    }

    public void StopTextInput()
    {
        IsTextInputActive = false;
        StopCount++;
    }

    public void SetInputArea(Rect caretRect, int cursorOffset) => LastInputArea = caretRect;

    public void ClearComposition() => CompositionClearCount++;

    /// <summary>What the window told the input method's copy of the field, oldest first
    /// (<see cref="ITextInputHost.SyncTextInput"/>): a phone keyboard's view of the text and the caret.</summary>
    public IReadOnlyList<TextInputSync> Syncs => _syncs;
    private readonly List<TextInputSync> _syncs = [];

    /// <summary>The newest of <see cref="Syncs"/>; null before the first.</summary>
    public TextInputSync? LastSync => _syncs.Count > 0 ? _syncs[^1] : null;

    /// <summary>The text the input method's copy holds: the last text it was told, with the edits
    /// <see cref="HeadlessWindow.InputMethodEdit"/> made in it since. Null while it was told none.</summary>
    public string? CopyText { get; internal set; }

    public void SyncTextInput(string? text, int selectionStart, int selectionEnd)
    {
        _syncs.Add(new TextInputSync(text, selectionStart, selectionEnd));
        CopyText = text;
    }
}

/// <summary>One <see cref="ITextInputHost.SyncTextInput"/> call: the field's text (null for none handed
/// over), where its selection was started, and the caret, as UTF-16 offsets.</summary>
public readonly record struct TextInputSync(string? Text, int SelectionStart, int SelectionEnd);
