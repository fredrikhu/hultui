using HultUI.Core.Elements;
using HultUI.Core.Primitives;

namespace HultUI.Core.Events;

/// <summary>
/// Tracks pointer state for enter/leave detection and click synthesis.
/// </summary>
/// <param name="timeProvider">
/// Clock used for double-click timing. Defaults to the system clock; headless
/// testing injects a manually advanced provider so click timing is deterministic.
/// </param>
public sealed class PointerState(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private Element? _hoveredElement;
    private Element? _pressedElement;
    private bool _pressedEnabled;
    private int _pressedButton;
    private Point _pressedPosition;
    private Point _lastPosition;
    private DateTime _lastClickTime;
    private Point _lastClickPosition;
    private int _clickCount;

    private const double DoubleClickMaxMs = 400;
    private const float DoubleClickMaxDistance = 5f;

    /// <summary>How far a finger may move between press and release and still tap, in layout
    /// units: Android's touch slop (8 dp).</summary>
    internal const float TouchSlop = 8f;

    /// <summary>Whether a finger that pressed at <paramref name="press"/> and lifted at
    /// <paramref name="release"/> tapped: within the touch slop, as a click needs. For a control that
    /// acts on a tap at its release, where a click handler would cost it a handler of its own.</summary>
    internal static bool WithinTouchSlop(Point press, Point release) => Distance(press, release) <= TouchSlop;
    private const double DoubleTapMaxMs = 300;
    private const float DoubleTapMaxDistance = 32f;
    /// <summary>A pen's double tap: the mouse's time, and a reach between a mouse's and a finger's. The
    /// tip comes down in the air's own time, and never twice on one spot.</summary>
    private const float DoublePenTapMaxDistance = 16f;

    public Element? HoveredElement => _hoveredElement;

    /// <summary>The element the press in progress landed on; null with no press.</summary>
    internal Element? PressedElement => _pressedElement;

    /// <summary>Whether the press in progress landed on an element that took input then.</summary>
    internal bool PressedEnabled => _pressedElement is not null && _pressedEnabled;

    /// <summary>How many times the hover of an element its parent draws hover for (a list's tint
    /// under the row, <see cref="Element.DrawsChildHover"/>) has changed. Such an element's look
    /// changes with no mark of its own, where a hover style marks the element it restyles: the
    /// window reads this to know whether a hover it moved with no input has a frame to draw.</summary>
    internal int DrawnHoverChanges { get; private set; }

    private void HoverChanged(Element element)
    {
        if (element.Parent is { DrawsChildHover: true }) DrawnHoverChanges++;
    }

    /// <summary>
    /// Update the hovered element based on pointer position.
    /// Dispatches PointerEnter/PointerLeave events following mouseenter/mouseleave
    /// semantics: moving between an element and its descendants does NOT fire
    /// leave on the ancestor.
    /// </summary>
    public void UpdateHover(Element? newHovered, Point position, KeyModifiers modifiers)
    {
        _lastPosition = position;

        if (ReferenceEquals(_hoveredElement, newHovered))
            return;

        var oldHovered = _hoveredElement;
        _hoveredElement = newHovered;

        // Find the common ancestor to avoid firing leave/enter on shared ancestors
        var commonAncestor = FindCommonAncestor(oldHovered, newHovered);

        // Fire PointerLeave on elements that lost the pointer (old → common ancestor, exclusive).
        // Each event is made for the first element that listens and shared up the chain, as it
        // always was; a chain with no listener makes none. Hover styles (SetInteractionHovered)
        // need no event, and the pair was 112 bytes on every hover change, listened to or not.
        // Whether an element listens is asked as the walk reaches it, which is when its
        // handlers were looked up before: one a handler further down adds is still heard.
        PointerLeaveEvent? leaveEvt = null;
        for (var el = oldHovered; el is not null && !ReferenceEquals(el, commonAncestor); el = el.Parent)
        {
            el.SetInteractionHovered(false);
            HoverChanged(el);
            if (el.HasEventHandler<PointerLeaveEvent>())
                EventDispatcher.DispatchDirect(leaveEvt ??= new PointerLeaveEvent { Position = position, Modifiers = modifiers }, el);
        }

        // Fire PointerEnter on elements that gained the pointer (new → common ancestor, exclusive)
        PointerEnterEvent? enterEvt = null;
        for (var el = newHovered; el is not null && !ReferenceEquals(el, commonAncestor); el = el.Parent)
        {
            el.SetInteractionHovered(true);
            HoverChanged(el);
            if (el.HasEventHandler<PointerEnterEvent>())
                EventDispatcher.DispatchDirect(enterEvt ??= new PointerEnterEvent { Position = position, Modifiers = modifiers }, el);
        }
    }

    /// <summary>
    /// The hovered element has left the window (a build removed it, or its overlay closed): its
    /// part of the hover chain, from it up to the top of what went, gets PointerLeave, and hover
    /// rests on <paramref name="survivor"/>, the deepest element of the old chain still shown,
    /// which never lost the pointer and keeps its hover. The next <see cref="UpdateHover"/> goes
    /// on from there. Going on from the removed element instead finds no ancestor in common with
    /// anything shown: the surviving part of the chain was entered a second time and never left.
    /// <para>The leave is not a drawn hover change (<see cref="DrawnHoverChanges"/>): a list's tint
    /// under a removed row went with the row, and the frame that showed the build drew without
    /// it. Counted, it drew that frame's pixels again: Meridian, a key switching tabs with the
    /// pointer resting on the map list, two frames a switch (plan 17 round 14).</para>
    /// </summary>
    internal void LeaveRemoved(Element? survivor, Point position, KeyModifiers modifiers)
    {
        PointerLeaveEvent? leaveEvt = null;
        for (var el = _hoveredElement; el is not null && !ReferenceEquals(el, survivor); el = el.Parent)
        {
            el.SetInteractionHovered(false);
            if (el.HasEventHandler<PointerLeaveEvent>())
                EventDispatcher.DispatchDirect(leaveEvt ??= new PointerLeaveEvent { Position = position, Modifiers = modifiers }, el);
        }
        _hoveredElement = survivor;
    }

    private static Element? FindCommonAncestor(Element? a, Element? b)
    {
        if (a is null || b is null) return null;

        // Bring the deeper of the two up to the other's depth, then step both up together
        // until they meet. Two elements in different trees (one of them since removed) reach
        // null together and share nothing. A set of a's ancestors, which this used to build,
        // was ~350 bytes on every hover change.
        int depthA = Depth(a), depthB = Depth(b);
        for (; depthA > depthB; depthA--) a = a!.Parent;
        for (; depthB > depthA; depthB--) b = b!.Parent;

        while (a is not null && !ReferenceEquals(a, b))
        {
            a = a.Parent;
            b = b!.Parent;
        }
        return a;
    }

    private static int Depth(Element element)
    {
        int depth = 0;
        for (var el = element.Parent; el is not null; el = el.Parent)
            depth++;
        return depth;
    }

    /// <summary>
    /// Handle a pointer down event. Returns the event for dispatching.
    /// </summary>
    public PointerDownEvent HandlePointerDown(Element target, Point position, int button, KeyModifiers modifiers)
    {
        ClearPressedChain(); // defensive: drop any stale press (e.g. a press consumed by a drag)
        _pressedElement = target;
        _pressedEnabled = target.IsEffectivelyEnabled;
        _pressedButton = button;
        _pressedPosition = position;

        // :active-style press applies to the target and its ancestors.
        for (var el = target; el is not null; el = el.Parent)
            el.SetInteractionPressed(true);

        // The run of repeated clicks is counted here, on the press, not on the release that
        // synthesizes the click. A double-click gesture that only resolves on release cannot
        // be dragged: by the time the word is selected the button is already up. Counting on
        // the press lets the second press select the word and the motion after it keep
        // extending — and it is what the platforms do (Win32 measures the double-click
        // interval between successive button-downs).
        if (button == PointerEvent.LeftButton)
        {
            var now = _time.GetUtcNow().UtcDateTime;
            // A finger's double tap: Android's timing and reach (300 ms, 32 DIP) against the
            // mouse's 400 ms and 5 units, which no finger lands twice inside.
            bool touch = PointerContext.IsTouch;
            bool continuesRun = (now - _lastClickTime).TotalMilliseconds < (touch ? DoubleTapMaxMs : DoubleClickMaxMs)
                && Distance(position, _lastClickPosition) < (touch ? DoubleTapMaxDistance
                    : PointerContext.Type == PointerType.Pen ? DoublePenTapMaxDistance : DoubleClickMaxDistance);
            _clickCount = continuesRun ? _clickCount + 1 : 1;
            _lastClickTime = now;
            _lastClickPosition = position;
        }

        return new PointerDownEvent
        {
            Position = position,
            Button = button,
            Modifiers = modifiers,
            ClickCount = button == PointerEvent.LeftButton ? _clickCount : 1
        };
    }

    /// <summary>
    /// Handle a pointer up event. Returns the up event and optionally a click/double-click event.
    /// </summary>
    public (PointerUpEvent upEvent, ClickEvent? clickEvent, DoubleClickEvent? doubleClickEvent) HandlePointerUp(
        Element target, Point position, int button, KeyModifiers modifiers)
    {
        ClearPressedChain();

        var upEvent = new PointerUpEvent
        {
            Position = position,
            Button = button,
            Modifiers = modifiers
        };

        ClickEvent? clickEvent = null;
        DoubleClickEvent? doubleClickEvent = null;

        // Synthesize click if released on the same element that was pressed.
        // A retained-mode rebuild between down and up (e.g. selecting a row
        // MarkDirty()s and re-realizes VirtualList rows with fresh identities)
        // detaches the pressed element, so identity no longer matches even
        // though the pointer never left the spot. Fall back to: the pressed
        // element was removed from the tree (Parent is null) and the pointer
        // stayed put — treat it as a click on whatever now sits under it.
        bool sameTarget = ReferenceEquals(target, _pressedElement);
        bool pressedRecycled = !sameTarget
            && _pressedElement is { Parent: null }
            && Distance(position, _pressedPosition) < (PointerContext.Type == PointerType.Pen ? TouchSlop : DoubleClickMaxDistance);
        // Only the primary button synthesizes a click. Every other toolkit draws the line
        // here — the DOM gives the middle and right buttons `auxclick`, not `click` — and so
        // does most of this one already: Calendar, ContextMenu, DatePicker, Dropdown and
        // TextArea each open with `if (evt.Button != 0) return`, one control at a time.
        //
        // What made it worth doing centrally: `OnClick` takes no button, so every handler in
        // every app reads as "when this is activated" and fired on a middle click too. That
        // was harmless while nobody pressed the middle button over a list, and stopped being
        // harmless the moment middle-drag became the way to scroll one — a press that never
        // left the autoscroll's dead zone staged the diff line under the pointer.
        //
        // The button is still on PointerDown and PointerUp, which is where a handler that
        // really wants the middle or right button belongs (Vesper closes a tab from there).
        // A finger's tap is a click only within the touch slop of its press: a finger that slid
        // was doing something else (docs/design/POINTER-IDENTITY.md §3). A cancelled press is no
        // click at all.
        bool withinSlop = !PointerContext.IsTouch || WithinTouchSlop(_pressedPosition, position);
        if (button == PointerEvent.LeftButton && button == _pressedButton && (sameTarget || pressedRecycled)
            && withinSlop && !PointerContext.Cancelling
            // Pressed while it was disabled, it is not clicked by the release once it is enabled.
            && (_pressedEnabled || !target.IsEffectivelyEnabled))
        {
            // The count was settled by the matching press; the release only reports it, so a
            // handler that acts on the press and one that acts on the click see the same run.
            clickEvent = new ClickEvent
            {
                Position = position,
                Button = button,
                Modifiers = modifiers,
                ClickCount = _clickCount
            };

            if (_clickCount == 2)
            {
                doubleClickEvent = new DoubleClickEvent
                {
                    Position = position,
                    Button = button,
                    Modifiers = modifiers
                };
            }
        }

        _pressedElement = null;
        return (upEvent, clickEvent, doubleClickEvent);
    }

    /// <summary>
    /// Forget the press in progress without synthesizing a click. For gestures the OS takes
    /// over mid-press — a native drag runs a modal loop and swallows the release — where the
    /// press would otherwise stay armed and its :active styling stuck on the row.
    /// </summary>
    public void CancelPress()
    {
        ClearPressedChain();
        _pressedElement = null;
    }

    /// <summary><see cref="CancelPress"/>, and the event that tells what the press was on.</summary>
    internal PointerCancelEvent TakeCancelledPress()
    {
        CancelPress();
        return new PointerCancelEvent { Position = _pressedPosition, Button = _pressedButton };
    }

    private void ClearPressedChain()
    {
        for (var el = _pressedElement; el is not null; el = el.Parent)
            el.SetInteractionPressed(false);
    }

    private static float Distance(Point a, Point b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>A finger's press that a control acts on at its tap, at the release: where it landed, in
/// the window, its place in a run of taps, and its modifiers. Values, not the press's event: that
/// holds the element the press last reached, which may be a page since rebuilt away.</summary>
internal readonly record struct TouchPress(Point At, int ClickCount, KeyModifiers Modifiers)
{
    public static TouchPress Of(PointerDownEvent press) => new(press.Position, press.ClickCount, press.Modifiers);

    /// <summary>Whether <paramref name="release"/> ends this press as a tap: a finger's, within the
    /// touch slop, as a click needs (<see cref="PointerState.WithinTouchSlop"/>).</summary>
    public bool IsTapBy(PointerUpEvent release) =>
        release.ActsAsTouch && PointerState.WithinTouchSlop(At, release.Position);
}
