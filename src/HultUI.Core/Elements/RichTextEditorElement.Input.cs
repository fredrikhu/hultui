using HultUI.Core.Events;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.RichText;

namespace HultUI.Core.Elements;

public partial class RichTextEditorElement
{
    // The x Up and Down hold to, from the content box's left edge; -1 until a vertical move.
    private float _preferredX = -1;

    private bool _dragging;
    private SelectionUnit _dragUnit;
    private (RichPosition Start, RichPosition End) _dragAnchor;
    private int _pressedLink = -1;
    private Point _pressPoint;

    /// <summary>Runs on Ctrl+K: an app shows its link editor (a popover with the address) and
    /// calls <see cref="RichEditState.SetLink"/> or <see cref="RichEditState.InsertLink"/>.</summary>
    public Action? LinkRequested { get; set; }

    /// <summary>Runs when a person asks to add a picture, or to change the one selected
    /// (<see cref="RichEditState.CurrentImage"/>): the toolbar's Picture button, the context menu.
    /// An app shows its own picker and calls <see cref="RichEditState.InsertImage(RichImage)"/> or
    /// <see cref="RichEditState.SetImage"/>. Without it, nothing offers pictures.</summary>
    public Action? ImageRequested { get; set; }

    /// <summary>Whether a pointer drag is selecting.</summary>
    public bool IsDragging => _dragging;

    // Layout for the document as it is now — an edit since the last frame has not been laid out
    // — or false before the first frame, when nothing has been measured to move through.
    private bool EnsureFreshLayout()
    {
        if (_renderCtx is null) return false;
        if (!ReferenceEquals(_laidOutDocument, _state.Document))
            EnsureLayout(_renderCtx, _laidOutWidth >= 0 ? _laidOutWidth : Layout.AbsoluteContentBox.Width);
        return _blocks.Count > 0;
    }

    // A point in layout space, as the touch handles' are, into the document's.
    private Point ToDocument(Point layout)
    {
        var content = Layout.AbsoluteContentBox;
        return new Point(layout.X - content.X, layout.Y - content.Y + _scrollY);
    }

    // A pointer's point into the document's. Layout is unscrolled: a scroll view above the editor
    // moves it only when painting, so its offset is taken back first.
    private Point PointerToDocument(Point pointer) => ToDocument(PointerToLayout(pointer));

    // ── Text and the input method ──

    private void OnTextInput(TextInputEvent evt)
    {
        if (!_focused || ReadOnly) return;
        _composition.Clear();
        var before = _state.Document;
        _state.InsertText(evt.Text);
        Typed(TextUndoHistory.EditKind.Typing, before);
    }

    // The document was edited at the caret by hand: the word there is not marked until the caret leaves it.
    private void Typed(TextUndoHistory.EditKind kind, RichDocument before)
    {
        if (_spelling is null || ReferenceEquals(before, _state.Document)) return;
        var caret = _state.Selection.Focus;
        _spelling.Edited(kind, caret.Offset, caret.Block);
    }

    private void OnTextEditing(TextEditingEvent evt)
    {
        if (!_focused || ReadOnly) return;
        if (!_composition.IsActive && evt.Text.Length > 0 && !_state.Selection.IsCollapsed)
            _state.DeleteSelection();
        _composition.Set(evt.Text, evt.SegmentStart, evt.SegmentLength);
        if (evt.Text.Length > 0)
        {
            _needsScrollToCaret = true;   // it is written at the caret
            FollowCaret();
        }
        MarkPaintDirty();
    }

    // ── Keyboard ──

    private void OnKeyDown(KeyDownEvent evt)
    {
        if (!_focused) return;
        if (ReadOnly && LinksNow() is { } links && links.OnKeyDown(evt)) { evt.StopPropagation = true; return; }
        bool shift = evt.Modifiers.HasFlag(KeyModifiers.Shift);
        bool ctrl = evt.Modifiers.HasFlag(KeyModifiers.Ctrl);
        bool alt = evt.Modifiers.HasFlag(KeyModifiers.Alt);

        if (ctrl && !alt && TryCtrlShortcut(evt, shift)) { evt.StopPropagation = true; return; }
        if (ctrl && alt && !ReadOnly && evt.Digit is int level and <= 6)
        {
            if (level == 0) _state.SetBlockKind(BlockKind.Paragraph);
            else _state.ToggleBlockKind(BlockKind.Heading, level);
            AnnounceBlock();
            evt.StopPropagation = true;
            return;
        }

        switch (evt.Key)
        {
            case KeyCode.Left: MoveHorizontal(-1, ctrl, shift); break;
            case KeyCode.Right: MoveHorizontal(+1, ctrl, shift); break;

            // A viewer has no caret to chase: plain navigation scrolls, as in a read-only text area.
            case KeyCode.Up:
                if (ReadOnly && !shift) { ScrollBy(0, -LineScroll()); break; }
                MoveVertical(-1, shift);
                break;
            case KeyCode.Down:
                if (ReadOnly && !shift) { ScrollBy(0, LineScroll()); break; }
                MoveVertical(+1, shift);
                break;
            case KeyCode.PageUp:
                if (ReadOnly && !shift) { ScrollBy(0, -PageScroll()); break; }
                MovePage(-1, shift);
                break;
            case KeyCode.PageDown:
                if (ReadOnly && !shift) { ScrollBy(0, PageScroll()); break; }
                MovePage(+1, shift);
                break;
            case KeyCode.Home:
                if (ReadOnly && !shift) { ScrollOffsetY = 0; break; }
                MoveToLineEdge(start: true, document: ctrl, shift);
                break;
            case KeyCode.End:
                if (ReadOnly && !shift) { ScrollOffsetY = MaxScrollY(); break; }
                MoveToLineEdge(start: false, document: ctrl, shift);
                break;

            // Ctrl+Enter and Alt+Enter are the form's — submit, most often — not a new paragraph.
            case KeyCode.Enter:
                if (ReadOnly || ctrl || alt) return;
                if (shift) _state.InsertLineBreak();
                else _state.SplitBlock();
                break;
            case KeyCode.Backspace:
                if (ReadOnly) return;
                Delete(TextUndoHistory.EditKind.DeleteBackward, word: ctrl);
                break;
            case KeyCode.Delete:
                if (ReadOnly) return;
                Delete(TextUndoHistory.EditKind.DeleteForward, word: ctrl);
                break;

            // Tab nests a list item and indents code; anywhere else it moves focus on, so a form
            // with an editor in it can still be left from the keyboard.
            case KeyCode.Tab:
                if (ReadOnly || ctrl || alt || !TabEdits(shift)) return;
                break;

            default:
                return;
        }
        evt.StopPropagation = true;
        MarkPaintDirty();
    }

    private void Delete(TextUndoHistory.EditKind kind, bool word)
    {
        var before = _state.Document;
        bool selected = !_state.Selection.IsCollapsed;
        if (kind == TextUndoHistory.EditKind.DeleteBackward) _state.DeleteBackward(word);
        else _state.DeleteForward(word);
        if (!selected) Typed(kind, before);
    }

    private bool TabEdits(bool shift)
    {
        if (_state.CurrentTable is not null) return _state.NextCell(backward: shift);
        var block = _state.CurrentBlock;
        if (block.IsListItem || (_state.Selection.Start.Block != _state.Selection.End.Block && block.Indent > 0))
        {
            // A Shift+Tab with nothing left to outdent moves focus back, so an editor that is all
            // list can still be left from the keyboard.
            if (shift) return _state.Outdent();
            _state.Indent();
            return true;
        }
        if (block.Kind == BlockKind.CodeBlock && !shift)
            return _state.InsertText("    ");
        return false;
    }

    /// <summary>Ctrl plus a letter or digit, by the letter printed on the key.</summary>
    private bool TryCtrlShortcut(KeyDownEvent evt, bool shift)
    {
        switch (evt.ShortcutLetter)
        {
            case 'a': SelectAll(); return true;
            case 'c': Copy(); return true;
            case 'x' when shift: if (!ReadOnly && _state.ToggleStyle(InlineStyle.Strike)) AnnounceStyle(InlineStyle.Strike, HultUIStrings.Current.Strikethrough); return true;
            case 'x': if (!ReadOnly) Cut(); return true;
            case 'v': if (!ReadOnly) Paste(plainText: shift); return true;
            case 'z': if (!ReadOnly) { if (shift) _state.Redo(); else Undo(); } return true;
            case 'y': if (!ReadOnly) _state.Redo(); return true;
            case 'b': if (!ReadOnly && _state.ToggleStyle(InlineStyle.Bold)) AnnounceStyle(InlineStyle.Bold, HultUIStrings.Current.Bold); return true;
            case 'i': if (!ReadOnly && _state.ToggleStyle(InlineStyle.Italic)) AnnounceStyle(InlineStyle.Italic, HultUIStrings.Current.Italic); return true;
            case 'u': if (!ReadOnly && _state.ToggleStyle(InlineStyle.Underline)) AnnounceStyle(InlineStyle.Underline, HultUIStrings.Current.Underline); return true;
            case 'e': if (!ReadOnly && _state.ToggleStyle(InlineStyle.Code)) AnnounceStyle(InlineStyle.Code, HultUIStrings.Current.Code); return true;
            case 'k': if (!ReadOnly) LinkRequested?.Invoke(); return true;
        }
        if (shift && !ReadOnly && evt.Digit is int d)
        {
            switch (d)
            {
                case 7: _state.ToggleBlockKind(BlockKind.NumberedItem); AnnounceBlock(); return true;
                case 8: _state.ToggleBlockKind(BlockKind.BulletItem); AnnounceBlock(); return true;
                case 9: _state.ToggleBlockKind(BlockKind.TaskItem); AnnounceBlock(); return true;
            }
        }
        return false;
    }

    private float LineScroll() => ResolvedInherited.FontSize * 1.5f;

    // A page is what is seen of the editor at once: one as tall as its document shows no more of it than the
    // scroll views round it do.
    private float PageScroll()
    {
        float page = Layout.AbsoluteContentBox.Height;
        for (var e = Parent; e is not null; e = e.Parent)
            if (e is ScrollViewElement view && view.ContentHeight > view.Layout.AbsoluteContentBox.Height)
                page = Math.Min(page, view.Layout.AbsoluteContentBox.Height);
        return Math.Max(LineScroll(), page - LineScroll());
    }

    private void MoveHorizontal(int direction, bool word, bool extend)
    {
        var sel = _state.Selection;
        _preferredX = -1;
        _upstream = false;
        if (!extend && !sel.IsCollapsed && !word)
        {
            _state.MoveTo(direction < 0 ? sel.Start : sel.End, extend: false);
            return;
        }

        var from = sel.Focus;
        RichPosition to;
        if (!word && VisualStep(from, direction > 0) is { } visual) to = visual;
        else to = direction < 0 ? _state.StepLeft(from, word) : _state.StepRight(from, word);
        _state.MoveTo(to, extend);
    }

    // Across a line that mixes directions an arrow moves by what is seen, not by reading order.
    private RichPosition? VisualStep(RichPosition from, bool right)
    {
        if (!EnsureFreshLayout() || _blocks[from.Block].Paragraph is not { } para) return null;
        int line = para.LineOf(from.Offset, _upstream);
        return para.TryMoveCaretVisually(line, from.Offset, right, out int result) ? new RichPosition(from.Block, result) : null;
    }

    private void MoveVertical(int direction, bool extend)
    {
        if (!EnsureFreshLayout())
        {
            _state.MoveTo(direction < 0 ? _state.StepLeft(_state.Selection.Focus) : _state.StepRight(_state.Selection.Focus), extend);
            return;
        }
        var focus = _state.Selection.Focus;
        if (_preferredX < 0) _preferredX = CaretRect(focus, _upstream).X;
        var step = LineStep(focus, _upstream, direction, _preferredX);
        var (target, upstream) = step ?? (direction < 0 ? _state.Document.Start : _state.Document.End, false);
        _upstream = upstream;
        _state.MoveTo(target, extend);
    }

    private void MovePage(int direction, bool extend)
    {
        if (!EnsureFreshLayout()) return;
        var caret = CaretRect(_state.Selection.Focus, _upstream);
        if (_preferredX < 0) _preferredX = caret.X;
        float page = PageScroll();
        var (target, upstream) = PositionAt(_preferredX, caret.Y + caret.Height / 2 + direction * page);
        ScrollBy(0, direction * page);
        _upstream = upstream;
        _state.MoveTo(target, extend);
    }

    private void MoveToLineEdge(bool start, bool document, bool extend)
    {
        _preferredX = -1;
        if (document || !EnsureFreshLayout())
        {
            _upstream = false;
            _state.MoveTo(start ? _state.Document.Start : _state.Document.End, extend);
            return;
        }
        var (lineStart, lineEnd, endUpstream) = LineBounds(_state.Selection.Focus, _upstream);
        _upstream = !start && endUpstream;
        _state.MoveTo(start ? lineStart : lineEnd, extend);
    }

    // ── Pointer ──

    private void OnPointerDown(PointerDownEvent evt)
    {
        // A second finger reaches the capture holder too (docs/design/POINTER-IDENTITY.md §2):
        // the selection follows the first. The same in the move, release and cancel.
        if (!evt.IsPrimary) return;
        if (evt.Button == PointerEvent.RightButton && EnsureFreshLayout())
        {
            // The context menu that opens next is about what is under the pointer — a table's
            // rows, a picture — so a press outside the selection moves the caret there first.
            var press = PointerToDocument(evt.Position);
            var (p, up) = PositionAt(press.X, press.Y);
            var s = _state.Selection;
            if (s.IsCollapsed || p < s.Start || p > s.End)
            {
                _upstream = up;
                _preferredX = -1;
                MoveInPlace(p, extend: false);
            }
            _spelling?.DoneTyping();
            return;
        }
        if (evt.Button != 0 || !EnsureFreshLayout()) return;
        _touchPress = null;
        // A finger's press may be a scroll starting, which must leave the caret, the keyboard's copy
        // of it and a task's box as they are, as Android's does: what the press does is made at the
        // tap, at its release (OnPointerUp). A scroll that takes the finger cancels the press. It
        // moved the caret, or ticked a task, under every scroll that started on the editor. Nor is a
        // finger held: a press that captured it could never scroll the page or the editor
        // (docs/design/GESTURES.md §2).
        if (evt.PointerType == PointerType.Touch)
        {
            _dragging = false;
            _pressedLink = -1;
            _touchPress = TouchPress.Of(evt);
            return;
        }
        if (!PressAt(evt.Position, evt.ClickCount, evt.Modifiers)) return;
        _dragging = true;
        evt.CapturePointer();
    }

    /// <summary>A finger's press, which its tap acts on (<see cref="OnPointerUp"/>): its point, its
    /// place in a double tap's run and its modifiers. Null for none.</summary>
    private TouchPress? _touchPress;

    /// <summary>What a press does at window point <paramref name="position"/>: a task's box is ticked
    /// or cleared (false), or the caret goes there, the word or the block around it for a double or
    /// triple press, and a link under it is noted for the release.</summary>
    private bool PressAt(Point position, int clickCount, KeyModifiers modifiers)
    {
        var at = PointerToDocument(position);

        if (!ReadOnly && TaskBoxAt(at) is int task)
        {
            _pageStays = true;   // the box is what the user looks at, wherever the caret is
            try { _state.ToggleChecked(task); }
            finally { _pageStays = false; }
            return false;
        }

        var (pos, upstream) = PositionAt(at.X, at.Y);
        _pressedLink = FollowsLinks(modifiers) && LinksNow() is { } links ? links.At(position) : -1;
        _links?.Leave();
        _pressPoint = position;

        _dragUnit = DragSelection.UnitFor(clickCount);
        if (modifiers.HasFlag(KeyModifiers.Shift) && _dragUnit == SelectionUnit.Character)
            MoveInPlace(pos, extend: true);
        else
        {
            _dragAnchor = UnitRange(pos);
            SelectInPlace(_dragAnchor.Start, _dragAnchor.End);
        }
        _upstream = upstream;
        _preferredX = -1;
        _spelling?.DoneTyping();
        MarkPaintDirty();
        return true;
    }

    private void OnPointerMove(PointerMoveEvent evt)
    {
        if (!_dragging || !evt.IsPrimary || !EnsureFreshLayout()) return;
        if (_pressedLink >= 0 && Distance(evt.Position, _pressPoint) > 4f) _pressedLink = -1;
        // A finger's drag does not select, as on a phone: a sideways one moves the caret and an
        // upright one scrolls (the window's gestures), and a long press selects.
        if (evt.PointerType == PointerType.Touch) return;
        var at = PointerToDocument(evt.Position);
        var (pos, upstream) = PositionAt(at.X, at.Y);
        _upstream = upstream;
        if (_dragUnit == SelectionUnit.Character)
            MoveInPlace(pos, extend: true);
        else
        {
            var hit = UnitRange(pos);
            if (hit.Start < _dragAnchor.Start) SelectInPlace(_dragAnchor.End, hit.Start);
            else SelectInPlace(_dragAnchor.Start, hit.End);
        }
    }

    private void OnPointerUp(PointerUpEvent evt)
    {
        if (!evt.IsPrimary) return;
        if (_touchPress is { } press)
        {
            // A finger's tap, a release within the touch slop of its press as a click is: what the
            // mouse's press does, at the press's point, made now, and the link under it followed.
            _touchPress = null;
            if (!press.IsTapBy(evt) || !EnsureFreshLayout() || !PressAt(press.At, press.ClickCount, press.Modifiers)) return;
        }
        else if (!_dragging) return;
        _dragging = false;
        int link = _pressedLink;
        _pressedLink = -1;
        if (link >= 0 && _state.Selection.IsCollapsed) LinksNow()?.Follow(link);
    }

    /// <summary>The system took the press: the selection it made stays, and no link opens. A finger's
    /// press made none, and its tap will not come.</summary>
    private void OnPointerCancel(PointerCancelEvent evt)
    {
        if (!evt.IsPrimary) return;
        _dragging = false;
        _pressedLink = -1;
        _touchPress = null;
    }

    private static float Distance(Point a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>The range one press covers at <paramref name="pos"/>: the caret, the word, or
    /// on a triple click the block.</summary>
    private (RichPosition Start, RichPosition End) UnitRange(RichPosition pos)
    {
        var text = _state.Document[pos.Block].Text;
        switch (_dragUnit)
        {
            case SelectionUnit.Word:
                var (s, e) = WordBoundary.RangeAt(text, pos.Offset);
                return (pos with { Offset = s }, pos with { Offset = e });
            case SelectionUnit.Line:
                return (pos with { Offset = 0 }, pos with { Offset = text.Length });
            default:
                return (pos, pos);
        }
    }

    /// <summary>The task whose box is under document point <paramref name="at"/>.</summary>
    private int? TaskBoxAt(Point at)
    {
        int b = BlockAt(at.Y);
        var bl = _blocks[b];
        if (bl.Block.Kind != BlockKind.TaskItem || bl.Paragraph is not { } para) return null;
        var line = para.Lines[0];
        float size = Math.Max(8f, bl.Style.FontSize * _rt.CheckboxScale);
        var box = CheckboxRect(bl.Block.Indent * _rt.IndentWidth, _rt.IndentWidth, bl.Top + bl.TextY + line.OffsetY,
            line.Height, size);
        // A little larger than drawn: a box this small is easy to miss.
        var hit = new Rect(box.X - 3, box.Y - 3, box.Width + 6, box.Height + 6);
        return hit.Contains(at) ? b : null;
    }

    /// <summary>Called by the window while the pointer is captured outside the editor.</summary>
    public void UpdateDragPosition(Point position)
    {
        if (!_dragging) return;
        OnPointerMove(new PointerMoveEvent { Position = position });
    }

    public void EndDrag() => _dragging = false;

    // ──── Touch text editing (docs/design/SOFT-KEYBOARD.md §4) ────

    /// <summary>The insertion handle is being dragged: the caret moves with no selection.</summary>
    private bool _touchCaretOnly;

    bool ITouchTextEditing.HasTouchSelection => !_state.Selection.IsCollapsed;

    /// <inheritdoc/>
    /// <remarks>The caret, or what is selected.</remarks>
    public override Rect ContextMenuAnchor => ITouchTextEditing.MenuAnchor(this);

    (Rect Start, Rect End)? ITouchTextEditing.TouchCaretBoxes()
    {
        if (!EnsureFreshLayout()) return null;
        var selection = _state.Selection;
        // The end's caret on the line it ends, where a selection ends at a soft wrap.
        return (FromDocument(CaretRect(selection.Start, upstream: false)),
            FromDocument(CaretRect(selection.End, upstream: !selection.IsCollapsed || _upstream)));
    }

    /// <summary>A document rect where the editor lays it out: <see cref="ToDocument"/> undone.</summary>
    private Rect FromDocument(Rect r)
    {
        var content = Layout.AbsoluteContentBox;
        return new Rect(r.X + content.X, r.Y + content.Y - _scrollY, Math.Max(r.Width, CursorWidth), r.Height);
    }

    void ITouchTextEditing.TouchSelectWordAt(Point position)
    {
        if (!EnsureFreshLayout()) return;
        var at = ToDocument(position);
        var (pos, upstream) = PositionAt(at.X, at.Y);
        // Past a paragraph's text (right of its end, or below its last line), the caret goes there
        // and no word is selected, as Android's EditText does, so the bar offers Paste there.
        if (PastParagraphEnd(pos, upstream, at))
        {
            _dragUnit = SelectionUnit.Character;
            SelectInPlace(pos, pos);
        }
        else
        {
            _dragUnit = SelectionUnit.Word;
            _dragAnchor = UnitRange(pos);
            SelectInPlace(_dragAnchor.Start, _dragAnchor.End);
        }
        _upstream = upstream;
        _preferredX = -1;
        MarkPaintDirty();
    }

    /// <summary>Whether document point <paramref name="at"/>, nearest <paramref name="pos"/>, is off
    /// its paragraph's text: below the paragraph's last line, or right of its end.</summary>
    private bool PastParagraphEnd(RichPosition pos, bool upstream, Point at)
    {
        if (_blocks[pos.Block].Paragraph is not { } para) return false;
        var lines = para.Lines;
        if (lines.Count == 0) return false;
        int end = lines[^1].Start + lines[^1].Length;
        if (at.Y > CaretRect(new RichPosition(pos.Block, end), upstream: false).Bottom) return true;
        return pos.Offset == end && at.X > CaretRect(pos, upstream).Right;
    }

    void ITouchTextEditing.TouchExtendSelectionTo(Point position)
    {
        if (!EnsureFreshLayout()) return;
        var at = ToDocument(position);
        var (pos, upstream) = PositionAt(at.X, at.Y);
        var hit = UnitRange(pos);
        if (hit.Start < _dragAnchor.Start) SelectInPlace(_dragAnchor.End, hit.Start);
        else SelectInPlace(_dragAnchor.Start, hit.End);
        _upstream = upstream;
        _preferredX = -1;
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchBeginHandleDrag(bool movesEnd)
    {
        var selection = _state.Selection;
        _touchCaretOnly = selection.IsCollapsed;
        if (!_touchCaretOnly)
            SelectInPlace(movesEnd ? selection.Start : selection.End, movesEnd ? selection.End : selection.Start);
    }

    void ITouchTextEditing.TouchBeginCaretDrag()
    {
        _touchCaretOnly = true;
        var selection = _state.Selection;
        if (selection.IsCollapsed) return;
        SelectInPlace(selection.Focus, selection.Focus);
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchDragHandleTo(Point position)
    {
        if (!EnsureFreshLayout()) return;
        var at = ToDocument(position);
        var (pos, upstream) = PositionAt(at.X, at.Y);
        var selection = _state.Selection;
        if (pos == selection.Focus || (!_touchCaretOnly && pos == selection.Anchor)) return;
        MoveInPlace(pos, extend: !_touchCaretOnly);
        _upstream = upstream;
        _preferredX = -1;
        MarkPaintDirty();
    }

    void ITouchTextEditing.TouchEndHandleDrag() => _touchCaretOnly = false;

    IReadOnlyList<ContextMenuItem> ITouchTextEditing.TouchEditItems() => BuildContextMenuItems();

    private void OnScroll(ScrollEvent evt)
    {
        if (!evt.IsFor(this)) return;
        float dy = evt.RemainingDeltaY;
        if (dy == 0) return;
        float before = _scrollY;
        _scrollY = Math.Clamp(before - dy * ScrollSpeed, 0, MaxScrollY());
        bool moved = _scrollY != before;
        if (moved) MarkPaintDirty();
        evt.Consume(this, movedX: false, movedY: moved);
    }

    // ── Clipboard ──

    /// <summary>Copies the selection as rich content, HTML and plain text.</summary>
    public void Copy()
    {
        if (_state.Selection.IsCollapsed || Clipboard is null) return;
        Clipboard.SetData(RichClipboard.Formats(_state.SelectedFragment));
    }

    public void Cut()
    {
        if (ReadOnly || _state.Selection.IsCollapsed || Clipboard is null) return;
        Copy();
        _state.DeleteSelection();
    }

    /// <summary>Pastes what another rich editor copied as it was; anything else as text, in the
    /// marks typing would take; and a picture, where there is no text, by way of
    /// <see cref="ImagePasted"/>. <paramref name="plainText"/> pastes text even when there is more, and
    /// nothing else.</summary>
    public void Paste(bool plainText = false)
    {
        if (ReadOnly || Clipboard is null) return;
        if (!plainText && Clipboard.GetData(RichClipboard.MimeType) is { } data && RichClipboard.Read(data) is { } fragment)
            _state.InsertFragment(fragment);
        else if (Clipboard.GetText() is { Length: > 0 } text)
            _state.InsertText(text);
        else if (!plainText)
            PasteImage();
    }

    /// <summary>Undo as Ctrl+Z, the menu and the toolbar do it: the last edit
    /// (<see cref="RichEditState.Undo"/>), or, right after a picture was pasted that the app has not stored
    /// yet, that picture, which is not in the document and is called off.</summary>
    public bool Undo() => CallOffLastImage() || _state.Undo();

    /// <summary>Whether <see cref="Undo"/> has something to take back.</summary>
    public bool CanUndo => LastImageToUndo is not null || _state.CanUndo;

    // ── Context menu ──

    private IReadOnlyList<ContextMenuItem> BuildContextMenuItems()
    {
        bool hasSelection = !_state.Selection.IsCollapsed;
        // The link the keyboard is on in the viewer, else the one the caret is in.
        string? link = LinksNow()?.CurrentTarget ?? _state.LinkRangeAt(_state.Selection.Focus)?.Target;
        var items = new List<ContextMenuItem>();
        var s = HultUIStrings.Current;
        AddSpellingItems(items);

        if (link is not null && LinkActivated is not null)
        {
            items.Add(new ContextMenuItem { Label = s.OpenLink, Action = () => LinkActivated?.Invoke(link) });
            if (!ReadOnly && _state.Features.Allows(RichTextFeatures.Links))
                items.Add(new ContextMenuItem { Label = s.RemoveLink, Action = () => _state.SetLink(null) });
            items.Add(ContextMenuItem.Separator());
        }

        if (!ReadOnly && _state.CurrentTable is not null)
        {
            bool shape = _state.Features.Allows(RichTextFeatures.Tables);
            items.Add(new ContextMenuItem { Label = s.InsertRowAbove, IsDisabled = !shape, Action = () => _state.InsertRow(below: false) });
            items.Add(new ContextMenuItem { Label = s.InsertRowBelow, IsDisabled = !shape, Action = () => _state.InsertRow() });
            items.Add(new ContextMenuItem { Label = s.InsertColumnLeft, IsDisabled = !shape, Action = () => _state.InsertColumn(after: false) });
            items.Add(new ContextMenuItem { Label = s.InsertColumnRight, IsDisabled = !shape, Action = () => _state.InsertColumn() });
            if (shape)
                items.Add(new ContextMenuItem
                {
                    Label = s.AlignColumn,
                    Children =
                    [
                        new ContextMenuItem { Label = s.ColumnLeft, IsChecked = _state.CurrentBlock.Align == BlockAlign.Start, Action = () => _state.SetAlign(BlockAlign.Start) },
                        new ContextMenuItem { Label = s.ColumnCenter, IsChecked = _state.CurrentBlock.Align == BlockAlign.Center, Action = () => _state.SetAlign(BlockAlign.Center) },
                        new ContextMenuItem { Label = s.ColumnRight, IsChecked = _state.CurrentBlock.Align == BlockAlign.End, Action = () => _state.SetAlign(BlockAlign.End) },
                    ],
                });
            items.Add(ContextMenuItem.Separator());
            items.Add(new ContextMenuItem { Label = s.DeleteRow, Action = () => _state.DeleteRow() });
            items.Add(new ContextMenuItem { Label = s.DeleteColumn, Action = () => _state.DeleteColumn() });
            items.Add(new ContextMenuItem { Label = s.DeleteTable, IsDanger = true, Action = () => _state.DeleteTable() });
            items.Add(ContextMenuItem.Separator());
        }

        if (!ReadOnly && _state.CurrentImage is not null && ImageRequested is not null)
        {
            items.Add(new ContextMenuItem { Label = s.ChangePicture, Action = () => ImageRequested?.Invoke() });
            items.Add(ContextMenuItem.Separator());
        }

        if (!ReadOnly)
        {
            items.Add(ContextMenuItem.Edit(EditCommand.Undo, () => Undo(), disabled: !CanUndo));
            items.Add(ContextMenuItem.Edit(EditCommand.Redo, () => _state.Redo(), disabled: !_state.CanRedo));
            items.Add(ContextMenuItem.Separator());
            items.Add(ContextMenuItem.Edit(EditCommand.Cut, Cut, disabled: !hasSelection));
        }
        items.Add(ContextMenuItem.Edit(EditCommand.Copy, Copy, disabled: !hasSelection));
        if (!ReadOnly)
            items.Add(ContextMenuItem.Edit(EditCommand.Paste, () => Paste(),
                disabled: Clipboard?.GetText() is null && Clipboard?.HasFormat(RichClipboard.MimeType) != true
                    && ImageFormatToPaste is null));
        items.Add(ContextMenuItem.Separator());
        items.Add(ContextMenuItem.Edit(EditCommand.SelectAll, SelectAll));
        return items;
    }

    // On a misspelled word the menu begins with what it may be, and the ways to say it is right.
    private void AddSpellingItems(List<ContextMenuItem> items)
    {
        var (start, end) = (_state.Selection.Start, _state.Selection.End);
        var block = _state.Document[start.Block];
        if (!ShowsSpelling || start.Block != end.Block || !IsProse(block)) return;
        items.AddRange(_spelling!.MenuItems(block, start.Offset, end.Offset, (at, word, correction) =>
        {
            // The menu was open for a while: only if the word is still there.
            if (start.Block < _state.Document.BlockCount
                && string.CompareOrdinal(_state.Document[start.Block].Text, at, word, 0, word.Length) == 0)
                _state.ReplaceWord(new RichPosition(start.Block, at), word.Length, correction);
        }));
    }
}
