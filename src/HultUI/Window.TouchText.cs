using HultUI.Core.Accessibility;
using HultUI.Core.Animation;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Localization;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using TextB = HultUI.Core.Builders.Text;

namespace HultUI;

// Touch text editing (docs/design/SOFT-KEYBOARD.md §4), for the three controls that implement
// ITouchTextEditing: a tap shows the insertion handle under the caret for a few seconds, a long
// press or a double tap selects a word and shows two handles and the edit bar, a handle's drag
// moves its end, and a tap elsewhere, typing, the focus leaving or the mouse put them away. The
// handles are drawn by the window above everything; the bar is an overlay above the selection.
public sealed partial class Window
{
    private enum TouchHandle { None, Insertion, Start, End }

    /// <summary>The handles' radius: 22 layout units across, what a finger can take.</summary>
    internal const float TouchHandleRadius = 11f;

    /// <summary>How far from a handle's middle a finger still takes it.</summary>
    private const float TouchHandleReach = 24f;

    /// <summary>How long the insertion handle shows after a tap, as on Android.</summary>
    private const float InsertionHandleSeconds = 4f;

    /// <summary>The field showing handles, or null.</summary>
    private Element? _touchText;

    /// <summary>Two handles (a selection) rather than the insertion handle.</summary>
    private bool _touchTextSelects;

    private TouchHandle _draggedHandle;
    private long _handleFinger = NoFinger;

    /// <summary>From the finger to the dragged caret's middle, kept for the drag: the finger holds
    /// the handle below the line, and the text it moves to is the line's.</summary>
    private Point _handleGrab;
    private Point _handleDownAt;
    private bool _handleMoved;

    private OverlayHandle? _editBar;
    private TweenHandle? _insertionHandleTimer;

    /// <summary>A finger landed off the handles and the bar: the handles go if it is a tap, and
    /// stay, following the text, if it scrolls (the bar comes back when it ends).</summary>
    private bool _touchTextPendingHide;

    /// <summary>The focus move a finger's press would make, as a mouse's press makes it: to
    /// <see cref="TouchPressFocus.To"/>, or off everything when the press found nothing focusable. A
    /// press may be a scroll starting, which leaves the focus where it is, and a phone's keyboard with
    /// it, as Android's does: a swipe that started on a field brought its keyboard up
    /// (SOFT-KEYBOARD.md §14). So the move waits. A tap makes it at its release, before the click, the
    /// order a mouse has; a long press, or a press a handler captured, makes a move to an element at
    /// once; a scroll, a pan, a slide or a cancel drops it. Made only while the focus is where the press
    /// found it (<see cref="TouchPressFocus.Was"/>): a handler that moved it meanwhile keeps its move,
    /// which came after the mouse's. Null for no such press.</summary>
    private TouchPressFocus? _touchPressFocus;

    private readonly record struct TouchPressFocus(Element? To, Element? Was, Point At);

    /// <summary>A finger's press: its focus move to <paramref name="to"/> (null: off everything) waits.
    /// <paramref name="at"/> is where the press is, in the tree it hit.</summary>
    private void HoldTouchPressFocus(Element? to, Point at) =>
        _touchPressFocus = new TouchPressFocus(to, _focusManager.FocusedElement, at);

    /// <summary>Makes the focus move a finger's press held, if the focus is still where the press
    /// found it. <paramref name="releasedOn"/> is what the release went to: the focus goes to its
    /// focusable ancestor when the element the press found was rebuilt away meanwhile.</summary>
    private void TakeTouchPressFocus(Element releasedOn)
    {
        if (_touchPressFocus is not { } held) return;
        _touchPressFocus = null;
        if (!ReferenceEquals(_focusManager.FocusedElement, held.Was)) return;
        var to = held.To;
        if (to is not null && !IsShownInWindow(to) && (to = FindFocusableAncestor(releasedOn, at: null)) is null) return;
        FocusForPress(to, PointerEvent.LeftButton, releasedOn, held.At);
    }

    /// <summary>A long press, or a press a handler captured: no scroll comes of it, and a move to an
    /// element is made now, as the mouse's press made it, <paramref name="pressed"/> being what the
    /// finger is on now. A press on nothing focusable keeps the focus, as its scroll would (§9): only
    /// a tap clears it.</summary>
    private void TakeTouchPressFocusToElement(Element pressed)
    {
        if (_touchPressFocus is { To: not null }) TakeTouchPressFocus(pressed);
        else _touchPressFocus = null;
    }

    /// <summary>The handles shown, for tests: none, the insertion handle, or a selection's two.</summary>
    internal int TouchHandleCount => _touchText is null ? 0 : _touchTextSelects ? 2 : 1;

    /// <summary>The handles drawn now, in the window, for tests: the start's then the end's, or
    /// the insertion handle's.</summary>
    internal List<Rect> TouchHandleBoxes()
    {
        var boxes = new List<Rect>();
        foreach (var shown in ShownHandles()) boxes.Add(HandleBox(shown));
        return boxes;
    }

    /// <summary>The edit bar's content while it is open, for tests.</summary>
    internal Element? TouchEditBar
    {
        get
        {
            if (_editBar is not { } bar) return null;
            for (int i = 0; i < _overlays.Count; i++)
                if (_overlays[i].Id == bar.Id) return _overlays[i].Content;
            return null;
        }
    }

    /// <summary>The text control <paramref name="element"/> is, or is inside: what a finger on it edits.</summary>
    private static Element? TouchTextOwnerOf(Element? element)
    {
        for (var e = element; e is not null; e = e.Parent)
            if (e is ITouchTextEditing) return e.IsEnabledForAccessibility ? e : null;
        return null;
    }

    private static ITouchTextEditing? TouchTextOf(Element? element) => TouchTextOwnerOf(element) as ITouchTextEditing;

    /// <summary>Where <paramref name="element"/>'s layout boxes are drawn in the window: its
    /// ancestors' scroll, sticky shift and overlay place.</summary>
    private static Point LayoutToWindow(Element element)
    {
        var drawn = element.WindowBorderBox;
        var laid = element.Layout.AbsoluteBorderBox;
        return new Point(drawn.X - laid.X, drawn.Y - laid.Y);
    }

    private static Rect Offset(Rect r, Point by) => new(r.X + by.X, r.Y + by.Y, r.Width, r.Height);

    /// <summary>The caret boxes of the field's selection ends, in the window, or null when the
    /// field cannot say yet.</summary>
    private (Rect Start, Rect End)? TouchCaretsInWindow()
    {
        if (_touchText is not { } owner || TouchTextOf(owner) is not { } text) return null;
        if (text.TouchCaretBoxes() is not var (start, end)) return null;
        var by = LayoutToWindow(owner);
        return (Offset(start, by), Offset(end, by));
    }

    /// <summary>A handle on screen: which, its caret, and for an end of a selection whether it hangs to the
    /// left of it, away from what is selected.</summary>
    private readonly record struct ShownHandle(TouchHandle Handle, Rect Caret, bool OnLeft);

    /// <summary>A handle's box: under its caret, with its square corner on the caret, on the side the
    /// selection is not (the start's on the left, in a line read from the left), the insertion handle
    /// centred below.</summary>
    private static Rect HandleBox(ShownHandle shown)
    {
        const float d = TouchHandleRadius * 2;
        var caret = shown.Caret;
        return shown.Handle switch
        {
            TouchHandle.Start or TouchHandle.End => new Rect(shown.OnLeft ? caret.X - d : caret.X + caret.Width, caret.Bottom, d, d),
            _ => new Rect(caret.X + caret.Width / 2 - TouchHandleRadius, caret.Bottom + TouchHandleRadius * 0.5f, d, d),
        };
    }

    /// <summary>Whether a caret is where the field shows text: inside its content and every
    /// scroll view's around it. A handle whose caret scrolled away is not drawn or taken.</summary>
    private bool CaretShown(Rect caret)
    {
        float x = caret.X, y = caret.Y + caret.Height / 2;
        for (var e = _touchText; e is not null; e = e.Parent)
        {
            if (!ReferenceEquals(e, _touchText) && e is not ScrollViewElement) continue;
            var box = e.WindowContentBox;
            if (x < box.X - 1 || x > box.Right + 1 || y < box.Y || y > box.Bottom) return false;
        }
        return true;
    }

    private IEnumerable<ShownHandle> ShownHandles()
    {
        if (TouchCaretsInWindow() is not var (start, end)) yield break;
        if (_touchTextSelects)
        {
            // Text read from the right has its start on the right: seen where both are on one line, and else
            // by the side the control's lines start on.
            bool startsRight = start.Y == end.Y ? start.X > end.X : _touchText is { IsRightToLeft: true };
            if (CaretShown(start)) yield return new(TouchHandle.Start, start, OnLeft: !startsRight);
            if (CaretShown(end)) yield return new(TouchHandle.End, end, OnLeft: startsRight);
        }
        else if (CaretShown(end))
            yield return new(TouchHandle.Insertion, end, OnLeft: false);
    }

    // ──── Showing and hiding ────

    /// <summary>After a tap on a field: the insertion handle for a few seconds, or, where the tap
    /// selected (the second of a double tap), the selection's handles and the bar.</summary>
    private void ShowTouchTextAfterTap(Element field)
    {
        if (TouchTextOf(field) is not { } text) return;
        if (text.HasTouchSelection) ShowTouchSelection(field);
        else ShowInsertionHandle(field);
    }

    private void ShowInsertionHandle(Element field)
    {
        CloseEditBar();
        _touchText = field;
        _touchTextSelects = false;
        RestartInsertionHandleTimer();
        _root?.MarkPaintDirty();
    }

    private void RestartInsertionHandleTimer()
    {
        _insertionHandleTimer?.Cancel();
        _insertionHandleTimer = Animate.After(InsertionHandleSeconds, () =>
        {
            _insertionHandleTimer = null;
            if (_touchText is not null && !_touchTextSelects && _handleFinger == NoFinger && _editBar is null)
                HideTouchText();
        });
    }

    /// <summary>The selection's two handles and the edit bar; with nothing selected (an empty
    /// field), the insertion handle and the bar, for Paste.</summary>
    private void ShowTouchSelection(Element field)
    {
        if (TouchTextOf(field) is not { } text) return;
        _insertionHandleTimer?.Cancel();
        _insertionHandleTimer = null;
        _touchText = field;
        _touchTextSelects = text.HasTouchSelection;
        OpenEditBar();
        _root?.MarkPaintDirty();
    }

    private void HideTouchText()
    {
        if (_touchText is null && _editBar is null) return;
        _insertionHandleTimer?.Cancel();
        _insertionHandleTimer = null;
        if (_handleFinger != NoFinger) TouchTextOf(_touchText)?.TouchEndHandleDrag();
        _handleFinger = NoFinger;
        _draggedHandle = TouchHandle.None;
        _touchText = null;
        CloseEditBar();
        _root?.MarkPaintDirty();
    }

    /// <summary>What puts the handles away besides a touch: a key (typing, or the keyboard's own
    /// keys), the mouse, the wheel. Called for each input before it is handled.</summary>
    private void HideTouchTextFor(InputEvent evt)
    {
        switch (evt)
        {
            case InputEvent.KeyInput { IsDown: true }:
            case InputEvent.TextInputInput:
            case InputEvent.InputMethodEditInput:
            case InputEvent.MouseWheelInput:
            case InputEvent.MouseButtonInput { IsDown: true } when !PointerContext.IsTouch:
                HideTouchText();
                break;
        }
    }

    /// <summary>Each frame before drawing: the handles go when their field went, lost the focus,
    /// or lost the selection they were showing (typed over, cut).</summary>
    private void CheckTouchText()
    {
        if (_touchText is not { } owner) return;
        if (!IsShownInWindow(owner) || !ReferenceEquals(_focusManager.FocusedElement, owner)
            || TouchTextOf(owner) is not { } text || (_touchTextSelects && !text.HasTouchSelection))
            HideTouchText();
    }

    // ──── The edit bar ────

    private void OpenEditBar()
    {
        CloseEditBar();
        if (_touchText is not { } owner || TouchTextOf(owner) is not { } text) return;
        var theme = Application.Theme.ContextMenu;
        var bar = Flex.Row().Padding(new Thickness(2, 4)).Background(theme.Background)
            .Border(new Thickness(theme.BorderWidth), theme.BorderColor).CornerRadius(theme.CornerRadius + 2)
            .AccessibleRole(AccessibilityRole.Group);
        // On more rows than one in a window narrower than its items.
        bar.Flex.Wrap = FlexWrap.Wrap;
        var menu = text.TouchEditItems();
        var buttons = new List<Element>();
        // Android shows what can be done now: a disabled Paste is left out, not greyed.
        foreach (var item in TouchEdit.BarItems(menu))
        {
            var action = item.Action!;
            buttons.Add(EditBarButton(item.Label, theme, () => RunEditBarItem(action)));
        }
        // The rest of the field's menu (a link's items, a table's), which a long press no longer opens.
        if (TouchEdit.HasMore(menu))
            buttons.Add(EditBarButton("⋯", theme, OpenTouchTextMenu, accessibleName: HultUIStrings.Current.More));
        if (buttons.Count == 0) return;
        bar.Children(buttons.ToArray());
        _editBar = ShowAnchoredOverlay(bar, owner, PlaceEditBar, dismissOnOutsideClick: false,
            onDismissed: () => _editBar = null);
    }

    /// <summary>One item of the bar: no focus of its own, so the field keeps the keyboard and its
    /// selection while a finger presses it.</summary>
    private static BoxElement EditBarButton(string label, ContextMenuTheme theme, Action run, string? accessibleName = null)
    {
        var button = Box.New().Padding(new Thickness(10, 12)).CornerRadius(theme.CornerRadius)
            .AccessibleRole(AccessibilityRole.Button).AccessibleName(accessibleName ?? label)
            .Children(TextB.New(label).FontSize(theme.FontSize + 1).TextColor(theme.TextColor).MaxLines(1));
        button.On<ClickEvent>(_ => run());
        return button;
    }

    /// <summary>The bar's "more": the field's whole context menu, at the selection.</summary>
    private void OpenTouchTextMenu()
    {
        if (_touchText is not { } owner || TouchCaretsInWindow() is not var (_, end)) return;
        HideTouchText();
        TryShowContextMenu(owner, new Point(Application.LayoutDirection == LayoutDirection.Rtl ? end.Right : end.X, end.Bottom));
    }

    private void CloseEditBar()
    {
        if (_editBar is not { } bar) return;
        _editBar = null;
        CloseOverlay(bar);
    }

    /// <summary>Above the selection, centred on it, or below its handles where there is no room
    /// above; inside the window either way, over the selection where neither has room.</summary>
    private Point PlaceEditBar(Size bar, Size window)
    {
        if (TouchCaretsInWindow() is not var (start, end)) return new Point(-10000, -10000);
        float top = Math.Min(start.Y, end.Y), bottom = Math.Max(start.Bottom, end.Bottom);
        float middle = start.Y == end.Y ? (start.X + end.Right) / 2 : (top == start.Y ? start.X : end.X);
        float x = Math.Clamp(middle - bar.Width / 2, 4, Math.Max(4, window.Width - bar.Width - 4));
        float y = top - bar.Height - 8;
        if (y < SafeArea.Top + 4) y = Math.Max(SafeArea.Top + 4, Math.Min(bottom + TouchHandleRadius * 2 + 8, window.Height - bar.Height - 4));
        return new Point(x, y);
    }

    /// <summary>An item of the bar: its action, then the handles for what is left. A Select all
    /// shows the new selection's handles and the bar again; a Copy leaves the selection and puts
    /// them away, as do a Cut and a Paste, which leave none.</summary>
    private void RunEditBarItem(Action action)
    {
        var owner = _touchText;
        var before = TouchCaretsInWindow();
        action();
        if (owner is null || TouchTextOf(owner) is not { } text) { HideTouchText(); return; }
        // The action's change is laid out in the next frame; the ends are read from the control.
        var after = TouchCaretsInWindow();
        if (text.HasTouchSelection && !Equals(before, after)) ShowTouchSelection(owner);
        else HideTouchText();
    }

    // ──── Fingers on the handles ────

    /// <summary>A primary finger's down: on a handle, it takes the handle (true); anywhere but the
    /// bar, the handles and the bar go.</summary>
    private bool TryTakeTouchHandle(long finger, Point at)
    {
        if (_touchText is null) return false;
        foreach (var shown in ShownHandles())
        {
            var (handle, caret, _) = shown;
            var box = HandleBox(shown);
            float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
            float dx = at.X - cx, dy = at.Y - cy;
            if (dx * dx + dy * dy > TouchHandleReach * TouchHandleReach) continue;
            if (TouchTextOf(_touchText) is not { } text) break;
            _handleFinger = finger;
            _draggedHandle = handle;
            _handleDownAt = at;
            _handleMoved = false;
            _handleGrab = new Point(caret.X + caret.Width / 2 - at.X, caret.Y + caret.Height / 2 - at.Y);
            _insertionHandleTimer?.Cancel();
            _insertionHandleTimer = null;
            CloseEditBar();
            text.TouchBeginHandleDrag(movesEnd: handle != TouchHandle.Start);
            _root?.MarkPaintDirty();
            return true;
        }
        if (!OnEditBar(at))
        {
            CloseEditBar();
            _touchTextPendingHide = true;
        }
        return false;
    }

    /// <summary>The primary finger lifted after a scroll or a long press that took it. After a
    /// scroll the handles stay where the text went, and the bar comes back for a selection.</summary>
    private void AfterTouchGesture(bool longPressed)
    {
        _touchPressFocus = null;   // a scroll moves no focus; a long press made its move as it fired
        if (!_touchTextPendingHide) return;
        _touchTextPendingHide = false;
        if (longPressed || _touchText is null) return;   // the long press decided for itself
        if (_touchTextSelects) OpenEditBar();
        else RestartInsertionHandleTimer();
    }

    /// <summary>The primary finger lifted as a tap, or was cancelled: the old handles go, and a
    /// tap on a focused field shows its own.</summary>
    private void AfterTouchTap(Element? pressed, bool cancel, bool tap)
    {
        // The release made the press's focus move, or dropped it; a release that found nothing
        // under the finger did neither.
        _touchPressFocus = null;
        if (_touchTextPendingHide)
        {
            _touchTextPendingHide = false;
            HideTouchText();
        }
        if (!cancel && tap && TouchTextOwnerOf(pressed) is { } field && ReferenceEquals(_focusManager.FocusedElement, field))
            ShowTouchTextAfterTap(field);
    }

    /// <summary>A long press on text (SOFT-KEYBOARD.md §4): the word under the finger, its handles
    /// and the edit bar, in place of the context menu. False where the finger is on no text.</summary>
    private bool SelectWordByTouch(Element target, Point at)
    {
        _touchTextPendingHide = false;
        if (TouchTextOwnerOf(target) is not { } field || TouchTextOf(field) is not { } text)
        {
            HideTouchText();
            return false;
        }
        if (!ReferenceEquals(_focusManager.FocusedElement, field)) _focusManager.SetFocus(field, FocusReason.Pointer);
        var by = LayoutToWindow(field);
        text.TouchSelectWordAt(new Point(at.X - by.X, at.Y - by.Y));
        ShowTouchSelection(field);
        return true;
    }

    private bool OnEditBar(Point at)
    {
        if (_editBar is null || TouchEditBar is not { } bar) return false;
        var (hit, _) = HitTestOverlays(at);
        for (var e = hit; e is not null; e = e.Parent)
            if (ReferenceEquals(e, bar)) return true;
        return false;
    }

    private void DragTouchHandle(Point at)
    {
        if (_touchText is not { } owner || TouchTextOf(owner) is not { } text) return;
        if (!_handleMoved && Distance(at, _handleDownAt) <= PointerState.TouchSlop) return;
        _handleMoved = true;
        // The point the caret goes to, in the space the field is laid out in.
        var by = LayoutToWindow(owner);
        text.TouchDragHandleTo(new Point(at.X + _handleGrab.X - by.X, at.Y + _handleGrab.Y - by.Y));
        _root?.MarkPaintDirty();
    }

    // ──── A finger moving on the text, not on a handle ────

    /// <summary>The caret follows the finger from here: a sideways drag on the focused field, or a
    /// long press past its text. The insertion handle shows under the caret, and the bar goes.</summary>
    private void BeginTouchCaretDrag(TouchGesture g, Element field)
    {
        if (TouchTextOf(field) is not { } text) return;
        g.TextField = field;
        g.ExtendsWords = false;
        _insertionHandleTimer?.Cancel();
        _insertionHandleTimer = null;
        _touchText = field;
        _touchTextSelects = false;
        // The press left a selection as it was (it may have been a scroll): the caret alone moves.
        text.TouchBeginCaretDrag();
        _root?.MarkPaintDirty();
    }

    /// <summary>The finger moved: the caret goes to it, or the long press's selection grows to the
    /// word under it. The bar goes while it changes.</summary>
    private void MoveTouchText(TouchGesture g, Point at)
    {
        if (g.TextField is not { } field || TouchTextOf(field) is not { } text || !IsShownInWindow(field)) return;
        var by = LayoutToWindow(field);
        var point = new Point(at.X - by.X, at.Y - by.Y);
        var before = TouchCaretsInWindow();
        if (g.ExtendsWords) text.TouchExtendSelectionTo(point);
        else text.TouchDragHandleTo(point);
        if (Equals(before, TouchCaretsInWindow())) return;
        CloseEditBar();
        _root?.MarkPaintDirty();
    }

    /// <summary>The finger lifted: after a long press the bar comes back, for the selection or for
    /// Paste; after a drag the insertion handle stays a while.</summary>
    private void EndTouchTextMove(TouchGesture g, bool cancel)
    {
        var field = g.TextField!;
        var text = TouchTextOf(field);
        if (!g.ExtendsWords) text?.TouchEndHandleDrag();
        if (cancel || text is null || !IsShownInWindow(field)) HideTouchText();
        else if (g.LongPressed) ShowTouchSelection(field);
        else ShowInsertionHandle(field);
    }

    private void ReleaseTouchHandle(bool cancel)
    {
        var owner = _touchText;
        var dragged = _draggedHandle;
        bool moved = _handleMoved;
        _handleFinger = NoFinger;
        _draggedHandle = TouchHandle.None;
        if (owner is null || TouchTextOf(owner) is not { } text) return;
        text.TouchEndHandleDrag();
        if (cancel) { HideTouchText(); return; }
        // A tap on the insertion handle offers Paste and Select all; a drag of it shows it again
        // for a while. A selection's handle let go brings the bar back.
        if (dragged == TouchHandle.Insertion && moved) ShowInsertionHandle(owner);
        else ShowTouchSelection(owner);
    }

    // ──── Drawing ────

    /// <summary>After the overlays, so a handle is never under a menu's edge or a dialog's
    /// panel it belongs to: the handles of the field being edited, in the theme's primary.</summary>
    private void RenderTouchHandles(IRenderContext ctx)
    {
        if (_touchText is null) return;
        var color = Application.Theme.Primary;
        const float r = TouchHandleRadius;
        foreach (var shown in ShownHandles())
        {
            var (handle, caret, _) = shown;
            var box = HandleBox(shown);
            var corners = handle switch
            {
                TouchHandle.Start or TouchHandle.End => shown.OnLeft ? new CornerRadius(r, 0, r, r) : new CornerRadius(0, r, r, r),
                _ => new CornerRadius(r),
            };
            if (handle == TouchHandle.Insertion)   // a stem from the caret to the knob
                ctx.DrawRect(new Rect(caret.X + caret.Width / 2 - 1, caret.Bottom, 2, box.Y - caret.Bottom + r), color);
            ctx.DrawRoundedRect(box, corners, color, Color.Transparent, default);
        }
    }
}
