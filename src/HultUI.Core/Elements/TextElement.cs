using HultUI.Core.Accessibility;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI.Core.Elements;

public partial class TextElement : Element
{
    // MeasureContent below reads the width only.
    public TextElement() => MeasuresAtWidthOnly = true;

    private string _content = "";

    public string Content
    {
        get => _content;
        set
        {
            if (_content == value) return;
            _content = value;
            // Keep any active selection within the new text.
            _anchor = Math.Clamp(_anchor, 0, _content.Length);
            _caret = Math.Clamp(_caret, 0, _content.Length);
            if (_links is { } links)
            {
                links.TextChanged();
                _drawnSpansStale = true;
            }
            MarkLayoutDirty();
            MarkPaintDirty();
            // Text content is this element's accessible name (and, when it labels
            // a button, the button's name-from-content), so a change is an
            // a11y-visible property change.
            NotifyAccessibilityPropertyChanged(AccessibilityProperties.Name);
        }
    }

    /// <summary>
    /// Makes this text the label of the element <paramref name="field"/> points at. The field's accessible
    /// name is then the text, read when a screen reader asks, so the two cannot differ, and a reader is told
    /// that the one labels the other: UIA's LabeledBy, AT-SPI's <c>labelled-by</c> and <c>label-for</c>.
    /// <example><code>
    /// private readonly Ref&lt;TextInputElement&gt; _email = new();
    /// …
    /// Text.New("Email address").LabelFor(_email),
    /// TextInput.New().WithRef(_email)
    /// </code></example>
    /// </summary>
    /// <remarks>
    /// <para>A name the app gives the field itself (<see cref="Element.AccessibleName"/>) comes before the
    /// label's, and the label's before a placeholder, a check box's own text and any other name the framework
    /// works out. The label's own <see cref="Element.AccessibleName"/>, when it has one, is said for its
    /// text.</para>
    /// <para>The two may be built in either order and by different components, as long as both use the same
    /// ref. A label counts while it is in the window. A field has one label: the last text built for it.</para>
    /// <para>A press on the label focuses the field, and a click on it clicks a check box, a radio button or a
    /// switch. <see cref="Builders.Field"/> makes the label, the field and the texts under it in one.</para>
    /// </remarks>
    public TextElement LabelFor<T>(Ref<T> field) where T : Element => LabelFor((IRef)field);

    internal TextElement LabelFor(IRef field)
    {
        LabelForRef = field;
        return this;
    }

    private TextOverflow _overflow = TextOverflow.Clip;
    private int? _maxLines;

    /// <summary>What a line too long for the box shows at its end. A change lays the label out
    /// again: its measured width, its flex base and its automatic minimum all depend on it.</summary>
    public TextOverflow Overflow
    {
        get => _overflow;
        set
        {
            if (_overflow == value) return;
            _overflow = value;
            WrapChanged();
        }
    }

    /// <summary>The most lines the label wraps to, or null for no limit. A change lays the label out
    /// again, as <see cref="Overflow"/> does.</summary>
    public int? MaxLines
    {
        get => _maxLines;
        set
        {
            if (_maxLines == value) return;
            _maxLines = value;
            WrapChanged();
        }
    }

    /// <summary>
    /// Lays the label out and paints it again after <see cref="MaxLines"/> or
    /// <see cref="Overflow"/> changed — unless it is marked for both already, as every label is
    /// from its construction until its first frame. Marking again would then change nothing, and
    /// the marks check the thread: a builder's <c>.MaxLines(1)</c> on a new label, which before
    /// these setters marked anything ran on whatever thread built it, threw in a Debug build when
    /// that was not the UI thread.
    /// </summary>
    private void WrapChanged()
    {
        if ((DirtyFlags & DirtyFlags.Layout) == 0) MarkLayoutDirty();
        if ((DirtyFlags & DirtyFlags.Paint) == 0) MarkPaintDirty();
    }

    private IReadOnlyList<TextSpan>? _spans;

    /// <summary>
    /// Optional per-range text colors (syntax highlighting and similar). Spans are
    /// character ranges into <see cref="Content"/>, sorted and non-overlapping;
    /// uncovered characters use the element's text color. Purely a paint concern —
    /// layout and measurement are unaffected.
    /// </summary>
    public IReadOnlyList<TextSpan>? Spans
    {
        get => _spans;
        set
        {
            // Value-compare so reconciliation (which rebuilds span lists each
            // frame) doesn't mark paint dirty when the highlighting is unchanged.
            if (ReferenceEquals(_spans, value) || SpansEqual(_spans, value)) return;
            // Metric-affecting spans (bold, italic, size) change measurement, so a
            // list gaining, losing or moving one has to re-layout, not just repaint.
            bool metric = AnyMetricAffecting(_spans) || AnyMetricAffecting(value);
            _spans = value;
            _drawnSpansStale = true;
            if (metric) MarkLayoutDirty();
            MarkPaintDirty();
        }
    }

    /// <summary>The character a mnemonic marks, underlined while the window shows keyboard cues
    /// (Alt held, <see cref="FocusManager.MnemonicCues"/>); -1 for none. Set by the control the
    /// label belongs to (a button that uses mnemonics). A label with spans of its own keeps them,
    /// and shows no underline.</summary>
    internal int MnemonicIndex
    {
        get => _mnemonicIndex;
        set
        {
            if (_mnemonicIndex == value) return;
            _mnemonicIndex = value;
            MarkPaintDirty();
        }
    }
    private int _mnemonicIndex = -1;

    private static bool AnyMetricAffecting(IReadOnlyList<TextSpan>? spans)
    {
        if (spans is null) return false;
        for (int i = 0; i < spans.Count; i++)
            if (spans[i].IsMetricAffecting) return true;
        return false;
    }

    private static bool SpansEqual(IReadOnlyList<TextSpan>? a, IReadOnlyList<TextSpan>? b)
    {
        if (a is null || b is null) return false;   // both-null is caught by ReferenceEquals
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    public static TextElement New(string content, [OriginFile] string? file = null, [OriginLine] int line = 0) =>
        new TextElement { _content = content }.WithOrigin(file, line);

    // ──── Text selection (opt-in) ────

    private bool _selectable;
    private bool _selectionWired;
    private int _anchor;  // fixed end of the selection
    private int _caret;   // moving end of the selection
    private bool _isDragging;
    private SelectionUnit _dragUnit;
    private (int Start, int End) _dragAnchor;

    // Cached from the last render so pointer handling can hit-test with the same
    // wrapped layout, spans and font metrics that were drawn. Null while there is
    // nothing to hit: no text, or no render yet.
    private TextParagraph? _paragraph;

    /// <summary>
    /// When true the label's text can be selected with the mouse and copied
    /// (drag to select, double/triple-click, Ctrl+C, right-click Copy). Off by
    /// default — plain labels stay non-interactive. A screen reader can read the
    /// text by character, word and line, and is told what is selected in it.
    /// </summary>
    public bool Selectable
    {
        get => _selectable;
        set
        {
            if (_selectable == value) return;
            _selectable = value;
            IsFocusable = value || _links is not null;
            Inherited.Cursor = value ? CursorType.Text : CursorType.Default;
            if (value)
                WireSelection();
            else
            {
                ClearSelection();
                _isDragging = false;
            }
            MarkPaintDirty();
            // The label's node offers its text from now on, or no longer does: a tree is built for it.
            if (AccessibilityClients.Active) NotifyAccessibilityPropertyChanged(AccessibilityProperties.Text);
        }
    }

    // The handlers every selectable or linked label is wired with, shared by all of them: each reads
    // the label it runs on from the event, as an element's own handlers only ever run on it (a patch
    // keeps the live element's, EventDispatcher sets CurrentTarget). Bound to each label they were
    // six delegates, a closure for the blur and a handler array grown 2 → 4 → 8 slots: 880 B a
    // selectable label on top of a plain one's 672, and every row a diff or a viewer makes has one
    // or two (plan 17 round 18).
    private static readonly Action<PointerDownEvent> PointerDownHandler = static e => ((TextElement)e.CurrentTarget).OnPointerDown(e);
    private static readonly Action<PointerMoveEvent> PointerMoveHandler = static e => ((TextElement)e.CurrentTarget).OnPointerMove(e);
    private static readonly Action<PointerUpEvent> PointerUpHandler = static e => ((TextElement)e.CurrentTarget).OnPointerUp(e);
    private static readonly Action<ClickEvent> ClickHandler = static e => ((TextElement)e.CurrentTarget).OnClick(e);
    private static readonly Action<KeyDownEvent> KeyDownHandler = static e => ((TextElement)e.CurrentTarget).OnKeyDown(e);
    private static readonly Action<BlurEvent> BlurHandler = static e => ((TextElement)e.CurrentTarget).OnBlur();

    /// <summary>Highlight colour for the selected range.</summary>
    private Color _selectionColor = new(66, 135, 245, 80);
    public Color SelectionColor
    {
        get => _selectionColor;
        set { if (_selectionColor == value) return; _selectionColor = value; MarkPaintDirty(); }
    }

    /// <summary>Clipboard reference — set by the window when this label is focused.</summary>
    public IClipboard? Clipboard { get; set; }

    /// <summary>
    /// Opt-in group that lets a mouse drag select across several labels at once. Give every
    /// label that should share one selection the <b>same</b> group and its own
    /// <see cref="SelectionIndex"/> — e.g. all the code-line labels of a diff. A drag then
    /// spans from the pressed label to the one under the pointer, and Ctrl+C / Copy yields
    /// the whole span. Null (the default) keeps a label's selection self-contained.
    /// </summary>
    public TextSelectionGroup? SelectionGroup { get; set; }

    /// <summary>
    /// This label's line number within its <see cref="SelectionGroup"/>. Ordering comes from
    /// this, not from tree order, so the label can be rebuilt or recycled freely. -1 (the
    /// default) means the label takes no part in a group selection.
    /// </summary>
    public int SelectionIndex { get; set; } = -1;

    private bool InGroup => SelectionGroup is not null && SelectionIndex >= 0;

    // The selection is *derived* when the label belongs to a group: the group holds it in
    // model coordinates and the label works out its own share on demand. Nothing has to be
    // pushed back into the element, so a row recycled off-screen and later rebuilt shows the
    // right highlight the moment it is drawn, with no re-apply pass anywhere.
    private (int Anchor, int Caret) Sel =>
        InGroup ? SelectionGroup!.RangeFor(SelectionIndex, _content.Length) : (_anchor, _caret);

    private int SelectionStart { get { var (a, c) = Sel; return Math.Min(a, c); } }
    private int SelectionEnd { get { var (a, c) = Sel; return Math.Max(a, c); } }
    public bool HasSelection { get { var (a, c) = Sel; return a != c; } }
    public string SelectedText =>
        HasSelection ? _content[Math.Clamp(SelectionStart, 0, _content.Length)..Math.Clamp(SelectionEnd, 0, _content.Length)] : "";

    /// <summary>True while the user is dragging to select. Used by the window for pointer capture.</summary>
    public bool IsDragging => _isDragging;

    // ── Cross-label (group) selection support, driven by the window ──
    internal int ContentLength => _content.Length;
    internal int CaretOffset => _caret;
    /// <summary>The unit the press that started this drag selects by, and the range it
    /// covers in this label — what the window's group drag anchors on.</summary>
    internal SelectionUnit DragUnit => _dragUnit;
    internal (int Start, int End) DragAnchorRange => _dragAnchor;
    /// <summary>Maps a screen point to a caret offset in this label's text.</summary>
    internal int OffsetAt(Point screenPos) => PositionFromPoint(screenPos);
    /// <summary>The paragraph the last render drew and hit-tests against; null when the label
    /// is neither selectable nor linked, or has no text.</summary>
    internal TextParagraph? DrawnParagraph => _paragraph;
    /// <summary>Sets this label's selection range directly (window group-drag driver).</summary>
    internal void SetSelectionRange(int anchor, int caret)
    {
        int n = _content.Length;
        _anchor = Math.Clamp(anchor, 0, n);
        _caret = Math.Clamp(caret, 0, n);
        SelectionMoved();
    }

    protected internal override void ApplyTheme(Theme theme)
    {
        base.ApplyTheme(theme);
        SelectionColor = theme.Selection;
    }

    private void WireSelection()
    {
        if (_selectionWired) return;
        _selectionWired = true;

        // The six in one array that holds them exactly (the click one may be there already).
        // A cancelled press ends its drag through the window (Window.DispatchRelease), not a
        // seventh handler: 24 B on every selectable label.
        ReserveHandlers(4 + (_clickWired ? 0 : 1) + (_keysWired ? 0 : 1));
        OnOwn(PointerDownHandler);
        OnOwn(PointerMoveHandler);
        OnOwn(PointerUpHandler);
        WireClick();
        WireKeys();
        OnOwn(BlurHandler);

        UseOwnContextMenu();
    }

    // A grouped label keeps its selection on blur: focus moves between the group's own
    // labels during a drag, and a virtualized row loses focus merely by scrolling out of
    // view. The window clears the group when the user presses outside it.
    private void OnBlur()
    {
        if (!InGroup && HasSelection) { ClearSelection(); SelectionMoved(); }
    }

    private protected override Func<IReadOnlyList<ContextMenuItem>>? OwnContextMenuItems() =>
        _selectionWired ? BuildContextMenuItems : null;

    private void ClearSelection() => _anchor = _caret = 0;

    /// <summary>The text a copy should yield: the whole group span when grouped, else this label's.</summary>
    private string GroupAwareSelectedText() =>
        InGroup ? SelectionGroup!.SelectedText : (HasSelection ? SelectedText : "");

    /// <summary>Select-all: the whole group when grouped, else this label's own text.</summary>
    private void SelectAll()
    {
        if (InGroup) SelectionGroup!.SelectAll();
        else { _anchor = 0; _caret = _content.Length; }
    }

    /// <summary>Sets a selection within this one label, routed through the group if there is one.</summary>
    private void SelectLocalRange(int from, int to)
    {
        if (InGroup)
        {
            SelectionGroup!.Anchor(SelectionIndex, from);
            SelectionGroup!.ExtendTo(SelectionIndex, to);
        }
        else { _anchor = from; _caret = to; }
    }

    private IReadOnlyList<ContextMenuItem> BuildContextMenuItems()
    {
        // In a group both commands act on the whole span, not just this line.
        bool hasSelection = InGroup ? SelectionGroup!.HasSelection : HasSelection;
        return
        [
            ContextMenuItem.Edit(EditCommand.Copy, () => { if (GroupAwareSelectedText() is { Length: > 0 } t) Clipboard?.SetText(t); },
                disabled: !hasSelection),
            ContextMenuItem.Edit(EditCommand.SelectAll, () => { SelectAll(); SelectionMoved(); },
                disabled: InGroup ? SelectionGroup!.Count == 0 : _content.Length == 0),
        ];
    }

    private void OnPointerDown(PointerDownEvent evt)
    {
        if (!_selectable || evt.Button != 0) return;
        // The keyboard is in the text now, not on a link; a click on one puts it back there.
        _links?.Leave();
        int pos = PositionFromPoint(evt.Position);
        // The word (or the line) is taken here, on the press that completes the double or
        // triple click, rather than on the release: the button is still down, so the motion
        // after it goes on extending the selection in whole words.
        _dragUnit = DragSelection.UnitFor(evt.ClickCount);
        _dragAnchor = UnitRangeAt(pos, _dragUnit);
        if (evt.Modifiers.HasFlag(KeyModifiers.Shift) && _dragUnit == SelectionUnit.Character)
        {
            _caret = pos;
        }
        else
        {
            (_anchor, _caret) = _dragAnchor;
        }
        _isDragging = true;
        SelectionMoved();
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_isDragging) return;
        DragTo(evt.Position);
    }

    private void OnPointerUp(PointerUpEvent evt) => _isDragging = false;

    /// <summary>The range one drag step covers at <paramref name="offset"/> under
    /// <paramref name="unit"/>. A label holds one line, so a triple click takes all of it.</summary>
    internal (int Start, int End) UnitRangeAt(int offset, SelectionUnit unit) => unit switch
    {
        SelectionUnit.Word => WordBoundary.RangeAt(_content, offset),
        SelectionUnit.Line => (0, _content.Length),
        _ => (offset, offset),
    };

    private void DragTo(Point position)
    {
        int pos = PositionFromPoint(position);
        if (_dragUnit == SelectionUnit.Character)
            _caret = pos;
        else
            (_anchor, _caret) = DragSelection.Extend(_dragAnchor, UnitRangeAt(pos, _dragUnit));
        SelectionMoved();
    }

    private void OnClick(ClickEvent evt)
    {
        // A plain click on a link follows it; a second click is the word-select gesture, so
        // only the first one counts. Links work whether or not the label is selectable.
        if (evt.ClickCount == 1 && _links is { } links && links.Follow(links.At(evt.Position)))
        {
            evt.StopPropagation = true;
            return;
        }
        // Word and line selection happen on the press that completes the multi-click, not
        // here — see OnPointerDown.
    }

    /// <summary>A label is as wide as its column, not as its letters.</summary>
    internal override bool FillsBox => false;

    private void OnKeyDown(KeyDownEvent evt)
    {
        _links?.OnKeyDown(evt);
        if (!_selectable) return;
        bool ctrl = evt.Modifiers.HasFlag(KeyModifiers.Ctrl);
        if (evt.Modifiers.HasFlag(KeyModifiers.Shift) && ExtendSelectionByKey(evt.Key, ctrl))
        {
            // Consumed: without this the list underneath would scroll on the same key and
            // the selection would appear to jump two lines for every one the user asked for.
            evt.StopPropagation = true;
            SelectionMoved();
            return;
        }
        switch (evt.Key)
        {
            case KeyCode.C when ctrl:
                // A grouped label's copy spans the whole group; the window handles it (it
                // tracks the group holding the live selection, which outlives any one
                // label), so don't also copy just this line.
                if (!InGroup && HasSelection)
                {
                    Clipboard?.SetText(SelectedText);
                    evt.UsedUnmarked = true;
                }
                break;
            case KeyCode.A when ctrl:
                SelectAll();
                SelectionMoved();
                evt.UsedUnmarked = true;
                break;
        }
    }

    /// <summary>
    /// Shift+navigation over the selection, the way a text editor moves its caret. Grouped,
    /// the loose end travels through the whole model — past lines that were never realized —
    /// because the group holds it as a line number rather than as a position in an element.
    /// Ungrouped there is only this one line to move along. Returns false for keys that mean
    /// nothing here, which then carry on to whoever else wants them.
    /// </summary>
    private bool ExtendSelectionByKey(KeyCode key, bool ctrl)
    {
        if (InGroup)
        {
            var g = SelectionGroup!;
            // A label that has focus but no live anchor — clicked once, or arrived at by Tab
            // — starts the selection where its own caret sits.
            if (g.FocusIndex < 0) g.Anchor(SelectionIndex, _caret);
            return key switch
            {
                KeyCode.Left => g.ExtendByCharacter(-1),
                KeyCode.Right => g.ExtendByCharacter(1),
                KeyCode.Up => g.ExtendByLine(-1),
                KeyCode.Down => g.ExtendByLine(1),
                KeyCode.PageUp => g.ExtendByLine(-LinesPerPage()),
                KeyCode.PageDown => g.ExtendByLine(LinesPerPage()),
                KeyCode.Home => ctrl ? g.ExtendToDocumentEdge(-1) : g.ExtendToLineEdge(-1),
                KeyCode.End => ctrl ? g.ExtendToDocumentEdge(1) : g.ExtendToLineEdge(1),
                _ => false,
            };
        }

        int caret = key switch
        {
            KeyCode.Left => _caret - 1,
            KeyCode.Right => _caret + 1,
            KeyCode.Home or KeyCode.PageUp => 0,
            KeyCode.End or KeyCode.PageDown => _content.Length,
            _ => -1,
        };
        if (caret < 0 || caret > _content.Length) return false;
        if (caret == _caret) return true;   // already at the edge; still ours to swallow
        _caret = SnapToBoundary(caret);
        return true;
    }

    /// <summary>
    /// How many lines a page key should cover: what fits in the scrolling ancestor, less one
    /// row of overlap, the way editors page. Falls back to a screenful-ish constant before
    /// layout has run or outside a scroller.
    /// </summary>
    private int LinesPerPage()
    {
        float rowHeight = Layout.AbsoluteBorderBox.Height;
        for (var e = Parent; e is not null; e = e.Parent)
        {
            if (e is not ScrollViewElement scroller) continue;
            float viewport = scroller.Layout.AbsoluteContentBox.Height;
            if (rowHeight > 0 && viewport > rowHeight)
                return Math.Max(1, (int)(viewport / rowHeight) - 1);
            break;
        }
        return 20;
    }

    /// <summary>Called by the window to extend the selection while the pointer is captured outside this label.</summary>
    public void UpdateDragPosition(Point position)
    {
        if (!_isDragging) return;
        DragTo(position);
    }

    /// <summary>Called by the window when the pointer is released during a drag capture.</summary>
    public void EndDrag() => _isDragging = false;

    // Maps a screen point to a character index in Content, through the paragraph
    // laid out at render time: the drawn runs, so a bold word, a larger one or a
    // centred line maps where it is seen.
    //
    // Measured from where the label is on screen (ScreenContentBox), not from its layout box:
    // layout is unscrolled, and every scroll view above the label moves it when painting. A
    // label of one line hides the difference, since any height maps to its only line; one long
    // label in a scrolled pane selected the lines as far above the pointer as the pane had
    // scrolled.
    private int PositionFromPoint(Point screenPos)
    {
        if (_paragraph is null || _paragraph.Text != _content) return 0;
        var drawn = ScreenContentBox;
        int offset = _paragraph.OffsetAt(screenPos.X - drawn.X, screenPos.Y - drawn.Y);
        return SnapToBoundary(Math.Clamp(offset, 0, _content.Length));
    }

    // If pos lands between halves of a surrogate pair, snap to the pair's start.
    private int SnapToBoundary(int pos) =>
        pos > 0 && pos < _content.Length && char.IsLowSurrogate(_content[pos]) && char.IsHighSurrogate(_content[pos - 1])
            ? pos - 1
            : pos;

    // Content, Spans, Overflow and MaxLines mark their layout when they change.
    private protected override bool PatchMarksOwnLayout => GetType() == typeof(TextElement);

    internal override void PatchFrom(Element source)
    {
        base.PatchFrom(source);
        if (source is TextElement text)
        {
            Content = text.Content;
            Overflow = text.Overflow;
            MaxLines = text.MaxLines;
            Spans = text.Spans;
            MnemonicIndex = text.MnemonicIndex;
            // Carry the opt-in flag from the freshly built element, but keep our
            // own live selection (the incoming element has none). Content's setter
            // already clamped the offsets to the new text.
            Selectable = text.Selectable;
            SelectionColor = text.SelectionColor;
            SelectionGroup = text.SelectionGroup;
            SelectionIndex = text.SelectionIndex;
            // Links and their handler come from the freshly built element, like any other
            // app-supplied handler: a closure from the previous build captures stale state.
            Links = text.Links;
            LinkActivated = text.LinkActivated;
            // The two setters above make a label focusable or not as they turn on and off; what the
            // app said after them on the new one stands.
            TakeFocusable(text);
            // Its line in the group, or the group's text, may be another now.
            TellSelection();
        }
    }

    // Measured under the mode it will be drawn with. Clip and Ellipsis truncate
    // differently, so measuring under one and painting under the other reports a width
    // the element never occupies — and couples every Ellipsis label to changes in the
    // Clip path, which is how a clipping fix once resized cards that never clip.
    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) =>
        MeasureContent(availableWidth, availableHeight, ctx, out _);

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx,
        out float sameFromWidth)
    {
        // Spans ride along so metric-affecting ones (bold, italic, size) size the
        // element the way they will draw; the overload ignores paint-only lists.
        var size = ctx.MeasureText(Content, ResolvedInherited, availableWidth, MaxLines, Overflow, DrawnSpans, out sameFromWidth);
        // A button's label is never broken inside a word. Offered a pixel less than its word, it was
        // measured as "Ico" over "n", narrow enough to fit, so nothing overflowed and the floor that
        // keeps a shrinking item as wide as its widest word (MeasureMinContentWidth) was never asked
        // for. Other text does break there: a path or an address in running text has to
        // (docs/plans/13-min-content.md). Asked only of a label that is not on one line with room.
        if (Parent is ButtonElement && float.IsNaN(sameFromWidth)
            && MeasureMinContentWidth(ctx) is var word && word > availableWidth)
            return ctx.MeasureText(Content, ResolvedInherited, word, MaxLines, Overflow, DrawnSpans);
        return size;
    }

    // The widest word, not the widest character: measuring text at zero available
    // width wraps it one character per line, which under-reports the width below
    // which the text really breaks. A label of one line that truncates has no such
    // width: it shows less of its text, down to none of it, so it may shrink to nothing,
    // as CSS lets an item with `overflow: hidden` — and a box holding it past it too.
    // Held at its widest word, it drew the rest over whatever was beside it.
    internal override float MeasureMinContentWidth(IMeasureContext ctx) =>
        MaxLines == 1 || string.IsNullOrEmpty(Content)
            ? 0f
            : ctx.MinContentTextWidth(Content, ResolvedInherited, DrawnSpans);

    // The text unwrapped: its widest line, as it would lay out with all the room it wanted.
    internal override float MeasureMaxContentWidth(IMeasureContext ctx) =>
        MeasureContent(LayoutSpace.Unbounded, LayoutSpace.Unbounded, ctx).Width;

    // Drawn from the top of the content box, wrapped at its width.
    internal override float? MeasureBaseline(Size borderBox, IMeasureContext ctx) =>
        string.IsNullOrEmpty(Content)
            ? null
            : ContentTop + ctx.MeasureFirstBaseline(Content, ResolvedInherited, ContentSizeOf(borderBox).Width,
                MaxLines, Overflow, DrawnSpans);

    public override void Render(IRenderContext ctx)
    {
        // A label needs the drawn line layout kept only if something will hit-test against
        // it: a selection, or a link. Links count as much as selection does — without the
        // cache a click cannot be mapped to a character offset, so a link on an otherwise
        // plain label would simply never fire.
        bool hitTestable = _selectable || _links is not null;

        var contentBox = Layout.AbsoluteContentBox;
        var style = ResolvedInherited;

        if (string.IsNullOrEmpty(Content) || TooNarrowForItsEllipsis(ctx, contentBox.Width, style))
        {
            _paragraph = null;
            return;
        }

        if (hitTestable)
        {
            // The lines a click reads are the lines drawn: one paragraph, laid out from the text,
            // style, width, spans, line limit and overflow DrawText would lay out, and kept from
            // frame to frame until one of them changes. A frame that only moves the label (a
            // scroll) or repaints around it (a hover) draws the one it has: a new one every frame
            // was ~320 B a label, 10 KB a frame over a screen of diff or file viewer lines
            // (plan 17, round 2).
            if (_paragraph is not { } paragraph || !StillLaidOutAs(paragraph, style, contentBox.Width))
                _paragraph = paragraph = ctx.LayoutParagraph(Content, style, contentBox.Width, DrawnSpans, MaxLines, Overflow);
            if (_selectable && HasSelection)
                DrawSelection(ctx, paragraph, style, contentBox);
            // Drawn from it too, rather than looked up again by DrawText: at the box's width a
            // line's LineLeft is DrawText's alignment offset, so the glyphs land where DrawText
            // puts them.
            ctx.DrawParagraph(paragraph, new Point(contentBox.X, contentBox.Y));
            if (_textSource is not null && AccessibilityClients.Active) NoteDrawnForReader(paragraph);
            return;
        }

        _paragraph = null;
        if (_spans is { Count: > 0 } spans)
            ctx.DrawText(Content, contentBox, style, Overflow, MaxLines, spans);
        else if (_mnemonicIndex >= 0 && _mnemonicIndex < Content.Length && Mnemonics.ShowsCue(FocusManager))
            ctx.DrawText(Content, contentBox, style, Overflow, MaxLines, Mnemonics.Underline(_mnemonicIndex));
        else
            ctx.DrawText(Content, contentBox, style, Overflow, MaxLines);
    }

    protected internal override void AddPageParts(Printing.PageParts parts, IRenderContext ctx)
    {
        if (string.IsNullOrEmpty(Content)) return;
        var content = Layout.AbsoluteContentBox;
        var lines = ctx.LayoutParagraph(Content, ResolvedInherited, content.Width, DrawnSpans, MaxLines, Overflow).Lines;
        if (lines.Count > 1) parts.AddLines(lines, content.Y - Layout.AbsoluteY, together: HeadingLevel > 0);
    }

    /// <summary>Whether <paramref name="paragraph"/> is what laying this label out now would give:
    /// everything it was laid out from is as it was. Spans compare by reference — the setter keeps
    /// the list it has when handed an equal one, so only a real change replaces it, and the underlines
    /// of links are added to it once (<see cref="DrawnSpans"/>).</summary>
    private bool StillLaidOutAs(TextParagraph paragraph, ResolvedInheritedStyle style, float width) =>
        paragraph.MaxWidth == width
        && paragraph.Style == style
        && ReferenceEquals(paragraph.Spans, DrawnSpans)
        && paragraph.MaxLines == MaxLines
        && paragraph.Overflow == Overflow
        && paragraph.Text == _content;

    /// <summary>The border box and the text's ink, which overflows it whenever the text is
    /// longer than the box. A selection is left unbounded: its highlight runs past a line's
    /// last glyph by a measure of its own.</summary>
    public override Rect? PaintBounds(IRenderContext ctx)
    {
        var box = Layout.AbsoluteBorderBox;
        if (string.IsNullOrEmpty(Content)) return box;
        if (TooNarrowForItsEllipsis(ctx, Layout.AbsoluteContentBox.Width, ResolvedInherited)) return box;
        if (_selectable && HasSelection) return null;
        return ctx.TextPaintBounds(Content, Layout.AbsoluteContentBox, ResolvedInherited, Overflow, MaxLines, DrawnSpans)
            is Rect ink ? box.Union(ink) : null;
    }

    /// <summary>A label that nothing hit-tests only paints. A selectable one, or one with links,
    /// keeps the lines it drew for a click to read (<see cref="Render"/>). Not a subclass: its
    /// <see cref="Render"/> may do more.</summary>
    internal override bool RenderOnlyPaints =>
        GetType() == typeof(TextElement) && !_selectable && _links is null;

    /// <summary>
    /// Whether this is a label of one line ending in an ellipsis, truncated in a box narrower
    /// than the ellipsis itself. It draws nothing then: the text shows as much of itself as
    /// fits, and here not even the ellipsis does — drawn, it would lie over whatever is beside
    /// the box. A row with no room left for a truncating label gives it none (its automatic
    /// minimum is 0). Text that fits is drawn however narrow: a count of "7" is narrower than
    /// an ellipsis. An ellipsis is narrower than twice the font size, so only boxes narrower
    /// than that measure anything (one line each way, kept by the text pipeline).
    /// </summary>
    private bool TooNarrowForItsEllipsis(IRenderContext ctx, float width, ResolvedInheritedStyle style) =>
        MaxLines == 1 && Overflow == TextOverflow.Ellipsis && width < 2f * style.FontSize
        && width < ctx.MeasureText(Ellipsis, style).Width && width < ctx.MeasureText(Content, style).Width;

    private const string Ellipsis = "…";

    // When the selection continues past a line (onto a wrapped or newline-separated
    // one), its box runs a little past the last glyph so the spanned break reads as
    // selected, like a browser's.
    private void DrawSelection(IRenderContext ctx, TextParagraph paragraph, ResolvedInheritedStyle style, Rect contentBox)
    {
        var boxes = _selectionBoxes ??= [];
        boxes.Clear();
        paragraph.SelectionBoxes(SelectionStart, SelectionEnd, boxes, style.FontSize * 0.35f);
        foreach (var box in boxes)
            ctx.DrawRect(box with { X = contentBox.X + box.X, Y = contentBox.Y + box.Y }, SelectionColor);
    }

    private List<Rect>? _selectionBoxes;
}
