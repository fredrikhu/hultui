using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI;

// Input from the platform to the element it is for: keys, text, the mouse, the wheel and drops, each routed by
// RouteInputEvent, with the element that holds the pointer. Fingers come through Window.Touch.cs, and a pen
// through Window.Pen.cs.
public sealed partial class Window
{
    // Where the pointer last was in the window, its modifiers and the buttons held down: where a
    // hover settled without a move is hit-tested, and whether it may be yet (SettleHover).
    private Point _pointerAt;
    private KeyModifiers _pointerModifiers;
    private int _buttonsDown;
    // The element that captured the pointer on its press (PointerDownEvent.CapturePointer),
    // and the overlay offset its coordinates carry; moves and the release go to it directly.
    private Element? _pointerCaptureTarget;
    private Point _pointerCaptureOffset;
    // Set while the captured element holds the pointer past its release (PointerUpEvent.HoldPointer):
    // an edge that a click picked up. Asked whether it still does.
    private Func<bool>? _pointerHold;
    /// <summary>The button whose release is dropped: its press only closed an anchored overlay
    /// from that overlay's own anchor. -1 for none.</summary>
    private int _swallowedRelease = -1;

    /// <summary>
    /// Raised for every key pressed in the window, before it goes anywhere: before a dialog, a
    /// menu or the focused element has it, and before Tab moves the focus. For keys that belong to
    /// the whole window whatever holds the keyboard, as a "lock now" shortcut: a key handler on
    /// the root never sees a key typed in a dialog, whose content is not under the root
    /// (docs/FOCUS.md). Only DevTools' F11 and F12 come first.
    /// <para><see cref="ElementEvent.StopPropagation"/> ends the key here: nothing else sees it,
    /// the text it would type is not typed, and a Tab does not move the focus. Its release still
    /// comes, as a <see cref="KeyUpEvent"/> to the focused element. The event's target is null.</para>
    /// </summary>
    public event Action<KeyDownEvent>? PreviewKeyDown;

    /// <summary>
    /// Raised for every input the user gives the window, before it is routed and whatever it
    /// reaches: a key, typed text, a pointer moving, pressing or releasing, a wheel turned, a drop.
    /// Nothing stops it, and it stops nothing. For an idle timeout: a handler on the root misses
    /// what goes into a dialog or a popover, whose content is not under the root. A pointer move
    /// raises it, so keep the handler to noting the time.
    /// </summary>
    public event Action? InputActivity;

    // The text of a key PreviewKeyDown ended or a handler suppressed (KeyDownEvent.SuppressText),
    // which arrives next as text input and is not typed.
    private string? _previewStoppedText;

    /// <summary>
    /// Gives the DevTools inspector first refusal on an input event. Returns true
    /// when the event was consumed and must not reach the app.
    ///
    /// Two distinct jobs live here. In the inspector's own window, navigation keys
    /// drive the panel. In an inspected window with the picker armed, pointer input
    /// selects elements instead of operating them — that is the whole point of a
    /// picker, and it is why the interception has to happen before dispatch rather
    /// than as a handler somewhere in the tree.
    /// </summary>
    private bool TryHandleDevToolsInput(InputEvent evt)
    {
        var host = Application.InspectorHost;

        if (IsDevToolsWindow)
        {
            return host is not null
                   && evt is InputEvent.KeyInput { IsDown: true } panelKey
                   && host.HandleKey(panelKey.KeyCode, panelKey.Modifiers);
        }

        if (Application.DevToolsHotkeysEnabled
            && evt is InputEvent.KeyInput { IsDown: true } key
            && key.Modifiers.HasFlag(KeyModifiers.Ctrl) && key.Modifiers.HasFlag(KeyModifiers.Shift))
        {
            // Ctrl+Shift+I only. Browsers also bind Ctrl+Shift+C to "inspect", but a
            // browser is the devtools host — a general UI framework claiming that
            // chord takes it from the app underneath, silently and before dispatch.
            // The first real app this shipped against already owned it ("copy as
            // path"), so the picker is armed from the panel's Pick button or from
            // OpenInspector(startPicking: true) instead.
            if (key.KeyCode == KeyCode.I)
            {
                Application.ToggleInspector(this, startPicking: false);
                return true;
            }
        }

        if (_devTools.Inspector is not { IsPicking: true } inspector) return false;

        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
                inspector.SetHovered(PickTargetAt(new Point(move.X, move.Y)));
                // The preview moved, so the highlight has to be repainted even
                // though nothing in the app tree changed.
                _root!.MarkPaintDirty();
                return true;

            case InputEvent.MouseButtonInput { IsDown: true } press:
                inspector.Pick(PickTargetAt(new Point(press.X, press.Y)));
                _root!.MarkPaintDirty();
                return true;

            // Swallow the matching release so the app never sees a lone button-up
            // (which reads as the end of a drag it never started).
            case InputEvent.MouseButtonInput:
                return true;

            case InputEvent.KeyInput { IsDown: true, KeyCode: KeyCode.Escape }:
                inspector.SetPicking(false);
                _root!.MarkPaintDirty();
                return true;

            // Wheel events fall through on purpose: scrolling the app to reach an
            // element that is off-screen is part of picking it.
            default:
                return false;
        }
    }

    /// <summary>The element the picker would select at <paramref name="pos"/> (overlays first, then the main tree).</summary>
    private Element? PickTargetAt(Point pos)
    {
        var (overlayTarget, _) = HitTestOverlays(pos);
        return overlayTarget ?? (_root is null ? null : HitTester.HitTest(_root, pos));
    }

    /// <summary>A modifier on its own is not keyboard use, nor a chord with Ctrl, Alt or Super:
    /// Ctrl+C after a click is the mouse user's shortcut, not navigation.</summary>
    private static bool IsKeyboardUse(InputEvent.KeyInput key) =>
        !IsModifierKey(key.KeyCode)
        && (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0;

    /// <summary>A modifier or a lock key: nothing on its own.</summary>
    private static bool IsModifierKey(KeyCode code) =>
        code is KeyCode.ShiftLeft or KeyCode.ShiftRight or KeyCode.CtrlLeft or KeyCode.CtrlRight
            or KeyCode.AltLeft or KeyCode.AltRight or KeyCode.SuperLeft or KeyCode.SuperRight
            or KeyCode.CapsLock or KeyCode.NumLock or KeyCode.ScrollLock;

    // TargetTakesText from the element the key goes to (KeyChord.Matches: a letter typed there is no
    // shortcut); IsComposing from the window's input method.
    private KeyDownEvent NewKeyDown(InputEvent.KeyInput key, Element? target) => new()
    {
        Key = key.KeyCode,
        Modifiers = key.Modifiers,
        IsRepeat = key.IsRepeat,
        ScanCode = key.ScanCode,
        LayoutKey = key.LayoutKey,
        ModifierKeys = key.ModifierKeys,
        Text = key.Text,
        TargetTakesText = target is { TakesTypedText: true },
        IsComposing = _composing,
    };

    /// <summary>The handler the platform's input goes to: <see cref="HandleInputEvent"/>, or with
    /// <see cref="FrameLog"/> or the frame-times log on, the one that counts it.</summary>
    private Action<InputEvent> _inputHandler;

    private Action<InputEvent> InputHandler() =>
        FrameLog.On || Application.FrameTimes is not null ? HandleInputEventLogged : HandleInputEvent;

    /// <summary>Takes the input handler again, for a log started after the window was made
    /// (<see cref="Application.StartFrameTimes"/>).</summary>
    internal void ChooseInputHandler()
    {
        PlatformWindow.InputReceived -= _inputHandler;
        _inputHandler = InputHandler();
        PlatformWindow.InputReceived += _inputHandler;
    }

    /// <summary>Handles <paramref name="evt"/> as if the platform had delivered it, counted as the
    /// platform's is: an input script's step (<see cref="InputScript"/>). UI thread.</summary>
    internal void InjectInput(InputEvent evt) => _inputHandler(evt);

    /// <summary><see cref="HandleInputEvent"/>, counted with its bytes for <see cref="FrameLog"/>
    /// and timed for the frame-times log.</summary>
    private void HandleInputEventLogged(InputEvent evt)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        HandleInputEvent(evt);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        if (FrameLog.On) FrameLog.Input(bytes);
        Application.FrameTimes?.Input(this, evt, System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, bytes);
    }

    /// <summary>Routes one input. What an element's handler throws is told where the event is
    /// dispatched; this is for the callbacks that are no element's, a context menu item's action.</summary>
    private void HandleInputEvent(InputEvent evt)
    {
        try
        {
            RouteInputEvent(evt);
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            // What it wrote before it threw shows, as it does after a handler.
            _root?.MarkPaintDirty();
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler)) throw;
        }
    }

    private void RouteInputEvent(InputEvent evt)
    {
        if (_root is null || (PenPresses && IsMouseUnderAPen(evt))) return;

        UnhandledExceptions.Call(InputActivity);
        NotePointer(evt);
        if (TryHandleDevToolsInput(evt)) return;
        if (_touchText is not null) HideTouchTextFor(evt);
        if (_enabledChanged) SettleEnabled();

        // Snapshot the state that decides whether the input needs a frame (see the tail of
        // this method). Everything the framework changes on an input marks itself dirty
        // (interaction styles, controls' own state, scrolling, overlays, capture drags) —
        // these are the remaining signals.
        long handlersBefore = EventDispatcher.HandlerInvocationCount;
        var hoveredBefore = _lastHoveredElement;
        int drawnHoverBefore = _pointerState.DrawnHoverChanges;
        bool draggingBefore = _isDragging;
        var focusedBefore = _focusManager.FocusedElement;
        bool keyboardBefore = _focusFromKeyboard;
        // Until the next input that is no key, its release included: an app that answers a key with a
        // page made anew focuses it a frame later, when a quick press may be over.
        // Not Escape: the popup it closes gives the focus back to a button whose tooltip the user
        // did not ask for, and the next Escape would only close that.
        _keyMovesFocus = evt is InputEvent.KeyInput { KeyCode: not (KeyCode.Escape or KeyCode.Back) };

        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
            {
                var pos = new Point(move.X, move.Y);

                // Autoscroll owns the pointer while the middle button is down. A move only
                // moves the aiming point — the scrolling itself is per frame, in
                // TickAutoScroll, because the view has to keep moving while the pointer is
                // held still. Ahead of a capture: the press that anchored the autoscroll still
                // reaches its element, which may capture the pointer with it (a web view
                // captures every press, to keep a drag that leaves the page), and the moves
                // going there instead left the view standing still under the ring.
                if (_autoScrollTarget is not null)
                {
                    _autoScrollPointer = pos;
                    break;
                }

                // An element that captured the pointer on its press gets every move,
                // wherever the pointer is, and nothing else hears about the pointer
                // (no hover changes, no drag start) until the release, or, for one that
                // holds it past that, until it lets go.
                if (_pointerHold is not null) HoldsPointer();
                if (_pointerCaptureTarget is { } captured)
                {
                    if (captured.Parent is null && !ReferenceEquals(captured, _root))
                    {
                        _pointerCaptureTarget = null;   // rebuilt away mid-drag: the capture ends with it
                    }
                    else
                    {
                        EventDispatcher.DispatchPointerMove(captured,
                            new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y),
                            new Point(move.DeltaX, move.DeltaY), move.Modifiers);
                        break;
                    }
                }

                // A scrollbar or text drag gets every move, wherever the pointer is, in the
                // space of the tree it started in.
                if (HoldsElementDrag())
                {
                    var inTree = ToDragTree(pos);
                    if (_scrollbarDragTarget is not null)
                        _scrollbarDragTarget.UpdateScrollbarDrag(inTree);
                    else if (_textInputDragTarget is not null)
                        _textInputDragTarget.UpdateDragPosition(inTree);
                    else if (_textAreaDragTarget is not null)
                        _textAreaDragTarget.UpdateDragPosition(inTree);
                    else if (_groupDragToken is not null)
                    {
                        TrackSelectionPointer(inTree);
                        UpdateGroupDrag(WithinSelectionView(inTree));
                    }
                    else
                    {
                        TrackSelectionPointer(inTree);
                        _textElementDragTarget!.UpdateDragPosition(WithinSelectionView(inTree));
                    }
                    break;
                }

                // If actively dragging (internal), update drag hover
                if (_isDragging && !_isExternalDrag)
                {
                    UpdateDragHover(pos, move.Modifiers);
                    break;
                }

                // Check if a potential drag should activate
                if (_potentialDragSource is not null)
                {
                    float dx = pos.X - _dragStartPos.X;
                    float dy = pos.Y - _dragStartPos.Y;
                    // A pen wobbles more than a mouse as it taps: its tap on a row that can be dragged is a click.
                    float threshold = PointerContext.Type == PointerType.Pen ? PointerState.TouchSlop : DragThreshold;
                    if (dx * dx + dy * dy >= threshold * threshold)
                    {
                        StartInternalDrag(pos, move.Modifiers);
                        break;
                    }
                }

                // On a tooltip of the hovered control's own (a chart's): the pointer has not left the control.
                if (!PointerContext.IsTouch && _lastHoveredElement?.HoldsHover(pos) == true) break;

                _pointerOnTooltip = PointerIsOnTooltip();
                var (target, effectivePos) = HoverAt(pos, move.Modifiers);

                // The event is made only when something on the path listens for moves.
                if (target is not null)
                    EventDispatcher.DispatchPointerMove(target, effectivePos, new Point(move.DeltaX, move.DeltaY), move.Modifiers);
                break;
            }

            case InputEvent.MouseButtonInput button:
            {
                var pos = new Point(button.X, button.Y);

                // Hide tooltip on any mouse button press, and the keyboard's cues: an Alt held
                // through a click (Alt+drag) is not a keyboard user's.
                if (button.IsDown)
                {
                    HideTooltip();
                    SetMnemonicCues(false);
                }

                // Held past its release, the pointer's next press is the holder's too, wherever it
                // lands, and so is that press's release (the capture's own path below). It focuses,
                // closes and opens nothing.
                if (button.IsDown && HoldsPointer())
                {
                    _focusFromKeyboard = false;
                    var heldPos = new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y);
                    EventDispatcher.Dispatch(
                        _pointerState.HandlePointerDown(_pointerCaptureTarget!, heldPos, button.Button, button.Modifiers),
                        _pointerCaptureTarget!);
                    break;
                }

                // The release of a press that only closed an anchored overlay goes nowhere.
                if (!button.IsDown && button.Button == _swallowedRelease)
                {
                    _swallowedRelease = -1;
                    break;
                }

                // End the autoscroll. Nothing has to be suppressed: a click is the primary
                // button's alone (see PointerState), so the middle button never synthesizes
                // one however far it travelled. The release is still dispatched, so nothing
                // is left holding a pressed :active style — and ahead of the capture's own
                // release below, which ends in a break: an element that captured the middle
                // press (a web view) left the gesture running after the button came up.
                if (!button.IsDown && button.Button == 1 && _autoScrollTarget is not null)
                    EndAutoScroll();

                // The release ends a pointer capture: it goes to the captured element
                // (with the click, if that element was also pressed), then hover catches
                // up with wherever the pointer is now.
                if (!button.IsDown && _pointerCaptureTarget is { } captured)
                {
                    _pointerCaptureTarget = null;
                    var capturedPos = new Point(pos.X - _pointerCaptureOffset.X, pos.Y - _pointerCaptureOffset.Y);
                    var (overlayHover, overlayHoverOffset) = HitTestOverlays(pos, pointer: true);
                    var nowUnder = overlayHover ?? HitTester.PointerTarget(_root, pos);
                    var (capUp, capClick, capDbl) = _pointerState.HandlePointerUp(captured, capturedPos, button.Button, button.Modifiers);
                    DispatchRelease(capUp, captured);
                    TakePointerHold(capUp, captured, _pointerCaptureOffset);
                    // A click needs the release over the element (or inside it), as it
                    // would without capture; letting go elsewhere is how a press is abandoned.
                    bool releasedOver = false;
                    for (var el = nowUnder; el is not null; el = el.Parent)
                        if (ReferenceEquals(el, captured)) { releasedOver = true; break; }
                    if (releasedOver && capClick is not null) EventDispatcher.Dispatch(capClick, captured);
                    if (releasedOver && capDbl is not null) EventDispatcher.Dispatch(capDbl, captured);
                    // Held on past the release: hover stands still until it is let go.
                    if (_pointerCaptureTarget is not null) break;

                    var hoverPos = overlayHover is not null
                        ? new Point(pos.X - overlayHoverOffset.X, pos.Y - overlayHoverOffset.Y) : pos;
                    MoveHoverTo(nowUnder, hoverPos, button.Modifiers);
                    break;
                }

                // End internal drag on button up
                if (!button.IsDown && _isDragging && !_isExternalDrag)
                {
                    EndInternalDrag(pos, button.Modifiers);
                    break;
                }

                // Cancel potential drag on button up (didn't reach threshold)
                if (!button.IsDown && _potentialDragSource is not null)
                    _potentialDragSource = null;

                // End scrollbar drag on button up
                if (!button.IsDown && _scrollbarDragTarget is not null)
                {
                    _scrollbarDragTarget.EndScrollbarDrag();
                    _scrollbarDragTarget = null;
                    _dragTree = null;
                    break;
                }

                // End text input drag on button up
                if (!button.IsDown && _textInputDragTarget is not null)
                {
                    _textInputDragTarget.EndDrag();
                    _textInputDragTarget = null;
                    // Don't break — still dispatch PointerUp/Click to the target
                }

                if (!button.IsDown && _textAreaDragTarget is not null)
                {
                    _textAreaDragTarget.EndDrag();
                    _textAreaDragTarget = null;
                }

                if (!button.IsDown && _textElementDragTarget is not null)
                {
                    _textElementDragTarget.EndDrag();
                    _textElementDragTarget = null;
                }

                // End a group drag but keep the selection so Ctrl+C / Copy can use it.
                // Clear the anchor label's own drag flag — group mode never routed through
                // _textElementDragTarget, so without this its OnPointerMove would keep
                // extending the selection on a plain hover after the button is released.
                if (!button.IsDown && _groupDragToken is not null)
                {
                    ForEachShownGroupLabel(_groupDragToken, static label => label.EndDrag());
                    _groupDragToken = null;
                }

                if (!button.IsDown)
                {
                    _selectionScroll = null;
                    _dragTree = null;   // held past the release, a closed dialog's tree could not be collected
                }

                // Check overlays first, then main tree
                var (overlayTarget, overlayOffset) = HitTestOverlays(pos, pointer: true);
                var target = overlayTarget ?? HitTester.PointerTarget(_root, pos);
                // A cancelled press goes to the element that took it, wherever the finger is now,
                // and so does the release of a finger or a pen that stayed within the touch slop
                // (_releaseOnPressed): its tap is the pressed element's.
                if (!button.IsDown && (PointerContext.Cancelling || _releaseOnPressed)
                    && _pointerState.PressedElement is { } pressed && IsShownInWindow(pressed))
                    target = pressed;
                if (target is null) break;

                bool isOverlayHit = overlayTarget is not null;
                var effectiveBtnPos = isOverlayHit
                    ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
                    : pos;

                if (button.IsDown)
                {
                    // A press is the pointer taking over, whatever it lands on: the focus that
                    // follows is not keyboard focus, and the ring stays down until the keyboard is used.
                    _focusFromKeyboard = false;

                    // Dismiss overlays when clicking outside them. A press in an overlay is
                    // outside the anchored overlays above it (a popover opened from a dialog
                    // closes on a press elsewhere in the dialog); the others keep the old rule
                    // and close only on a press in the main tree.
                    if (_overlays.Count > 0)
                    {
                        int hitLevel = isOverlayHit ? OverlayIndexOf(overlayTarget!) : -1;
                        bool onAnchor = PressIsOnAnchorAbove(pos, target, hitLevel);
                        DismissOverlaysOnOutsideClick(hitLevel);
                        // A press on the anchor of the overlay it closed does nothing else: the
                        // button that opened the overlay would open it again on the click.
                        if (onAnchor)
                        {
                            _swallowedRelease = button.Button;
                            break;
                        }
                    }

                    // Check if click is on a scrollbar — walk up from target to find a ScrollViewElement
                    // Not for a finger: a finger anywhere in the view scrolls it, and the thin desktop
                    // bar is no target for one (touch scrollbars are later, GESTURES.md §7). In an
                    // overlay too, in its space: a dialog's bars took no press at all, and a text
                    // area's put the caret under the bar instead.
                    if (button.Button == 0 && !PointerContext.IsTouch && TryStartScrollbarDrag(target, effectiveBtnPos))
                    {
                        if (_scrollbarDragTarget is not null) _dragTree = TopOf(target);
                        break;
                    }

                    // Middle button in anything that can scroll: anchor an autoscroll here.
                    // Claimed before the press is dispatched, but the press still goes out —
                    // a middle click that never leaves the dead zone has to keep meaning
                    // whatever the app made it mean.
                    if (button.Button == 1 && FindAutoScrollAncestor(target) is { } scroller)
                    {
                        _autoScrollTarget = scroller;
                        _autoScrollTree = TopOf(target);
                        _autoScrollInOverlay = isOverlayHit;
                        _autoScrollOrigin = pos;
                        _autoScrollPointer = pos;
                        _autoScrollLastMs = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                        PlatformWindow.SetCursor(CursorType.Move);
                    }

                    // Move focus to a focusable element under the pointer. For the
                    // main tree this always runs (clicking empty space clears focus).
                    // For overlays we only take focus when the hit is itself focusable
                    // — a dialog's text input should focus, but a transient popup like
                    // a context menu opened on a TextInput must keep the underlying
                    // element's focus and selection.
                    var focusTarget = FindFocusableAncestor(target, effectiveBtnPos);
                    // A finger's press may be a scroll starting, which keeps the focus and a phone's
                    // keyboard: its move waits for the release (Window.TouchText.cs).
                    _touchPressFocus = null;
                    if (!isOverlayHit || focusTarget is not null)
                    {
                        if (PointerContext.IsTouch) HoldTouchPressFocus(focusTarget, effectiveBtnPos);
                        else FocusForPress(focusTarget, button.Button, target, effectiveBtnPos);
                    }

                    var downEvt = _pointerState.HandlePointerDown(target, effectiveBtnPos, button.Button, button.Modifiers);
                    EventDispatcher.Dispatch(downEvt, target);

                    // A handler that captured the pointer owns the gesture from here: no
                    // text drag, no drag source, no context menu comes of this press.
                    if (downEvt.CaptureTarget is { } capture)
                    {
                        // Nor a scroll: a finger's press moves the focus now, as the mouse's did.
                        TakeTouchPressFocusToElement(target);
                        _pointerCaptureTarget = capture;
                        _pointerCaptureOffset = isOverlayHit ? overlayOffset : default;
                        break;
                    }

                    // A press outside the labels of a group that holds a live selection
                    // clears it (so a stale multi-line highlight doesn't linger).
                    if (_activeTextGroup is not null &&
                        !(target is TextElement at && ReferenceEquals(at.SelectionGroup, _activeTextGroup)))
                    {
                        _activeTextGroup.Clear();
                        RepaintGroup(_activeTextGroup);
                        _activeTextGroup = null;
                    }

                    // Start pointer capture for text input drag selection. Not for a finger, which
                    // would then never scroll the page it landed on: touch selection starts from a
                    // long press (phase 4, GESTURES.md §2). In an overlay too: a field in a dialog
                    // left alone heard neither the moves outside it nor the release, and took the
                    // button for still down when the pointer came back, moving the caret to it.
                    bool textDrag = button.Button == 0 && !PointerContext.IsTouch
                        && target is TextInputElement { IsDragging: true } or TextAreaElement { IsDragging: true }
                            or TextElement { IsDragging: true };
                    if (textDrag && target is TextInputElement dragInput)
                        _textInputDragTarget = dragInput;
                    else if (textDrag && target is TextAreaElement dragArea)
                        _textAreaDragTarget = dragArea;
                    else if (textDrag && target is TextElement dragLabel)
                    {
                        if (dragLabel.SelectionGroup is { } grp && dragLabel.SelectionIndex >= 0)
                        {
                            // Group drag: the window drives selection across every label
                            // sharing this token, so the highlight and copy span lines.
                            _groupDragToken = grp;
                            _activeTextGroup = grp;
                            _groupDragX = dragLabel.Layout.AbsoluteContentBox.X + 2f;
                            _groupDragUnit = dragLabel.DragUnit;
                            _groupDragAnchorIndex = dragLabel.SelectionIndex;
                            _groupDragAnchorRange = dragLabel.DragAnchorRange;
                            // Shift keeps the existing anchor and moves only the loose end,
                            // so a click then a shift-click covers the span between them —
                            // and a drag from there carries on extending from the same anchor.
                            if (button.Modifiers.HasFlag(KeyModifiers.Shift) && grp.FocusIndex >= 0
                                && _groupDragUnit == SelectionUnit.Character)
                            {
                                grp.ExtendTo(dragLabel.SelectionIndex, dragLabel.CaretOffset);
                            }
                            else
                            {
                                // A double or triple press starts with its whole word or line
                                // already selected, which is the range the label worked out.
                                grp.Anchor(dragLabel.SelectionIndex, _groupDragAnchorRange.Start);
                                if (_groupDragUnit != SelectionUnit.Character)
                                    grp.ExtendTo(dragLabel.SelectionIndex, _groupDragAnchorRange.End);
                            }
                            RepaintGroup(grp);
                        }
                        else
                        {
                            _textElementDragTarget = dragLabel;
                        }
                        _selectionScroll = NearestScrollView(dragLabel);
                        TrackSelectionPointer(effectiveBtnPos);
                    }
                    if (textDrag) _dragTree = TopOf(target);

                    // Record potential drag source if the element (or ancestor) is draggable
                    // In an overlay too (a dialog's own drag and drop: its rows, chips, tiles).
                    // Not for a finger: a finger that moves scrolls, and drags only from a long press
                    // (docs/design/GESTURES.md §4).
                    if (button.Button == 0 && !PointerContext.IsTouch
                        && _textInputDragTarget is null && _textAreaDragTarget is null && _textElementDragTarget is null && _groupDragToken is null)
                    {
                        var draggable = FindDraggableAncestor(target);
                        if (draggable is not null)
                        {
                            _potentialDragSource = draggable;
                            _dragStartPos = pos;
                        }
                    }

                    // Right-click: show context menu. Allowed on overlay hits too so a
                    // text input inside a dialog gets its Cut/Copy/Paste menu; the menu
                    // is itself an overlay and stacks above the dialog.
                    if (button.Button == 2)
                        TryShowContextMenu(target, pos);
                }
                else
                {
                    // A finger's tap moves the focus its press would have moved, before the click, as a
                    // mouse's press does; a cancel, a slide or a gesture's claim drops the move.
                    if (_releaseOnPressed && !PointerContext.Cancelling) TakeTouchPressFocus(target);
                    else _touchPressFocus = null;
                    var (upEvt, clickEvt, dblClickEvt) = _pointerState.HandlePointerUp(target, effectiveBtnPos, button.Button, button.Modifiers);
                    DispatchRelease(upEvt, target);
                    TakePointerHold(upEvt, null, isOverlayHit ? overlayOffset : default);
                    if (clickEvt is not null)
                    {
                        EventDispatcher.Dispatch(clickEvt, target);
                        // A label's click is its check box's, as in a web page. The press focused it. One that followed a
                        // link in the label stopped there.
                        if (target.Labelled is CheckboxElement or RadioButtonElement or ToggleSwitchElement
                            && clickEvt is { Handled: false, StopPropagation: false })
                            EventDispatcher.Dispatch(new ClickEvent { Position = clickEvt.Position, Button = clickEvt.Button, Modifiers = clickEvt.Modifiers },
                                target.Labelled!);
                    }
                    if (dblClickEvt is not null)
                        EventDispatcher.Dispatch(dblClickEvt, target);
                }
                break;
            }

            case InputEvent.TouchInput touch:
                HandleTouch(touch);
                break;

            case InputEvent.PenInput pen:
                HandlePen(pen);
                break;

            case InputEvent.PointerLeftWindowInput:
            {
                // Out of the window, the pointer is over nothing of ours: leave the hover
                // chain as a move onto empty space would, or a button at the edge (or a web
                // page) keeps its hover state until the pointer comes back. Not while a press
                // holds the pointer — the platform keeps sending that element moves outside.
                if (_pointerCaptureTarget is not null || _isDragging || _autoScrollTarget is not null) break;
                MoveHoverTo(null, default, KeyModifiers.None);
                _cursorFollowsHover = false;
                SetScrollbarHover(null, default);
                _pointerOnTooltip = false;
                UpdateTooltipHover(null);
                break;
            }

            case InputEvent.MouseWheelInput wheel:
            {
                _fling = null;   // the wheel takes over from a finger's throw
                var pos = new Point(wheel.MouseX, wheel.MouseY);
                // Overlays first, as a press does: a wheel over a dialog or a popup list is
                // that overlay's, not the page's underneath it.
                var (overlayTarget, overlayOffset) = HitTestOverlays(pos);
                var target = overlayTarget ?? HitTester.HitTest(_root, pos);
                if (target is not null)
                {
                    var at = overlayTarget is not null
                        ? new Point(pos.X - overlayOffset.X, pos.Y - overlayOffset.Y)
                        : pos;
                    long now = Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();
                    var scroll = new ScrollEvent
                    {
                        Position = at, DeltaX = wheel.DeltaX, DeltaY = wheel.DeltaY, Modifiers = wheel.Modifiers,
                        Latched = _wheelGesture.LatchFor(target, now),
                    };
                    EventDispatcher.Dispatch(scroll, target);
                    _wheelGesture.Dispatched(scroll, now);
                }
                break;
            }

            case InputEvent.KeyInput key:
            {
                // Any key that means something on its own is the keyboard taking over, as a
                // browser's :focus-visible has it: the focus shows its ring from now on, wherever
                // a handler moves it — an arrow through a tab strip, not only Tab.
                if (key.IsDown && IsKeyboardUse(key))
                    _focusFromKeyboard = true;
                // A key while a press holds the reader's focus move: the move is told first, so the
                // key's own focus move, if it makes one, is told as any key's is.
                if (key.IsDown && _a11yPressHold >= 0 && !IsModifierKey(key.KeyCode))
                    EndA11yPressHold();

                // F12 cycles DevTools: enabled → enabled + continuous redraw → disabled
                if (key.IsDown && key.KeyCode == KeyCode.F12 && Application.DevToolsHotkeysEnabled)
                {
                    if (!_devTools.IsEnabled)
                    {
                        _devTools.IsEnabled = true;
                    }
                    else if (!_devTools.ContinuousRedraw)
                    {
                        _devTools.ContinuousRedraw = true;
                    }
                    else
                    {
                        _devTools.IsEnabled = false;
                        _devTools.ContinuousRedraw = false;
                        _devTools.HoveredElement = null;
                    }
                    _devTools.ShowBoundingBoxes = _devTools.IsEnabled;
                    // The HUD and the boxes come or go: the window's own drawing, which no
                    // element marks.
                    _root.MarkPaintDirty();
                    break;
                }

                // Trace recording is a developer surface like the HUD, so the same
                // switch governs it. The HULTUI_TRACE environment variable still
                // works either way, which is what benchmark automation uses.
                if (key.IsDown && key.KeyCode == KeyCode.F11 && Application.DevToolsHotkeysEnabled)
                {
                    if (!Tracer.IsRecording)
                    {
                        Tracer.StartRecording();
                        // Same graphics stamp the env-driven path gets at startup.
                        if (PlatformWindow.DescribeGraphics() is { } gfx)
                            Tracer.Annotate("Graphics", gfx);
                    }
                    else
                        Tracer.StopRecording(FrameTracer.DefaultPath);
                }

                // Alt held shows the mnemonics of buttons and check boxes, as a menu bar's titles; AltGr,
                // which types, does not (the test MenuBar.HandleKey makes).
                if (key.KeyCode is KeyCode.AltLeft or KeyCode.AltRight)
                {
                    if (!key.IsDown) SetMnemonicCues(false);
                    else if ((key.KeyCode == KeyCode.AltLeft || key.ModifierKeys == ModifierKeys.None)
                        && (key.ModifierKeys & ModifierKeys.AltGr) == 0)
                        SetMnemonicCues(true);
                }

                // Escape (or Back) puts back what a click picked up, and does nothing else.
                if (key.IsDown && key.KeyCode is KeyCode.Escape or KeyCode.Back && CancelPointerHold()) break;

                // Escape closes an open tooltip and nothing else: a dialog or a menu under it takes
                // the next one (WCAG 1.4.13, dismissible).
                if (key.IsDown && key.KeyCode == KeyCode.Escape && DismissTooltip()) break;

                // The window's own keys first, whatever holds the keyboard (PreviewKeyDown). A key
                // it ends goes nowhere else, and the text it would type is held back from the text
                // input that follows it.
                if (key.IsDown)
                {
                    _previewStoppedText = null;
                    if (PreviewKeyDown is { } preview)
                    {
                        var previewEvent = NewKeyDown(key, KeyTarget());
                        preview(previewEvent);
                        if (previewEvent.StopPropagation)
                        {
                            _previewStoppedText = key.Text;
                            break;
                        }
                    }
                }

                // Back with a context menu open closes the menu, as Escape does, before an app's
                // handler (a page's history) could take it under the menu.
                if (key.IsDown && key.KeyCode == KeyCode.Back && _contextMenuElement is not null)
                {
                    HandleMenuKey(key with { KeyCode = KeyCode.Escape, Text = null });
                    break;
                }

                // An open context menu takes its keys (HandleMenuKey) without taking the focus.
                if (key.IsDown && _contextMenuElement is not null && HandleMenuKey(key)) break;

                // Back (docs/design/ANDROID-PLATFORM.md §4): the app's handlers first, as any key;
                // then what Escape would do where the keyboard is (close a dialog, a popover, a
                // dropdown, leave full screen); and when Escape found nothing to do either, the
                // system's own back, which on Android moves the app to the background.
                if (key.IsDown && key.KeyCode == KeyCode.Back)
                {
                    var backTarget = KeyTarget();
                    var back = NewKeyDown(key, backTarget);
                    EventDispatcher.Dispatch(back, backTarget);
                    if (back.StopPropagation || back.Handled) break;

                    int overlaysBefore = _overlays.Count;
                    var escape = NewKeyDown(key with { KeyCode = KeyCode.Escape, ScanCode = 0, Text = null }, backTarget);
                    EventDispatcher.Dispatch(escape, backTarget);
                    if (escape.StopPropagation || escape.Handled || _overlays.Count < overlaysBefore) break;

                    _keyUnused = true;
                    Application.SystemBack?.Invoke();
                    break;
                }

                // Tab / Shift+Tab focus traversal. Dispatch the key to the focused
                // element first so an app can observe or intercept Tab; a handler
                // that sets StopPropagation cancels the default traversal (mirrors a
                // browser's preventDefault on a Tab keydown). Without this the key
                // never reached KeyDown handlers at all, so app-level Tab bindings
                // were silently dead. Only a plain Tab or Shift+Tab traverses, as in a
                // browser: Ctrl+Tab, Alt+Tab and Super+Tab are the app's or the desktop's,
                // and one that nothing took does nothing.
                if (key.IsDown && key.KeyCode == KeyCode.Tab)
                {
                    var tabTarget = KeyTarget();
                    var tabEvent = NewKeyDown(key, tabTarget);
                    EventDispatcher.Dispatch(tabEvent, tabTarget);
                    if (tabEvent.StopPropagation)
                        break;

                    // A host's own controls come after the last element (SendInput): no wrap there.
                    bool moved = (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0
                        && MoveFocus(forward: !key.Modifiers.HasFlag(KeyModifiers.Shift), wrap: !_fromHost);
                    _keyUnused = !moved && !tabEvent.Handled;
                    break;
                }

                // OK on a D-pad, on a field whose keyboard is not open: the keyboard comes up, and the
                // field does not take it as its Enter (which would submit the form).
                if (key.IsDown && OpensKeyboardOnEnter(key)) break;

                var target = KeyTarget();
                bool copied = false;
                // Ctrl/Cmd+C over a grouped label copies the whole cross-label selection
                // (the label's own handler skips grouped copy, so there's no double).
                // Keyed off the group holding the selection rather than off the focused
                // element: in a virtualized list the label the user pressed in may have been
                // recycled by the time they hit Ctrl+C, and the copy has to work anyway.
                // The text comes from the group's model, so it spans lines that were never
                // realized — copying 900 lines does not need 900 live labels.
                if (key.IsDown && key.KeyCode == KeyCode.C
                    && KeyChord.IsPrimaryHeld(key.Modifiers)
                    && _activeTextGroup is { HasSelection: true } copyGroup)
                {
                    var text = copyGroup.SelectedText;
                    if (text.Length > 0) Clipboard?.SetText(text);
                    copied = text.Length > 0;
                }
                if (key.IsDown)
                {
                    // Shift+navigation moves the loose end of a group selection, which
                    // changes the highlight on labels other than the focused one — so the
                    // whole realized group repaints, exactly as it does after a drag. The
                    // focused label's group, which no press need have made the active one:
                    // reached by Tab, its Ctrl+C copied nothing.
                    var group = GroupOf(target) ?? _activeTextGroup;
                    int before = group?.Version ?? 0;
                    var down = NewKeyDown(key, target);
                    EventDispatcher.Dispatch(down, target);
                    // A handler used the key and dropped what it types (KeyDownEvent.SuppressText).
                    if (down.TextSuppressed) _previewStoppedText = key.Text;
                    // Shift alone puts a group's loose end at the label's caret, which selects
                    // nothing: another group's selection stands.
                    if (group is not null && group.Version != before
                        && (group.HasSelection || ReferenceEquals(group, _activeTextGroup)))
                        GroupSelectionMoved(group);
                    // The Menu key and Shift+F10, when nothing took them: the context menu of the
                    // key's target, or of its nearest ancestor that has one; in a list, of the row
                    // the keyboard is on first.
                    bool acted;
                    if (!down.StopPropagation && !down.Handled && _contextMenuElement is null
                        && IsContextMenuKey(down) && target is not null)
                        acted = OpenContextMenu(target);
                    // A D-pad's arrow that nothing used moves the focus (docs/design/DPAD-FOCUS.md).
                    else if (_arrowKeysMoveFocus && !down.StopPropagation && !down.Handled
                        && _contextMenuElement is null && ArrowDirection(key) is { } direction)
                        acted = MoveFocusInDirection(direction);
                    else acted = ScrollByUnusedKey(down, target);
                    _keyUnused = !acted && !copied && !down.Handled && !down.StopPropagation
                        && !down.UsedUnmarked && !down.TextSuppressed;
                }
                else
                {
                    EventDispatcher.Dispatch(
                        new KeyUpEvent { Key = key.KeyCode, Modifiers = key.Modifiers, ScanCode = key.ScanCode },
                        target);
                }
                break;
            }

            case InputEvent.TextInputInput textInput:
            {
                // Text committed: whatever the input method composed is done.
                _composing = false;
                // The text of a key PreviewKeyDown ended: not typed. Only the input right behind
                // the key, and only the same text (an IME's commit is not the key's).
                if (_previewStoppedText is { } stopped)
                {
                    _previewStoppedText = null;
                    if (stopped == textInput.Text) break;
                }
                // Text no key brought (the WinForms host's AltGr keys, text that came late) is the
                // open menu's, as a typed character; it never reaches the element under the menu.
                if (_contextMenuElement is not null)
                {
                    char typed = ContextMenuElement.TypedChar(textInput.Text);
                    if (typed != '\0')
                        DeepestContextMenu!.HandleTypedKey(typed, alt: false, Application.Platform.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                    ShowMenuMnemonics();
                    break;
                }
                var target = KeyTarget();
                EventDispatcher.Dispatch(new TextInputEvent { Text = textInput.Text }, target);
                NoteTypedIntoSyncTarget(target);
                break;
            }

            case InputEvent.InputMethodEditInput edit:
                HandleInputMethodEdit(edit);
                break;

            case InputEvent.TextEditingInput editInput:
            {
                // An empty edit is a commit or a cancel.
                _composing = editInput.Text.Length > 0;
                // A composition under an open menu: the menu has the keys, so the field does not.
                if (_contextMenuElement is not null) break;
                var target = KeyTarget();
                EventDispatcher.Dispatch(new TextEditingEvent
                {
                    Text = editInput.Text,
                    SegmentStart = editInput.SegmentStart,
                    SegmentLength = editInput.SegmentLength,
                }, target);
                break;
            }

            // ──── OS-level drag & drop ────
            case InputEvent.DropBeginInput begin:
            {
                _isExternalDrag = true;
                _isDragging = true;
                _dragData = new DragData { NativeData = begin.NativeData };
                _dragHoveredElement = null;
                _dragAccepted = false;
                _dragModifiers = KeyModifiers.None;
                break;
            }

            case InputEvent.DropPositionInput dropPos:
            {
                if (!_isExternalDrag) break;
                var pos = new Point(dropPos.X, dropPos.Y);
                UpdateDragHover(pos, dropPos.Modifiers);
                if (dropPos.Feedback is { } feedback) feedback.Accepted = _dragAccepted;
                break;
            }

            case InputEvent.DropFileInput dropFile:
            {
                if (_dragData is not null)
                    _dragData.Files.Add(dropFile.Path);
                break;
            }

            case InputEvent.DropTextInput dropText:
            {
                if (_dragData is not null)
                    _dragData.Text = dropText.Text;
                break;
            }

            case InputEvent.DropCompleteInput complete:
            {
                bool dropped = EndExternalDrag(complete.Modifiers);
                if (complete.Feedback is { } feedback) feedback.Accepted = dropped;
                break;
            }

            case InputEvent.DropCancelInput:
            {
                if (_isExternalDrag) CancelExternalDrag();
                break;
            }
        }

        // The press that holds the reader's focus move let go, its release and its click handled (by
        // whichever path above took them): the move is told now, at the end of this input's frame, after
        // what the click changed.
        if (_a11yPressHold >= 0 && evt is InputEvent.MouseButtonInput { IsDown: false } released
            && released.Button == _a11yPressHold)
            EndA11yPressHold();

        // The input safety net. An app handler may change what is drawn without marking
        // anything dirty (the imperative-mutation convention; HULTUI002 catches the common
        // miss), so an input that ran one gets a frame. Every input follows the same rule: a
        // key-up, a wheel notch that scrolls nothing or a press on static content used to
        // force a frame as well, whatever it changed — the up frame was 42–46 % of a key
        // press's frame time in Junction and Vesper Commander. Nothing else needs the net:
        // the framework's own handlers (owned, OnOwn) and passive ones (OnPassive) mark what
        // they change, as do interaction styles, scrolling, overlays and capture drags. What
        // counts as "a handler ran" is an ordinary handler for an event this input
        // dispatched (the key, the press and its focus and blur, the click, the drag's
        // enter, over and leave) on that event's path. The rest of the conditions are the
        // window's own drawing: a hover change that is drawn with no mark of its own, the drag
        // ghost (while a drag runs and on the input that ends it) and the focus ring, which
        // moves with the focus and shows or hides as the keyboard takes over or the pointer does.
        // A hover change mostly asks for its frame itself, as after the settle (SettleHover): a
        // hover or pressed look marks its element (InteractionStyles), a scrollbar its bar, a
        // tooltip opens an overlay, an owned enter or leave handler marks what it changes, and an
        // app's runs as a handler above. Only two things draw from the hover with nothing marked:
        // a list's tint under the row the pointer is on (VirtualListElement.HoverHighlight,
        // counted by DrawnHoverChanges) and the DevTools inspector, which draws the hovered
        // element's box — on a change only: a render per move while it is open just spins the
        // FPS counter. Every hover change drew a frame: a sweep of the pointer down Junction's
        // diff drew 42 for 52 moves, the same pixels each time (plan 17 round 13).
        if (EventDispatcher.HandlerInvocationCount != handlersBefore     // a handler ran — may have mutated silently
            || (!ReferenceEquals(_lastHoveredElement, hoveredBefore)     // the hover moved, onto or off something
                && (_pointerState.DrawnHoverChanges != drawnHoverBefore  //   drawn from it: a list's row tint
                    || _devTools.IsEnabled))                             //   or the inspector's box
            || _isDragging || draggingBefore                             // drag ghost follows the cursor, or goes
            || !ReferenceEquals(_focusManager.FocusedElement, focusedBefore)
            || (_focusFromKeyboard != keyboardBefore && _focusManager.FocusedElement is not null))
        {
            _root.MarkPaintDirty();
        }

        // The hovered element may have gone (a build while a press held the pointer that this input
        // let go of, an overlay this input closed). With nothing marked the window shows the tree as
        // it is laid out, so hover is settled now (SettleHover), and that asks for a frame only for
        // what it draws: a list's tint, an app's enter or leave handler, the inspector. Otherwise the
        // end of the frame this input has marked settles it, against the tree that frame draws. The
        // release asked for a frame every time: a right click in Vesper Commander, whose mark rebuilt
        // the rows under the held button, drew its release as the same pixels 6 times of 6 (plan 17
        // round 15).
        if (_hoverMayBeStale && !PointerHeld)
        {
            if (_lastHoveredElement is { } hovered && !IsShownInWindow(hovered))
            {
                if (ShowsTreeAsLaidOut()) SettleHover();
                else _root.MarkPaintDirty();
            }
            else _hoverMayBeStale = false;
        }

        // Content scrolled under the pointer while a press held it (a drag, a selection's edge scroll, the
        // autoscroll, a press that scrolled what it selected into view): hover follows it at the release
        // (FollowScrollWithHover). With nothing marked, now, asking for a frame only when that changes
        // something drawn (the tint, a handler, the inspector, as SettleHover); otherwise in the frame
        // this input has marked, before it draws. It asked for a frame every time: a click on a request
        // in Meridian's map, which scrolls the row into view under the held button, drew its release
        // as the same pixels 9 times of 10 (plan 17 round 15).
        if (evt is InputEvent.MouseButtonInput { IsDown: false } && !PointerHeld && _lastHoveredElement is not null
            && _contentMovesFollowed != ScrollViewElement.ContentMoves)
        {
            if (!ShowsTreeAsLaidOut()) _root.MarkPaintDirty();
            else
            {
                int drawn = _pointerState.DrawnHoverChanges;
                if (FollowScrollWithHover() || _pointerState.DrawnHoverChanges != drawn || _devTools.IsEnabled)
                    _root.MarkPaintDirty();
            }
        }
    }

    /// <summary>Whether a press holds the pointer: a button is down (a press, a capture, a drag, a
    /// selection, a scrollbar thumb, an autoscroll), or an OS drag is over the window.</summary>
    private bool PointerHeld => _buttonsDown != 0 || _isDragging || _pointerHold is not null;

    /// <summary>After a release: the element that asks to hold the pointer past it
    /// (<see cref="PointerUpEvent.HoldPointer"/>) captures it, and one that held it already keeps it for
    /// as long as it says (the release of another button).</summary>
    private void TakePointerHold(PointerUpEvent up, Element? holder, Point offset)
    {
        if (up.Holder is { } asked) (_pointerCaptureTarget, _pointerHold, _pointerCaptureOffset) = (asked, up.Holding, offset);
        else if (_pointerHold is { } holding)
        {
            if (holder is not null && holding()) _pointerCaptureTarget = holder;
            else _pointerHold = null;
        }
    }

    /// <summary>Whether an element holds the pointer past its release. One that has let go by itself (a
    /// key moved its edge, or it left the window) loses the capture here.</summary>
    private bool HoldsPointer()
    {
        if (_pointerHold is not { } holding) return false;
        if (_pointerCaptureTarget is not null && holding()) return true;
        _pointerHold = null;
        _pointerCaptureTarget = null;
        return false;
    }

    /// <summary>Takes the pointer back from the element that holds it past its release, as the system
    /// taking a press does: a <see cref="PointerCancelEvent"/>, on which it undoes what it began. False
    /// when none held it.</summary>
    private bool CancelPointerHold()
    {
        if (!HoldsPointer()) return false;
        var holder = _pointerCaptureTarget!;
        _pointerHold = null;
        _pointerCaptureTarget = null;
        _pointerState.CancelPress();
        EventDispatcher.Dispatch(new PointerCancelEvent
        {
            Position = new Point(_pointerAt.X - _pointerCaptureOffset.X, _pointerAt.Y - _pointerCaptureOffset.Y),
            Modifiers = _pointerModifiers,
        }, holder);
        // Hover stood still meanwhile; it catches up with the pointer once what was put back is laid out.
        RequestPostFrameCallback(() =>
        {
            if (!PointerHeld && _pointerCaptureTarget is null && _lastHoveredElement is not null)
                HoverAt(_pointerAt, _pointerModifiers);
        });
        return true;
    }

    /// <summary>Where the pointer is, its modifiers and its buttons, from every pointer input, before
    /// anything (the DevTools picker) can swallow it.</summary>
    private void NotePointer(InputEvent evt)
    {
        switch (evt)
        {
            case InputEvent.MouseMoveInput move:
                _pointerAt = new Point(move.X, move.Y);
                _pointerModifiers = move.Modifiers;
                break;
            case InputEvent.MouseButtonInput button:
                _pointerAt = new Point(button.X, button.Y);
                _pointerModifiers = button.Modifiers;
                int bit = 1 << (button.Button & 31);
                _buttonsDown = button.IsDown ? _buttonsDown | bit : _buttonsDown & ~bit;
                break;
            case InputEvent.MouseWheelInput wheel:
                _pointerAt = new Point(wheel.MouseX, wheel.MouseY);
                _pointerModifiers = wheel.Modifiers;
                break;
        }
    }
}
