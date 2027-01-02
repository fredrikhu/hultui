using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

// Editing text whose indents mean something, code above all: Tab and Shift+Tab, Backspace in an indent, and
// Enter (docs/ELEMENTS.md §16, "Editing code"). Each of the two is off until asked for.
//
// A field that keeps Tab is one the keyboard must still be able to leave. Escape, then Tab, does, as in the
// editors on the web; and Ctrl+M, VS Code's key, gives Tab back to the window for as long as the focus stays,
// for where Escape closes what the field is in (a dialog). A reader is told of Ctrl+M with the field's name,
// and the context menu shows it.
public partial class TextAreaElement
{
    private sealed class Indents
    {
        public bool Tab, Keep;
        public string? Step;

        // Ctrl+M was pressed: Tab moves the focus until it is pressed again or the focus leaves.
        public bool TabLeaves;
        // The last key was Escape: a Tab next moves the focus.
        public bool AfterEscape;

        // What a reader is told after the field's own description, and what it was made of.
        public HultUIStrings? Words;
        public string? Description, Told;
    }

    // None on an area that asks for neither.
    private Indents? _indents;

    /// <summary>
    /// Tab puts an indent in, and Shift+Tab takes one out, where they moved the focus: at the caret, or of each
    /// line that the selection touches. Backspace in an indent of spaces takes a step of it. False, the
    /// default: Tab is the window's.
    /// <para>The keyboard leaves the area by Escape, then Tab or Shift+Tab, or by Ctrl+M, which gives Tab back to
    /// the window until the focus has left. The context menu has it, and a screen reader says it with the
    /// field.</para>
    /// <para>The builder is <c>.TabIndents()</c>, which takes the <see cref="Indent"/> too.</para>
    /// </summary>
    public bool TabIndents
    {
        get => _indents is { Tab: true };
        set
        {
            if (TabIndents == value) return;
            (_indents ??= new()).Tab = value;
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Description);
        }
    }

    /// <summary>One step of indent: a tab, or spaces. Null, the default, for what the text itself is indented with
    /// (<see cref="TextIndent.Of"/>), four spaces where it does not say.</summary>
    public string? Indent
    {
        get => _indents?.Step;
        set
        {
            if (Indent == value) return;
            TextIndent.Check(value);
            (_indents ??= new()).Step = value;
        }
    }

    /// <summary>Enter starts the new line with the indent of the line it was pressed on. A line with nothing but
    /// its indent is left empty.</summary>
    public bool KeepsIndent
    {
        get => _indents is { Keep: true };
        set
        {
            if (KeepsIndent != value) (_indents ??= new()).Keep = value;
        }
    }

    private string IndentStep => _indents?.Step ?? TextIndent.Of(_text) ?? TextIndent.Default;

    private void CopyIndentsFrom(TextAreaElement source)
    {
        if (source._indents is null && _indents is null) return;
        TabIndents = source.TabIndents;
        Indent = source.Indent;
        KeepsIndent = source.KeepsIndent;
    }

    // ──── Keys ────

    /// <summary>Tab, and the two keys that give it back. True when the key is done with.</summary>
    private bool OnIndentKey(KeyDownEvent evt)
    {
        if (_indents is not { Tab: true } indents || !TakesEdits) return false;
        // The Shift of a Shift+Tab comes first, as a key of its own.
        if (evt.Key is KeyCode.ShiftLeft or KeyCode.ShiftRight) return false;

        bool afterEscape = indents.AfterEscape;
        var held = evt.Modifiers & (KeyModifiers.Shift | KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super);
        // Not used: what the area is in may close at it.
        indents.AfterEscape = evt.Key == KeyCode.Escape && held == 0;

        if (held == KeyModifiers.Ctrl && evt.ShortcutLetter == 'm')
        {
            ToggleTabLeaves();
            evt.Handled = true;
            return true;
        }
        // An input method's keys are its own.
        if (evt.Key != KeyCode.Tab || (held & ~KeyModifiers.Shift) != 0
            || afterEscape || indents.TabLeaves || _composition.IsActive) return false;

        if ((held & KeyModifiers.Shift) != 0) TakeIndentOut();
        else PutIndentIn();
        // Stopped, where the other keys are marked: the window moves the focus at a Tab that is not.
        evt.Handled = evt.StopPropagation = true;
        MarkPaintDirty();
        return true;
    }

    private void ToggleTabLeaves()
    {
        var indents = _indents!;
        indents.TabLeaves = !indents.TabLeaves;
        var s = HultUIStrings.Current;
        Announce(indents.TabLeaves ? s.TabMovesFocus : s.TabIndents);
    }

    private IReadOnlyList<ContextMenuItem> MenuWithTabItem() =>
        TabIndents && TakesEdits ? [.. BuildContextMenuItems(), ContextMenuItem.Separator(), TabItem()] : BuildContextMenuItems();

    private ContextMenuItem TabItem() => new()
    {
        Label = HultUIStrings.Current.TabMovesFocus,
        Chord = TabKey,
        IsChecked = _indents!.TabLeaves,
        Action = ToggleTabLeaves,
    };

    private static readonly KeyChord TabKey = new(KeyCode.M, KeyModifiers.Ctrl);

    // The next press of Tab is an indent again.
    private void TabIsIndentAgain()
    {
        if (_indents is { } indents) indents.AfterEscape = false;
    }

    private void TabIsIndentOnReturn()
    {
        if (_indents is { } indents) indents.AfterEscape = indents.TabLeaves = false;
    }

    /// <summary><paramref name="description"/>, and after it how the keyboard leaves an area that keeps Tab: a
    /// reader says it as the focus arrives.</summary>
    internal string? DescriptionWithKeys(string? description)
    {
        if (_indents is not { Tab: true } indents || !TakesEdits) return description;
        var words = HultUIStrings.Current;
        if (indents.Told is null || !ReferenceEquals(indents.Words, words) || indents.Description != description)
        {
            string keys = words.TabIndentsHelp(TabKey.ToDisplayString());
            (indents.Words, indents.Description) = (words, description);
            indents.Told = string.IsNullOrEmpty(description) ? keys : $"{description}. {keys}";
        }
        return indents.Told;
    }

    // ──── Tab and Shift+Tab ────

    private void PutIndentIn()
    {
        string step = IndentStep;
        if (!SelectsLines())
        {
            // To the next step from the line's start, as a tab goes: two spaces after "ab" with a step of four.
            int start = SelectionStart, width = TextIndent.WidthOf(step);
            string inserted = step == "\t" ? step : new string(' ', width - ColumnOf(start) % width);
            if (Replace(start, SelectionEnd, inserted, TextUndoHistory.EditKind.Typing)) NotifyChanged();
            return;
        }

        var (from, to) = SelectedLines();
        var changed = new System.Text.StringBuilder(to - from + 64);
        int first = SelectionStart, last = SelectionEnd, newFirst = first, newLast = last, added = 0;
        for (int line = from; line <= to;)
        {
            int end = HardLineEnd(line);
            // No white space on an empty line.
            bool blank = end == line || (end == line + 1 && _text[line] == '\r');
            if (!blank)
            {
                // A selection that starts at the line's start keeps the indent in it.
                if (first > line) newFirst += step.Length;
                if (last > line) newLast += step.Length;
                changed.Append(step);
                added += step.Length;
            }
            changed.Append(_text, line, Math.Min(end + 1, to) - line);
            line = end + 1;
        }
        // All of it or none: what Replace cuts to the limit is the text's own end.
        if (added == 0 || _maxLength is { } most && _text.Length + added > most) return;
        ReplaceLines(from, to, changed.ToString(), newFirst, newLast);
    }

    private void TakeIndentOut()
    {
        int width = TextIndent.WidthOf(IndentStep);
        var (from, to) = SelectedLines();
        var changed = new System.Text.StringBuilder(to - from);
        int first = SelectionStart, last = SelectionEnd, newFirst = first, newLast = last, taken = 0;
        for (int line = from; line <= to;)
        {
            int end = HardLineEnd(line), text = line;
            if (text < end && _text[text] == '\t') text++;
            else while (text < end && text - line < width && _text[text] == ' ') text++;
            newFirst -= Math.Clamp(first - line, 0, text - line);
            newLast -= Math.Clamp(last - line, 0, text - line);
            taken += text - line;
            changed.Append(_text, text, Math.Min(end + 1, to) - text);
            line = end + 1;
        }
        if (taken > 0) ReplaceLines(from, to, changed.ToString(), newFirst, newLast);
    }

    private void ReplaceLines(int from, int to, string lines, int first, int last)
    {
        bool forward = _cursorPos >= _selectionStart;
        if (!Replace(from, to, lines, TextUndoHistory.EditKind.Other)) return;
        (_selectionStart, _cursorPos) = forward ? (first, last) : (last, first);
        NotifyChanged();
    }

    /// <summary>Whether Tab indents what is selected, and does not put its indent in place of it: it is on more
    /// than one line, or all of a line's text.</summary>
    private bool SelectsLines()
    {
        if (!HasSelection) return false;
        int start = SelectionStart, end = SelectionEnd;
        if (_text.AsSpan(start, end - start).Contains('\n')) return true;
        int lineStart = HardLineStart(start);
        return HardLineEnd(end) == end && !_text.AsSpan(lineStart, start - lineStart).ContainsAnyExcept(' ', '\t')
            && _text.AsSpan(start, end - start).ContainsAnyExcept(' ', '\t');
    }

    // From the start of the first line the selection touches to the end of the last. One it only reaches the start
    // of is not touched: a whole line selected ends there.
    private (int From, int To) SelectedLines()
    {
        int end = SelectionEnd;
        if (HasSelection && _text[end - 1] == '\n') end--;
        return (HardLineStart(SelectionStart), HardLineEnd(end));
    }

    // How far into its line `pos` is, in spaces: a tab is four wide wherever it stands (TextMeasure.TabSpaces).
    private int ColumnOf(int pos)
    {
        int start = HardLineStart(pos);
        return pos - start + _text.AsSpan(start, pos - start).Count('\t') * (TextMeasure.TabSpaces - 1);
    }

    // ──── Backspace and Enter ────

    /// <summary>Where Backspace at <paramref name="pos"/> deletes from: a character back, or in an indent of spaces
    /// that Tab put in, a step.</summary>
    private int BackspaceFrom(int pos)
    {
        if (!TabIndents || pos == 0 || _text[pos - 1] != ' ') return StepLeft(pos);
        int start = HardLineStart(pos);
        if (_text.AsSpan(start, pos - start).ContainsAnyExcept(' ', '\t')) return StepLeft(pos);
        int spaces = (ColumnOf(pos) - 1) % TextIndent.WidthOf(IndentStep) + 1;
        int from = pos;
        while (spaces-- > 0 && from > start && _text[from - 1] == ' ') from--;
        return from;
    }

    /// <summary>What Enter replaces, and with what: the selection by a line break, and with
    /// <see cref="KeepsIndent"/> the line's indent after it. The spaces either side of the break go with it: those
    /// of a line that has nothing else, and those before what moves to the new line.</summary>
    private (int Start, int End, string Inserted) LineBreak()
    {
        int start = SelectionStart, end = SelectionEnd;
        if (!KeepsIndent) return (start, end, "\n");
        int lineStart = HardLineStart(start);
        int indent = _text.AsSpan(lineStart, start - lineStart).IndexOfAnyExcept(' ', '\t');
        if (indent < 0)
            return (lineStart, end, string.Concat("\n", _text.AsSpan(lineStart, start - lineStart)));
        while (end < _text.Length && _text[end] is ' ' or '\t') end++;
        return (start, end, string.Concat("\n", _text.AsSpan(lineStart, indent)));
    }
}
