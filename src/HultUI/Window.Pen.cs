using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI;

// Pens (docs/design/PEN.md). A pen is the pointer, as the mouse is: it goes through the mouse's own
// paths (hover, press, capture, click, focus, selection, drags), with its ID and its type stamped on
// every event they make and how it is held beside them (PointerContext). It differs from the mouse
// where a hand holding a tip over glass does: a tap may wobble, its hover ends when it is lifted away,
// it has one press at a time, and fingers that land while it presses are the palm. Where PenScrolls is
// on, its tip is a finger instead (Window.Touch.cs, Window.Gestures.cs), and it is the mouse in the air.
public sealed partial class Window
{
    /// <summary>The pen among the fingers, while it acts as one. No platform's finger has this number.</summary>
    private const long PenFinger = long.MinValue + 1;

    /// <summary>The first pen's pointer ID. Above every finger's, which count up from
    /// <see cref="FirstTouchPointerId"/> and start again.</summary>
    private const int FirstPenPointerId = 1 << 20;

    /// <summary>The pens seen, by the platform's number, in the order they came: the place is the ID.</summary>
    private readonly List<long> _pens = [];

    /// <summary>The pen last heard from, where it was and how it was held.</summary>
    private long _pen;
    private Point _penAt;
    private PenState _penState = PenState.Hovering;

    /// <summary>It is over the window or on it: what it does next moves on from <see cref="_penAt"/>.</summary>
    private bool _penIsNear;

    /// <summary>The button it holds down, where it went down, and whether that press is a finger's. -1 with
    /// none held.</summary>
    private int _penButton = -1;
    private Point _penDownAt;
    private bool _penIsFinger;

    /// <summary>
    /// Whether a pen scrolls: dragged over a list or a page it moves the content, as a finger does, and
    /// a long press opens the context menu or selects a word. Off, a pen is used as the mouse is: dragged
    /// over text it selects, over a scrollbar it moves the bar, and its barrel button opens the context
    /// menu. An element that captures the pointer on its press, as a drawing surface does, gets every move
    /// either way.
    /// <para>On by default on Android and iOS, where every app scrolls so, and off elsewhere.</para>
    /// </summary>
    public bool PenScrolls { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>A pen holds a button down: its tip, or one on its barrel.</summary>
    private bool PenPresses => _penButton >= 0;

    private int PenPointerId(long pen)
    {
        int at = _pens.IndexOf(pen);
        if (at < 0)
        {
            at = _pens.Count;
            _pens.Add(pen);
        }
        return FirstPenPointerId + at;
    }

    private void HandlePen(InputEvent.PenInput pen)
    {
        // A second pen waits for the first to let go: there is one pointer.
        if (PenPresses && pen.PenId != _pen) return;
        // Down again with no release heard (a host that lost the foreground): that press is over.
        if (pen.Phase == PenPhase.Down && pen.Button == _penButton)
            HandlePen(pen with { Phase = PenPhase.Cancel, State = PenState.Hovering });

        var at = new Point(pen.X, pen.Y);
        var phase = pen.Phase switch
        {
            // One press at a time. A barrel button squeezed in the middle of a stroke, which a hand does
            // without meaning to, would end the stroke as it came up; the handler sees it in PenState.
            PenPhase.Down when PenPresses => PenPhase.Move,
            PenPhase.Up when pen.Button != _penButton => PenPhase.Move,
            PenPhase.Leave when PenPresses => PenPhase.Cancel,
            PenPhase.Cancel when !PenPresses => PenPhase.Leave,
            var it => it,
        };
        // Neither says where the pen is: it was last seen here.
        if (phase is PenPhase.Leave or PenPhase.Cancel) at = _penAt;
        bool wasNear = _penIsNear && _pen == pen.PenId;
        var from = wasNear ? _penAt : at;
        _pen = pen.PenId;
        _penAt = at;
        _penState = pen.State;
        _penIsNear = phase is not (PenPhase.Leave or PenPhase.Cancel);

        if (phase == PenPhase.Down)
        {
            // The hand comes down before the tip does: what it began to scroll or press is called off.
            TakeFingersAway(pen.Modifiers);
            _penDownAt = at;
            _penIsFinger = PenScrolls && pen.Button == PointerEvent.LeftButton;
        }
        // In the air over a finger at work, the pen is not the pointer yet.
        else if (_primaryFinger != NoFinger && !PenPresses) return;

        if (_penIsFinger)
        {
            if (phase is PenPhase.Up or PenPhase.Cancel) _penIsFinger = false;
            if (phase is PenPhase.Down) _penButton = pen.Button;
            else if (phase is not PenPhase.Move) _penButton = -1;
            HandleTouch(new InputEvent.TouchInput(PenFinger, phase switch
            {
                PenPhase.Down => TouchPhase.Down,
                PenPhase.Move => TouchPhase.Move,
                PenPhase.Up => TouchPhase.Up,
                _ => TouchPhase.Cancel,
            }, at.X, at.Y, pen.Modifiers));
            return;
        }

        using var scope = PointerContext.EnterPen(PenPointerId(pen.PenId), pen.State, actsAsTouch: false,
            cancelling: phase == PenPhase.Cancel);
        switch (phase)
        {
            case PenPhase.Move:
                HandleInputEvent(new InputEvent.MouseMoveInput(at.X, at.Y, at.X - from.X, at.Y - from.Y, pen.Modifiers));
                break;

            case PenPhase.Down:
                _penButton = pen.Button;
                // A tablet that does not see the pen in the air, or a fast tap: nothing has hovered here yet.
                // Not for a press that places what an earlier tap picked up, which presses nothing it lands on.
                if ((!wasNear || from != at) && _pointerHold is null) HoverAt(at, pen.Modifiers);
                HandleInputEvent(new InputEvent.MouseButtonInput(at.X, at.Y, pen.Button, true, pen.Modifiers));
                break;

            case PenPhase.Up:
                ReleasePen(at, pen.Button, pen.Modifiers);
                break;

            case PenPhase.Cancel:
                ReleasePen(at, _penButton, pen.Modifiers);
                HandleInputEvent(new InputEvent.PointerLeftWindowInput());
                break;

            case PenPhase.Leave:
                // No sticky hover: a pen lifted away is over nothing.
                HandleInputEvent(new InputEvent.PointerLeftWindowInput());
                break;
        }
    }

    private void ReleasePen(Point at, int button, KeyModifiers modifiers)
    {
        _penButton = -1;
        // A tap that wobbled is the pressed element's, as a finger's is: a button's label and the padding
        // round it are two elements.
        _releaseOnPressed = Distance(at, _penDownAt) <= PointerState.TouchSlop;
        try
        {
            HandleInputEvent(new InputEvent.MouseButtonInput(at.X, at.Y, button, false, modifiers));
        }
        finally
        {
            _releaseOnPressed = false;
        }
    }

    /// <summary>Whether <paramref name="evt"/> is a mouse's and not for anyone, as a pen presses: a move would go to
    /// what the pen holds, and a line be drawn to the mouse. A mouse that presses is used in earnest, and takes the
    /// pointer from the pen.</summary>
    private bool IsMouseUnderAPen(InputEvent evt)
    {
        if (PointerContext.Type == PointerType.Pen) return false; // the pen's own, on the mouse's paths
        switch (evt)
        {
            case InputEvent.MouseMoveInput or InputEvent.MouseButtonInput { IsDown: false }:
                return true;
            case InputEvent.MouseButtonInput press:
                HandlePen(new InputEvent.PenInput(_pen, PenPhase.Cancel, _penAt.X, _penAt.Y, PenState.Hovering, press.Modifiers));
                return false;
            default:
                return false;
        }
    }

    /// <summary>A drag out to another app took the press, and its release with it.</summary>
    private void ForgetPenPress()
    {
        if (!_penIsFinger) _penButton = -1;
    }

    /// <summary>Cancels every finger on the window, as the system does when it takes them. What they do
    /// until they lift is heard no more.</summary>
    private void TakeFingersAway(KeyModifiers modifiers)
    {
        if (_fingers.Count == 0) return;
        // The primary one last: the others go to what holds its capture, which ends with it.
        foreach (long finger in _fingers.Keys.OrderBy(f => f == _primaryFinger).ToArray())
            HandleTouch(new InputEvent.TouchInput(finger, TouchPhase.Cancel, 0, 0, modifiers));
    }
}
