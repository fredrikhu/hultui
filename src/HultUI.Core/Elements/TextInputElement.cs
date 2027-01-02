using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Spelling;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

public partial class TextInputElement : BoxElement, ITouchTextEditing, IInputMethodText
{
    private string _text = "";
    private int _cursorPos;
    private int _selectionStart;
    private bool _focused;
    private bool _isDragging;
    private SelectionUnit _dragUnit;
    private (int Start, int End) _dragAnchor;
    private float _scrollOffset; // horizontal scroll for text wider than the box
    private IRenderContext? _renderCtx; // cached for hit-testing with real font metrics
    private CompositionState _composition;
    private readonly TextUndoHistory _history = new();

    /// <summary>The value. Setting a different one from code also forgets the undo history,
    /// whose recorded offsets describe the text it replaced; a rebuild handing back the value
    /// the user is already editing keeps it.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var newValue = value ?? "";
            bool changed = _text != newValue;
            var map = changed ? BuildShownMap(newValue, _atomicRuns, _spans) : null;
            _text = newValue;
            if (changed) SetMap(map);
            _cursorPos = SnapToBoundary(Math.Min(_cursorPos, _text.Length));
            _selectionStart = _cursorPos;
            MarkPaintDirty();
            if (changed)
            {
                _history.Clear();
                NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
                RemeasureIfValueWidthChanged();
                OnValueChanged();
            }
        }
    }

    public int CursorPosition
    {
        get => _cursorPos;
        set
        {
            _cursorPos = SnapToBoundary(Math.Clamp(value, 0, _text.Length));
            _selectionStart = _cursorPos;
            _history.Seal();
            CaretMoved();
        }
    }

    /// <summary>Whether <see cref="Undo"/> has an edit to take back. Always false while
    /// <see cref="ReadOnly"/>.</summary>
    public bool CanUndo => !ReadOnly && _history.CanUndo;

    /// <summary>Whether <see cref="Redo"/> has an undone edit to re-apply. Always false while
    /// <see cref="ReadOnly"/>.</summary>
    public bool CanRedo => !ReadOnly && _history.CanRedo;

    /// <summary>
    /// Takes back the last edit — what Ctrl+Z does. Typing undoes a word at a time, a run of
    /// Backspaces or Deletes as one, a paste or cut on its own, and the selection the edit was
    /// made from comes back with the text. Reported through <see cref="TextChanged"/> like any
    /// other edit. False when there was nothing to undo, or while an input method is composing.
    /// </summary>
    public bool Undo()
    {
        if (ReadOnly || _composition.IsActive) return false;
        // The map for the value the step gives back is built before anything moves (AtomicRuns).
        if (!_history.TryPeekUndo(_text, out var next))
            return _history.Undo(ref _text, out _, out _); // false; drops a history the value no longer matches
        var map = BuildShownMap(next, _atomicRuns, _spans);
        _history.Undo(ref _text, out int caret, out int anchor);
        CommitUndone(map, caret, anchor);
        return true;
    }

    /// <summary>Re-applies the last undone edit — Ctrl+Y or Ctrl+Shift+Z. Any new edit discards
    /// what could have been redone.</summary>
    public bool Redo()
    {
        if (ReadOnly || _composition.IsActive) return false;
        if (!_history.TryPeekRedo(_text, out var next))
            return _history.Redo(ref _text, out _, out _);
        var map = BuildShownMap(next, _atomicRuns, _spans);
        _history.Redo(ref _text, out int caret, out int anchor);
        CommitUndone(map, caret, anchor, bias: 1);   // after the edit, as Replace left it
        return true;
    }

    private void CommitUndone(ShownMap? map, int caret, int anchor, int bias = 0)
    {
        SetMap(map);
        _spelling?.Edited(TextUndoHistory.EditKind.Other, caret);
        _cursorPos = SnapToBoundary(caret, bias);
        _selectionStart = SnapToBoundary(anchor, bias);
        RemeasureIfValueWidthChanged();
        OnValueChanged();
        NotifyChanged();
        MarkPaintDirty();
    }

    // ──── UTF-16 surrogate-pair stepping ────
    // Emojis and other supplementary-plane codepoints occupy two UTF-16 chars.
    // Treat them as a single unit for cursor movement / deletion so we never
    // leave an orphan surrogate in _text (which would later crash the shaper).
    // An atomic run is one unit the same way: the caret steps over it whole.
    private int StepLeft(int pos)
    {
        if (pos <= 0) return 0;
        if (Map?.RunEndingAt(pos) is { } r and >= 0) return Map!.Runs[r].Start;
        if (pos >= 2 && char.IsLowSurrogate(_text[pos - 1]) && char.IsHighSurrogate(_text[pos - 2]))
            return pos - 2;
        return pos - 1;
    }

    private int StepRight(int pos)
    {
        if (pos >= _text.Length) return _text.Length;
        if (Map?.RunStartingAt(pos) is { } r and >= 0) return Map!.Runs[r].End;
        if (pos + 1 < _text.Length && char.IsHighSurrogate(_text[pos]) && char.IsLowSurrogate(_text[pos + 1]))
            return pos + 2;
        return pos + 1;
    }

    // If pos lands between halves of a surrogate pair or inside an atomic run, snap to the
    // pair's or the run's start, or to its end for a positive bias (the far end of a range being
    // widened outward, a caret moving forward).
    private int SnapToBoundary(int pos, int bias = 0)
    {
        if (Map?.RunIndexContaining(pos) is { } r and >= 0)
            return bias > 0 ? Map!.Runs[r].End : Map!.Runs[r].Start;
        if (pos > 0 && pos < _text.Length
            && char.IsLowSurrogate(_text[pos])
            && char.IsHighSurrogate(_text[pos - 1]))
            return bias > 0 ? pos + 1 : pos - 1;
        return pos;
    }

    public int SelectionStart => Math.Min(_selectionStart, _cursorPos);
    public int SelectionEnd => Math.Max(_selectionStart, _cursorPos);
    public bool HasSelection => _selectionStart != _cursorPos;
    public string SelectedText => HasSelection ? _text[SelectionStart..SelectionEnd] : "";

    /// <summary>Selects the whole value and puts the caret at its end — what Ctrl+A does, for
    /// a caller that wants the same effect on a field it just focused: a find bar re-opened
    /// with a query still in it, where the next keystroke should replace rather than append.
    /// A no-op on an empty field.</summary>
    public void SelectAll()
    {
        _selectionStart = 0;
        _cursorPos = _text.Length;
        _history.Seal();
        CaretMoved();
        MarkPaintDirty();
    }

    /// <summary>
    /// Selects from <paramref name="anchor"/> to <paramref name="caret"/> (UTF-16 offsets into
    /// <see cref="Text"/>, each clamped to it), the caret drawn at <paramref name="caret"/>, as
    /// <see cref="TextAreaElement.Select"/> does: a rename field selecting a name without its
    /// extension. The range is widened outward to whole surrogate pairs and atomic runs. An input method's
    /// composition is cancelled first. Like <see cref="SelectAll"/>, it ends the current undo step
    /// and does not publish the PRIMARY selection.
    /// </summary>
    public void Select(int anchor, int caret)
    {
        CancelComposition();
        int a = Math.Clamp(anchor, 0, _text.Length);
        int c = Math.Clamp(caret, 0, _text.Length);
        if (a == c)
            _selectionStart = _cursorPos = SnapToBoundary(c);   // a caret stays a caret
        else if (a < c)
            (_selectionStart, _cursorPos) = (SnapToBoundary(a, -1), SnapToBoundary(c, 1));
        else
            (_cursorPos, _selectionStart) = (SnapToBoundary(c, -1), SnapToBoundary(a, 1));
        _history.Seal();
        CaretMoved();
        MarkPaintDirty();
    }

    /// <summary>
    /// Types <paramref name="text"/> at the caret, replacing the selection, as a paste does: one
    /// undo step, the caret after it, and <see cref="TextChanged"/> raised. Works on a field without
    /// focus, for an Insert menu, a token picker or text typed elsewhere and forwarded here. An
    /// input method's composition is cancelled first. Empty text with nothing selected does nothing,
    /// and so does any while <see cref="ReadOnly"/>; <see cref="MaxLength"/> cuts it.
    /// </summary>
    public void InsertText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 && !HasSelection) return; // nothing to do, nothing to raise
        CancelComposition();
        if (Replace(SelectionStart, SelectionEnd, text, TextUndoHistory.EditKind.Other)) NotifyChanged();
        MarkPaintDirty();
    }

    /// <summary>Drops a running composition, here and in the platform's input method: an edit or
    /// a selection made from code would otherwise land under a preedit the input method still
    /// places at the old caret.</summary>
    private void CancelComposition()
    {
        if (!_composition.IsActive) return;
        _composition.Clear();
        TextInputHost?.ClearComposition();
    }

    /// <summary>Called whenever the value changes — <see cref="Text"/>, an edit, Undo and Redo —
    /// for a subclass that keeps state derived from it (a combo box's open list).</summary>
    internal virtual void OnValueChanged() { }

    /// <summary>The text shown in the empty field. When the app gives the field no other name, it is
    /// the field's accessible name too, and a change of it is told as one.</summary>
    public string Placeholder
    {
        get => _placeholder;
        set
        {
            if (_placeholder == value) return;
            _placeholder = value;
            NotifyAccessibilityPropertyChanged(Accessibility.AccessibilityProperties.Name);
        }
    }
    private string _placeholder = "";
    public Color PlaceholderColor { get; set; } = new(150, 150, 150, 255);
    public Color SelectionColor { get; set; } = new(66, 135, 245, 80);
    public Color CursorColor { get; set; } = new(0, 0, 0, 255);
    public Color FocusBorderColor { get; set; } = new(66, 135, 245, 255);
    public float CursorWidth { get; set; } = 1.5f;

    /// <summary>Password entry: the value is drawn as bullets, assistive tech is told it is a
    /// password and given the bullets too, and Cut and Copy do nothing (Paste still works).
    /// The real text is still held in <see cref="Text"/> and reported through
    /// <see cref="TextChanged"/>.</summary>
    public bool Masked
    {
        get => _masked;
        set
        {
            if (_masked == value) return;
            _masked = value;
            // Once a password, never handed to the keyboard's copy (IInputMethodText), revealed or not.
            if (value) _wasMasked = true;
            _mapStale = true; // runs are not drawn over bullets
            _history.BreaksAtWords = !value;
            MarkLayoutDirty(); // the content is measured on what is shown
            MarkPaintDirty();
            // A reveal toggle must reach a reader now, not on the next layout-driven rebuild.
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.IsPassword);
            // And the platform's input method, if the field has the keyboard (the window arms it).
            if (_focused) FocusManager?.NotifyTextInputChanged();
        }
    }
    private bool _masked;
    private bool _wasMasked;

    /// <summary>
    /// What this field holds, for the platform's text input: on a phone, which keyboard it shows
    /// and whether it capitalizes and corrects (<see cref="TextInputKind"/>). <see cref="Masked"/>
    /// wins over it, so a masked field always asks for <see cref="TextInputKind.Password"/>. The
    /// builder is <c>.Kind(...)</c>.
    /// </summary>
    public TextInputKind InputKind
    {
        get => _inputKind;
        set
        {
            if (_inputKind == value) return;
            _inputKind = value;
            if (_focused) FocusManager?.NotifyTextInputChanged();
        }
    }
    private TextInputKind _inputKind;

    /// <summary>
    /// The value can be selected and copied, and the user cannot change it: typing, an input method, a
    /// paste, a cut, undo, a password manager and a reader's new value all leave it. The field keeps the
    /// focus, its caret and its place in Tab's order. <see cref="Text"/> still sets it from code.
    /// For a value the user cannot use at all right now, disable the field (<see cref="Element.IsEnabled"/>).
    /// </summary>
    public bool ReadOnly { get => IsReadOnlyField; set => IsReadOnlyField = value; }

    /// <summary>
    /// Misspelled words get a wavy line, and the menu on one offers what it may have been meant to be,
    /// "Add to dictionary" and "Ignore". For text the user writes in their own words, so off until asked
    /// for. The system's checker is asked, in the user's languages, or in the field's own
    /// (<see cref="Element.Language"/>). Never in a masked or read-only field, nor one
    /// whose <see cref="InputKind"/> is something else than text.
    /// The builder is <c>.SpellCheck()</c>.
    /// </summary>
    public bool SpellCheck
    {
        get => _spelling is not null;
        set => FieldSpelling.Turn(ref _spelling, this, value);
    }

    /// <summary>Words that are right in this field whatever a dictionary says: names of the app's, or of what the
    /// text is about. Letter case counts as the set's own comparer says. A set that grows while the field
    /// shows is taken up when the field is next drawn. Setting one turns <see cref="SpellCheck"/> on.</summary>
    public IReadOnlySet<string>? SpellCheckWords
    {
        get => _spelling?.Right;
        set
        {
            if (value is not null) SpellCheck = true;
            if (_spelling is { } spelling) spelling.Right = value;
        }
    }
    private FieldSpelling? _spelling;

    /// <summary>
    /// The most characters the user can put in the field, as <see cref="Text"/>'s length counts them
    /// (UTF-16 units, as HTML's <c>maxlength</c>: most emoji are 2 or more); null, the default, for no limit.
    /// What does not fit is left out: typed, pasted (the start goes in), chosen by an input method or
    /// set by a reader. A character is never split. A value set from code may be longer; it can then only
    /// get shorter.
    /// </summary>
    public int? MaxLength
    {
        get => _maxLength;
        set
        {
            if (value is { } length) ArgumentOutOfRangeException.ThrowIfNegative(length);
            _maxLength = value;
        }
    }
    private int? _maxLength;

    private protected override void OnTakesEditsChanged()
    {
        if (!TakesEdits) CancelComposition();
    }

    /// <summary>What this field asks of the platform's text input when it has focus.</summary>
    internal TextInputKind RequestedInputKind => Masked ? TextInputKind.Password : _inputKind;

    /// <summary>What stands in for each character of a masked value.</summary>
    internal const char MaskGlyph = '●';

    /// <summary>The value as it is shown: bullets while <see cref="Masked"/>, its atomic runs
    /// drawn as their shown text, the text itself otherwise. What a screen reader is given, so it
    /// learns no more than the screen shows.</summary>
    internal string ShownText => Masked ? new string(MaskGlyph, _text.Length) : Map?.Shown ?? _text;

    public Action<string>? TextChanged { get; set; }

    /// <summary>
    /// Clipboard reference — set by Application when the element is focused.
    /// </summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>
    /// IME host — set by Window when this element gains focus. Used to position
    /// the OS candidate window and cancel composition on blur.
    /// </summary>
    public ITextInputHost? TextInputHost { get; set; }

    /// <summary>
    /// Current IME preedit string. Empty when no composition is active.
    /// Exposed for tests and custom rendering hooks.
    /// </summary>
    public string CompositionText => _composition.Text ?? "";
    public int CompositionSegmentStart => _composition.SegmentStart;
    public int CompositionSegmentLength => _composition.SegmentLength;
    public bool IsComposing => _composition.IsActive;

    /// <summary>
    /// Whether this input draws a box of its own. Set false — see the <c>Chromeless()</c>
    /// builder — and the theme's background, border, corner radius and padding are left alone
    /// so the caller owns them.
    ///
    /// <para>For an input that lives inside a control someone else composed — a search box with
    /// a magnifier beside the text, a cell editor, the text half of a combo box. Without it
    /// there is no way to get one: <c>ApplyTheme</c> runs on every style pass and re-imposes the
    /// theme's box, so a background set on the instance survives exactly until the next pass and
    /// then silently reverts. The colours that are about the <i>text</i> — placeholder, caret,
    /// selection — still come from the theme, because those are not chrome.</para>
    ///
    /// <para>The element keeps whatever padding it was given (its own default, if none), since
    /// a caller composing the box usually wants to space the parts itself.</para>
    /// </summary>
    public bool DrawsChrome { get; set; } = true;

    // ──── Underline (see TextInputTheme.UnderlineColor) ────

    public Color? UnderlineColor { get; set; }
    public Color? FocusUnderlineColor { get; set; }
    public float UnderlineThickness { get; set; } = 1f;
    public float FocusUnderlineThickness { get; set; } = 2f;

    /// <summary>Fill while focused; null keeps <see cref="BoxElement.BackgroundColor"/>.</summary>
    public Color? FocusBackground { get; set; }

    private void DrawUnderline(IRenderContext ctx)
    {
        // Chromeless means the caller owns the box, and the underline is part of the box.
        if (!DrawsChrome) return;

        var color = _focused ? FocusUnderlineColor ?? UnderlineColor : UnderlineColor;
        if (color is not { } c) return;

        TextFieldUnderline.Draw(ctx, Layout.AbsoluteBorderBox, CornerRadius, c,
            _focused ? FocusUnderlineThickness : UnderlineThickness);
    }

    /// <summary>
    /// This field's own look, layered over the theme's: each knob resolves from here, then
    /// <see cref="TextInputTheme"/>, then the palette. Null: the theme's field. Compared by
    /// reference, so hand the same instance each build — a static on the app's UI helpers.
    /// Where the theme's field is flush, this is how a view gets a bordered one without a
    /// wrapper box.
    /// </summary>
    public TextInputStyle? Style
    {
        get => _style;
        set
        {
            if (ReferenceEquals(_style, value)) return;
            _style = value;
            MarkStyleDirty();
        }
    }
    private TextInputStyle? _style;

    // A read-only field types nothing: its letters are the app's shortcuts.
    internal override bool TakesTypedText => !ReadOnly;

    protected internal override void ApplyTheme(Theme theme)
    {
        var ti = theme.TextInput;
        var s = _style;
        if (DrawsChrome)
        {
            CornerRadius = s?.CornerRadius ?? ti.CornerRadius;
            // Another padding or border (a theme, a style set on the live field) lays the field
            // out again: a rebuild no longer does it for every field it patches.
            var box = BoxRead;
            var padding = s?.Padding ?? ti.Padding;
            var border = s?.BorderWidth ?? ti.BorderWidth;
            if (box.Padding != padding || box.BorderWidth != border)
            {
                Box.Padding = padding;
                Box.BorderWidth = border;
                MarkLayoutDirty();
            }
            BackgroundColor = s?.Background ?? ti.Background ?? theme.Background;
            BorderColor = s?.Border ?? ti.BorderColor ?? theme.ControlBorder;
        }
        // Theme font size is a default: an explicit builder FontSize wins and isn't
        // re-clobbered on the StyleResolver passes that aren't preceded by a rebuild
        // (matches TextAreaElement).
        Inherited.FontSize ??= s?.FontSize ?? ti.FontSize;
        FocusBorderColor = s?.FocusBorder ?? ti.FocusBorderColor ?? theme.Primary;
        UnderlineColor = s?.Underline ?? ti.UnderlineColor;
        FocusUnderlineColor = s?.FocusUnderline ?? ti.FocusUnderlineColor;
        UnderlineThickness = s?.UnderlineThickness ?? ti.UnderlineThickness;
        FocusUnderlineThickness = s?.FocusUnderlineThickness ?? ti.FocusUnderlineThickness;
        FocusBackground = s?.FocusBackground ?? ti.FocusBackground;
        PlaceholderColor = s?.Placeholder ?? ti.PlaceholderColor ?? theme.Secondary;
        SelectionColor = s?.Selection ?? ti.SelectionColor ?? theme.Selection;
        CursorColor = s?.Cursor ?? ti.CursorColor ?? theme.TextColor;
        if (_spelling is { } spelling) spelling.Color = theme.ErrorColor;
    }

    protected override void OnUnmounted()
    {
        _spelling?.Leave();
        base.OnUnmounted();
    }

    public TextInputElement()
    {
        IsFocusable = true;
        ShowsFocusVisual = false;   // draws its own
        Box.Padding = new Thickness(4, 8, 4, 8);
        // No font size of its own: ApplyTheme's `??=` fills it from the style or the theme,
        // and a builder .FontSize() set before that wins. A default here made the theme's
        // FontSize dead — the coalesce never saw a null.
        Inherited.Cursor = CursorType.Text;

        OnOwn<FocusEvent>(_ => { _focused = true; MarkPaintDirty(); });
        OnOwn<BlurEvent>(_ =>
        {
            _focused = false;
            _history.Seal();
            _spelling?.DoneTyping();
            CancelComposition();
            MarkPaintDirty();
        });
        OnOwn<TextInputEvent>(OnTextInput);
        OnOwn<TextEditingEvent>(OnTextEditing);
        OnOwn<KeyDownEvent>(OnKeyDown);
        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<PointerMoveEvent>(OnPointerMove);
        OnOwn<PointerUpEvent>(OnPointerUp);
    }

    private protected override Func<IReadOnlyList<ContextMenuItem>>? OwnContextMenuItems() => BuildContextMenuItems;

    private IReadOnlyList<ContextMenuItem> BuildContextMenuItems()
    {
        bool canCopy = HasSelection && !Masked;
        bool hasClipboard = Clipboard?.GetText() is not null;

        if (ReadOnly)
            return
            [
                ContextMenuItem.Edit(EditCommand.Copy, Copy, disabled: !canCopy),
                ContextMenuItem.Edit(EditCommand.SelectAll, SelectAll, disabled: _text.Length == 0),
            ];

        return
        [
            .. SpellingItems(),
            ContextMenuItem.Edit(EditCommand.Undo, () => Undo(), disabled: !CanUndo),
            ContextMenuItem.Edit(EditCommand.Redo, () => Redo(), disabled: !CanRedo),
            ContextMenuItem.Separator(),
            ContextMenuItem.Edit(EditCommand.Cut, () => { Cut(); MarkPaintDirty(); }, disabled: !canCopy),
            ContextMenuItem.Edit(EditCommand.Copy, Copy, disabled: !canCopy),
            ContextMenuItem.Edit(EditCommand.Paste, () => { Paste(); MarkPaintDirty(); }, disabled: !hasClipboard),
            ContextMenuItem.Separator(),
            ContextMenuItem.Edit(EditCommand.SelectAll, SelectAll, disabled: _text.Length == 0),
        ];
    }

    /// <summary>What the menu begins with on a misspelled word: suggestions, and the ways to say it is right.</summary>
    private IReadOnlyList<ContextMenuItem> SpellingItems() =>
        ShowsSpelling ? _spelling!.MenuItems(_text, 0, _text.Length, SelectionStart, SelectionEnd, Correct) : [];

    // The menu was open for a while: only if the word is still there.
    private void Correct(int start, string word, string correction)
    {
        if (string.CompareOrdinal(_text, start, word, 0, word.Length) != 0) return;
        if (Replace(start, start + word.Length, correction, TextUndoHistory.EditKind.Other)) NotifyChanged();
        MarkPaintDirty();
    }

    // A password is nobody's to check, nor one revealed after it was masked: its words would go to the
    // system's checker, and to the user's dictionary. An address or a number is not made of words, and with
    // atomic runs what is shown is not the value.
    private bool ChecksSpelling => _spelling is not null && !_masked && !_wasMasked && TakesEdits
        && _inputKind == TextInputKind.Text && Map is null;

    private bool ShowsSpelling => ChecksSpelling && !_composition.IsActive;

    /// <summary>True while the user is dragging to select text. Used by Application for pointer capture.</summary>
    public bool IsDragging => _isDragging;

    public static TextInputElement New(string text = "", [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new TextInputElement { _text = text, _cursorPos = text.Length, _selectionStart = text.Length }
            .WithOrigin(file, line);

    private void OnTextInput(TextInputEvent evt)
    {
        // An input method's edit, which the window applies whole (ApplyInputMethodEdit).
        if (!_focused || evt.IsInputMethodEdit) return;
        // IME commit arrives as a normal TextInput — the selection was already
        // consumed when composition started, so only clear the preedit.
        _composition.Clear();
        if (Replace(SelectionStart, SelectionEnd, evt.Text, TextUndoHistory.EditKind.Typing)) NotifyChanged();
        MarkPaintDirty();
    }

    // ──── An input method's copy of the value (docs/design/SOFT-KEYBOARD.md §11) ────

    // A masked value is never handed to the keyboard, nor one revealed after it was masked: a
    // revealed password asks for the text keyboard, which learns what it is given. With atomic runs
    // the keyboard would edit what is shown, which is not the value.
    string? IInputMethodText.InputMethodText => ReadOnly || _masked || _wasMasked || Map is not null ? null : _text;
    int IInputMethodText.InputMethodAnchor => _selectionStart;
    int IInputMethodText.InputMethodCaret => _cursorPos;

    void IInputMethodText.ApplyInputMethodEdit(int start, int end, string text, int anchor, int caret)
    {
        if (ReadOnly) return;
        _composition.Clear();
        bool edited = start != end || text.Length > 0;
        int whole = _text.Length - (end - start) + text.Length;
        if (edited)
            edited = Replace(start, end, text,
                TextUndoHistory.KindOfInputMethodEdit(start, end, text.Length, SelectionStart, SelectionEnd));
        // Cut to MaxLength, it leaves the caret after what went in; the keyboard is told so next.
        if (_text.Length != whole) (anchor, caret) = (_selectionStart, _cursorPos);
        int a = SnapToBoundary(Math.Clamp(anchor, 0, _text.Length));
        int c = SnapToBoundary(Math.Clamp(caret, 0, _text.Length));
        if (a != _selectionStart || c != _cursorPos)
        {
            // Where the keyboard left it: its own caret keys, or a word it put in with the caret
            // elsewhere. A caret moved ends the undo step, as a click does.
            (_selectionStart, _cursorPos) = (a, c);
            _history.Seal();
            CaretMoved();
        }
        if (edited) NotifyChanged();
        MarkPaintDirty();
    }

    private void OnTextEditing(TextEditingEvent evt)
    {
        if (!_focused || ReadOnly) return;
        // IMEs replace the current selection on first composition event.
        if (!_composition.IsActive && evt.Text.Length > 0 && HasSelection)
            DeleteSelection();
        _composition.Set(evt.Text, evt.SegmentStart, evt.SegmentLength);
        MarkPaintDirty();
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused) return;

        bool shift = evt.Modifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = evt.Modifiers.HasFlag(KeyModifiers.Ctrl);

        // Letter chords go by the letter on the key, not its position: on a German keyboard the
        // key KeyCode calls Y is the one printed Z, and Ctrl+Z there must undo, not redo.
        if (ctrl && TryLetterShortcut(evt.ShortcutLetter, shift))
        {
            // Marked, not stopped: the key still bubbles, and an app's handler that checks
            // Handled leaves it (KeyDownEvent.TargetTakesText).
            evt.Handled = true;
            MarkPaintDirty();
            return;
        }

        // On a D-pad (ArrowKeysMoveFocus) a bare Left at the start and Right at the end leave the field,
        // as an Android TV's fields do: with no Tab, the field's edge is the way out of it, and an empty
        // Search field on a Shield kept the D-pad from the rail. docs/design/DPAD-FOCUS.md §4. In a line read
        // from the right its start is at the right.
        if (FocusManager is { ArrowKeysMoveFocus: true } && !shift && !ctrl && !HasSelection
            && evt.Key is KeyCode.Left or KeyCode.Right
            && _cursorPos == (evt.Key == KeyCode.Left != ReadsFromRight ? 0 : _text.Length))
            return;

        switch (evt.Key)
        {
            case KeyCode.Left:
                if (ctrl)
                    MoveCursorByWord(on: ReadsFromRight, shift);
                else
                    MoveCursor(-1, shift);
                break;

            case KeyCode.Right:
                if (ctrl)
                    MoveCursorByWord(on: !ReadsFromRight, shift);
                else
                    MoveCursor(1, shift);
                break;

            case KeyCode.Home:
                MoveCursorTo(0, shift);
                break;

            case KeyCode.End:
                MoveCursorTo(_text.Length, shift);
                break;

            case KeyCode.Backspace when !ReadOnly:
                if (HasSelection)
                    DeleteSelection();
                else if (_cursorPos > 0)
                {
                    int target = ctrl ? FindWordBoundaryLeft(_cursorPos) : StepLeft(_cursorPos);
                    Replace(target, _cursorPos, "", TextUndoHistory.EditKind.DeleteBackward);
                }
                NotifyChanged();
                break;

            case KeyCode.Delete when !ReadOnly:
                if (HasSelection)
                    DeleteSelection();
                else if (_cursorPos < _text.Length)
                {
                    int target = ctrl ? FindWordBoundaryRight(_cursorPos) : StepRight(_cursorPos);
                    Replace(_cursorPos, target, "", TextUndoHistory.EditKind.DeleteForward);
                }
                NotifyChanged();
                break;

            default:
                return; // Don't mark paint dirty for unhandled keys
        }

        evt.Handled = true;
        MarkPaintDirty();
    }

    /// <summary>Ctrl plus a letter: select all, the clipboard, undo and redo. False for a letter
    /// the field has no use for, which leaves the key to the rest of the handler; a read-only one
    /// takes the two that do not edit.</summary>
    private bool TryLetterShortcut(char letter, bool shift)
    {
        switch (letter)
        {
            case 'a': SelectAll(); return true;
            case 'c': Copy(); return true;
            case 'x' when !ReadOnly: Cut(); return true;
            case 'v' when !ReadOnly: Paste(); return true;
            case 'z' when !ReadOnly: if (shift) Redo(); else Undo(); return true;
            case 'y' when !ReadOnly: Redo(); return true;
            default: return false;
        }
    }

    // A masked value never reaches the clipboard, where any application can read it — what
    // browsers do with a password field. Cut does nothing at all, rather than delete what it
    // would not copy.
    //
    // While atomic runs are drawn, the clipboard gets what is shown (\xE9, never the lone surrogate
    // no clipboard carries), and the field remembers what that stood for: pasting the same text back
    // puts the value's characters back, so a cut and paste keeps a name's bytes.
    private void Copy()
    {
        if (HasSelection && !Masked && Clipboard is not null)
            PutSelectionOnClipboard(Clipboard);
    }

    private void Cut()
    {
        if (!HasSelection || Masked || Clipboard is null) return;
        PutSelectionOnClipboard(Clipboard);
        DeleteSelection();
        NotifyChanged();
    }

    private void PutSelectionOnClipboard(IClipboard clipboard)
    {
        var shown = SelectedShownText;
        clipboard.SetText(shown);
        _lastCopy = Map is null ? null : (shown, SelectedText);
    }

    private void Paste()
    {
        if (Clipboard?.GetText() is not { } clipText) return;
        // Only into a field that still has runs to show it (the value it pasted into may have none
        // yet): without them, or masked, the value's characters (a lone surrogate) could not be shown.
        if (_atomicRuns is not null && !Masked && _lastCopy is { } copy && clipText == copy.Shown) clipText = copy.Value;
        if (Replace(SelectionStart, SelectionEnd, clipText, TextUndoHistory.EditKind.Other)) NotifyChanged();
    }

    /// <summary>What an assistive tool's set-value does (UIA's value pattern): the whole value
    /// replaced as a paste over Ctrl+A would, one edit Ctrl+Z takes back, told through
    /// <see cref="TextChanged"/>. Nothing while an input method is composing.
    /// A reader sends what it was given, the shown text: with atomic runs, only the stretch it
    /// changed is replaced, widened to whole runs, so the escapes it left alone keep the characters
    /// they stand for.</summary>
    internal void SetValueFromAssistiveTool(string value)
    {
        if (ReadOnly || _composition.IsActive) return;
        if (Map is not { } map)
        {
            if (value == _text) return;
            Replace(0, _text.Length, value, TextUndoHistory.EditKind.Other);
        }
        else
        {
            var shown = map.Shown;
            if (value == shown) return;
            int prefix = 0, max = Math.Min(shown.Length, value.Length);
            while (prefix < max && shown[prefix] == value[prefix]) prefix++;
            // Not into a run: text added before an escape that starts as the escape does
            // ("\\xE9" for "\xE9") is an insertion before it, not a change of it.
            prefix = map.ToShown(map.FromShown(prefix, -1));
            int suffix = 0;
            while (suffix < max - prefix && shown[^(suffix + 1)] == value[^(suffix + 1)]) suffix++;
            int start = map.FromShown(prefix, -1), end = map.FromShown(shown.Length - suffix, 1);
            int keptAfter = shown.Length - map.ToShown(end);
            Replace(start, end, value[map.ToShown(start)..(value.Length - keptAfter)], TextUndoHistory.EditKind.Other);
        }
        NotifyChanged();
        MarkPaintDirty();
    }

    /// <summary>A reader's selection, from <paramref name="anchor"/> to <paramref name="caret"/>
    /// (offsets in the shown text the reader was given, clamped, widened to whole atomic runs and
    /// kept off the middle of a surrogate pair), as a click there would leave it: no edit, the
    /// current undo step ended. Nothing while an input method is composing.</summary>
    internal void SetSelectionFromAssistiveTool(int anchor, int caret)
    {
        if (_composition.IsActive) return;
        int length = ShownText.Length;
        int a = Math.Clamp(anchor, 0, length), c = Math.Clamp(caret, 0, length);
        _selectionStart = SnapToBoundary(Map?.FromShown(a, Math.Sign(a - c)) ?? a);
        _cursorPos = SnapToBoundary(Map?.FromShown(c, Math.Sign(c - a)) ?? c);
        _history.Seal();
        CaretMoved();
        MarkPaintDirty();
    }

    /// <summary>The one way the value is edited: the range [<paramref name="start"/>,
    /// <paramref name="end"/>) becomes <paramref name="inserted"/>, the caret lands collapsed
    /// after it, and the undo history hears about it. An edit that bypasses this is one Ctrl+Z
    /// cannot take back — and the next undo then finds text it does not describe and drops the
    /// history. It is what refuses an edit while <see cref="ReadOnly"/> and cuts one to
    /// <see cref="MaxLength"/>; false when that left nothing to do.</summary>
    private bool Replace(int start, int end, string inserted, TextUndoHistory.EditKind kind)
    {
        if (ReadOnly) return false;
        var fitting = TextLimit.Fit(inserted, _maxLength, _text.Length - (end - start));
        if (fitting.Length == 0 && inserted.Length > 0 && start == end) return false;
        inserted = fitting;
        var next = string.Concat(_text.AsSpan(0, start), inserted, _text.AsSpan(end));
        // Built before anything is committed: a run function that throws leaves the field as it was.
        var map = BuildShownMap(next, _atomicRuns, _spans);
        _history.Record(kind, start, _text[start..end], inserted, _cursorPos, _selectionStart);
        _text = next;
        SetMap(map);
        _cursorPos = _selectionStart = SnapToBoundary(start + inserted.Length, 1);
        _spelling?.Edited(kind, _cursorPos);
        RemeasureIfValueWidthChanged();
        OnValueChanged();
        return true;
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (evt.Button == PointerEvent.RightButton && !OnTrailingSlot(evt))
        {
            // The menu that opens next is about what is under the pointer: a press outside the selection
            // moves the caret there first, as the rich text editor's does.
            int pressed = PositionFromPoint(PointerToLayout(evt.Position));
            if (!HasSelection || pressed < SelectionStart || pressed > SelectionEnd)
                PlaceCaretAt(evt.Position, 1, KeyModifiers.None);
            else _spelling?.DoneTyping();
            return;
        }
        if (evt.Button != 0) return;
        _touchPress = null;
        // A press in a subclass's trailing strip is the subclass's: no caret moves, no drag starts.
        if (OnTrailingSlot(evt)) return;

        // A finger's press may be a scroll starting, which must leave the caret where it is, and the
        // keyboard's copy of it with it, as Android's does: the caret goes to the tap, at its release
        // (OnPointerUp). A scroll that takes the finger cancels the press. It moved the caret under
        // every scroll that started on the focused field. A finger's drag does not select either, as
        // on a phone: a sideways one moves the caret and an upright one scrolls (the window's
        // gestures), and a long press selects.
        if (evt.PointerType == PointerType.Touch)
        {
            _isDragging = false;
            _touchPress = TouchPress.Of(evt);
            return;
        }

        // The word (or the whole value) is taken on the second press, not on the release that
        // completes the double-click: the button is still down, so the drag that follows keeps
        // extending the selection a word at a time.
        PlaceCaretAt(evt.Position, evt.ClickCount, evt.Modifiers);
        _isDragging = true;
    }

    /// <summary>A finger's press on the text, which its tap acts on (<see cref="OnPointerUp"/>): its
    /// point, its place in a double tap's run and its modifiers. Null for none.</summary>
    private TouchPress? _touchPress;

    /// <summary>A finger's tap, a release within the touch slop of its press as a click is: what the
    /// mouse's press does, at the press's point, made now: the caret there, or the word for the second
    /// tap of a double tap. At the release, not the click: a handler for the click would be the
    /// field's ninth, and double its handler array.</summary>
    private void TakeTouchTap(PointerUpEvent evt)
    {
        if (_touchPress is not { } press) return;
        _touchPress = null;
        if (press.IsTapBy(evt))
            PlaceCaretAt(press.At, press.ClickCount, press.Modifiers);
    }

    /// <summary>A press's caret, at window point <paramref name="position"/>: there, or the word or
    /// the value around it for a double or triple press; Shift moves the caret alone.</summary>
    private void PlaceCaretAt(Point position, int clickCount, KeyModifiers modifiers)
    {
        int pos = PositionFromPoint(PointerToLayout(position));
        _dragUnit = DragSelection.UnitFor(clickCount);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        if (shift && _dragUnit == SelectionUnit.Character)
        {
            _cursorPos = pos;
        }
        else
        {
            _dragAnchor = UnitRangeAt(pos);
            (_selectionStart, _cursorPos) = _dragAnchor;
        }

        _history.Seal();
        _spelling?.DoneTyping();
        CaretMoved();
        MarkPaintDirty();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_isDragging) return;

        DragTo(evt.Position);
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        _isDragging = false;
        TakeTouchTap(evt);
    }

    /// <summary>The range one drag step covers at <paramref name="pos"/>, under the unit the
    /// press that started the drag settled on.</summary>
    private (int Start, int End) UnitRangeAt(int pos) => _dragUnit switch
    {
        SelectionUnit.Word => Masked ? (0, _text.Length) : SnapOutward(WordBoundary.RangeAt(_text, pos)),
        // One line is the whole value here — an input holds no line breaks to divide it.
        SelectionUnit.Line => (0, _text.Length),
        _ => (pos, pos),
    };

    private (int Start, int End) SnapOutward((int Start, int End) range) =>
        (SnapToBoundary(range.Start, -1), SnapToBoundary(range.End, 1));

    // A pointer's point, from a move or from the window while the drag is held outside.
    private void DragTo(Point position)
    {
        int pos = PositionFromPoint(PointerToLayout(position));
        if (_dragUnit == SelectionUnit.Character)
            _cursorPos = pos;
        else
            (_selectionStart, _cursorPos) = DragSelection.Extend(_dragAnchor, UnitRangeAt(pos));
        CaretMoved();
        MarkPaintDirty();
    }

    /// <summary>
    /// Called by Application to update drag selection when pointer is outside this element's bounds.
    /// </summary>
    public void UpdateDragPosition(Point position)
    {
        if (!_isDragging) return;
        DragTo(position);
    }

    /// <summary>
    /// Called by Application when pointer is released during a drag capture.
    /// </summary>
    public void EndDrag()
    {
        _isDragging = false;
    }

    // ──── Touch text editing (docs/design/SOFT-KEYBOARD.md §4) ────

    /// <summary>The insertion handle is being dragged: the caret moves with no selection.</summary>
    private bool _touchCaretOnly;

    bool ITouchTextEditing.HasTouchSelection => HasSelection;

    /// <inheritdoc/>
    /// <remarks>As tall as the field, where the caret is, or what is selected.</remarks>
    public override Rect ContextMenuAnchor
    {
        get
        {
            var box = WindowBorderBox;
            return new Rect(ITouchTextEditing.MenuAnchor(this).X, box.Y, 0, box.Height);
        }
    }

    (Rect Start, Rect End)? ITouchTextEditing.TouchCaretBoxes() =>
        _renderCtx is null ? null : (CaretBoxAt(SelectionStart), CaretBoxAt(SelectionEnd));

    /// <summary>The caret's box before character <paramref name="index"/>, as the field draws it.</summary>
    internal Rect CaretBoxAt(int index)
    {
        var contentBox = TextBox;
        var style = ResolvedInherited;
        var shown = ShownText;
        float x = shown.Length > 0 ? _renderCtx!.TextCaretX(shown, style, Math.Clamp(ToShown(index), 0, shown.Length)) : 0;
        float height = _renderCtx!.MeasureText("X", style).Height;
        return new Rect(CaretLeft(LineLeft(contentBox, _renderCtx, shown, style), x), contentBox.Y + (contentBox.Height - height) / 2, CursorWidth, height);
    }

    void ITouchTextEditing.TouchSelectWordAt(Point position)
    {
        int pos = PositionFromPoint(position);
        // Past the text's end, the caret goes there and no word is selected, as Android's EditText
        // does, so the bar offers Paste at the end. The last word was selected, and nothing could be
        // pasted after it (a Galaxy S25).
        if (pos == _text.Length && _renderCtx is not null
            && (ReadsFromRight ? position.X < CaretBoxAt(pos).X : position.X > CaretBoxAt(pos).Right))
            (_selectionStart, _cursorPos) = (pos, pos);
        else
        {
            _dragUnit = SelectionUnit.Word;
            _dragAnchor = UnitRangeAt(pos);
            (_selectionStart, _cursorPos) = _dragAnchor;
        }
        _history.Seal();
        CaretMoved();
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchExtendSelectionTo(Point position)
    {
        var to = DragSelection.Extend(_dragAnchor, UnitRangeAt(PositionFromPoint(position)));
        if (to == (_selectionStart, _cursorPos)) return;
        (_selectionStart, _cursorPos) = to;
        CaretMoved();
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchBeginHandleDrag(bool movesEnd)
    {
        _touchCaretOnly = !HasSelection;
        if (!_touchCaretOnly)
        {
            int start = SelectionStart, end = SelectionEnd;
            (_selectionStart, _cursorPos) = movesEnd ? (start, end) : (end, start);
        }
        _history.Seal();
        CaretMoved();
    }

    void ITouchTextEditing.TouchBeginCaretDrag()
    {
        _touchCaretOnly = true;
        _selectionStart = _cursorPos;
        _history.Seal();
        CaretMoved();
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchDragHandleTo(Point position)
    {
        int pos = PositionFromPoint(position);
        if (pos == _cursorPos || (!_touchCaretOnly && pos == _selectionStart)) return;
        _cursorPos = pos;
        if (_touchCaretOnly) _selectionStart = pos;
        CaretMoved();
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchEndHandleDrag() => _touchCaretOnly = false;

    IReadOnlyList<ContextMenuItem> ITouchTextEditing.TouchEditItems() => BuildContextMenuItems();

    // A point in layout space: a pointer's goes through PointerToLayout first, as layout is
    // unscrolled and a scroll view above the field moves it only when painting.
    private int PositionFromPoint(Point layoutPoint)
    {
        var contentBox = TextBox;
        float clickX = layoutPoint.X - LineLeft(contentBox, _renderCtx, ShownText, ResolvedInherited);
        int shownPos = HitTestTextPosition(clickX);
        if (Map is not { } map) return SnapToBoundary(shownPos);

        // Inside a run's shown text: the edge nearer the click, by where each edge is drawn.
        int r = map.RunAtShown(shownPos);
        if (r < 0) return SnapToBoundary(map.FromShown(shownPos, 0));
        var shown = map.Shown;
        var style = ResolvedInherited;
        int from = map.ToShown(map.Runs[r].Start), to = from + map.Runs[r].Shown.Length;
        float x0 = _renderCtx?.TextCaretX(shown, style, from) ?? MeasureSubstring(shown, from, style);
        float x1 = _renderCtx?.TextCaretX(shown, style, to) ?? MeasureSubstring(shown, to, style);
        return Math.Abs(clickX - x0) <= Math.Abs(clickX - x1) ? map.Runs[r].Start : map.Runs[r].End;
    }

    private void MoveCursor(int delta, bool extendSelection)
    {
        MoveCursorBy(delta, extendSelection);
        CaretMoved();
    }

    private void MoveCursorBy(int delta, bool extendSelection)
    {
        _history.Seal();
        if (!extendSelection && HasSelection)
        {
            // Collapse selection in the direction of movement
            _cursorPos = delta < 0 != ReadsFromRight ? SelectionStart : SelectionEnd;
            _selectionStart = _cursorPos;
            return;
        }

        // On a line that mixes directions the arrow keys move the caret VISUALLY:
        // pressing Right on the last Latin character before a Hebrew word lands on
        // the right-hand end of that word, because that is what is next on screen.
        // A line that reads left to right says so and keeps the logical step below — as a masked
        // value's bullets do, so the caret's path cannot trace where the text changes direction.
        // The step is taken in the shown text and mapped back; a step into a run's shown text lands
        // on the run's edge in the direction the step moved in the text (in right-to-left text Right
        // lowers the offset), or the caret would snap back where it started and never cross the run.
        int caretShown = ToShown(_cursorPos);
        if (_renderCtx is not null
            && _renderCtx.TryMoveCaretVisually(ShownText, ResolvedInherited, caretShown, delta > 0, out int visual))
        {
            visual = Math.Clamp(visual, 0, ShownText.Length);
            _cursorPos = SnapToBoundary(Map?.FromShown(visual, Math.Sign(visual - caretShown)) ?? visual,
                Math.Sign(visual - caretShown));
            if (!extendSelection)
                _selectionStart = _cursorPos;
            return;
        }

        // Step by codepoint, not UTF-16 code unit, so emojis move as one.
        _cursorPos = delta < 0 ? StepLeft(_cursorPos) : StepRight(_cursorPos);
        if (!extendSelection)
            _selectionStart = _cursorPos;
    }

    private void MoveCursorTo(int pos, bool extendSelection)
    {
        _history.Seal();
        _cursorPos = SnapToBoundary(Math.Clamp(pos, 0, _text.Length), Math.Sign(pos - _cursorPos));
        if (!extendSelection)
            _selectionStart = _cursorPos;
        CaretMoved();
    }

    private void MoveCursorByWord(bool on, bool extendSelection) =>
        MoveCursorTo(on ? FindWordBoundaryRight(_cursorPos) : FindWordBoundaryLeft(_cursorPos), extendSelection);

    /// <summary>Whether the value as shown is read from the right: its start is on the right, and the words
    /// before one are to the right of it.</summary>
    private bool ReadsFromRight => ResolvedInherited.TextDirection != TextDirection.Ltr && RtlText.ReadsFromRight(ShownText, ResolvedInherited.TextDirection);

    // ──── Where the line is ────

    /// <summary>Where the line's left end is drawn, its scroll taken off: at the text box's left edge, or as
    /// far before its right edge as the line is wide, where a line starts on the right. The scroll is how far
    /// the line has gone past the side it starts on.</summary>
    private float LineLeft(in Rect textBox, IRenderContext? ctx, string shown, ResolvedInheritedStyle style) =>
        LineLeft(textBox, ReachOf(ctx, shown, style), _scrollOffset);

    private float LineLeft(in Rect textBox, LineReach line, float scroll) =>
        IsRightToLeft ? textBox.Right - line.Right + scroll : textBox.X - line.Left - scroll;

    /// <summary>A line's letters are from 0 to <paramref name="Letters"/>, and the line from <paramref name="Left"/>
    /// to <paramref name="Right"/>: white space it ends in can be past its letters, at the left of them where it is
    /// read from the right, and the caret goes there too.</summary>
    private readonly record struct LineReach(float Letters, float Left, float Right)
    {
        public float Width => Right - Left;
    }

    private LineReach ReachOf(IRenderContext? ctx, string shown, ResolvedInheritedStyle style)
    {
        if (shown.Length == 0) return default;
        float width = ctx?.MeasureText(shown, style).Width ?? MeasureSubstring(shown, shown.Length, style);
        if (ctx is null || !char.IsWhiteSpace(shown[^1])) return new LineReach(width, 0f, width);
        float end = ctx.TextCaretX(shown, style, shown.Length);
        return new LineReach(width, Math.Min(0f, end), Math.Max(width, end));
    }

    /// <summary>How far a boundary is from the side the line starts on.</summary>
    private float AlongLine(LineReach line, float x) => IsRightToLeft ? line.Right - x : x - line.Left;

    /// <summary>The caret's left edge at a boundary <paramref name="x"/> along a line drawn from
    /// <paramref name="lineLeft"/>: it stands after the boundary, on the side a line goes on to.</summary>
    private float CaretLeft(float lineLeft, float x) => lineLeft + x - (IsRightToLeft ? CursorWidth : 0f);

    // A masked value is one word, as a browser's password field is: a caret that stopped at
    // its word boundaries would show where its spaces and punctuation are.
    private int FindWordBoundaryLeft(int from) => Masked ? 0 : SnapToBoundary(WordBoundary.WordLeft(_text, from), -1);

    private int FindWordBoundaryRight(int from) => Masked ? _text.Length : SnapToBoundary(WordBoundary.WordRight(_text, from), 1);

    private void DeleteSelection()
    {
        if (!HasSelection) return;
        Replace(SelectionStart, SelectionEnd, "", TextUndoHistory.EditKind.Other);
    }

    private void NotifyChanged()
    {
        TextChanged?.Invoke(_text);
        NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
    }

    /// <summary>
    /// Given an X position in text space, returns the character index closest to it.
    /// </summary>
    private int HitTestTextPosition(float x)
    {
        // Hit what is drawn: bullets, for a masked value.
        var shown = ShownText;
        if (shown.Length == 0) return 0;

        var style = ResolvedInherited;
        if (_renderCtx is not null)
            return _renderCtx.TextOffsetAtX(shown, style, x);

        // No render context (tests): fall back to the same nearest-boundary search
        // over the estimated widths MeasureSubstring hands out.
        int lo = 0, hi = shown.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (MeasureSubstring(shown, mid, style) < x) lo = mid + 1;
            else hi = mid;
        }
        int before = Math.Max(0, lo - 1);
        return Math.Abs(MeasureSubstring(shown, before, style) - x) <= Math.Abs(MeasureSubstring(shown, lo, style) - x)
            ? before
            : lo;
    }

    private float MeasureSubstring(string text, int length, ResolvedInheritedStyle style)
    {
        if (length == 0) return 0;
        var sub = text[..length];
        if (_renderCtx is not null)
            return _renderCtx.MeasureText(sub, style).Width;
        return sub.Length * style.FontSize * 0.6f; // fallback for tests
    }

    /// <summary>Default content width for an input with no text and no explicit width,
    /// so a bare flex child still occupies a visible box.</summary>
    private const float DefaultContentWidth = 120f;

    /// <summary>A strip at the content box's end that the text, its hit test and the measure
    /// leave free, for a subclass to draw in (a combo box's drop button).</summary>
    internal virtual float TrailingReserve => 0f;

    /// <summary>Whether a press is on what stands in <see cref="TrailingReserve"/>: from there to the field's
    /// edge, and at least a target's width of the field (<see cref="HitTester.MinTarget"/>).</summary>
    private protected bool OnTrailingSlot(PointerEvent evt)
    {
        if (TrailingReserve <= 0) return false;
        var (box, text) = (Layout.AbsoluteBorderBox, TextBox);
        float x = PointerToLayout(evt.Position).X;
        return IsRightToLeft ? x <= Math.Max(text.X, box.X + HitTester.MinTarget) : x >= Math.Min(text.Right, box.Right - HitTester.MinTarget);
    }

    /// <summary>The content box less <see cref="TrailingReserve"/>: where the text goes.</summary>
    private protected Rect TextBox
    {
        get
        {
            var content = Layout.AbsoluteContentBox;
            return FromStart(content, content with { Width = Math.Max(0, content.Width - TrailingReserve) });
        }
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        var style = ResolvedInherited;
        // Height comes from the font's line box. Without this, a bare flex-child
        // input (no explicit Height) measures its content as zero and paints
        // nothing — text, caret and placeholder all live inside a collapsed box.
        float lineHeight = ctx.MeasureText("Ag", style, float.PositiveInfinity, 1).Height;
        if (lineHeight <= 0) lineHeight = style.FontSize * 1.4f;

        // A default content width keeps an ungrown input visible; a flex-grown or
        // explicitly-sized input still wins (grow and forced sizing override the
        // measured content size).
        // The bullets' width for a masked value: a field that grows with its content would
        // otherwise trace the text with its edge.
        float textWidth = string.IsNullOrEmpty(_text)
            ? 0f
            : ctx.MeasureText(ShownText, style, float.PositiveInfinity, 1).Width;
        float width = Math.Max(textWidth + CursorWidth, DefaultContentWidth) + TrailingReserve;
        _measuredWidth = width;

        return new Size(width, lineHeight);
    }

    /// <summary>
    /// The field's minimum is its empty width, whatever it holds, as a browser's <c>&lt;input&gt;</c>
    /// sizes by its <c>size</c>, not its value. A flex item shrinks no narrower than this (its
    /// automatic minimum, LayoutEngine.AutomaticMinMain), and it was the value's width: a long value
    /// held a shrinking row past its container (Organizer's command bar, worked around with
    /// <c>MinWidth(0)</c>). A narrowed field scrolls its text to the caret, as it does at a set width.
    /// </summary>
    internal override float MeasureMinContentWidth(IMeasureContext ctx) =>
        Math.Max(CursorWidth, DefaultContentWidth) + TrailingReserve;

    // The width the last measure gave, for an edit to compare its value's width with; NaN before one.
    private float _measuredWidth = float.NaN;

    /// <summary>
    /// The value changed: lays the field out again when its content width changed with it. A field
    /// sized by its value kept the width of the value it was last laid out with while it was typed
    /// in, as an edit marked paint only and a rebuild handing back the typed value found nothing new
    /// (<see cref="PatchFrom"/> compares with the live text). A set width, which the value never
    /// moves, asks for nothing; nor a width that stays at the empty field's.
    /// </summary>
    private void RemeasureIfValueWidthChanged()
    {
        if (float.IsNaN(_measuredWidth) || BoxRead.Width.Resolve(LayoutSpace.Unbounded) is not null) return;
        if (_renderCtx is { } ctx)
        {
            float text = _text.Length == 0 ? 0f : ctx.MeasureText(ShownText, ResolvedInherited).Width;
            float width = Math.Max(text + CursorWidth, DefaultContentWidth) + TrailingReserve;
            if (Math.Abs(width - _measuredWidth) < 0.5f) return;
        }
        _measuredWidth = float.NaN;   // marked once; the next measure records it again
        MarkLayoutDirty();
    }

    // The line the field reserves — an "X" — centred in the content box, as Render places it.
    // Measured on that "X" rather than the value, so the field's baseline does not move with
    // what is typed in it.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx)
    {
        var style = ResolvedInherited;
        float line = ctx.MeasureText("X", style, float.PositiveInfinity, 1).Height;
        return ContentTop + (ContentSizeOf(borderBox).Height - line) / 2
            + ctx.MeasureFirstBaseline("X", style, float.PositiveInfinity, 1);
    }

    public override void Render(IRenderContext ctx)
    {
        _renderCtx = ctx; // cache for hit-testing

        // Draw background/border
        var origBorder = BorderColor;
        var origBackground = BackgroundColor;
        if (_focused)
        {
            BorderColor = FocusBorderColor;
            if (FocusBackground is { } fb) BackgroundColor = fb;
        }
        base.Render(ctx);
        if (_focused)
        {
            BorderColor = origBorder;
            BackgroundColor = origBackground;
        }

        DrawUnderline(ctx);

        var contentBox = TextBox;
        var style = ResolvedInherited;

        // When composing, the preedit is visually inserted at the caret but not
        // part of _text. displayText contains both for measurement/rendering.
        bool composing = _composition.IsActive;
        // Bullets for a masked value, the preedit among them while an input method composes —
        // it is what is being typed, and the input method's own window shows it anyway. Every
        // width below is measured on this, never on _text: a highlight or a caret placed by the
        // real glyphs would trace what the bullets hide.
        string shown = ShownText;
        // Where the caret is in what is drawn: an atomic run's shown text is longer than its value.
        int caretShown = ToShown(_cursorPos);
        string displayText = composing
            ? string.Concat(shown.AsSpan(0, caretShown), _composition.Text, shown.AsSpan(caretShown))
            : shown;

        // IME caret placement. SDL's start/length are ambiguous (Wayland
        // sends cursor_begin/cursor_end, other backends send active-segment
        // start/length). When the IME doesn't specify anything non-trivial
        // (both zero), put the caret at the end of the preedit — the
        // behavior users expect and what Firefox/Chrome/GTK do. Otherwise
        // trust the IME's specified position.
        int caretIndex;
        if (composing)
        {
            if (_composition.SegmentStart == 0 && _composition.SegmentLength == 0)
                caretIndex = caretShown + _composition.Text.Length;
            else
                caretIndex = caretShown + _composition.SegmentStart + _composition.SegmentLength;
        }
        else
        {
            caretIndex = caretShown;
        }

        float cursorX = displayText.Length > 0
            ? ctx.TextCaretX(displayText, style, caretIndex)
            : 0;
        var line = ReachOf(ctx, displayText, style);

        // Auto-scroll to keep cursor visible. Clamp to [0, maxScroll] so that
        // when the text shrinks (e.g. after an IME commit replaces a wide
        // preedit with shorter committed text) the offset snaps back and the
        // caret doesn't end up pinned to the left edge.
        float scrollPadding = style.FontSize;
        _scrollOffset = ScrollToShow(_scrollOffset, AlongLine(line, cursorX), line.Width, contentBox.Width, CursorWidth, scrollPadding);
        float lineLeft = LineLeft(contentBox, line, _scrollOffset);

        ctx.PushClip(contentBox);

        // Selection highlight (suppressed during composition — IMEs don't show it)
        if (HasSelection && !composing)
        {
            // One rect per contiguous visual stretch: a selection spanning a
            // direction change covers two pieces of the line, not the gap between.
            foreach (var r in ctx.TextSelectionRanges(shown, style, ToShown(SelectionStart), ToShown(SelectionEnd)))
                ctx.DrawRect(new Rect(
                    lineLeft + r.X0, contentBox.Y,
                    r.X1 - r.X0, contentBox.Height), SelectionColor);
        }

        // The line sits in the middle of the content box, however tall the box is — the same
        // place the caret goes. Drawn into the whole box it sat at the top, which is why every
        // fixed-height field used to be an input inside a centring row.
        // A box shorter than the line trims both edges evenly rather than lopping off the
        // descenders, which is the kinder failure.
        float textHeight = ctx.MeasureText("X", style).Height;
        float textTop = contentBox.Y + (contentBox.Height - textHeight) / 2;
        NoteReaderLine(lineLeft, textTop - contentBox.Y, textHeight);

        // Draw text or placeholder
        if (displayText.Length == 0 && !string.IsNullOrEmpty(Placeholder) && !(LooksFocused && TakesEdits))
        {
            var placeholderStyle = style with { TextColor = PlaceholderColor };
            ctx.DrawText(Placeholder, new Rect(contentBox.X, textTop, contentBox.Width, textHeight),
                placeholderStyle, TextOverflow.Clip, 1);
        }
        else if (displayText.Length > 0)
        {
            // The room past the line's end is on the side it ends on, so the text stays where it is aligned.
            var textRect = new Rect(IsRightToLeft ? lineLeft - scrollPadding : lineLeft, textTop, line.Letters + scrollPadding, textHeight);
            // Paint-only syntax spans (e.g. mask token highlighting) — only when the display
            // text is the real value (not masked bullets or an IME preedit). Atomic runs keep their
            // style under a preedit, moved past it, so an escape never looks like typed text.
            var spans = Map is { } map
                ? composing ? ShiftPast(map.RunSpans, caretShown, _composition.Text.Length) : map.Spans
                : Masked || composing ? null : _spans;
            ctx.DrawText(displayText, textRect, style, TextOverflow.Clip, 1, spans);
            if (ShowsSpelling) DrawSpellingMarks(ctx, contentBox, lineLeft, textTop, style);
        }

        // Preedit underline
        if (composing)
        {
            float underlineY = textTop + textHeight;

            foreach (var r in ctx.TextSelectionRanges(displayText, style,
                caretShown, caretShown + _composition.Text.Length))
                ctx.DrawRect(new Rect(
                    lineLeft + r.X0, underlineY,
                    r.X1 - r.X0, 1f), CursorColor);

            if (_composition.SegmentLength > 0)
            {
                int segStartIdx = caretShown + _composition.SegmentStart;
                foreach (var r in ctx.TextSelectionRanges(displayText, style,
                    segStartIdx, segStartIdx + _composition.SegmentLength))
                    ctx.DrawRect(new Rect(
                        lineLeft + r.X0, underlineY,
                        r.X1 - r.X0, 2f), CursorColor);
            }
        }

        // Caret + IME area. In a read-only field too: the arrow keys move it, Shift selects from it, and
        // it is what shows the field has the focus.
        if (_focused && IsEffectivelyEnabled)
        {
            var caretRect = new Rect(CaretLeft(lineLeft, cursorX), textTop, CursorWidth, textHeight);
            ctx.DrawRect(caretRect, CursorColor);
            TextInputHost?.SetInputArea(caretRect, 0);
        }

        ctx.Pop(); // clip
    }

    private void DrawSpellingMarks(IRenderContext ctx, Rect contentBox, float lineLeft, float textTop, ResolvedInheritedStyle style)
    {
        var spelling = _spelling!;
        if (!spelling.Begin()) return;
        var marks = spelling.MarksOf(_text, 0, _text.Length, _focused ? _cursorPos : -1);
        if (marks.Count == 0) return;
        float baseline = textTop + ctx.MeasureFont(style).FirstBaseline(style.LineHeight);
        foreach (var (start, length) in marks)
            foreach (var r in ctx.TextSelectionRanges(_text, style, start, start + length))
                if (lineLeft + r.X1 > contentBox.X && lineLeft + r.X0 < contentBox.Right)
                    spelling.Draw(ctx, lineLeft + r.X0, lineLeft + r.X1, baseline, style.FontSize);
    }

    // The runs' spans with those at or after the caret moved past a preedit of length shift.
    private static TextSpan[] ShiftPast(TextSpan[] spans, int caret, int shift)
    {
        var moved = new TextSpan[spans.Length];
        for (int i = 0; i < spans.Length; i++)
            moved[i] = spans[i].Start >= caret ? spans[i] with { Start = spans[i].Start + shift } : spans[i];
        return moved;
    }

    // Its chrome is the theme's (compared on a themed twin); of what it copies below, the content
    // is measured on the value and the caret's width, so a change to either marks layout here.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(TextInputElement);
    private protected override bool PatchThemesTwin => GetType() == typeof(TextInputElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is TextInputElement input)
        {
            if (CursorWidth != input.CursorWidth || _text != (input.Text ?? ""))
                MarkLayoutDirty();
            Placeholder = input.Placeholder;
            DrawsChrome = input.DrawsChrome;
            Style = input.Style;
            PlaceholderColor = input.PlaceholderColor;
            SelectionColor = input.SelectionColor;
            CursorColor = input.CursorColor;
            FocusBorderColor = input.FocusBorderColor;
            UnderlineColor = input.UnderlineColor;
            FocusUnderlineColor = input.FocusUnderlineColor;
            UnderlineThickness = input.UnderlineThickness;
            FocusUnderlineThickness = input.FocusUnderlineThickness;
            FocusBackground = input.FocusBackground;
            CursorWidth = input.CursorWidth;
            TextChanged = input.TextChanged;
            // Unkeyed siblings match by position, so the live element patched here can be one
            // that was built unmasked — a username field the password field moved into.
            Masked = input.Masked;
            InputKind = input.InputKind;
            SpellCheck = input.SpellCheck;
            SpellCheckWords = input.SpellCheckWords;
            _maxLength = input._maxLength;
            Spans = input.Spans;
            AtomicRuns = input.AtomicRuns; // before Text, so the value's map is built once

            // Preserve the caret and selection across a reconcile patch. The Text
            // setter resets both to an end-collapsed default, which would wipe a
            // live selection (or jump the caret) whenever a MarkDirty() rebuilds
            // the tree while the user is editing — e.g. a Shift+Home selection
            // vanishing because an unrelated signal fired. When the incoming text
            // is the same string the user is already editing (the common
            // rebuild-on-keystroke case), restore the caret/anchor they placed.
            int caret = _cursorPos;
            int anchor = _selectionStart;
            var newText = input.Text ?? "";
            bool sameText = _text == newText;
            Text = newText;
            if (sameText)
            {
                _cursorPos = SnapToBoundary(Math.Clamp(caret, 0, _text.Length));
                _selectionStart = SnapToBoundary(Math.Clamp(anchor, 0, _text.Length));
            }
        }
    }
}
