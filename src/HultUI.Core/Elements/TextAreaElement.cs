using System.Runtime.InteropServices;
using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Spelling;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

public partial class TextAreaElement : BoxElement, IScrollbarDraggable, IAutoScrollable, IPanScrollable, ITouchTextEditing,
    IInputMethodText
{
    private string _text = "";
    private int _cursorPos;
    private int _selectionStart;
    private bool _focused;
    private bool _isDragging;
    private SelectionUnit _dragUnit;
    private (int Start, int End) _dragAnchor;
    private float _scrollOffsetY;
    private IRenderContext? _renderCtx;
    private CompositionState _composition;

    // Wrapped-line cache: each entry is the char index where that line starts.
    // Line i spans _lineStarts[i] .. _lineStarts[i+1]-1 (or end of text).
    // Kept until the text changes or one of what the breaks were found with does: the width,
    // the style's metrics, the render context and the UI culture (which picks Han faces). Every
    // rebuild of a parent hands the area its text again, and wrapping a large document again
    // for that was most of a keystroke elsewhere in the app.
    //
    // An edit patches the list in place (ComputeLineStarts): the rows of the hard lines it did
    // not touch are kept — those before it as they are, those after it moved by the characters
    // it added or took away — and only the lines it touched are wrapped again. _linesVersion
    // counts the times the list was worked out, and what was cut from it (ShowLines) is of one
    // version. _lineStarts stays when it is no longer valid, for the next pass to patch.
    private List<int>? _lineStarts;
    private bool _linesValid;
    private int _linesVersion;
    private float _lastWrapWidth;
    private ResolvedInheritedStyle _linesStyle;
    private IRenderContext? _linesContext;
    private System.Globalization.CultureInfo? _linesCulture;

    // The rows of the lines an edit touched, worked out before they go into _lineStarts, kept
    // between passes unless a pass left it large; and where the user-perceived characters of a
    // line being wrapped end, as far as its rows' searches read (Clusters).
    private List<int>? _touchedStarts;
    private Clusters? _clusters;

    // The height of a row, for the style metrics it was measured in.
    private float _lineHeight;
    private ResolvedInheritedStyle _lineHeightStyle;

    // The width of each hard line by its number, NaN where it was not measured, for the text in
    // _widthsText. Line starts are worked out again for every line on a resize, and for the lines
    // an edit touched on an edit, and a line that fits is the width of it; this keeps that width
    // for each line the edit did not touch — those before it at the same number, those after it
    // shifted by the lines it added or took away (CarryLineWidths) — so neither measures a line
    // again; the same comparison says which lines' rows an edit keeps. Measured in one style's metrics,
    // one render context and one UI culture (which picks Han faces); another starts over.
    // 4 bytes a line, where the pipeline's shape cache held each line's whole shaping for this.
    private float[] _lineWidths = [];
    private int _lineWidthCount;
    private string? _widthsText;
    private ResolvedInheritedStyle _widthsStyle;
    private IRenderContext? _widthsContext;
    private System.Globalization.CultureInfo? _widthsCulture;

    // The widths each hard line's rows hold for, beside _lineWidths and carried with them (empty
    // where not known): a line that wraps at a new width keeps them (WrapLine), and at the next
    // width, a line whose range holds it takes its rows from the last width's instead of being
    // searched again (WrapLines). Empty until the first pass at a new width over lines laid out at
    // another (the open and an edit find none); 8 bytes a line. _rangesAdvance is the monospace
    // advance they were found with (rows that break by count depend on it).
    private WrapRange[] _lineRanges = [];
    private float _rangesAdvance;

    // While such a pass runs: the rows at the last width, copied before it writes over them
    // (_previousStarts, kept for the next), how far the lines taking theirs have read them, and where
    // the lines are in them — those before the edit at the same places, those after it moved.
    private List<int>? _previousStarts;
    private List<int>? _reuseRows;
    private int _reuseRow, _reuseFront, _reuseShift;

    // Where each line's spans begin: _spanReach[k] is the furthest any of Spans[0..k] ends. The
    // spans are sorted by start but may overlap, so their ends alone are not sorted (a long
    // string's span ends after the search tint inside it, which comes next); this running
    // maximum is, and the first span that can reach a line is the first whose entry passes the
    // line's start. Worked out once per list (see SpansForLine).
    private IReadOnlyList<TextSpan>? _spanReachOf;
    private int _spanReachCount;
    private int[] _spanReach = [];
    private readonly List<TextSpan> _lineSpans = [];

    // The same for Highlights, a list of its own: a find step hands the area another list of
    // highlights and keeps its spans, so only the highlights are indexed again.
    private IReadOnlyList<TextHighlight>? _highlights;
    private IReadOnlyList<TextHighlight>? _highlightReachOf;
    private int _highlightReachCount;
    private int[] _highlightReach = [];

    // The text of each line drawn last frame, from line _shownFrom on, cut by version
    // _shownVersion of the line starts: a frame that draws the same lines — a caret blink, a
    // selection drag, a wheel step that moves most of them — draws the same strings instead of
    // cutting each anew. _shownNext is the other array, which the next frame fills.
    private string?[] _shown = [];
    private string?[] _shownNext = [];
    private int _shownVersion;
    private int _shownFrom;
    private int _shownCount;

    // Preferred column (in pixels) for up/down navigation
    private float _preferredX = -1;

    // Set when the cursor moves; cleared after Render scrolls to it.
    // This prevents scroll-wheel offset from being overridden every frame.
    private bool _needsScrollToCursor;

    // A press put it there, where it shows: sideways, no more than that is scrolled to.
    private bool _pressedCaret;

    private readonly TextUndoHistory _history = new();

    /// <summary>The value. Setting a different one from code also forgets the undo history —
    /// see <see cref="TextInputElement.Text"/>.</summary>
    public string Text
    {
        get => _text;
        set
        {
            var newValue = value ?? "";
            bool changed = _text != newValue;
            _text = newValue;
            _cursorPos = Math.Min(_cursorPos, _text.Length);
            _selectionStart = _cursorPos;
            MarkPaintDirty();
            if (changed)
            {
                // Only then: a patch hands the area its text on every rebuild of its parent.
                InvalidateLines();
                _history.Clear();
                NotifyAccessibilityPropertyChanged(AccessibilityProperties.Value);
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

    /// <summary>Takes back the last edit — what Ctrl+Z does; see
    /// <see cref="TextInputElement.Undo"/> for how edits group. A line break typed with Enter
    /// counts as typing, so a new line's first word starts a step of its own.</summary>
    public bool Undo()
    {
        if (ReadOnly || _composition.IsActive || !_history.Undo(ref _text, out _cursorPos, out _selectionStart))
            return false;
        AfterHistoryStep();
        return true;
    }

    /// <summary>Re-applies the last undone edit — Ctrl+Y or Ctrl+Shift+Z.</summary>
    public bool Redo()
    {
        if (ReadOnly || _composition.IsActive || !_history.Redo(ref _text, out _cursorPos, out _selectionStart))
            return false;
        AfterHistoryStep();
        return true;
    }

    private void AfterHistoryStep()
    {
        _spelling?.Edited(TextUndoHistory.EditKind.Other, _cursorPos);
        _preferredX = -1;
        _needsScrollToCursor = true;
        InvalidateLines();
        NotifyChanged();
        MarkPaintDirty();
    }

    // ──── UTF-16 surrogate-pair stepping (see TextInputElement for rationale) ────
    private int StepLeft(int pos)
    {
        if (pos <= 0) return 0;
        if (pos >= 2 && char.IsLowSurrogate(_text[pos - 1]) && char.IsHighSurrogate(_text[pos - 2]))
            return pos - 2;
        return pos - 1;
    }

    private int StepRight(int pos)
    {
        if (pos >= _text.Length) return _text.Length;
        if (pos + 1 < _text.Length && char.IsHighSurrogate(_text[pos]) && char.IsLowSurrogate(_text[pos + 1]))
            return pos + 2;
        return pos + 1;
    }

    private int SnapToBoundary(int pos)
    {
        if (pos > 0 && pos < _text.Length
            && char.IsLowSurrogate(_text[pos])
            && char.IsHighSurrogate(_text[pos - 1]))
            return pos - 1;
        return pos;
    }

    /// <summary>
    /// Selects from <paramref name="anchor"/> to <paramref name="caret"/> (UTF-16 offsets,
    /// clamped and kept off the middle of a surrogate pair); the caret is drawn at
    /// <paramref name="caret"/> and scrolled into view. Equal offsets place a caret. Ends the
    /// current undo step, as a click does. For a field that jumps the caret itself — to the
    /// next placeholder, to a search hit.
    /// </summary>
    public void Select(int anchor, int caret)
    {
        _selectionStart = SnapToBoundary(Math.Clamp(anchor, 0, _text.Length));
        _cursorPos = SnapToBoundary(Math.Clamp(caret, 0, _text.Length));
        _history.Seal();
        _preferredX = -1;
        _needsScrollToCursor = true;
        MarkPaintDirty();
    }

    public int SelectionStart => Math.Min(_selectionStart, _cursorPos);
    public int SelectionEnd => Math.Max(_selectionStart, _cursorPos);
    public bool HasSelection => _selectionStart != _cursorPos;
    public string SelectedText => HasSelection ? _text[SelectionStart..SelectionEnd] : "";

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

    // ──── Underline (see TextInputTheme.UnderlineColor) ────
    public Color? UnderlineColor { get; set; }
    public Color? FocusUnderlineColor { get; set; }
    public float UnderlineThickness { get; set; } = 1f;
    public float FocusUnderlineThickness { get; set; } = 2f;
    public Color? FocusBackground { get; set; }

    public Action<string>? TextChanged { get; set; }

    /// <summary>When true the buffer can be selected, scrolled, and copied, but not
    /// edited (no typing / Enter / Backspace / Delete / Cut / Paste), and no caret is
    /// drawn — a selectable read-only viewer (e.g. a code preview).</summary>
    public bool ReadOnly { get => IsReadOnlyField; set => IsReadOnlyField = value; }

    /// <summary>
    /// Misspelled words get a wavy line, and the menu on one offers what it may have been meant to be,
    /// "Add to dictionary" and "Ignore". For text the user writes in their own words, so off until asked
    /// for. The system's checker is asked, in the user's languages, or in the field's own
    /// (<see cref="Element.Language"/>). Never in a read-only area.
    /// The builder is <c>.SpellCheck()</c>.
    /// </summary>
    public bool SpellCheck
    {
        get => _spelling is not null;
        set => FieldSpelling.Turn(ref _spelling, this, value);
    }

    /// <summary>Words that are right in this area whatever a dictionary says: names of the app's, or of what the
    /// text is about. Letter case counts as the set's own comparer says. A set that grows while the area
    /// shows is taken up when the area is next drawn. Setting one turns <see cref="SpellCheck"/> on.</summary>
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

    /// <summary>The most characters the user can put in the area, a line break counting as one; null,
    /// the default, for no limit. As <see cref="TextInputElement.MaxLength"/>.</summary>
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

    // A read-only viewer types nothing: its letters are the app's shortcuts.
    internal override bool TakesTypedText => !ReadOnly;

    private protected override void OnTakesEditsChanged()
    {
        if (!TakesEdits) CancelComposition();
    }

    private void CancelComposition()
    {
        if (!_composition.IsActive) return;
        _composition.Clear();
        TextInputHost?.ClearComposition();
    }

    // The caret says where the focus is, and a viewer has none: its border alone changes too little to see.
    private protected override bool NeedsFocusVisual => ReadOnly;

    /// <summary>Optional per-range text colors (syntax highlighting and similar), in
    /// whole-buffer UTF-16 offsets. Purely a paint concern — never affects wrapping or
    /// measurement. Each visible line slices the spans it overlaps.
    /// <para>A span's <see cref="TextSpan.Color"/>, <see cref="TextSpan.Background"/> and
    /// <see cref="TextSpan.Decoration"/> are drawn. Its weight, slant, size and family are not:
    /// they change how wide the characters are, and the area places its caret, selection and
    /// lines in its one style. For bold or italic runs, use a RichTextEditor (read-only, it is a
    /// viewer) or a TextElement with spans.</para>
    /// <para>Sorted by start. They may overlap, as a search tint's background over a syntax
    /// colour does. The list is indexed the first time it is drawn — where each line's spans
    /// begin — and kept by reference: to change the spans, hand a new list rather than
    /// changing this one in place.</para>
    /// <para>Find matches go in <see cref="Highlights"/>, not here: merged into these, every
    /// find key copied and sorted every span of the document.</para></summary>
    public IReadOnlyList<TextSpan>? Spans { get; set; }

    /// <summary>Backgrounds over <see cref="Spans"/> — find matches, say — in whole-buffer UTF-16
    /// offsets: a layer of its own, so a find key hands the area its matches and keeps its spans.
    /// <para>Each is drawn behind the text of its range, after the selection and in start order
    /// with the spans' own backgrounds (a span before a highlight that starts where it does). A
    /// highlight never changes the colour of the text under it, its shaping or its wrapping:
    /// another list draws the area again and lays nothing out.</para>
    /// <para>Sorted by start; they may overlap. Kept by reference, as the spans are: to change
    /// them hand a new list, and the same list each build when they have not changed (the same
    /// list again costs nothing). Not text attributes: a reader is not told about them.</para></summary>
    public IReadOnlyList<TextHighlight>? Highlights
    {
        get => _highlights;
        set
        {
            if (ReferenceEquals(_highlights, value)) return;
            _highlights = value;
            MarkPaintDirty();
        }
    }

    /// <summary>
    /// When true the area is as tall as its wrapped text — one row per wrapped line, at least
    /// one — instead of taking only the height layout gives it and scrolling inside that. For
    /// a field in a document that flows (a report section, a comment box, a form's notes):
    /// the page around it scrolls, the area never does. Its width still comes from layout, and
    /// the text wraps to that width; each edit that changes the text asks for layout again, so
    /// a line typed or deleted moves what follows at once. An explicit height or a flex grow
    /// still wins, as for any measured element. Off by default: an editor pane keeps its size.
    /// </summary>
    public bool GrowsWithContent
    {
        get => _growsWithContent;
        set
        {
            if (_growsWithContent == value) return;
            _growsWithContent = value;
            MarkLayoutDirty();
        }
    }
    private bool _growsWithContent;

    // The context MeasureContent is wrapping with, before the first render has given the area
    // one of its own; line breaks found with it are kept for the render at the same width.
    private IMeasureContext? _measureCtx;

    public IClipboard? Clipboard { get; set; }
    public ITextInputHost? TextInputHost { get; set; }

    public string CompositionText => _composition.Text ?? "";
    public int CompositionSegmentStart => _composition.SegmentStart;
    public int CompositionSegmentLength => _composition.SegmentLength;
    public bool IsComposing => _composition.IsActive;

    /// <summary>True while the user is dragging to select text.</summary>
    public bool IsDragging => _isDragging;

    // Scrollbar appearance — facades over the shared Scrollbar, which is where the arithmetic,
    // the painting and the hover expansion live. This is the bar down the side; one that does not wrap has
    // another along the bottom (_sideways), which looks as this one does.
    private readonly Scrollbar _bar;
    private void BarsAlike() => _sideways?.Bar.CopyFrom(_bar);

    public Color ScrollbarColor { get => _bar.TrackColor; set { _bar.TrackColor = value; BarsAlike(); } }
    /// <summary>See <see cref="ScrollViewElement.ScrollbarThumbColor"/>.</summary>
    public Color ScrollbarThumbColor { get => _bar.ThumbColor; set { _bar.ThumbColor = value; BarsAlike(); } }
    public float ScrollbarWidth { get => _bar.Width; set { _bar.Width = value; BarsAlike(); } }

    /// <summary>See <see cref="ScrollViewElement.ScrollbarExpandOnHover"/>.</summary>
    public bool ScrollbarExpandOnHover { get => _bar.ExpandOnHover; set { _bar.ExpandOnHover = value; BarsAlike(); } }

    /// <summary>See <see cref="ScrollViewElement.ScrollbarExpandedWidth"/>.</summary>
    public float ScrollbarExpandedWidth { get => _bar.ExpandedWidth; set { _bar.ExpandedWidth = value; BarsAlike(); } }

    /// <summary>See <see cref="ScrollViewElement.ScrollbarTrackHoverColor"/>.</summary>
    public Color? ScrollbarTrackHoverColor { get => _bar.TrackHoverColor; set { _bar.TrackHoverColor = value; BarsAlike(); } }

    /// <summary>See <see cref="ScrollViewElement.ScrollbarExpandDuration"/>.</summary>
    public float ScrollbarExpandDuration { get => _bar.ExpandDuration; set { _bar.ExpandDuration = value; BarsAlike(); } }

    /// <summary>Corner radius of the track and thumb; defaults to half the width, the same pill
    /// <see cref="ScrollViewElement.ScrollbarRadius"/> draws. Set 0 for square ends.</summary>
    public float ScrollbarRadius { get => _bar.Radius; set { _bar.Radius = value; BarsAlike(); } }
    public float ScrollSpeed { get; set; } = 40f;

    /// <summary>
    /// This area's own look, layered over the theme's — the same <see cref="TextInputStyle"/>
    /// a single-line field takes, resolved ahead of <see cref="TextInputTheme"/>. Compared by
    /// reference, so hand the same instance each build.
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

    protected internal override void ApplyTheme(Theme theme)
    {
        _bar.ThemeThumb = theme.ScrollThumb;
        if (_sideways is { } sideways) sideways.Bar.ThemeThumb = theme.ScrollThumb;
        var ti = theme.TextInput;
        var s = _style;
        CornerRadius = s?.CornerRadius ?? ti.CornerRadius;
        // Another padding or border (a theme, a style set on the live area) lays the area out
        // again: a rebuild no longer does it for every area it patches (PatchThemesTwin).
        var box = BoxRead;
        var padding = s?.Padding ?? ti.Padding;
        var border = s?.BorderWidth ?? ti.BorderWidth;
        if (box.Padding != padding || box.BorderWidth != border)
        {
            Box.Padding = padding;
            Box.BorderWidth = border;
            MarkLayoutDirty();
        }
        // Theme font size is a default: an explicit builder FontSize (e.g. a code
        // preview) wins and isn't re-clobbered every StyleResolver pass.
        Inherited.FontSize ??= s?.FontSize ?? ti.FontSize;
        BackgroundColor = s?.Background ?? ti.Background ?? theme.Background;
        BorderColor = s?.Border ?? ti.BorderColor ?? theme.ControlBorder;
        FocusBorderColor = s?.FocusBorder ?? ti.FocusBorderColor ?? theme.Primary;
        UnderlineColor = s?.Underline ?? ti.UnderlineColor;
        FocusUnderlineColor = s?.FocusUnderline ?? ti.FocusUnderlineColor;
        UnderlineThickness = s?.UnderlineThickness ?? ti.UnderlineThickness;
        FocusUnderlineThickness = s?.FocusUnderlineThickness ?? ti.FocusUnderlineThickness;
        FocusBackground = s?.FocusBackground ?? ti.FocusBackground;
        PlaceholderColor = s?.Placeholder ?? ti.PlaceholderColor ?? theme.Secondary;
        LineNumberColor = s?.LineNumber ?? ti.LineNumberColor ?? PlaceholderColor;
        SelectionColor = s?.Selection ?? ti.SelectionColor ?? theme.Selection;
        CursorColor = s?.Cursor ?? ti.CursorColor ?? theme.TextColor;
        if (_spelling is { } spelling) spelling.Color = theme.ErrorColor;
    }

    protected override void OnUnmounted()
    {
        _spelling?.Leave();
        base.OnUnmounted();
    }

    public TextAreaElement()
    {
        _bar = new Scrollbar(this);
        IsFocusable = true;
        Box.Padding = new Thickness(4, 8, 4, 8);
        // No font size of its own — see TextInputElement: a default here made the theme's
        // FontSize dead, because ApplyTheme's `??=` never saw a null.
        Inherited.Cursor = CursorType.Text;

        OnOwn<FocusEvent>(_ => { _focused = true; MarkPaintDirty(); });
        OnOwn<BlurEvent>(_ =>
        {
            _focused = false;
            _history.Seal();
            _spelling?.DoneTyping();
            TabIsIndentOnReturn();
            CancelComposition();
            MarkPaintDirty();
        });
        OnOwn<TextInputEvent>(OnTextInput);
        OnOwn<TextEditingEvent>(OnTextEditing);
        OnOwn<KeyDownEvent>(OnKeyDown);
        OnOwn<PointerDownEvent>(OnPointerDown);
        OnOwn<PointerMoveEvent>(OnPointerMove);
        OnOwn<PointerUpEvent>(OnPointerUp);
        OnOwn<ScrollEvent>(OnScroll);
    }

    private protected override Func<IReadOnlyList<ContextMenuItem>>? OwnContextMenuItems() => MenuWithTabItem;

    private IReadOnlyList<ContextMenuItem> BuildContextMenuItems()
    {
        bool hasSelection = HasSelection;
        bool hasClipboard = Clipboard?.GetText() is not null;

        // Read-only: a viewer only copies and selects — no Cut / Paste.
        if (ReadOnly)
            return
            [
                ContextMenuItem.Edit(EditCommand.Copy, () => { if (HasSelection && Clipboard is not null) Clipboard.SetText(SelectedText); },
                    disabled: !hasSelection),
                ContextMenuItem.Edit(EditCommand.SelectAll, () => { SelectAll(); MarkPaintDirty(); }, disabled: _text.Length == 0),
            ];

        return
        [
            .. SpellingItems(),
            ContextMenuItem.Edit(EditCommand.Undo, () => Undo(), disabled: !CanUndo),
            ContextMenuItem.Edit(EditCommand.Redo, () => Redo(), disabled: !CanRedo),
            ContextMenuItem.Separator(),
            ContextMenuItem.Edit(EditCommand.Cut, () => { Cut(); MarkPaintDirty(); }, disabled: !hasSelection),
            ContextMenuItem.Edit(EditCommand.Copy, Copy, disabled: !hasSelection),
            ContextMenuItem.Edit(EditCommand.Paste, () => { Paste(); MarkPaintDirty(); }, disabled: !hasClipboard),
            ContextMenuItem.Separator(),
            ContextMenuItem.Edit(EditCommand.SelectAll, () => { SelectAll(); MarkPaintDirty(); }, disabled: _text.Length == 0),
        ];
    }

    /// <summary>What the menu begins with on a misspelled word: suggestions, and the ways to say it is right.</summary>
    private IReadOnlyList<ContextMenuItem> SpellingItems() =>
        !ShowsSpelling ? [] : _spelling!.MenuItems(_text, HardLineStart(_cursorPos), HardLineEnd(_cursorPos), SelectionStart, SelectionEnd, Correct);

    // The menu was open for a while: only if the word is still there.
    private void Correct(int start, string word, string correction)
    {
        if (string.CompareOrdinal(_text, start, word, 0, word.Length) != 0) return;
        if (Replace(start, start + word.Length, correction, TextUndoHistory.EditKind.Other)) NotifyChanged();
        MarkPaintDirty();
    }

    private bool ShowsSpelling => _spelling is not null && TakesEdits && !_composition.IsActive;

    // The line of the text itself, between its line breaks, whatever it wraps to.
    private int HardLineStart(int pos) => pos == 0 ? 0 : _text.LastIndexOf('\n', pos - 1) + 1;
    private int HardLineEnd(int pos) => _text.IndexOf('\n', pos) is var end and >= 0 ? end : _text.Length;

    public static TextAreaElement New(string text = "", [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new TextAreaElement { _text = text, _cursorPos = text.Length, _selectionStart = text.Length }
            .WithOrigin(file, line);

    // ──── Line Wrapping ────

    // The rows, the hard lines' widths and the row height were measured in the face the family
    // found before: all of them again, as in another render context.
    internal override void OnFontsChanged()
    {
        _linesValid = false;
        _widthsText = null;
        _lineHeight = 0;
        if (_lineNumbers is { } numbers) numbers.Digit = 0;
    }

    private void InvalidateLines()
    {
        _linesValid = false;
        // A growing area's height is its line count: a changed text may change it.
        if (_growsWithContent) MarkLayoutDirty();
    }

    /// <summary>How many times the line starts were worked out, for the tests that hold the
    /// area to working them out only when something that moves a break changed.</summary>
    internal int LineStartPasses => _linesVersion;

    /// <summary>How many hard lines too long to fit were broken into rows (searched, or by their
    /// count), for the tests that hold a resize to the lines whose breaks move.</summary>
    internal int LinesWrapped { get; private set; }

    /// <summary>
    /// Whether a hard line that wraps keeps the widths its rows hold for, and at another width
    /// inside them takes its rows from the last width's instead of being broken again
    /// (<see cref="WrapRange"/>). False is the reference path, every line that does not fit
    /// broken again at every width, for the tests that hold the two to the same rows.
    /// </summary>
    internal bool KeepsWrapRanges { get; set; } = true;

    /// <summary>
    /// The widths [Lo, Hi) at which a hard line breaks into the rows it has; the default holds
    /// none. Each row narrows it to the widths at which it breaks at the same place: the longest
    /// prefix that fits ends the row after the same word — from the prefix through that word to the
    /// one that reaches the end of the next — or, inside a word alone on its row, is the same
    /// (<see cref="RowEnd"/>, <see cref="FindLineBreak"/>, <see cref="BreakByCount"/>). The rows
    /// after one start where it ends, so at any width inside them all, the line breaks where it did.
    /// </summary>
    private readonly record struct WrapRange(float Lo, float Hi)
    {
        public bool Holds(float width) => Lo <= width && width < Hi;
    }

    /// <summary>
    /// A growing area's content: the width layout offers (the text wraps to it) by its wrapped
    /// line count in rows. A non-growing area measures nothing of its own, as before — its size
    /// is whatever layout gives it.
    /// </summary>
    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx)
    {
        if (!_growsWithContent) return base.MeasureContent(availableWidth, availableHeight, ctx);
        var style = ResolvedInherited;
        float lh = _renderCtx is not null ? GetLineHeight(style) : ctx.MeasureText("X", style, float.PositiveInfinity, 1).Height;
        if (lh <= 0) lh = style.FontSize * 1.4f;
        // Unbounded or zero width: the min-content probe. Wrapping at every character there
        // would report a column of single letters; one row is the honest floor.
        if (!(availableWidth > 0) || float.IsInfinity(availableWidth)) return new Size(0, lh);

        var previous = _measureCtx;
        _measureCtx = ctx;
        try
        {
            int rows = Math.Max(1, GetLineStarts(WrapWidthIn(availableWidth), style).Count);
            // With room for the bar along the bottom whether or not a line is long enough for it now: a line
            // typed past the edge moves nothing below the area.
            return new Size(availableWidth, rows * lh + (_sideways?.Bar.Width ?? 0f));
        }
        finally
        {
            _measureCtx = previous;
        }
    }

    /// <summary>A growing area's text wraps to any width, so it pins no minimum width of its own.</summary>
    internal override float MeasureMinContentWidth(IMeasureContext ctx) =>
        _growsWithContent ? 0f : base.MeasureMinContentWidth(ctx);

    /// <summary>
    /// Computes line starts using word wrapping for the given width.
    /// Each entry is the character index where a wrapped line begins.
    /// <para>The list is the area's own, patched in place when the text changes: read it
    /// before the next edit, or copy it.</para>
    /// </summary>
    internal List<int> GetLineStarts(float wrapWidth, ResolvedInheritedStyle style)
    {
        var culture = System.Globalization.CultureInfo.CurrentUICulture;
        if (_linesValid && Math.Abs(_lastWrapWidth - wrapWidth) < 0.5f
            && ReferenceEquals(_linesContext, _renderCtx) && ReferenceEquals(_linesCulture, culture)
            && StyleResolver.SameMetrics(_linesStyle, style))
            return _lineStarts!;

        var starts = ComputeLineStarts(wrapWidth, style, culture);
        _linesValid = true;
        _linesVersion++;
        _lastWrapWidth = wrapWidth;
        _linesStyle = style;
        _linesContext = _renderCtx;
        _linesCulture = culture;
        return starts;
    }

    /// <summary>
    /// Works the line starts out for the text now, in place in <see cref="_lineStarts"/>.
    /// Where the list there is was found at this very width, only the hard lines the edit
    /// touched are wrapped again: the rows of those before it are kept as they are, and those
    /// of the lines after it are moved by the characters the edit added or took away.
    /// <see cref="CarryLineWidths"/> says which lines those are, and keeps none when the
    /// style's metrics, the render context or the UI culture changed. A line's breaks depend
    /// on nothing but its own text, the width and those three (see WrapLines for why that
    /// holds), so the list is the one wrapping every line would give. A new width wraps every
    /// line, still measuring only those whose width is not kept, and a line kept from the last
    /// width whose rows hold for this one too (<see cref="WrapRange"/>) takes them from there: a
    /// resize drag of 1 px searched every wrapped line of a document again at each step, though
    /// 92–97 % of them kept the rows they had (plan 17, round 19).
    /// <para>A new text that differs from the last at both ends — a response sent again with a
    /// time at its top and its bottom, a file read again — touches every line between, most of
    /// them the same as before. Where the lines replaced are many, a wrapped line among them is
    /// found again by its text (<see cref="ReplacedLines"/>), and its rows are moved instead of
    /// searched: wrapping a 20,000-line log again took 91 ms where its old breaks take ~6.</para>
    /// </summary>
    private List<int> ComputeLineStarts(float wrapWidth, ResolvedInheritedStyle style,
        System.Globalization.CultureInfo culture)
    {
        var starts = _lineStarts ??= [];
        bool sameWidth = starts.Count > 0 && _lastWrapWidth == wrapWidth;
        string? oldText = _widthsText;
        int oldLength = oldText?.Length ?? 0;
        var kept = CarryLineWidths(style, culture);

        // The rows of the lines before the edit are the entries before the first line it
        // touched, and those of the lines after it the entries from the first of them on: a
        // hard line's own start is one of its rows, and its others are inside it.
        int count = starts.Count;
        int front = 0, from = 0, back = 0, head = 0, tail = count;
        if (sameWidth)
        {
            (front, from, back) = (kept.Front, kept.FrontEnd, kept.Back);
            head = LowerBound(starts, kept.FrontEnd);
            if (back > 0) tail = LowerBound(starts, kept.OldBackStart);
        }

        // Many rows replaced: their wrapped lines, by their text, for the lines that replace
        // them to find. An edit typed replaces a row or a few, and searches them.
        bool lookUp = sameWidth && kept.Same && tail - head >= ReplacedLines.ManyRows && oldText is not null && WordWrap;
        if (lookUp)
            (_replaced ??= new()).Begin(starts, head, tail, oldText!);

        if (tail == count && !lookUp)
        {
            // A new width over lines laid out at the last: each line that wraps keeps the widths
            // its rows hold for, and the lines kept take theirs from the last width's where those
            // hold this one, copied before the pass writes over them. Not at an open or an edit,
            // which pay for no range until a resize asks for one.
            bool ranged = !sameWidth && KeepsWrapRanges && count > 0 && kept.Front + kept.Back > 0;
            if (ranged)
            {
                if (_lineRanges.Length != _lineWidths.Length) _lineRanges = new WrapRange[_lineWidths.Length];
                var previous = _previousStarts ??= new List<int>(count);
                previous.Clear();
                previous.AddRange(starts);
                (_reuseRows, _reuseRow, _reuseFront, _reuseShift) = (previous, 0, kept.Front, oldLength - _text.Length);
            }

            // Nothing after the edit: the lines it touched go on the end (every line, when
            // nothing is kept).
            CollectionsMarshal.SetCount(starts, head);
            if (head == 0 && starts.Capacity < kept.Count) starts.Capacity = kept.Count;
            try
            {
                FindRows(starts, front, from, kept.Count - back, wrapWidth, style, ranged);
            }
            finally
            {
                _reuseRows = null;
                if (_previousStarts is { } spare && spare.Capacity > 4 * starts.Count + 1024)
                    _previousStarts = null;
            }
        }
        else
        {
            var touched = _touchedStarts ??= [];
            touched.Clear();
            // A row for each hard line it touched at least, room for which at once: grown by
            // doubling from empty, as a list too long to keep is each time, the rows of a
            // 19,000-line text replaced took fifteen arrays and 256 KB (plan 17, round 7).
            touched.EnsureCapacity(kept.Count - back - front);
            try
            {
                FindRows(touched, front, from, kept.Count - back, wrapWidth, style, ranged: false);
            }
            finally
            {
                _replaced?.End();
            }
            Splice(starts, head, tail, touched, _text.Length - oldLength);
            if (touched.Capacity > 4096) _touchedStarts = null;
        }

        // A document much shorter than the last does not keep the last one's room.
        if (starts.Capacity > 4 * starts.Count + 1024)
            starts.Capacity = starts.Count + starts.Count / 4 + 16;
        if (_sideways is { } sideways) sideways.Widest = Widest(_lineWidths.AsSpan(0, _lineWidthCount));
        return starts;
    }

    private void FindRows(List<int> into, int line, int pos, int endLine, float wrapWidth, ResolvedInheritedStyle style, bool ranged)
    {
        if (WordWrap) WrapLines(into, line, pos, endLine, wrapWidth, style, ranged);
        else TakeLines(into, line, pos, endLine, style);
    }

    // Appends the rows of hard lines [line..endLine) to `into`, the first of them starting at
    // `pos`: each line's start, then where it breaks if it does not fit whole. `ranged`: a pass at
    // a new width (see ComputeLineStarts), where a line keeps the widths its rows hold for, and
    // takes them from the last width's where those hold this one.
    private void WrapLines(List<int> into, int line, int pos, int endLine, float wrapWidth,
        ResolvedInheritedStyle style, bool ranged)
    {
        // Asked once a pass, not kept: the context answers for the face the style resolves to
        // now, which a font registered since may have changed.
        float asciiAdvance = FitsByCount && _renderCtx is not null ? _renderCtx.MonospaceAsciiAdvance(style) : 0f;
        // Ranges found with another advance say nothing of rows broken by this one's count.
        var ranges = _lineRanges;
        if (ranges.Length > 0 && !asciiAdvance.Equals(_rangesAdvance)) Array.Clear(ranges);
        _rangesAdvance = asciiAdvance;
        for (; line < endLine; line++)
        {
            into.Add(pos);
            int hardEnd = _text.IndexOf('\n', pos);
            if (hardEnd < 0) hardEnd = _text.Length;
            // None while its rows are written: a line's range is that of the rows it has.
            var range = default(WrapRange);
            if (ranges.Length > 0) (range, ranges[line]) = (ranges[line], default);

            // A guess at a character's width, for where to start looking for each break; the
            // line's own measurements correct it as they go (see FindLineBreak). The same guess
            // for every line: the search is the longest run that fits only while a longer
            // prefix never measures narrower, which shaping does not promise (Arabic joining
            // forms, kerning), and where it is not, where the search starts can move a break.
            // Started from the lines above, a line wrapped again after an edit could break
            // where the same line wrapped with the rest of the text does not.
            float charWidth = style.FontSize * 0.55f;

            // A line that fits is one width, kept for the next time (_lineWidths), and only one
            // that does not is cut into clusters and searched, unless it was wrapped before:
            // at this width with the same text (_replaced), or at another its rows hold for.
            if (!FitsWhole(line, pos, hardEnd, wrapWidth, style, asciiAdvance, ref charWidth))
            {
                if (ranged && range.Holds(wrapWidth) && TakeRows(line, pos, hardEnd, into))
                    ranges[line] = range;
                else if (_replaced?.TryMove(_text, pos, hardEnd, into) != true)
                {
                    var found = WrapLine(into, pos, hardEnd, wrapWidth, style, asciiAdvance, ranged, ref charWidth);
                    if (ranged) ranges[line] = found;
                }
            }
            pos = hardEnd + 1;
        }
        _clusters?.Done();
    }

    // Appends the rows after the first of hard line `line`, [pos..hardEnd), as the last width had
    // them (_reuseRows): a line kept before the edit starts at the same place there, one after it
    // _reuseShift chars further. False if no line starts there, which a kept range never meets.
    private bool TakeRows(int line, int pos, int hardEnd, List<int> into)
    {
        var old = CollectionsMarshal.AsSpan(_reuseRows);
        int oldPos = line < _reuseFront ? pos : pos + _reuseShift;
        int r = _reuseRow;
        while (r < old.Length && old[r] < oldPos) r++;
        _reuseRow = r;
        if (r == old.Length || old[r] != oldPos) return false;
        // Its rows are inside it: the next line starts past its end.
        int oldEnd = oldPos + (hardEnd - pos), shift = pos - oldPos;
        for (r++; r < old.Length && old[r] <= oldEnd; r++)
            into.Add(old[r] + shift);
        _reuseRow = r;
        return true;
    }

    // `starts` with entries [head..tail) replaced by `touched` and the entries from tail on moved
    // by `shift` characters, in place.
    private static void Splice(List<int> starts, int head, int tail, List<int> touched, int shift)
    {
        int count = starts.Count, after = count - tail, newCount = head + touched.Count + after;
        if (newCount > count)
        {
            starts.EnsureCapacity(newCount);
            CollectionsMarshal.SetCount(starts, newCount);
        }
        var all = CollectionsMarshal.AsSpan(starts);
        all.Slice(tail, after).CopyTo(all.Slice(head + touched.Count));   // overlapping is fine
        if (newCount < count)
            CollectionsMarshal.SetCount(starts, newCount);
        all = CollectionsMarshal.AsSpan(starts);
        Shift(all.Slice(head + touched.Count, after), shift);
        CollectionsMarshal.AsSpan(touched).CopyTo(all.Slice(head));
    }

    private static void Shift(Span<int> values, int by)
    {
        if (by == 0) return;
        int i = 0;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var vectors = MemoryMarshal.Cast<int, System.Numerics.Vector<int>>(values);
            var add = new System.Numerics.Vector<int>(by);
            for (int v = 0; v < vectors.Length; v++) vectors[v] += add;
            i = vectors.Length * System.Numerics.Vector<int>.Count;
        }
        for (; i < values.Length; i++) values[i] += by;
    }

    // The first index of the sorted `list` whose entry is at least `value`.
    private static int LowerBound(List<int> list, int value)
    {
        int lo = 0, hi = list.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (list[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private ReplacedLines? _replaced;

    /// <summary>
    /// The lines among the rows an edit replaced, while the lines that replace them are wrapped
    /// (between <see cref="Begin"/> and <see cref="End"/>): a line found here, with the same
    /// text, breaks where it did, and its rows are moved instead of searched. Nothing is copied:
    /// the old text and the old list are still there to read a line and its rows from. The lines
    /// that replace them mostly come in the same order — a new first and last line around the
    /// old ones — so each is first compared with the next old line that wrapped after the last
    /// one found, and the two after that; only when that keeps failing are the old lines that
    /// wrapped looked up by the hash of their text, worked out then, once (hashing every line
    /// of a 20,000-line log first cost 1.5 ms of a 6 ms pass).
    /// </summary>
    private sealed class ReplacedLines
    {
        // Fewer replaced rows than this are searched again: an edit typed replaces a few.
        public const int ManyRows = 64;

        // Lines not found in order before the old ones are hashed.
        private const int MissesBeforeHashing = 8;

        private readonly Dictionary<int, int> _firstRow = [];
        private bool _hashed;
        private List<int>? _rows;
        private string _old = "";
        private int _head, _tail, _next, _misses;

        /// <summary>The lines of rows [head..tail) of <paramref name="rows"/>, the list found
        /// for <paramref name="old"/>; the first of those rows starts a line.</summary>
        public void Begin(List<int> rows, int head, int tail, string old)
        {
            (_rows, _old, _head, _tail, _next, _misses, _hashed) = (rows, old, head, tail, head, 0, false);
        }

        /// <summary>Appends the rows after the first of line [start..end) of
        /// <paramref name="text"/> to <paramref name="into"/>, if a replaced line had its text;
        /// false if none did.</summary>
        public bool TryMove(string text, int start, int end, List<int> into)
        {
            if (_rows is not { } rows) return false;
            var line = text.AsSpan(start, end - start);
            int row = WrappedFrom(rows, _next);
            for (int k = 0; k < 3 && row < _tail; k++, row = WrappedFrom(rows, LineAfter(rows, row)))
                if (Same(rows, row, line))
                    return Move(rows, row, line.Length, start, into);

            if (++_misses < MissesBeforeHashing) return false;
            if (!_hashed) Hash(rows);
            return _firstRow.TryGetValue(string.GetHashCode(line), out row) && Same(rows, row, line)
                && Move(rows, row, line.Length, start, into);
        }

        // Whether the old line whose first row is `row` has the text of `line`.
        private bool Same(List<int> rows, int row, ReadOnlySpan<char> line)
        {
            int oldStart = rows[row], oldEnd = oldStart + line.Length;
            return oldEnd <= _old.Length && (oldEnd == _old.Length || _old[oldEnd] == '\n')
                && line.SequenceEqual(_old.AsSpan(oldStart, line.Length));
        }

        private bool Move(List<int> rows, int row, int length, int start, List<int> into)
        {
            int oldStart = rows[row], oldEnd = oldStart + length, r = row + 1;
            for (; r < _tail && rows[r] < oldEnd; r++)
                into.Add(rows[r] - oldStart + start);
            _next = r;
            return true;
        }

        // The first row of the old line after the one whose first row is `row`.
        private int LineAfter(List<int> rows, int row)
        {
            int next = row + 1;
            while (next < _tail && _old[rows[next] - 1] != '\n') next++;
            return next;
        }

        // The first row of the first old line from the one whose first row is `row` that wrapped:
        // a line that does not fit is one that wrapped, or one the search finds fits after all,
        // which it does again.
        private int WrappedFrom(List<int> rows, int row)
        {
            while (row < _tail)
            {
                int next = LineAfter(rows, row);
                if (next - row > 1) return row;
                row = next;
            }
            return _tail;
        }

        // The old lines that wrapped, by the hash of their text.
        private void Hash(List<int> rows)
        {
            _hashed = true;
            for (int row = _head; row < _tail;)
            {
                int next = LineAfter(rows, row);
                if (next - row > 1)
                {
                    int start = rows[row], end = _old.IndexOf('\n', start);
                    if (end < 0) end = _old.Length;
                    _firstRow.TryAdd(string.GetHashCode(_old.AsSpan(start, end - start)), row);
                }
                row = next;
            }
        }

        public void End()
        {
            (_rows, _old) = (null, "");
            bool large = _firstRow.Count > 1024;
            _firstRow.Clear();
            if (large) _firstRow.TrimExcess();
        }
    }

    // Where [start..hardEnd), too long to fit whole, breaks into lines: each wrapped line's
    // start after the first, appended to `into`. In a face proven monospace for printable ASCII
    // (`asciiAdvance` above 0) a row of it breaks by its count; any other row is searched, by
    // the line's user-perceived characters if it has any of more than one char. With `ranged`,
    // the widths the rows hold for (WrapRange), each row narrowing them; none where a row cannot
    // say.
    private WrapRange WrapLine(List<int> into, int start, int hardEnd, float wrapWidth, ResolvedInheritedStyle style,
        float asciiAdvance, bool ranged, ref float charWidth)
    {
        LinesWrapped++;
        Clusters? clusters = null;
        bool looked = false;
        float lower = float.NegativeInfinity, upper = ranged ? float.PositiveInfinity : float.NegativeInfinity;
        int segStart = start;
        while (segStart < hardEnd)
        {
            // How many chars fit on this wrapped line?
            int lineEnd = asciiAdvance > 0f ? BreakByCount(segStart, hardEnd, wrapWidth, style, asciiAdvance, ref lower, ref upper) : -1;
            if (lineEnd < 0)
            {
                if (!looked)
                {
                    looked = true;
                    if (HasJoiners(start, hardEnd))
                        (clusters = _clusters ??= new()).Line(_text, start, hardEnd, wholeLine: !ClustersByRow);
                }
                if (asciiAdvance > 0f && lower < upper)
                    NotByCount(segStart, hardEnd, wrapWidth, asciiAdvance, ref lower);
                clusters?.Row(segStart);
                lineEnd = FindLineBreak(segStart, hardEnd, wrapWidth, style, clusters, ref charWidth, ref lower, ref upper);
            }
            if (lineEnd >= hardEnd)
                break;
            into.Add(lineEnd);
            segStart = lineEnd;
        }
        return lower < upper ? new WrapRange(lower, upper) : default;
    }

    // Narrows `lower` to the widths at which the row from `start`, searched here, is not broken by
    // its count either (BreakByCount) — which would take it where the measured search does, but not
    // to the bit. The count reads the characters it takes and one more, so at the widths where it
    // would take one outside printable ASCII it does not break: from the row's first such character
    // on, its j-th (a sixteenth of an advance more, for the rounding of width / advance). If the
    // count here reached none, it failed for the width alone (on the rounding either side of a
    // multiple of the advance, or under one advance), at widths near this one only: no range.
    private void NotByCount(int start, int hardEnd, float wrapWidth, float advance, ref float lower)
    {
        float room = wrapWidth / advance;
        if (!(room >= 1f))
        {
            lower = float.PositiveInfinity;
            return;
        }
        int reach = (int)Math.Min(room, hardEnd - start) + 2;
        reach = Math.Min(reach, hardEnd - start);
        int j = MemoryMarshal.Cast<char, ushort>(_text.AsSpan(start, reach)).IndexOfAnyExceptInRange((ushort)0x20, (ushort)0x7E);
        if (j < 0)
            lower = float.PositiveInfinity;
        else if (j > 0)
            lower = Math.Max(lower, (j + 1f / 16) * advance);
    }

    /// <summary>
    /// Whether a searched row finds the ends of its user-perceived characters from a boundary at
    /// or before its start, and only as far as its search reads (<see cref="Clusters"/>). False is
    /// the reference path, those of the whole hard line found before its first row, as until plan
    /// 17 round 10, for the tests that hold the two to the same rows.
    /// </summary>
    internal bool ClustersByRow { get; set; } = true;

    /// <summary>
    /// Whether a hard line of printable ASCII (U+0020 to U+007E) in a face the render context
    /// proves monospace for those characters (<see cref="IRenderContext.MonospaceAsciiAdvance"/>)
    /// is taken as fitting, without measuring it, when one character more would still fit: n of
    /// them measure n times the advance, give or take rounding, which a character's room covers.
    /// A 19,000-line JSON response measured every line it opened with (18,887 widths) to find
    /// that they fit, and kept a 4 MB cache of them. A line with anything else in it — a tab, a
    /// carriage return, a character outside printable ASCII — or one that fits by less than a
    /// character is measured as before, and the rows are the ones measuring gives. A line too
    /// long to fit breaks the same way, row by row (<see cref="BreakByCount"/>). False is the
    /// reference path, every line measured and every row searched, for the tests that hold the
    /// two to the same rows.
    /// </summary>
    internal bool FitsByCount { get; set; } = true;

    // Every char from U+0020 to U+007E; one vectorized scan (as ushort: the char overload boxes
    // its two bounds, see HasJoiners).
    private static bool IsPrintableAscii(ReadOnlySpan<char> text) =>
        MemoryMarshal.Cast<char, ushort>(text).IndexOfAnyExceptInRange((ushort)0x20, (ushort)0x7E) < 0;

    // Whether hard line number `line`, [start..end), fits whole: by its count (FitsByCount), or
    // measured, only when it is no longer than a line of average characters — a longer one goes
    // to the search, which finds it fitting if it does — and then only if its width is not known
    // from the last time.
    private bool FitsWhole(int line, int start, int end, float wrapWidth, ResolvedInheritedStyle style,
        float asciiAdvance, ref float charWidth)
    {
        int length = end - start;
        if (length == 0) return true;
        if (asciiAdvance > 0f && (length + 1) * asciiAdvance <= wrapWidth && IsPrintableAscii(_text.AsSpan(start, length)))
            return true;
        if (length > wrapWidth / Math.Max(charWidth, 0.01f)) return false;
        float width = _lineWidths[line];
        if (float.IsNaN(width))
            _lineWidths[line] = width = _renderCtx is not null
                ? _renderCtx.MeasureTextWidth(_text.AsSpan(start, length), style)
                : length * style.FontSize * 0.6f; // fallback for tests, as MeasureSubstring's
        if (length >= 8) charWidth = width / length;
        return width <= wrapWidth;
    }

    /// <summary>
    /// Brings <see cref="_lineWidths"/> from the text they were measured in to the text now. The
    /// two are compared from each end: the hard lines wholly inside the part they start with
    /// alike are the same lines at the same numbers, and those wholly inside the part they end
    /// with alike are the same lines at numbers shifted by the difference in line count — with
    /// the newline that ends or starts each inside the part too, or the text's end or start.
    /// Those keep their widths; the lines between, which the edit touched, are not known. Any
    /// change to what a width depends on — the style's metrics, the render context, the UI
    /// culture — forgets them all.
    /// <para>Says which lines those were, and where they are in both texts, for the line starts
    /// (<see cref="ComputeLineStarts"/>).</para>
    /// </summary>
    private KeptLines CarryLineWidths(ResolvedInheritedStyle style, System.Globalization.CultureInfo culture)
    {
        string text = _text;
        string? old = _widthsText;
        int oldCount = _lineWidthCount;
        int oldLength = old?.Length ?? 0;
        int front = 0, back = 0, count;
        // Where line `front` starts — the same place in both texts, or just past the end of
        // either that has no such line — and where the last `back` lines start in the text now
        // and the old one, past the end when there are none.
        int frontEnd = 0, backStart = text.Length + 1, oldBackStart = oldLength + 1;
        bool same = old is not null && ReferenceEquals(_widthsContext, _renderCtx)
            && ReferenceEquals(_widthsCulture, culture) && StyleResolver.SameMetrics(_widthsStyle, style);
        if (same && ReferenceEquals(old, text))
        {
            front = count = oldCount;  // a resize: every line as it was
            frontEnd = text.Length + 1;
        }
        else if (same && old is not null)
        {
            int p = old.AsSpan().CommonPrefixLength(text);
            int s = CommonSuffixLength(old, text, Math.Min(old.Length, text.Length) - p);
            int q = text.Length - s;  // the common end is text[q..], old[q + shift..]
            int shift = old.Length - text.Length;
            int beforeP = text.AsSpan(0, p).Count('\n');
            int afterQ = text.AsSpan(q).Count('\n');
            front = beforeP;
            back = afterQ;
            count = front + text.AsSpan(p, q - p).Count('\n') + back + 1;
            // The line that ends at p ends there in both texts (they differ at p, so at most one
            // has a newline there; the other must end).
            if ((p == text.Length || text[p] == '\n') && (p == old.Length || old[p] == '\n'))
                front++;
            // The line that starts at q starts there in both.
            if ((q == 0 || text[q - 1] == '\n') && (q + shift == 0 || old[q + shift - 1] == '\n'))
                back++;
            // An empty line where the two parts meet can be counted in both; and a count gone
            // wrong must not reach past either text's lines.
            front = Math.Min(front, Math.Min(count, oldCount));
            back = Math.Max(0, Math.Min(back, Math.Min(count, oldCount) - front));

            frontEnd = StartOfLine(text, p, beforeP, front);
            if (back > 0)
            {
                backStart = StartOfLineFromEnd(text, q, afterQ, back);
                oldBackStart = backStart + shift;
            }
        }
        else
            count = text.AsSpan().Count('\n') + 1;

        // The lines' wrap ranges go with their widths, where a pass has kept any (_lineRanges).
        var widths = _lineWidths;
        var ranges = _lineRanges;
        bool ranged = ranges.Length > 0;
        if (widths.Length < count || widths.Length > 4 * count + 64)
        {
            // Room for some lines more, so typing Enter does not copy the array each time; and a
            // document much shorter than the last gets an array of its own size.
            var resized = new float[count + count / 4 + 16];
            Array.Copy(widths, resized, front);
            Array.Copy(widths, oldCount - back, resized, count - back, back);
            _lineWidths = widths = resized;
            if (ranged)
            {
                var resizedRanges = new WrapRange[resized.Length];
                Array.Copy(ranges, resizedRanges, front);
                Array.Copy(ranges, oldCount - back, resizedRanges, count - back, back);
                _lineRanges = ranges = resizedRanges;
            }
        }
        else
        {
            Array.Copy(widths, oldCount - back, widths, count - back, back);  // overlapping is fine
            if (ranged) Array.Copy(ranges, oldCount - back, ranges, count - back, back);
        }
        widths.AsSpan(front, count - back - front).Fill(float.NaN);
        if (ranged) ranges.AsSpan(front, count - back - front).Clear();

        _lineWidthCount = count;
        _widthsText = text;
        _widthsStyle = style;
        _widthsContext = _renderCtx;
        _widthsCulture = culture;
        return new KeptLines(same, front, back, count, frontEnd, backStart, oldBackStart);
    }

    /// <summary>What <see cref="CarryLineWidths"/> kept: hard lines [0, Front) and the last Back
    /// of the Count there are now; Same, whether the widths were measured as the text now would
    /// be (one style's metrics, render context and UI culture). Line Front starts at FrontEnd in both texts (one past the end
    /// of one that has no such line); the first of the last Back at BackStart in the text now and
    /// OldBackStart in the old one, each one past its text's end when Back is 0.</summary>
    private readonly record struct KeptLines(bool Same, int Front, int Back, int Count,
        int FrontEnd, int BackStart, int OldBackStart);

    // Where hard line `line` starts in a text whose first p chars it shares with the other text,
    // given that text[..p) holds `newlines` newlines and `line` is at most one more: after the
    // last of those or one before it, or, one more, after p — where this text has its newline or
    // ends, so both texts agree.
    private static int StartOfLine(string text, int p, int newlines, int line)
    {
        if (line == 0) return 0;
        if (line > newlines) return p + 1;
        int at = p;
        for (int n = newlines; n >= line; n--)
            at = text.LastIndexOf('\n', at - 1);
        return at + 1;
    }

    // Where the `fromEnd`-th hard line from the end of `text` starts, given that text[q..] holds
    // `newlines` newlines and `fromEnd` is at most one more: after one of those, or at q.
    private static int StartOfLineFromEnd(string text, int q, int newlines, int fromEnd)
    {
        if (fromEnd > newlines) return q;
        int at = q - 1;
        for (int n = newlines - fromEnd + 1; n > 0; n--)
            at = text.IndexOf('\n', at + 1);
        return at + 1;
    }

    // How many chars a and b end with alike, at most max: whole blocks compared at once, then
    // the block where they differ char by char.
    private static int CommonSuffixLength(string a, string b, int max)
    {
        const int Block = 256;
        int n = 0;
        while (n + Block <= max && a.AsSpan(a.Length - n - Block, Block).SequenceEqual(b.AsSpan(b.Length - n - Block, Block)))
            n += Block;
        while (n < max && a[a.Length - 1 - n] == b[b.Length - 1 - n])
            n++;
        return n;
    }

    /// <summary>
    /// Whether [start..end) has a char that may join another into one user-perceived character,
    /// so that a row is cut only where one ends (<see cref="Clusters"/>). False when every char is
    /// one: a char below U+0300, or among the dashes, quotes, arrows and box drawing a plain-text
    /// document uses, never joins another into one cluster (the joiners, marks, extenders and
    /// surrogates are all outside), so most lines skip the walk.
    /// </summary>
    private bool HasJoiners(int start, int end)
    {
        // The common answer — nothing above U+02FF — comes from a vectorized scan, and the
        // char-by-char test only runs from the first char past it.
        // As ushort: the char overload boxes its two bounds on every call (see NeedsBidi in
        // HultUI.Text), and this runs once per line that wraps with a row searched.
        int i = System.Runtime.InteropServices.MemoryMarshal.Cast<char, ushort>(_text.AsSpan(start, end - start))
            .IndexOfAnyExceptInRange((ushort)0, (ushort)0x02FF);
        if (i < 0) return false;
        i += start;
        while (i < end && StandsAlone(_text[i])) i++;
        return i < end;

        static bool StandsAlone(char c) =>
            c < '\u0300'
            || (c >= '\u2010' && c <= '\u2027') || (c >= '\u2030' && c <= '\u205E')
            || (c >= '\u2190' && c <= '\u23FF') || (c >= '\u2500' && c <= '\u25FF');
    }

    /// <summary>
    /// Where the user-perceived characters (grapheme clusters) of a hard line end — the places a
    /// searched row may be cut — found only for the rows searched, and only as far as a search
    /// reads: from a boundary at or before the row's start, on (<see cref="Row"/>,
    /// <see cref="Count"/>). Each end is the one walking the whole line from its start finds, by
    /// construction: each is one call on the rest of the line from an end that walk reaches — the
    /// line's start, the last end found, or a place between two chars below U+0300 other than CR
    /// LF. There is a boundary between any two of those: only a mark, a joiner, a prepended or
    /// Hangul letter, a regional indicator, or LF after CR, joins the char before it or the next,
    /// and all of them but LF are at U+0300 or above. A cluster of one char — the line's last, or
    /// one below U+0300 before another — is counted without the call.
    /// <para>The whole line's ends listed before its first row, one entry a char, were most of a
    /// keystroke: a one-line 89 K character JSON body with one emoji in it walked all of it at
    /// every key, 1.2 MB a key against 191 KB without the emoji (plan 17, round 10).</para>
    /// </summary>
    private sealed class Clusters
    {
        // The ends after the row's start are [_first..); _walked is the last end found, or where
        // the walk stands before it finds one. Ends before _first are earlier rows'.
        private List<int> _ends = [];
        private int _first, _walked, _lineEnd;
        private string _text = "";
        private bool _wholeLine;

        /// <summary>Starts on hard line [start..end) of <paramref name="text"/>. With
        /// <paramref name="wholeLine"/>, the reference: every end of the line found now, each by a
        /// call (<see cref="ClustersByRow"/>).</summary>
        public void Line(string text, int start, int end, bool wholeLine)
        {
            (_text, _lineEnd, _walked, _first, _wholeLine) = (text, end, start, 0, wholeLine);
            _ends.Clear();
            if (wholeLine)
                while (_walked < end) Next();
        }

        /// <summary>The row from <paramref name="start"/>, after those before it: its clusters
        /// are the ones that end after it.</summary>
        public void Row(int start)
        {
            if (start > _walked)
            {
                // Past what is found (the rows between broke by their count): from the nearest
                // place at or before the start where a cluster is known to end.
                _ends.Clear();
                _first = 0;
                int from = start;
                while (from > _walked && !Between(from)) from--;
                _walked = from;
                while (_walked < start) Next();
            }
            int at = _ends.BinarySearch(_first, _ends.Count - _first, start, null);
            _first = at < 0 ? ~at : at + 1;
            // The earlier rows' ends go once they are most of the list.
            if (_first > _ends.Count / 2)
            {
                _ends.RemoveRange(0, _first);
                _first = 0;
            }
        }

        /// <summary><paramref name="k"/>, or how many clusters the line has left after the row's
        /// start if fewer; found as far as that.</summary>
        public int Count(int k)
        {
            while (_ends.Count - _first < k && _walked < _lineEnd) Next();
            return Math.Min(k, _ends.Count - _first);
        }

        /// <summary>Where the row's first <paramref name="k"/> clusters end, k at most
        /// <see cref="Count"/>(k).</summary>
        public int End(int k)
        {
            if (_ends.Count - _first < k) Count(k);
            return _ends[_first + k - 1];
        }

        /// <summary>After the pass: the text is not held, nor a large list.</summary>
        public void Done()
        {
            _text = "";
            _ends.Clear();
            if (_ends.Capacity > 4096) _ends = [];
        }

        // The end of the cluster from _walked, which the whole line's walk reaches.
        private void Next()
        {
            int at = _walked;
            _walked += !_wholeLine && (at + 1 == _lineEnd || Between(at + 1))
                ? 1
                : Math.Max(1, System.Globalization.StringInfo.GetNextTextElementLength(_text.AsSpan(at, _lineEnd - at)));
            _ends.Add(_walked);
        }

        // Whether the chars either side of `p` are both below U+0300 and not CR LF: a cluster
        // ends there, wherever the one it ends started.
        private bool Between(int p)
        {
            char a = _text[p - 1], b = _text[p];
            return a < '̀' && b < '̀' && !(a == '\r' && b == '\n');
        }
    }

    /// <summary>
    /// Where the row from <paramref name="start"/> ends, whose longest prefix that fits ends at
    /// <paramref name="fitEnd"/>. White space hangs past the edge, as it does at the end of the text
    /// pipeline's lines and in CSS: a word that fits stays, and takes the white space after it, however
    /// much there is, so no row starts with it. Inside a word, the row ends after the white space before
    /// it; with none, between characters where the prefix ends.
    /// </summary>
    private int RowEnd(int start, int fitEnd, int hardEnd)
    {
        int end = fitEnd;
        if (end < hardEnd && char.IsWhiteSpace(_text[end]))
        {
            do end++;
            while (end < hardEnd && char.IsWhiteSpace(_text[end]));
            return end;
        }
        while (end > start && !char.IsWhiteSpace(_text[end - 1])) end--;
        return end > start ? end : fitEnd;
    }

    // The prefixes of the row from `start` that end it at `rowEnd` as the one to fitEnd does (RowEnd): from the one
    // through its last word, to `inkEnd` (start, when the row is white space alone), up to the one that reaches the
    // end of the word after it, `nextEnd` (-1: not found within 64 chars). False for a row cut between characters.
    private bool SameRowEnd(int start, int fitEnd, int rowEnd, int hardEnd, out int inkEnd, out int nextEnd)
    {
        (inkEnd, nextEnd) = (rowEnd, -1);
        if (!char.IsWhiteSpace(_text[rowEnd - 1])) return false;
        while (inkEnd > start && char.IsWhiteSpace(_text[inkEnd - 1])) inkEnd--;
        int at = Math.Max(fitEnd, rowEnd), reach = Math.Min(hardEnd, at + 64);
        while (at < reach && !char.IsWhiteSpace(_text[at])) at++;
        if (at < reach) nextEnd = at;
        return true;
    }

    /// <summary>
    /// Given a segment [start..hardEnd), find where to break the first line
    /// to fit within wrapWidth. Returns the char index where the next line starts.
    /// If the whole segment fits, or all but the white space it ends in, returns hardEnd.
    ///
    /// <para>The longest run of whole user-perceived characters that fits, at least one —
    /// cut anywhere else, a prefix can measure wider than the whole: half an emoji
    /// sequence draws as its parts. Found from a guess at about a line's length, then
    /// outward from it, so every prefix measured is about as long as a line. Measuring the
    /// whole rest of the segment first and bisecting all of it measured prefixes up to the
    /// segment's length for every line it wrapped to: a 1,700-character paragraph was
    /// shaped some 150,000 characters' worth, and a 900-line document took 30 ms and 41 MB
    /// to open. More of a line never measures narrower, so a prefix that does not fit
    /// settles that the rest does not either.</para>
    /// <para>The search ends having measured the lo clusters that fit and the lo + 1 that do
    /// not (or the rest, which fits), and where the row ends (<see cref="RowEnd"/>) reads only where
    /// the first ends: so the row is the same at any width at which lo is a count that ends it there
    /// — from the one through its last word to the one short of the end of the next — and
    /// [<paramref name="lower"/>, <paramref name="upper"/>) is narrowed to their widths (from no
    /// width up for one cluster, which is the floor). That holds while a longer prefix never
    /// measures narrower, which shaping does not promise (Arabic joining forms, kerning): where it
    /// fails, a search started from another guess could stop at another such pair. So the range is
    /// kept only where no prefix measured outside those counts breaks that rule, nor those just
    /// outside them, read until they differ by a character; otherwise it is left empty. An
    /// equality run over real documents in ten scripts holds it to the rows of a pass keeping
    /// none.</para>
    /// </summary>
    private int FindLineBreak(int start, int hardEnd, float wrapWidth, ResolvedInheritedStyle style,
        Clusters? clusters, ref float charWidth, ref float lower, ref float upper)
    {
        if (start >= hardEnd) return hardEnd;

        // The search counts clusters; k of them end at End(k), the last at hardEnd. With no
        // clusters each char is one. How many the rest of the line has is found only by
        // reading that far, which the search does not: AtMost(k) is k, or that many if fewer.
        int AtMost(int k) => clusters is null ? Math.Min(k, hardEnd - start) : clusters.Count(k);
        int End(int k) => clusters is null ? start + k : clusters.End(k);

        // Every probe is a prefix of the same text, so they are read off one table of its
        // prefix widths (IRenderContext.MeasureTextPrefixes) — measured one at a time, each
        // was shaped whole and cached as a string of its own. The table covers half as much
        // again as the probe that asks for it, so the probes around that one land inside;
        // one past it gets a longer table. A range of the document, not a string cut from it:
        // the context answers in scratch it keeps, good until its next text call, and nothing
        // here makes one before the search is done with the table.
        ITextPrefixWidths? prefixes = null;
        bool noPrefixes = _renderCtx is null;
        float Measure(int chars)
        {
            if (!noPrefixes && (prefixes is null || chars > prefixes.Length))
            {
                int window = Math.Min(hardEnd - start, chars + chars / 2 + 16);
                prefixes = _renderCtx!.MeasureTextPrefixes(_text, start, window, style);
                noPrefixes = prefixes is null;
            }
            return prefixes is not null ? prefixes.Width(chars) : MeasureSubstring(start, chars, style);
        }

        // The answer is in [lo, hi]: a prefix of lo fits (or lo is the one-cluster floor),
        // and once bounded, one of hi + 1 does not. Until then hi stands for the line's cluster
        // count, not known, and nothing reads it: a probe of all of them returns if it fits and
        // bounds if not, so lo stays below it.
        int lo = 1, hi = int.MaxValue;
        bool bounded = false;
        float loWidth = 0;
        // For the range: the width of the last prefix that did not fit (lo + 1 at the end, or 1
        // under the floor), and every prefix measured (a search makes a dozen or so).
        float hiWidth = 0;
        bool ranging = lower < upper;
        var probes = ranging ? _searchProbes ??= [] : null;
        probes?.Clear();
        int probe = AtMost(Math.Max((int)(wrapWidth / Math.Max(charWidth, 0.01f)), 1));
        int step = 0;
        for (int round = 0; ; round++)
        {
            int end = End(probe);
            float width = Measure(end - start);
            if (probe >= 8) charWidth = width / probe;
            probes?.Add((probe, width));
            if (width <= wrapWidth)
            {
                if (end == hardEnd)
                {
                    // The rest fits, and does at any width wider: from its own (or none, one
                    // cluster), or from a shorter prefix's that is wider, measured or near it.
                    if (ranging && probe > 1)
                        lower = prefixes is null
                            ? float.PositiveInfinity
                            : Math.Max(lower, Math.Max(WidestBefore(probe, width, charWidth), FittedBelow(probes!, probe, wrapWidth)));
                    return hardEnd;
                }
                lo = probe;
                loWidth = width;
            }
            else
            {
                hi = probe - 1;
                bounded = true;
                hiWidth = width;
            }
            if (lo >= hi) break;

            // Where the line should end, from the width so far: the next probe is just past
            // it while nothing has been seen not to fit — a step further each time that
            // still fits, doubling — then on it, every other round halving instead, so a
            // poor guess costs no more than a search would.
            int predicted = lo + (int)((wrapWidth - loWidth) / Math.Max(charWidth, 0.01f));
            if (!bounded)
            {
                probe = AtMost(Math.Max(predicted + 1, lo + 1) + step);
                step = step == 0 ? Math.Max(1, lo / 8) : step * 2;
            }
            else
                probe = round % 2 == 0 ? Math.Clamp(predicted, lo + 1, hi) : (lo + hi + 1) / 2;
        }

        int fitEnd = End(lo);
        int breakAt = RowEnd(start, fitEnd, hardEnd);

        // The widths at which this row breaks where it does. Where it ends after a word, lo can be
        // any count from the clusters through that word (kLow) to those just short of the end of the
        // next, which would move the break (kHigh, at most 64 chars on, and inside the prefix
        // table): SameRowEnd. Breaking between characters, only lo itself (kHigh lo + 1). From kLow's
        // width (none under it for one cluster: the floor takes it at any width) up to kHigh's,
        // and where a shorter prefix is wider than kLow's, measured or near it, from that one's,
        // and where a longer one is narrower than kHigh's, up to that one's: at any width between,
        // every prefix shorter than kLow fits and none from kHigh on does, so a search from any
        // guess stops at a count that ends the row there.
        // A row with no prefix table (BiDi text: right to left, emoji, Thai, marks), each prefix
        // measured on its own, keeps none: Arabic's joining forms make prefixes narrower near
        // most breaks, and the window's prefixes, each laid out anew, cost what taking the rows
        // saved (README.ar in Meridian at 960: 628 -> 646 KB a step, 376 -> 36 lines searched).
        if (ranging && prefixes is null)
            lower = float.PositiveInfinity;
        else if (ranging)
        {
            bool floor = lo > hi;   // no prefix fitted: hi is 0, lo the one-cluster floor
            int kLow = lo, kHigh = hi + 1;
            float wLow = loWidth, wHigh = hiWidth;
            if (!floor && SameRowEnd(start, fitEnd, breakAt, hardEnd, out int inkEnd, out int nextEnd))
            {
                // White space alone, at the line's start, is taken whole whatever fits.
                int k = inkEnd > start ? ClustersTo(inkEnd, lo) : 1;
                if (k > 0 && k < lo)
                    (kLow, wLow) = (k, k > 1 ? Measure(inkEnd - start) : 0f);
                if (nextEnd >= 0)
                {
                    int kh = lo + 1;
                    while (AtMost(kh) == kh && End(kh) < nextEnd) kh++;
                    if (kh > lo + 1 && AtMost(kh) == kh && (prefixes is null || End(kh) - start <= prefixes.Length))
                        (kHigh, wHigh) = (kh, Measure(End(kh) - start));
                }
            }
            float from = floor || kLow == 1
                ? float.NegativeInfinity
                : Math.Max(WidestBefore(kLow, wLow, charWidth), FittedBelow(probes!, kLow, wrapWidth));
            float to = Math.Min(NarrowestAfter(kHigh, wHigh, charWidth), FailedAbove(probes!, kHigh, wrapWidth));
            if (from < to)
            {
                lower = Math.Max(lower, from);
                upper = Math.Min(upper, to);
            }
            else
                lower = float.PositiveInfinity;
        }

        return breakAt;

        // The count of clusters that ends at `pos`, at most lo, or 0 if none does (a space a mark
        // joins to).
        int ClustersTo(int pos, int lo)
        {
            if (clusters is null) return pos - start;
            int a = 1, b = lo;
            while (a < b)
            {
                int m = (a + b) >> 1;
                if (End(m) < pos) a = m + 1;
                else b = m;
            }
            return End(a) == pos ? a : 0;
        }

        // The widest prefix the search measured that fitted, of fewer than k clusters; and the
        // narrowest that did not fit, of more than k.
        static float FittedBelow(List<(int Clusters, float Width)> probes, int k, float wrapWidth)
        {
            float widest = float.NegativeInfinity;
            foreach (var (n, w) in probes)
                if (n < k && w <= wrapWidth) widest = Math.Max(widest, w);
            return widest;
        }

        static float FailedAbove(List<(int Clusters, float Width)> probes, int k, float wrapWidth)
        {
            float narrowest = float.PositiveInfinity;
            foreach (var (n, w) in probes)
                if (n > k && w > wrapWidth) narrowest = Math.Min(narrowest, w);
            return narrowest;
        }

        // The widest of k clusters' `width` and the prefixes shorter than k, read back from k until
        // one is narrower than the widest by a character (the row's average), where shaping's
        // narrowings stop — a joining form or a kerning pair takes back a fraction of one. Arabic
        // at the end of a word: 899.7, 898.7, then 898.7 with the space after it. Eight read without
        // getting there, as with marks or spaces that measure nothing: no range (infinity).
        float WidestBefore(int k, float width, float margin)
        {
            float widest = width;
            for (int j = k - 1; j >= 1; j--)
            {
                if (k - j > 8) return float.PositiveInfinity;
                float w = Measure(End(j) - start);
                widest = Math.Max(widest, w);
                if (w <= widest - margin) break;
            }
            return widest;
        }

        // The narrowest of k clusters' `width` and the prefixes longer than k, read on from k as far
        // as the same, inside the prefix table (one past it would itemize a longer one: no range).
        float NarrowestAfter(int k, float width, float margin)
        {
            float narrowest = width;
            for (int j = k + 1; AtMost(j) == j; j++)
            {
                if (j - k > 8 || (prefixes is not null && End(j) - start > prefixes.Length))
                    return float.NegativeInfinity;
                float w = Measure(End(j) - start);
                narrowest = Math.Min(narrowest, w);
                if (w >= narrowest + margin) break;
            }
            return narrowest;
        }
    }

    // The prefixes a line-break search measured, as (clusters, width), for its range; kept between
    // searches.
    private List<(int Clusters, float Width)>? _searchProbes;

    /// <summary>
    /// Where the row from <paramref name="start"/> breaks by its count, in a face proven
    /// monospace for printable ASCII (<paramref name="advance"/>); -1 for the search
    /// (<see cref="FindLineBreak"/>). k of those characters measure k advances to within the
    /// proof's 1/4096 of one a character, so the longest run that fits is floor(width / advance)
    /// characters, and the break is where the search would put it (<see cref="RowEnd"/>). Only
    /// when the characters that settle it — through the first sure not to fit — are all printable
    /// ASCII, and the width is not under one advance (the search's one-character floor) nor NaN.
    /// A 1 MB minified script wrapped at 703 px built a prefix table and shaped the words its
    /// probes cut for every one of its 12,525 rows: 63.6 MB to open.
    /// <para>Within that rounding of a multiple m of the advance — (m + 1) × advance / 4096 and a
    /// thousandth of a pixel for float noise, either side — the search stops at m - 1 or m
    /// characters, which the count cannot tell apart; the break is the count's when the two end
    /// the row at the same place. Otherwise one prefix of m characters, measured as the search
    /// measures them, says which: m where it fits, m - 1 where not. Searching every row there
    /// instead cost a drag at 150 %, which steps 2/3 of a pixel and lands near a multiple every few
    /// steps: Meridian's 602,000-character response at 621.33 px, 0.05 from 94 advances, searched
    /// 3,426 rows of ASCII and shaped 7,145 words with their cuts, 144.2 KB a step over a 40-step
    /// drag (plan 17, round 20); searching only the rows the two counts break apart still cost that
    /// first drag 72.7 KB a step in a real window, where one prefix each costs 63.3 (round
    /// 21).</para>
    /// <para>A row broken here narrows [<paramref name="lower"/>, <paramref name="upper"/>) to the
    /// widths at which it breaks at the same place: from the count through its last word, up to
    /// the one that reaches the end of the next, each clear of its multiple's rounding
    /// by twice the slack (between characters, the count n alone; from n advances up, for the
    /// rest of the line). One the prefix of m settled: from that prefix's width up to clear of
    /// m + 1's rounding where it fits, and from clear of m - 1's up to that width where not.</para>
    /// </summary>
    private int BreakByCount(int start, int hardEnd, float wrapWidth, ResolvedInheritedStyle style, float advance,
        ref float lower, ref float upper)
    {
        float room = wrapWidth / advance;
        if (!(room >= 1f)) return -1;
        int length = hardEnd - start;
        int n = room < length ? (int)room : length;
        float slack = Slack(n + 1, advance);
        if (n == length)   // the rest of the line fits, by its count, or is measured
        {
            if (!(length * advance <= wrapWidth - slack && IsPrintableAscii(_text.AsSpan(start, length))))
                return -1;
            lower = Math.Max(lower, length * advance + 2 * slack);
            return hardEnd;
        }

        // The counts the search can stop at, from one sure to fit to the most that may: n, or near a
        // multiple of the advance, n and the count the width is a hair from.
        int fits = n, most = n;
        if (n * advance > wrapWidth - slack) fits = n - 1;
        else if ((n + 1) * advance <= wrapWidth + slack) most = n + 1;
        if (fits < 1 || most >= length
            || fits * advance > wrapWidth - Slack(fits + 1, advance)
            || (most + 1) * advance <= wrapWidth + Slack(most + 1, advance)
            || !IsPrintableAscii(_text.AsSpan(start, most + 1)))
            return -1;
        int fitEnd = start + fits, breakAt = RowEnd(start, fitEnd, hardEnd);
        // Two counts end the row at the same place unless the character the longer one adds ends a
        // word, or the break is between characters, where each count puts it. Then the search stops
        // at the longer where its prefix fits, and its prefix says so: a table of that one entry,
        // read as the search reads its own (a width measured on its own would keep a string-keyed
        // entry in the width cache for each).
        if (most > fits && RowEnd(start, start + most, hardEnd) is var longerBreak && longerBreak != breakAt)
        {
            if (_renderCtx?.MeasureTextPrefixes(_text, start, most, style) is not { } prefix)
                return -1;
            float widthMost = prefix.Width(most);
            bool longer = widthMost <= wrapWidth;
            if (lower < upper)
            {
                lower = Math.Max(lower, longer ? widthMost : fits * advance + 2 * Slack(fits + 1, advance));
                upper = Math.Min(upper, longer ? (most + 1) * advance - 2 * Slack(most + 1, advance) : widthMost);
            }
            return longer ? longerBreak : breakAt;
        }

        // The counts that break here too (SameRowEnd): from the one through the row's last word
        // (nLow) to the one a character short of the end of the next (nHigh), its n + 1 characters
        // printable ASCII; between characters, n alone. At a width on the rounding of a multiple
        // m of the advance between them, the count stops at m - 1 or m, as the search would: the
        // same break. Only in a pass that keeps ranges: reading on to the next space for each row
        // an open breaks by count cost a 1 MB minified script ~10 % of its open.
        if (lower < upper)
        {
            int nLow = fits, nHigh = most;
            if (SameRowEnd(start, fitEnd, breakAt, hardEnd, out int inkEnd, out int nextEnd))
            {
                nLow = inkEnd - start;
                if (nextEnd >= 0 && IsPrintableAscii(_text.AsSpan(fitEnd, nextEnd - fitEnd)))
                    nHigh = nextEnd - start - 1;
            }
            lower = Math.Max(lower, nLow * advance + 2 * Slack(nLow + 1, advance));
            upper = Math.Min(upper, (nHigh + 1) * advance - 2 * Slack(nHigh + 1, advance));
        }
        return breakAt;

        // How far k characters' width can be from k advances by the proof, with the float noise.
        static float Slack(int k, float advance) => k * advance * (1f / 4096) + 1e-3f;
    }

    private int LineCount(float wrapWidth, ResolvedInheritedStyle style) =>
        GetLineStarts(wrapWidth, style).Count;

    /// <summary>Number of visible lines in the viewport, used for PageUp/PageDown.</summary>
    private int GetPageLineCount()
    {
        float viewportHeight = Layout.AbsoluteContentBox.Height;
        float lh = GetLineHeight(ResolvedInherited);
        return Math.Max(1, (int)(viewportHeight / lh) - 1);
    }

    /// <summary>
    /// Returns (lineIndex, columnOffset) for a given cursor position.
    /// </summary>
    internal (int line, int col) CursorToLineCol(int pos, float wrapWidth, ResolvedInheritedStyle style)
    {
        var starts = GetLineStarts(wrapWidth, style);
        // Binary search for the last line where lineStart <= pos
        int lo = 0, hi = starts.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (starts[mid] <= pos)
                lo = mid;
            else
                hi = mid - 1;
        }
        return (lo, pos - starts[lo]);
    }

    /// <summary>
    /// Returns the flat string position for a (line, col) coordinate.
    /// </summary>
    private int LineColToCursor(int line, int col, float wrapWidth, ResolvedInheritedStyle style)
    {
        var starts = GetLineStarts(wrapWidth, style);
        line = Math.Clamp(line, 0, starts.Count - 1);
        int lineStart = starts[line];
        int lineEnd = line + 1 < starts.Count ? starts[line + 1] : _text.Length;

        // Don't count trailing \n as part of the line for column clamping
        if (lineEnd > lineStart && lineEnd <= _text.Length && lineEnd - 1 >= 0 && lineEnd - 1 < _text.Length && _text[lineEnd - 1] == '\n')
            lineEnd--;

        int maxCol = lineEnd - lineStart;
        return lineStart + Math.Clamp(col, 0, maxCol);
    }

    /// <summary>Length of visible characters on the given wrapped line (excluding trailing \n).</summary>
    private int GetLineLength(int lineIndex, float wrapWidth, ResolvedInheritedStyle style)
    {
        var starts = GetLineStarts(wrapWidth, style);
        int lineStart = starts[lineIndex];
        int lineEnd = lineIndex + 1 < starts.Count ? starts[lineIndex + 1] : _text.Length;
        if (lineEnd > lineStart && lineEnd <= _text.Length && lineEnd - 1 >= 0 && lineEnd - 1 < _text.Length && _text[lineEnd - 1] == '\n')
            lineEnd--;
        return lineEnd - lineStart;
    }

    // ──── Text Measurement ────

    // MeasureText(...).Width of the range, through the context's width of a span
    // (MeasureTextWidth): no string made, and the Skia context finds a width it measured before in
    // its width cache. A line search measures a line no prefix table covers (BiDi text: right to
    // left, emoji, Thai, marks) one probe at a time, and a drag asks for most of the same probes
    // again at the next width, where each was laid out whole as a string of its own.
    private float MeasureSubstring(int start, int length, ResolvedInheritedStyle style)
    {
        if (length <= 0) return 0;
        if (_renderCtx is not null)
            return _renderCtx.MeasureTextWidth(_text.AsSpan(start, length), style);
        var sub = _text.Substring(start, length);
        if (_measureCtx is not null)
            return _measureCtx.MeasureText(sub, style, float.PositiveInfinity, 1).Width;
        return sub.Length * style.FontSize * 0.6f; // fallback for tests
    }

    private float GetLineHeight(ResolvedInheritedStyle style)
    {
        if (_lineHeight > 0 && StyleResolver.SameMetrics(_lineHeightStyle, style)) return _lineHeight;
        if (_renderCtx is not null)
        {
            _lineHeight = _renderCtx.MeasureText("X", style).Height;
            _lineHeightStyle = style;
            return _lineHeight;
        }
        return style.FontSize; // fallback
    }

    // ──── Event Handlers ────

    private void OnTextInput(TextInputEvent evt)
    {
        // An input method's edit, which the window applies whole (ApplyInputMethodEdit).
        if (!_focused || ReadOnly || evt.IsInputMethodEdit) return;
        _composition.Clear();
        TabIsIndentAgain();
        if (Replace(SelectionStart, SelectionEnd, evt.Text, TextUndoHistory.EditKind.Typing)) NotifyChanged();
        MarkPaintDirty();
    }

    // ──── An input method's copy of the text (docs/design/SOFT-KEYBOARD.md §11) ────

    // A read-only area takes no typing: no keyboard is armed for it (Window.ResolveTextInput).
    string? IInputMethodText.InputMethodText => ReadOnly ? null : _text;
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
            // Where the keyboard left it (its own caret keys): a caret moved ends the undo step.
            (_selectionStart, _cursorPos) = (a, c);
            _history.Seal();
            _preferredX = -1;
            _needsScrollToCursor = true;
            CaretMoved();
        }
        if (edited) NotifyChanged();
        MarkPaintDirty();
    }

    private void OnTextEditing(TextEditingEvent evt)
    {
        if (!_focused || ReadOnly) return;
        if (!_composition.IsActive && evt.Text.Length > 0 && HasSelection)
            DeleteSelection();
        _composition.Set(evt.Text, evt.SegmentStart, evt.SegmentLength);
        MarkPaintDirty();
    }

    /// <summary>The one way the buffer is edited: the range [<paramref name="start"/>,
    /// <paramref name="end"/>) becomes <paramref name="inserted"/>, the caret lands collapsed
    /// after it, and the undo history hears about it — see
    /// <see cref="TextInputElement"/>'s copy of this for why nothing may bypass it. It cuts what goes
    /// in to <see cref="MaxLength"/>; false when that left nothing to do.</summary>
    private bool Replace(int start, int end, string inserted, TextUndoHistory.EditKind kind)
    {
        if (ReadOnly) return false;
        var fitting = TextLimit.Fit(inserted, _maxLength, _text.Length - (end - start));
        if (fitting.Length == 0 && inserted.Length > 0 && start == end) return false;
        inserted = fitting;
        _history.Record(kind, start, _text[start..end], inserted, _cursorPos, _selectionStart);
        _text = string.Concat(_text.AsSpan(0, start), inserted, _text.AsSpan(end));
        _cursorPos = _selectionStart = start + inserted.Length;
        _spelling?.Edited(kind, _cursorPos);
        _preferredX = -1;
        _needsScrollToCursor = true;
        InvalidateLines();
        return true;
    }

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused) return;

        bool shift = evt.Modifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = evt.Modifiers.HasFlag(KeyModifiers.Ctrl);

        if (OnIndentKey(evt)) return;

        // By the letter on the key, not its position — see TextInputElement.OnKeyDown.
        if (ctrl && TryLetterShortcut(evt.ShortcutLetter, shift))
        {
            // Marked, not stopped: see TextInputElement.OnKeyDown.
            evt.Handled = true;
            MarkPaintDirty();
            return;
        }

        switch (evt.Key)
        {
            // In a read-only viewer there's no visible caret to chase, so plain
            // navigation scrolls the content like a pager (matching the old keyboard
            // scroll). Shift+navigation still moves the caret to extend a selection.
            case KeyCode.Left:
                if (ReadOnly && !shift && !WordWrap) { ScrollSidewaysTo(ScrollOffsetX - ScrollSpeed); break; }
                if (ctrl) MoveCursorWordLeft(shift);
                else MoveCursor(-1, shift);
                _preferredX = -1;
                break;

            case KeyCode.Right:
                if (ReadOnly && !shift && !WordWrap) { ScrollSidewaysTo(ScrollOffsetX + ScrollSpeed); break; }
                if (ctrl) MoveCursorWordRight(shift);
                else MoveCursor(1, shift);
                _preferredX = -1;
                break;

            case KeyCode.Up:
                if (ReadOnly && !shift) { ScrollLines(-1); break; }
                MoveCursorVertical(-1, shift);
                break;

            case KeyCode.Down:
                if (ReadOnly && !shift) { ScrollLines(1); break; }
                MoveCursorVertical(1, shift);
                break;

            case KeyCode.PageUp:
                if (ReadOnly && !shift) { ScrollPage(-1); break; }
                MoveCursorVertical(-GetPageLineCount(), shift);
                break;

            case KeyCode.PageDown:
                if (ReadOnly && !shift) { ScrollPage(1); break; }
                MoveCursorVertical(GetPageLineCount(), shift);
                break;

            case KeyCode.Home:
                if (ReadOnly && !shift) { _scrollOffsetY = 0; ScrollOffsetX = 0; break; }
                if (ctrl)
                    MoveCursorTo(0, shift);
                else
                    MoveToLineStart(shift);
                _preferredX = -1;
                break;

            case KeyCode.End:
                if (ReadOnly && !shift) { _scrollOffsetY = MaxScrollY(); break; }
                if (ctrl)
                    MoveCursorTo(_text.Length, shift);
                else
                    MoveToLineEnd(shift);
                _preferredX = -1;
                break;

            case KeyCode.Enter:
                // Enter and Shift+Enter break the line. With Ctrl or Alt it is the app's (a send
                // or a submit): it inserted a newline as well, into the text it was sending.
                if (ReadOnly || (evt.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) != 0) return;
                var (breakStart, breakEnd, lineBreak) = LineBreak();
                if (Replace(breakStart, breakEnd, lineBreak, TextUndoHistory.EditKind.Typing)) NotifyChanged();
                break;

            case KeyCode.Backspace:
                if (ReadOnly) return;
                if (HasSelection)
                    DeleteSelection();
                else if (_cursorPos > 0)
                {
                    int target = ctrl ? FindWordBoundaryLeft(_cursorPos) : BackspaceFrom(_cursorPos);
                    Replace(target, _cursorPos, "", TextUndoHistory.EditKind.DeleteBackward);
                }
                _preferredX = -1;
                NotifyChanged();
                break;

            case KeyCode.Delete:
                if (ReadOnly) return;
                if (HasSelection)
                    DeleteSelection();
                else if (_cursorPos < _text.Length)
                {
                    int target = ctrl ? FindWordBoundaryRight(_cursorPos) : StepRight(_cursorPos);
                    Replace(_cursorPos, target, "", TextUndoHistory.EditKind.DeleteForward);
                }
                _preferredX = -1;
                NotifyChanged();
                break;

            default:
                return;
        }

        evt.Handled = true;
        MarkPaintDirty();
    }

    /// <summary>Ctrl plus a letter: select all, the clipboard, undo and redo. A read-only
    /// viewer takes only the two that do not edit; false leaves the key to the rest of the
    /// handler.</summary>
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

    private void SelectAll()
    {
        _selectionStart = 0;
        _cursorPos = _text.Length;
        _history.Seal();
        CaretMoved();
    }

    private void Copy()
    {
        if (HasSelection && Clipboard is not null)
            Clipboard.SetText(SelectedText);
    }

    private void Cut()
    {
        if (ReadOnly || !HasSelection || Clipboard is null) return;
        Clipboard.SetText(SelectedText);
        DeleteSelection();
        NotifyChanged();
    }

    private void Paste()
    {
        if (ReadOnly || Clipboard?.GetText() is not { } clipText) return;
        if (Replace(SelectionStart, SelectionEnd, clipText, TextUndoHistory.EditKind.Other)) NotifyChanged();
    }

    /// <summary>What an assistive tool's set-value does (UIA's value pattern): the whole buffer
    /// replaced as a paste over Ctrl+A would, one edit Ctrl+Z takes back, told through
    /// <see cref="TextChanged"/>. Refused when <see cref="ReadOnly"/>, as a paste is, and while
    /// an input method is composing.</summary>
    /// <summary>A reader's selection (<see cref="Select"/>), offsets in the text the area offers a
    /// reader, which are its own; told to the reader as a caret move.</summary>
    internal void SetSelectionFromAssistiveTool(int anchor, int caret)
    {
        Select(anchor, caret);
        CaretMoved();
    }

    internal void SetValueFromAssistiveTool(string value)
    {
        if (ReadOnly || _composition.IsActive || value == _text) return;
        Replace(0, _text.Length, value, TextUndoHistory.EditKind.Other);
        NotifyChanged();
        MarkPaintDirty();
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        TabIsIndentAgain();
        if (evt.Button == PointerEvent.RightButton)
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
        // A finger's press may be a scroll starting, which must leave the caret where it is, and the
        // keyboard's copy of it with it, as Android's does: the caret goes to the tap, at its release
        // (OnPointerUp). A scroll that takes the finger cancels the press. It moved the caret under
        // every scroll that started on the focused area. A finger's drag does not select either, as
        // on a phone: a sideways one moves the caret and an upright one scrolls (the window's
        // gestures), and a long press selects.
        if (evt.PointerType == PointerType.Touch)
        {
            _isDragging = false;
            _touchPress = TouchPress.Of(evt);
            return;
        }

        // The word or the line is taken on the press that completes the double or triple
        // click, so the drag that follows extends the selection in the same unit instead of
        // dropping back to characters the moment the pointer moves.
        PlaceCaretAt(evt.Position, evt.ClickCount, evt.Modifiers);
        _isDragging = true;
    }

    /// <summary>A finger's press on the text, which its tap acts on (<see cref="OnPointerUp"/>): its
    /// point, its place in a double tap's run and its modifiers. Null for none.</summary>
    private TouchPress? _touchPress;

    /// <summary>A press's caret, at window point <paramref name="position"/>: there, or the word or
    /// the line around it for a double or triple press; Shift moves the caret alone.</summary>
    private void PlaceCaretAt(Point position, int clickCount, KeyModifiers modifiers)
    {
        var at = PointerToLayout(position);
        int pos = PositionFromPoint(at);
        _dragUnit = DragSelection.UnitFor(clickCount);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        if (_lineNumbers is { } numbers)
        {
            numbers.Pressed = IsOnLineNumbers(at);
            if (numbers.Pressed) _dragUnit = SelectionUnit.Line;
        }
        if (shift && _dragUnit == SelectionUnit.Character)
        {
            _cursorPos = pos;
        }
        else if (shift && _lineNumbers is { Pressed: true })
        {
            _dragAnchor = (_selectionStart, _selectionStart);
            (_selectionStart, _cursorPos) = DragSelection.Extend(_dragAnchor, UnitRangeAt(pos));
        }
        else
        {
            _dragAnchor = UnitRangeAt(pos);
            (_selectionStart, _cursorPos) = _dragAnchor;
        }
        _history.Seal();
        _spelling?.DoneTyping();
        _preferredX = -1;
        _needsScrollToCursor = true;
        _pressedCaret = true;
        MarkPaintDirty();
        CaretMoved();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_isDragging) return;
        DragTo(evt.Position);
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        _isDragging = false;
        // A finger's tap, a release within the touch slop of its press as a click is: what the mouse's
        // press does, at the press's point, made now: the caret there, or the word for the second tap
        // of a double tap (TextInputElement.TakeTouchTap).
        if (_touchPress is not { } press) return;
        _touchPress = null;
        if (press.IsTapBy(evt))
            PlaceCaretAt(press.At, press.ClickCount, press.Modifiers);
    }

    /// <summary>The range one drag step covers at <paramref name="pos"/>, under the unit the
    /// press that started the drag settled on.</summary>
    private (int Start, int End) UnitRangeAt(int pos)
    {
        switch (_dragUnit)
        {
            case SelectionUnit.Word:
                return WordBoundary.RangeAt(_text, pos);
            case SelectionUnit.Line:
            {
                // Visual lines: what is selected is the row that was clicked, which on
                // wrapped text is not the whole logical line. The trailing break is part of
                // it, so dragging down adds whole rows rather than row-plus-newline halves.
                // A line number is the whole line's.
                if (_lineNumbers is { Pressed: true }) return HardLineAt(pos);
                var style = ResolvedInherited;
                float wrapWidth = GetWrapWidth();
                var (line, _) = CursorToLineCol(pos, wrapWidth, style);
                var starts = GetLineStarts(wrapWidth, style);
                int lineStart = starts[line];
                int lineEnd = line + 1 < starts.Count ? starts[line + 1] : _text.Length;
                return (lineStart, lineEnd);
            }
            default:
                return (pos, pos);
        }
    }

    // A pointer's point, from a move or from the window while the drag is held outside.
    private void DragTo(Point position)
    {
        int pos = PositionFromPoint(PointerToLayout(position));
        if (_dragUnit == SelectionUnit.Character)
            _cursorPos = pos;
        else
            (_selectionStart, _cursorPos) = DragSelection.Extend(_dragAnchor, UnitRangeAt(pos));
        _preferredX = -1;
        _needsScrollToCursor = true;
        MarkPaintDirty();
        CaretMoved();
    }

    /// <summary>Handed on at either end — see <see cref="ScrollEvent.Consume"/>. Wrapped text has no
    /// sideways axis, so its horizontal motion always goes to whatever is around the area.</summary>
    private void OnScroll(ScrollEvent evt)
    {
        if (!evt.IsFor(this)) return;
        float dx = WordWrap ? 0 : evt.RemainingDeltaX, dy = evt.RemainingDeltaY;
        if (dx == 0 && dy == 0) return;

        bool movedX = dx != 0 && ScrollSidewaysTo(ScrollOffsetX - dx * ScrollSpeed);
        float before = _scrollOffsetY;
        if (dy != 0) _scrollOffsetY = Math.Clamp(before - dy * ScrollSpeed, 0, MaxScrollY());
        bool movedY = _scrollOffsetY != before;
        if (movedY) MarkPaintDirty();
        evt.Consume(this, movedX, movedY);
    }

    /// <summary>Current vertical scroll offset in pixels. Setting it clamps to the
    /// scrollable range, so a caller need not know the content height.</summary>
    public float ScrollOffsetY
    {
        get => _scrollOffsetY;
        set
        {
            float clamped = Math.Clamp(value, 0, MaxScrollY());
            if (clamped == _scrollOffsetY) return;
            _scrollOffsetY = clamped;
            MarkPaintDirty();
        }
    }

    // ---- Autoscroll (IAutoScrollable) ----

    /// <inheritdoc cref="ScrollViewElement.MiddleClickAutoScroll"/>
    public bool MiddleClickAutoScroll { get; set; } = true;

    /// <summary>Whether the text is taller than the box holding it, or wider where it does not wrap
    /// (<see cref="WordWrap"/>).</summary>
    public bool CanAutoScroll =>
        TotalContentHeight() > Layout.AbsoluteContentBox.Height + 0.5f || ScrollsSideways;

    /// <summary>Moves the view down by <paramref name="dy"/>, and right by <paramref name="dx"/> where the
    /// text does not wrap: wrapped text has no overflow to the right to reach.</summary>
    public bool ScrollBy(float dx, float dy)
    {
        float before = _scrollOffsetY;
        ScrollOffsetY = before + dy;
        return ScrollSidewaysTo(ScrollOffsetX + dx) | _scrollOffsetY != before;
    }

    // ---- Pan (IPanScrollable): a finger's scroll, as the wheel's ----

    bool IPanScrollable.CanPan(PanAxis axis, int direction)
    {
        var (at, end) = axis == PanAxis.Horizontal ? (ScrollOffsetX, MaxScrollX()) : (_scrollOffsetY, MaxScrollY());
        return direction > 0 ? at < end - 0.01f : at > 0.01f;
    }

    Point IPanScrollable.PanBy(float dx, float dy)
    {
        float beforeX = ScrollOffsetX, before = _scrollOffsetY;
        ScrollBy(dx, dy);
        return new Point(ScrollOffsetX - beforeX, _scrollOffsetY - before);
    }

    Point IPanScrollable.PanOffset
    {
        get => new(ScrollOffsetX, _scrollOffsetY);
        set => (ScrollOffsetX, ScrollOffsetY) = (value.X, value.Y);
    }

    /// <summary>Largest valid vertical scroll offset (content height minus viewport).</summary>
    private float MaxScrollY() => Math.Max(0, TotalContentHeight() - Layout.AbsoluteContentBox.Height);

    /// <summary>
    /// Brings a text line into view, scrolling only when it is not already there — so walking
    /// matches down a file does not yank the viewport on every step.
    ///
    /// <para>Counted in <i>logical</i> lines, which is what a caller searching the text has.
    /// The body is drawn in <i>wrapped</i> rows, and every row is one line height tall, so the
    /// two only agree while nothing wraps. Multiplying the logical index by the line height —
    /// which is what this used to do — therefore lands short by one row per wrap above the
    /// target, and the further down the file the match is, the further above the viewport's
    /// bottom edge it stops. The line's character offset is resolved through the same wrap
    /// cache the renderer uses, so the answer is the row the line actually starts on.</para>
    /// </summary>
    public void ScrollLineIntoView(int line) =>
        ScrollOffsetIntoView(OffsetOfLogicalLine(line));

    /// <summary>
    /// Brings the character at <paramref name="offset"/> into view. Same scroll-only-when-needed
    /// behaviour as <see cref="ScrollLineIntoView"/>, but exact for a caller that already holds
    /// an absolute offset: on a logical line long enough to wrap several times, this lands on
    /// the row carrying that character rather than the row the line began on.
    /// </summary>
    public void ScrollOffsetIntoView(int offset)
    {
        var style = ResolvedInherited;
        float lh = GetLineHeight(style);
        if (lh <= 0) return;
        offset = SnapToBoundary(Math.Clamp(offset, 0, _text.Length));
        var (row, _) = CursorToLineCol(offset, GetWrapWidth(), style);
        float viewport = Layout.AbsoluteContentBox.Height - BottomBar();
        float top = row * lh;
        if (!WordWrap)
        {
            var (lineStart, lineEnd) = VisualLineRange(GetLineStarts(NoWrap, style), row);
            // What comes after it is what the caller is showing: a match's start alone would say little.
            RevealSideways(CaretXOnLine(row, lineStart, lineEnd, Math.Min(offset, lineEnd), style), 8 * style.FontSize);
        }

        if (top < _scrollOffsetY)
            _scrollOffsetY = top;
        else if (top + lh > _scrollOffsetY + viewport)
            _scrollOffsetY = top + lh - viewport;
        else
            return;   // already on screen — leave the viewport where the reader put it

        _scrollOffsetY = Math.Clamp(_scrollOffsetY, 0, MaxScrollY());
        MarkPaintDirty();
    }

    /// <summary>Character offset where hard line <paramref name="line"/> begins. Past the last
    /// line clamps to that line's start, so a stale index scrolls to the end rather than to 0.</summary>
    private int OffsetOfLogicalLine(int line)
    {
        int offset = 0;
        for (int seen = 0; seen < line; seen++)
        {
            int nl = _text.IndexOf('\n', offset);
            if (nl < 0) break;
            offset = nl + 1;
        }
        return offset;
    }

    /// <summary>Scrolls the viewport by <paramref name="lines"/> text lines (read-only pager nav).</summary>
    private void ScrollLines(int lines) =>
        _scrollOffsetY = Math.Clamp(_scrollOffsetY + lines * GetLineHeight(ResolvedInherited), 0, MaxScrollY());

    /// <summary>Scrolls the viewport a page (a viewport minus one line of context) up/down.</summary>
    private void ScrollPage(int dir)
    {
        float lh = GetLineHeight(ResolvedInherited);
        float page = Math.Max(lh, Layout.AbsoluteContentBox.Height - lh);
        _scrollOffsetY = Math.Clamp(_scrollOffsetY + dir * page, 0, MaxScrollY());
    }

    public void UpdateDragPosition(Point position)
    {
        if (!_isDragging) return;
        DragTo(position);
    }

    public void EndDrag() => _isDragging = false;

    // ──── Touch text editing (docs/design/SOFT-KEYBOARD.md §4) ────

    /// <summary>The insertion handle is being dragged: the caret moves with no selection.</summary>
    private bool _touchCaretOnly;

    bool ITouchTextEditing.HasTouchSelection => HasSelection;

    /// <inheritdoc/>
    /// <remarks>The caret, or what is selected.</remarks>
    public override Rect ContextMenuAnchor => ITouchTextEditing.MenuAnchor(this);

    (Rect Start, Rect End)? ITouchTextEditing.TouchCaretBoxes() =>
        _renderCtx is null ? null : (CaretBoxAt(SelectionStart), CaretBoxAt(SelectionEnd));

    /// <summary>The caret's box before character <paramref name="index"/>, as the area draws it:
    /// on its visual line, under the area's own scroll.</summary>
    internal Rect CaretBoxAt(int index)
    {
        var contentBox = Layout.AbsoluteContentBox;
        var style = ResolvedInherited;
        float wrapWidth = WrapWidthIn(contentBox.Width);
        var starts = GetLineStarts(wrapWidth, style);
        float lh = GetLineHeight(style);
        index = Math.Clamp(index, 0, _text.Length);
        var (line, _) = CursorToLineCol(index, wrapWidth, style);
        var (lineStart, lineEnd) = VisualLineRange(starts, line);
        float x = CaretLeft(TextBox(contentBox), CaretXOnLine(lineStart, lineEnd, index, style));
        return new Rect(x, contentBox.Y + line * lh - _scrollOffsetY, CursorWidth, lh);
    }

    void ITouchTextEditing.TouchSelectWordAt(Point position)
    {
        int pos = PositionFromPoint(position);
        _history.Seal();
        CaretMoved();
        // Off the text, the caret goes there and no word is selected, as Android's EditText does,
        // so the bar offers Paste there: right of a line that ends the text or a paragraph, or
        // below the last line. The last word was selected (a Galaxy S25).
        bool endsParagraph = pos == _text.Length || _text[pos] == '\n';
        bool pastLine = endsParagraph && position.X > CaretBoxAt(pos).Right;
        bool belowText = position.Y > CaretBoxAt(_text.Length).Bottom;
        if (pastLine || belowText)
            (_selectionStart, _cursorPos) = (pos, pos);
        else
        {
            _dragUnit = SelectionUnit.Word;
            _dragAnchor = UnitRangeAt(pos);
            (_selectionStart, _cursorPos) = _dragAnchor;
        }
        _needsScrollToCursor = true;
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchExtendSelectionTo(Point position)
    {
        var to = DragSelection.Extend(_dragAnchor, UnitRangeAt(PositionFromPoint(position)));
        if (to == (_selectionStart, _cursorPos)) return;
        CaretMoved();
        (_selectionStart, _cursorPos) = to;
        _preferredX = -1;
        _needsScrollToCursor = true;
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
    }

    void ITouchTextEditing.TouchBeginCaretDrag()
    {
        _touchCaretOnly = true;
        _history.Seal();
        if (_selectionStart == _cursorPos) return;
        _selectionStart = _cursorPos;
        CaretMoved();
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchDragHandleTo(Point position)
    {
        int pos = PositionFromPoint(position);
        if (pos == _cursorPos || (!_touchCaretOnly && pos == _selectionStart)) return;
        CaretMoved();
        _cursorPos = pos;
        if (_touchCaretOnly) _selectionStart = pos;
        // Past the area's edge the caret is on a line out of view: the area scrolls to it.
        _needsScrollToCursor = true;
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchEndHandleDrag() => _touchCaretOnly = false;

    IReadOnlyList<ContextMenuItem> ITouchTextEditing.TouchEditItems() => BuildContextMenuItems();

    // ──── Scrollbar thumb drag (IScrollbarDraggable) ────
    private bool _draggingScrollbar;
    private float _scrollbarGrabOffset;   // pointer Y minus thumb top at grab time

    public bool IsDraggingScrollbar => _draggingScrollbar || _sideways is { DraggingBar: true };

    private float TotalContentHeight() =>
        LineCount(GetWrapWidth(), ResolvedInherited) * GetLineHeight(ResolvedInherited) + BottomBar();

    // The window's point against the bar where it is drawn (ScreenContentBox), not its layout
    // box: layout is unscrolled, so inside a scrolled page the layout box is as far below the
    // bar as the page has scrolled, and a press on the bar's top part missed it.
    public bool TryStartScrollbarDrag(Point position)
    {
        var hit = _bar.HitTest(ScreenContentBox, TotalContentHeight(), _scrollOffsetY, position,
            vertical: true, out float grab, out float trackOffset);

        switch (hit)
        {
            case ScrollbarHit.Thumb:
                _draggingScrollbar = true;
                _scrollbarGrabOffset = grab;
                return true;
            case ScrollbarHit.Track:
                _scrollOffsetY = trackOffset;
                MarkPaintDirty();
                return true;
        }
        if (!ScrollsSideways) return false;
        var sideways = _sideways!;
        switch (sideways.Bar.HitTest(TextBox(ScreenContentBox), SidewaysExtent(), sideways.Offset, position,
            vertical: false, out grab, out trackOffset))
        {
            case ScrollbarHit.Thumb:
                sideways.DraggingBar = true;
                sideways.GrabOffset = grab;
                return true;
            case ScrollbarHit.Track:
                ScrollOffsetX = trackOffset;
                return true;
            default:
                return false;
        }
    }

    public bool IsPointOverScrollbar(Point position) => IsOverSideBar(position) || IsOverBottomBar(position);

    private bool IsOverSideBar(Point position) =>
        _bar.Contains(ScreenContentBox, TotalContentHeight(), position, vertical: true);

    private bool IsOverBottomBar(Point position) =>
        ScrollsSideways && _sideways!.Bar.Contains(TextBox(ScreenContentBox), SidewaysExtent(), position, vertical: false);

    /// <summary>See <see cref="IScrollbarDraggable.SetScrollbarHover"/> — the window decides this
    /// by geometry, because the bar is painted over the text it scrolls.</summary>
    public void SetScrollbarHover(Point? position)
    {
        _bar.SetHover(position is { } p && IsOverSideBar(p));
        _sideways?.Bar.SetHover(position is { } q && IsOverBottomBar(q));
    }

    public void UpdateScrollbarDrag(Point position)
    {
        if (_sideways is { DraggingBar: true } sideways)
            ScrollOffsetX = sideways.Bar.OffsetFromDrag(
                TextBox(ScreenContentBox), SidewaysExtent(), position, sideways.GrabOffset, vertical: false);
        if (!_draggingScrollbar) return;
        _scrollOffsetY = _bar.OffsetFromDrag(
            ScreenContentBox, TotalContentHeight(), position, _scrollbarGrabOffset, vertical: true);
        MarkPaintDirty();
    }

    public void EndScrollbarDrag()
    {
        _draggingScrollbar = false;
        if (_sideways is { } sideways) sideways.DraggingBar = false;
    }

    // ──── Cursor Movement ────

    private void MoveCursor(int delta, bool extendSelection)
    {
        _history.Seal();
        CaretMoved();
        if (!extendSelection && HasSelection)
        {
            _cursorPos = delta < 0 ? SelectionStart : SelectionEnd;
            _selectionStart = _cursorPos;
            _needsScrollToCursor = true;
            return;
        }

        // Visual movement within the caret's own visual line, when that line mixes
        // directions — see TextInputElement.MoveCursor. A move that would leave the
        // line has nothing visual to say, so the logical step below carries the
        // caret onto the next one.
        if (TryMoveCursorVisually(delta > 0, out int visual))
        {
            _cursorPos = SnapToBoundary(Math.Clamp(visual, 0, _text.Length));
            if (!extendSelection)
                _selectionStart = _cursorPos;
            _needsScrollToCursor = true;
            return;
        }

        _cursorPos = delta < 0 ? StepLeft(_cursorPos) : StepRight(_cursorPos);
        if (!extendSelection)
            _selectionStart = _cursorPos;
        _needsScrollToCursor = true;
    }

    private bool TryMoveCursorVisually(bool right, out int position)
    {
        position = _cursorPos;
        if (_renderCtx is null) return false;

        var style = ResolvedInherited;
        var starts = GetLineStarts(GetWrapWidth(), style);
        var (line, _) = CursorToLineCol(_cursorPos, GetWrapWidth(), style);
        var (lineStart, lineEnd) = VisualLineRange(starts, line);
        if (lineEnd <= lineStart || RowAdvance(lineStart, lineEnd, style) > 0) return false;

        if (!_renderCtx.TryMoveCaretVisually(
                _text[lineStart..lineEnd], style, _cursorPos - lineStart, right, out int rel))
            return false;

        position = lineStart + rel;
        return position != _cursorPos;
    }

    private void MoveCursorTo(int pos, bool extendSelection)
    {
        _history.Seal();
        CaretMoved();
        _cursorPos = SnapToBoundary(Math.Clamp(pos, 0, _text.Length));
        if (!extendSelection)
            _selectionStart = _cursorPos;
        _needsScrollToCursor = true;
    }

    private void MoveCursorVertical(int lineDelta, bool extendSelection)
    {
        var style = ResolvedInherited;
        float wrapWidth = GetWrapWidth();
        var (line, col) = CursorToLineCol(_cursorPos, wrapWidth, style);
        var starts = GetLineStarts(wrapWidth, style);

        // Compute preferred X from current position if not set
        if (_preferredX < 0)
        {
            var (lineStart, lineEnd) = VisualLineRange(starts, line);
            _preferredX = CaretXOnLine(lineStart, lineEnd, _cursorPos, style);
        }

        int targetLine = line + lineDelta;
        if (targetLine < 0)
        {
            MoveCursorTo(0, extendSelection);
            return;
        }
        if (targetLine >= starts.Count)
        {
            MoveCursorTo(_text.Length, extendSelection);
            return;
        }

        // Find the position on the target line closest to preferredX
        int targetLineStart = starts[targetLine];
        int targetLineEnd = targetLine + 1 < starts.Count ? starts[targetLine + 1] : _text.Length;
        if (targetLineEnd > targetLineStart && targetLineEnd <= _text.Length && _text[targetLineEnd - 1] == '\n')
            targetLineEnd--;

        int targetPos = HitTestLinePosition(targetLineStart, targetLineEnd, _preferredX, style);
        MoveCursorTo(targetPos, extendSelection);
    }

    private void MoveToLineStart(bool extendSelection)
    {
        var style = ResolvedInherited;
        float wrapWidth = GetWrapWidth();
        var (line, _) = CursorToLineCol(_cursorPos, wrapWidth, style);
        var starts = GetLineStarts(wrapWidth, style);
        MoveCursorTo(starts[line], extendSelection);
    }

    private void MoveToLineEnd(bool extendSelection)
    {
        var style = ResolvedInherited;
        float wrapWidth = GetWrapWidth();
        var (line, _) = CursorToLineCol(_cursorPos, wrapWidth, style);
        var starts = GetLineStarts(wrapWidth, style);
        int lineEnd = line + 1 < starts.Count ? starts[line + 1] : _text.Length;
        if (lineEnd > 0 && lineEnd <= _text.Length && lineEnd - 1 >= 0 && _text[lineEnd - 1] == '\n')
            lineEnd--;
        // An empty last row: the break before its start is the row's above.
        MoveCursorTo(Math.Max(lineEnd, starts[line]), extendSelection);
    }

    private void MoveCursorWordLeft(bool extendSelection) =>
        MoveCursorTo(FindWordBoundaryLeft(_cursorPos), extendSelection);

    private void MoveCursorWordRight(bool extendSelection) =>
        MoveCursorTo(FindWordBoundaryRight(_cursorPos), extendSelection);

    private int FindWordBoundaryLeft(int from) => WordBoundary.WordLeft(_text, from);

    private int FindWordBoundaryRight(int from) => WordBoundary.WordRight(_text, from);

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

    // ──── Hit Testing ────

    private float GetWrapWidth()
    {
        float w = Layout.AbsoluteContentBox.Width;
        return WrapWidthIn(w > 0 ? w : 200f); // fallback for pre-layout
    }

    // A point in layout space: a pointer's goes through PointerToLayout first, as layout is
    // unscrolled and a scroll view above the area moves it only when painting. A page scrolled
    // by three lines put a click three lines below where it landed.
    private int PositionFromPoint(Point layoutPoint)
    {
        var contentBox = Layout.AbsoluteContentBox;
        var style = ResolvedInherited;
        float wrapWidth = GetWrapWidth();
        float lh = GetLineHeight(style);
        var starts = GetLineStarts(wrapWidth, style);

        float localY = layoutPoint.Y - contentBox.Y + _scrollOffsetY;
        int line = Math.Clamp((int)(localY / lh), 0, starts.Count - 1);

        float localX = layoutPoint.X - TextBox(contentBox).X + ScrollOffsetX;
        int lineStart = starts[line];
        int lineEnd = line + 1 < starts.Count ? starts[line + 1] : _text.Length;
        if (lineEnd > lineStart && lineEnd <= _text.Length && _text[lineEnd - 1] == '\n')
            lineEnd--;

        return SnapToBoundary(HitTestLinePosition(lineStart, lineEnd, localX, style));
    }

    /// <summary>
    /// Given a line from lineStart to lineEnd and an X offset, find the closest char position.
    /// </summary>
    private int HitTestLinePosition(int lineStart, int lineEnd, float x, ResolvedInheritedStyle style)
    {
        if (lineStart >= lineEnd) return lineStart;

        if (RowAdvance(lineStart, lineEnd, style) is > 0 and var advance)
            return lineStart + Math.Clamp((int)MathF.Round(x / advance), 0, lineEnd - lineStart);

        if (_renderCtx is not null)
            return lineStart + _renderCtx.TextOffsetAtX(_text[lineStart..lineEnd], style, x);

        // No render context (tests): nearest boundary over the estimated widths.
        int lo = lineStart, hi = lineEnd;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (MeasureSubstring(lineStart, mid - lineStart, style) < x) lo = mid + 1;
            else hi = mid;
        }
        int before = Math.Max(lineStart, lo - 1);
        return Math.Abs(MeasureSubstring(lineStart, before - lineStart, style) - x)
               <= Math.Abs(MeasureSubstring(lineStart, lo - lineStart, style) - x)
            ? before
            : lo;
    }

    /// <summary>
    /// Visual x, relative to the start of a visual line, of the caret at flat
    /// position <paramref name="pos"/>. For text that reads left to right this is
    /// the width of the prefix; once a line contains right-to-left script it is
    /// not, so the mapping goes through the render context's laid-out line.
    /// </summary>
    private float CaretXOnLine(int lineStart, int lineEnd, int pos, ResolvedInheritedStyle style)
        => CaretXOnLine(-1, lineStart, lineEnd, pos, style);

    // The same for visual line number `line`, whose text is the shown line's while it is on screen.
    private float CaretXOnLine(int line, int lineStart, int lineEnd, int pos, ResolvedInheritedStyle style)
        => _renderCtx is null
            ? MeasureSubstring(lineStart, pos - lineStart, style)
            : RowAdvance(lineStart, lineEnd, style) is > 0 and var advance
            ? (pos - lineStart) * advance
            : _renderCtx.TextCaretX(LineText(line, lineStart, lineEnd), style, pos - lineStart);

    // Where the caret is drawn for an x on its row: inside the box, at its edge after white space that hangs
    // past it (RowEnd), as browsers draw it. Outside, it would be clipped, and gone after a space typed at
    // the end of a full row.
    // One that does not wrap scrolls to it.
    private float CaretLeft(Rect textBox, float x) =>
        _sideways is { } sideways ? textBox.X + x - sideways.Offset
            : textBox.X + Math.Max(0f, Math.Min(x, textBox.Width - CursorWidth));

    /// <summary>Visual x-ranges covering <c>[from, to)</c> on one visual line.</summary>
    private IReadOnlyList<TextRangeBox> SelectionRangesOnLine(
        int line, int lineStart, int lineEnd, int from, int to, ResolvedInheritedStyle style)
    {
        if (to <= from) return [];
        if (_renderCtx is null)
        {
            float a = MeasureSubstring(lineStart, from - lineStart, style);
            float b = MeasureSubstring(lineStart, to - lineStart, style);
            return b > a ? [new TextRangeBox(a, b)] : [];
        }
        if (RowAdvance(lineStart, lineEnd, style) is > 0 and var advance)
            return [new TextRangeBox((from - lineStart) * advance, (to - lineStart) * advance)];
        return _renderCtx.TextSelectionRanges(
            LineText(line, lineStart, lineEnd), style, from - lineStart, to - lineStart);
    }

    /// <summary>The character range of a visual line, excluding a trailing newline.</summary>
    private (int Start, int End) VisualLineRange(IReadOnlyList<int> starts, int lineIndex)
    {
        int lineStart = starts[lineIndex];
        int lineEnd = lineIndex + 1 < starts.Count ? starts[lineIndex + 1] : _text.Length;
        if (lineEnd > lineStart && lineEnd <= _text.Length && _text[lineEnd - 1] == '\n')
            lineEnd--;
        return (lineStart, lineEnd);
    }

    // ──── Rendering ────

    // The first row sits at the top of the content box; rows are "X"-high, as Render lays them.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx) =>
        ContentTop + ctx.MeasureFirstBaseline("X", ResolvedInherited, float.PositiveInfinity, 1);

    /// <summary>The box's — the text is clipped to it — while the scrollbars fit inside it.</summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        return _bar.PaintsInside(box, vertical: true) && _sideways?.Bar.PaintsInside(TextBox(box), vertical: false) != false
            ? base.PaintBounds(ctx) : null;
    }

    public override void Render(IRenderContext ctx)
    {
        if (_renderCtx != ctx)
        {
            _renderCtx = ctx;
            _lineHeight = 0; // a row is measured again in the new context
        }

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

        TextFieldUnderline.Draw(ctx, Layout.AbsoluteBorderBox, CornerRadius,
            (_focused ? FocusUnderlineColor ?? UnderlineColor : UnderlineColor) ?? Color.Transparent,
            _focused ? FocusUnderlineThickness : UnderlineThickness);

        var contentBox = Layout.AbsoluteContentBox;
        var style = ResolvedInherited;
        float wrapWidth = WrapWidthIn(contentBox.Width);
        var starts = GetLineStarts(wrapWidth, style);
        float lh = GetLineHeight(style);
        int lineCount = starts.Count;
        float bottomBar = BottomBar();
        float totalHeight = lineCount * lh + bottomBar;

        float maxScroll = Math.Max(0, totalHeight - contentBox.Height);
        int cursorLine = -1;

        // Auto-scroll to keep cursor visible — only when cursor moved
        if (_needsScrollToCursor)
        {
            _needsScrollToCursor = false;
            (cursorLine, _) = CursorToLineCol(_cursorPos, wrapWidth, style);
            float cursorY = cursorLine * lh;
            if (cursorY - _scrollOffsetY < 0)
                _scrollOffsetY = cursorY;
            if (cursorY + lh - _scrollOffsetY > contentBox.Height - bottomBar)
                _scrollOffsetY = cursorY + lh - contentBox.Height + bottomBar;
            if (_sideways is not null)
            {
                var (lineStart, lineEnd) = VisualLineRange(starts, cursorLine);
                // Some of what comes next with it. Not at a press, which would move the text under the pointer.
                RevealSideways(CaretXOnLine(cursorLine, lineStart, lineEnd, _cursorPos, style),
                    _pressedCaret ? 0f : 2 * style.FontSize);
            }
        }
        _pressedCaret = false;
        _scrollOffsetY = Math.Clamp(_scrollOffsetY, 0, maxScroll);
        if (_sideways is { } moved) moved.Offset = Math.Clamp(moved.Offset, 0, MaxScrollX());
        var textBox = TextBox(contentBox);
        float textX = textBox.X - ScrollOffsetX;
        NoteAreaFrame(textX, contentBox.Y);

        // Determine visible line range
        int firstVisible = Math.Max(0, (int)(_scrollOffsetY / lh));
        int lastVisible = Math.Min(lineCount - 1, (int)((_scrollOffsetY + contentBox.Height) / lh));
        ShowLines(starts, firstVisible, lastVisible);
        DrawLineNumbers(ctx, contentBox, style, starts, lh, firstVisible, lastVisible);

        ctx.PushClip(textBox);

        // Draw selection highlight
        if (HasSelection)
            RenderSelection(ctx, textBox, textX, style, starts, lh, firstVisible, lastVisible);

        // Draw text or placeholder
        if (string.IsNullOrEmpty(_text) && !string.IsNullOrEmpty(Placeholder) && !(LooksFocused && TakesEdits))
        {
            var placeholderStyle = style with { TextColor = PlaceholderColor };
            ctx.DrawText(Placeholder, textBox, placeholderStyle, TextOverflow.Clip, 1);
        }
        else
        {
            for (int i = firstVisible; i <= lastVisible; i++)
            {
                var (lineStart, displayEnd) = VisualLineRange(starts, i);
                if (displayEnd > lineStart)
                {
                    string lineText = _shown[i - firstVisible]!;
                    float lineY = contentBox.Y + i * lh - _scrollOffsetY;
                    var lineRect = new Rect(textX, lineY, wrapWidth, lh);
                    if (_sideways is { } across)
                    {
                        // As wide as its text, so that it is at the left whichever way it reads.
                        int cut = across.Cuts[i - firstVisible];
                        float x = cut == 0 ? 0f : cut * RowAdvance(lineStart, displayEnd, style);
                        lineRect = new Rect(textX + x, lineY, _lineWidths[i] - x + 1f, lh);
                        lineStart += cut;
                        displayEnd = lineStart + lineText.Length;
                    }
                    var lineSpans = SpansForLine(lineStart, displayEnd);
                    if (lineSpans is not null)
                        ctx.DrawText(lineText, lineRect, style, TextOverflow.Clip, 1, lineSpans);
                    else
                        ctx.DrawText(lineText, lineRect, style, TextOverflow.Clip, 1);
                }
            }
            if (ShowsSpelling && _text.Length > 0)
                DrawSpellingMarks(ctx, textX, contentBox.Y, style, starts, lh, firstVisible, lastVisible);
        }

        // Draw cursor + preedit (a read-only viewer shows selection only, no caret).
        if (_focused && TakesEdits)
        {
            if (cursorLine < 0)
                (cursorLine, _) = CursorToLineCol(_cursorPos, wrapWidth, style);
            var (cursorLineStart, cursorLineEnd) = VisualLineRange(starts, cursorLine);
            float cursorBaseX = CaretLeft(textBox,
                CaretXOnLine(cursorLine, cursorLineStart, cursorLineEnd, _cursorPos, style));
            float cy = contentBox.Y + cursorLine * lh - _scrollOffsetY;

            float caretX = cursorBaseX;

            // Preedit overlay — rendered inline at the caret on its line. We do NOT
            // re-wrap the text around it; long preedits may overflow the right edge.
            // CJK preedits are almost always short, so this is a deliberate v1 trade.
            if (_composition.IsActive)
            {
                var preedit = _composition.Text;
                float preeditWidth = _renderCtx is not null
                    ? _renderCtx.MeasureText(preedit, style).Width
                    : preedit.Length * style.FontSize * 0.6f;
                var preRect = new Rect(cursorBaseX, cy, preeditWidth, lh);
                ctx.DrawText(preedit, preRect, style, TextOverflow.Clip, 1);

                // Thin underline across the preedit
                ctx.DrawRect(new Rect(cursorBaseX, cy + lh - 1f, preeditWidth, 1f), CursorColor);

                // Thick underline under the active segment
                if (_composition.SegmentLength > 0 && _renderCtx is not null)
                {
                    float segX = _composition.SegmentStart > 0
                        ? _renderCtx.MeasureText(preedit[.._composition.SegmentStart], style).Width
                        : 0;
                    float segEnd = _renderCtx.MeasureText(
                        preedit[..(_composition.SegmentStart + _composition.SegmentLength)], style).Width;
                    ctx.DrawRect(new Rect(cursorBaseX + segX, cy + lh - 2f, segEnd - segX, 2f), CursorColor);
                }

                // IME caret placement — see TextInputElement for rationale.
                // (0,0) from SDL is ambiguous and usually means "no preference";
                // default to the end of the preedit. Non-zero values pin the
                // caret to the IME-specified position.
                int caretChars = _composition.SegmentStart == 0 && _composition.SegmentLength == 0
                    ? preedit.Length
                    : _composition.SegmentStart + _composition.SegmentLength;
                float caretOffsetInPreedit = _renderCtx is not null
                    ? _renderCtx.MeasureText(preedit[..caretChars], style).Width
                    : caretChars * style.FontSize * 0.6f;
                caretX = cursorBaseX + caretOffsetInPreedit;
            }

            var caretRect = new Rect(caretX, cy, CursorWidth, lh);
            ctx.DrawRect(caretRect, CursorColor);
            TextInputHost?.SetInputArea(caretRect, 0);
        }

        ctx.Pop(); // clip

        _bar.Paint(ctx, contentBox, totalHeight, _scrollOffsetY, vertical: true);
        if (bottomBar > 0) _sideways!.Bar.Paint(ctx, textBox, SidewaysExtent(), ScrollOffsetX, vertical: false);
    }

    // A line of the text is checked whole, though only some of its rows may show: a word's own marks are
    // drawn on the rows that hold it.
    private void DrawSpellingMarks(IRenderContext ctx, float textX, float top, ResolvedInheritedStyle style, IReadOnlyList<int> starts,
        float lh, int firstVisible, int lastVisible)
    {
        var spelling = _spelling!;
        if (!spelling.Begin()) return;
        float baseline = ctx.MeasureFont(style).FirstBaseline(style.LineHeight);
        int row = firstVisible;
        while (row <= lastVisible)
        {
            int start = HardLineStart(starts[row]), end = HardLineEnd(starts[row]);
            var marks = spelling.MarksOf(_text, start, end, _focused ? _cursorPos : -1);
            for (; row <= lastVisible && starts[row] <= end; row++)
            {
                if (marks.Count == 0) continue;
                var (rowStart, rowEnd) = VisualLineRange(starts, row);
                float y = top + row * lh - _scrollOffsetY + baseline;
                foreach (var (markStart, length) in marks)
                    foreach (var r in SelectionRangesOnLine(row, rowStart, rowEnd,
                        Math.Max(rowStart, start + markStart), Math.Min(rowEnd, start + markStart + length), style))
                        spelling.Draw(ctx, textX + r.X0, textX + r.X1, y, style.FontSize);
            }
        }
    }

    /// <summary>The subset of <see cref="Spans"/> overlapping the visible line
    /// [<paramref name="lineStart"/>, <paramref name="lineEnd"/>), clipped and rebased
    /// to line-local offsets so the per-line DrawText colours the right characters.
    /// Returns null when the element has no spans or none touch this line.
    ///
    /// <para>Read from the first span that can reach the line, found by a binary search on
    /// the running maximum of the spans' ends, not from the first span: each line drawn of a
    /// 23,000-span JSON response walked ~11,500 spans to its own, 600,000 a frame. One list
    /// serves every line; the renderer reads it during its DrawText call only.</para>
    ///
    /// <para><see cref="Highlights"/> that reach the line come in with them, as background-only
    /// spans in start order (a span first at an equal start), found the same way in their own
    /// index: the renderer draws backgrounds in list order and lets a background-only span leave
    /// the text its colour. Each span and highlight is read once.</para></summary>
    internal List<TextSpan>? SpansForLine(int lineStart, int lineEnd)
    {
        var spans = Spans is { Count: > 0 } s ? s : null;
        var highlights = _highlights is { Count: > 0 } h ? h : null;
        int spanCount = 0, highlightCount = 0;
        if (spans is null)
        {
            if (_spanReachOf is not null) { _spanReachOf = null; _spanReach = []; }
        }
        else
        {
            spanCount = spans.Count;
            if (!ReferenceEquals(_spanReachOf, spans) || _spanReachCount != spanCount)
            {
                _spanReach = Reach(_spanReach, spanCount);
                int r = int.MinValue;
                for (int k = 0; k < spanCount; k++)
                    _spanReach[k] = r = Math.Max(r, spans[k].End);
                _spanReachOf = spans;
                _spanReachCount = spanCount;
            }
        }
        if (highlights is null)
        {
            if (_highlightReachOf is not null) { _highlightReachOf = null; _highlightReach = []; }
        }
        else
        {
            highlightCount = highlights.Count;
            if (!ReferenceEquals(_highlightReachOf, highlights) || _highlightReachCount != highlightCount)
            {
                _highlightReach = Reach(_highlightReach, highlightCount);
                int r = int.MinValue;
                for (int k = 0; k < highlightCount; k++)
                    _highlightReach[k] = r = Math.Max(r, highlights[k].End);
                _highlightReachOf = highlights;
                _highlightReachCount = highlightCount;
            }
        }
        if (spans is null && highlights is null) return null;

        var result = _lineSpans;
        result.Clear();
        int si = FirstReaching(_spanReach, spanCount, lineStart);
        int hi = FirstReaching(_highlightReach, highlightCount, lineStart);
        bool hasSpan = NextOnLine(spans, ref si, spanCount, lineStart, lineEnd, out var span);
        bool hasHighlight = NextOnLine(highlights, ref hi, highlightCount, lineStart, lineEnd, out var highlight);
        while (hasSpan || hasHighlight)
        {
            if (hasSpan && (!hasHighlight || span.Start <= highlight.Start))
            {
                int start = Math.Max(span.Start, lineStart);
                // Colour, background and decoration: what paints and measures nothing (see Spans).
                result.Add(new TextSpan(start - lineStart, Math.Min(span.End, lineEnd) - start, span.Color,
                    span.Background, span.Decoration));
                hasSpan = NextOnLine(spans, ref si, spanCount, lineStart, lineEnd, out span);
            }
            else
            {
                int start = Math.Max(highlight.Start, lineStart);
                result.Add(new TextSpan(start - lineStart, Math.Min(highlight.End, lineEnd) - start, default, highlight.Background));
                hasHighlight = NextOnLine(highlights, ref hi, highlightCount, lineStart, lineEnd, out highlight);
            }
        }
        return result.Count == 0 ? null : result;

        // A list much shorter than the last gets an array of its own size, so a large response
        // once shown does not keep its index for good.
        static int[] Reach(int[] reach, int count) =>
            reach.Length < count || reach.Length > 4 * count ? new int[count] : reach;
    }

    // The first entry whose running maximum end passes `lineStart`: the first that can reach a
    // line starting there.
    private static int FirstReaching(int[] reach, int count, int lineStart)
    {
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (reach[mid] <= lineStart) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    // The next span from `k` on with characters in [lineStart, lineEnd), reading each span once.
    private static bool NextOnLine(IReadOnlyList<TextSpan>? spans, ref int k, int count, int lineStart, int lineEnd,
        out TextSpan found)
    {
        while (k < count)
        {
            var s = spans![k++];
            if (s.End <= lineStart) continue;           // before this line; a longer one before it reaches it
            if (s.Start >= lineEnd) { k = count; break; }   // sorted ⇒ nothing left overlaps
            if (Math.Min(s.End, lineEnd) <= Math.Max(s.Start, lineStart)) continue;
            found = s;
            return true;
        }
        found = default;
        return false;
    }

    private static bool NextOnLine(IReadOnlyList<TextHighlight>? highlights, ref int k, int count, int lineStart,
        int lineEnd, out TextHighlight found)
    {
        while (k < count)
        {
            var h = highlights![k++];
            if (h.End <= lineStart) continue;
            if (h.Start >= lineEnd) { k = count; break; }
            if (Math.Min(h.End, lineEnd) <= Math.Max(h.Start, lineStart)) continue;
            found = h;
            return true;
        }
        found = default;
        return false;
    }

    // Fills _shown with the text of visual lines [first..last] (null for an empty one): last
    // frame's string for each line it showed, if it was cut by the same line starts — a new
    // version whenever the text or the wrap changes — and a new one for the rest.
    private void ShowLines(List<int> starts, int first, int last)
    {
        int keptFrom = 0, keptCount = 0;
        if (_shownVersion == _linesVersion)
            (keptFrom, keptCount) = (_shownFrom, _shownCount);
        int count = Math.Max(0, last - first + 1);
        if (_shownNext.Length < count)
            _shownNext = new string?[count + 8];
        if (_sideways is { } across)
            ShowLinesAcross(across, starts, first, last, keptFrom, keptCount);
        else for (int i = first; i <= last; i++)
        {
            var (lineStart, displayEnd) = VisualLineRange(starts, i);
            _shownNext[i - first] = displayEnd <= lineStart ? null
                : i >= keptFrom && i < keptFrom + keptCount ? _shown[i - keptFrom]
                : _text[lineStart..displayEnd];
        }
        (_shown, _shownNext) = (_shownNext, _shown);
        Array.Clear(_shownNext);  // last frame's lines: the new array keeps those still shown
        (_shownVersion, _shownFrom, _shownCount) = (_linesVersion, first, count);
    }

    // The text of [lineStart..lineEnd): the shown string of visual line `line` when that is the
    // line on screen, cut anew otherwise.
    private string LineText(int line, int lineStart, int lineEnd)
    {
        if (line >= _shownFrom && line < _shownFrom + _shownCount && _shownVersion == _linesVersion && _linesValid
            && _shown[line - _shownFrom] is { } shown && shown.Length == lineEnd - lineStart
            && _lineStarts![line] == lineStart)
            return shown;
        return _text[lineStart..lineEnd];
    }

    private void RenderSelection(IRenderContext ctx, Rect textBox, float textX, ResolvedInheritedStyle style,
        List<int> starts, float lh, int firstVisible, int lastVisible)
    {
        int selStart = SelectionStart;
        int selEnd = SelectionEnd;

        for (int i = firstVisible; i <= lastVisible; i++)
        {
            int lineStart = starts[i];
            int lineEnd = i + 1 < starts.Count ? starts[i + 1] : _text.Length;
            int displayEnd = lineEnd;
            if (displayEnd > lineStart && displayEnd <= _text.Length && _text[displayEnd - 1] == '\n')
                displayEnd--;

            // Clip selection to this line
            int ls = Math.Max(selStart, lineStart);
            int le = Math.Min(selEnd, displayEnd);
            if (ls >= le && !(selStart < lineEnd && selEnd > lineStart && lineStart == displayEnd))
                continue;

            float lineY = textBox.Y + i * lh - _scrollOffsetY;

            // The selection continues onto a later visual line — fill this one to the
            // right edge (like a browser). selEnd > displayEnd covers both a hard "\n"
            // (displayEnd = lineEnd - 1) and a soft wrap (displayEnd = lineEnd), so
            // wrapped mid-selection lines extend just like hard-broken ones.
            bool continues = selEnd > displayEnd && selStart <= displayEnd;
            float leadingX = ls > lineStart ? CaretXOnLine(i, lineStart, displayEnd, ls, style) : 0;
            if (continues)
            {
                float from = Math.Max(textBox.X, textX + leadingX);
                if (textBox.Right > from)
                    ctx.DrawRect(new Rect(from, lineY, textBox.Right - from, lh), SelectionColor);
                continue;
            }

            // One rect per contiguous visual stretch — a selection that crosses a
            // direction boundary covers two pieces of the line, not the gap between.
            foreach (var r in SelectionRangesOnLine(i, lineStart, displayEnd, ls, le, style))
                if (r.X1 > r.X0)
                    ctx.DrawRect(new Rect(textX + r.X0, lineY, r.X1 - r.X0, lh), SelectionColor);
        }
    }

    // Its chrome is the theme's (compared on a themed twin). Nothing it copies below is measured:
    // the area's box comes from its layout styles, and its lines are wrapped to that box when it
    // is drawn, so its text, spans and colours are paint. A rebuild of a pane around a long
    // document laid the area and every box above it out on every key (Meridian's response).
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(TextAreaElement);
    private protected override bool PatchThemesTwin => GetType() == typeof(TextAreaElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is TextAreaElement area)
        {
            Placeholder = area.Placeholder;
            Style = area.Style;
            PlaceholderColor = area.PlaceholderColor;
            SelectionColor = area.SelectionColor;
            CursorColor = area.CursorColor;
            FocusBorderColor = area.FocusBorderColor;
            CursorWidth = area.CursorWidth;
            TextChanged = area.TextChanged;
            _maxLength = area._maxLength;
            SpellCheck = area.SpellCheck;
            SpellCheckWords = area.SpellCheckWords;
            Spans = area.Spans;
            Highlights = area.Highlights;
            GrowsWithContent = area.GrowsWithContent;
            WordWrap = area.WordWrap;
            FirstLineNumber = area.FirstLineNumber;
            LineNumbers = area.LineNumbers;
            LineNumberColor = area.LineNumberColor;
            CopyIndentsFrom(area);
            MiddleClickAutoScroll = area.MiddleClickAutoScroll;

            // Preserve the caret / selection across a reconcile patch. The Text setter
            // collapses the selection to an end-anchored caret, which would wipe a live
            // selection (or drag) whenever an unrelated MarkDirty() rebuilds the tree
            // while the user is selecting. When the incoming text is the same string
            // being viewed (the common rebuild case), restore the caret/anchor.
            int caret = _cursorPos;
            int anchor = _selectionStart;
            var newText = area.Text ?? "";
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
