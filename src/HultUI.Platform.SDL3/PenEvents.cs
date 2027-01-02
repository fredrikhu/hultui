using HultUI.Core.Events;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// SDL's pen events as <see cref="InputEvent.PenInput"/>s, for one window (docs/design/PEN.md).
///
/// <para>SDL takes one report from a tablet apart: an event for where the pen is, one for each axis that
/// changed, one for the tip. Passed on so, a stroke would get each point with the pressure of the point
/// before. They are put together again here: an event for the place, the tip or a button begins a report,
/// and the axes behind it in the queue belong to it. SDL pushes them in one go, so the head of the queue
/// says whether the report is whole.</para>
///
/// <para>On Windows the pen is read from the window's own messages (<see cref="WindowsPen"/>), and SDL's
/// events only say when: what was read waits here until the queue has come to them, so a pen and the
/// keyboard are heard in order.</para>
/// </summary>
internal sealed unsafe class PenEvents(EventTranslator translator)
{
    /// <summary>What the buttons on a pen's barrel click, each on its own, in the air too.</summary>
    internal enum BarrelUse
    {
        /// <summary>X11 and Wayland: the first the middle button and the second the right, as a tablet's
        /// driver counts them.</summary>
        MiddleThenRight,
        /// <summary>macOS and Android: the first the right button.</summary>
        RightThenMiddle,
    }

    /// <summary>What a pen last reported. SDL tells an axis only when it changes, whichever window the
    /// pen is over, so it is kept for them all.</summary>
    private sealed class Pen
    {
        public float X, Y, Pressure, TiltX, TiltY, Twist, TangentialPressure;
        public bool MeasuresPressure, IsInContact, IsEraser;
        public PenButtons Buttons;
        /// <summary>It was taken away with its tip down. SDL never let go of the tip, and does not say when
        /// it comes down the next time.</summary>
        public bool LostRelease;
    }

    private static readonly Dictionary<SDL_PenID, Pen> s_pens = [];

    internal BarrelUse Barrel { get; set; } =
        OperatingSystem.IsLinux() || OperatingSystem.IsFreeBSD() ? BarrelUse.MiddleThenRight : BarrelUse.RightThenMiddle;

    /// <summary>The degrees in one of SDL's units of tilt. Not 1 on X11 (<see cref="X11Pen.TiltRange"/>).</summary>
    internal float TiltUnit { get; set; } = 1f;

    // The report being put together, and which of its axes have come.
    private Pen? _report;
    private SDL_PenID _reportPen;
    private PenPhase _reportPhase;
    private int _reportButton;
    private uint _reportAxes;

    /// <summary>The pen this window last heard from, until it left. 0 for none.</summary>
    private SDL_PenID _near;

    /// <summary>What was read from Windows, of every window, in the order it came.</summary>
    private static readonly Queue<(PenEvents Of, PenPhase Phase, float X, float Y, PenState State, int Button)> s_read = [];
    /// <summary>Not null once the pen is read from Windows.</summary>
    private MouseBesideAPen? _mouse;

    /// <summary>The pen is what the returned one is told, and no longer SDL's events.</summary>
    public WindowsPenTracker ReadFromWindows(MouseBesideAPen? mouse = null)
    {
        _mouse = mouse ?? new MouseBesideAPen();
        return new WindowsPenTracker((phase, x, y, state, button) => s_read.Enqueue((this, phase, x, y, state, button)));
    }

    /// <summary>Passes on what was read from Windows. Once more when SDL's queue is empty: a move of less
    /// than SDL tells has no event of its own.</summary>
    public static void SendRead()
    {
        while (s_read.TryDequeue(out var pen)) pen.Of.SendRead(pen.Phase, pen.X, pen.Y, pen.State, pen.Button);
    }

    private void SendRead(PenPhase phase, float x, float y, PenState state, int button)
    {
        const long thePen = 1; // Windows numbers a pen anew each time it comes near
        _mouse?.PenDid(phase, x, y);
        if (translator.Window != null) translator.SendPen(thePen, phase, x, y, state, button);
    }

    /// <summary>Takes an event that is a pen's, or the mouse's that SDL made from one. False for any
    /// other, which then goes its own way, after what the pen did before it.</summary>
    public bool Take(SDL_Event* evt)
    {
        // SDL goes on making a mouse of the pen, which is how it keeps the cursor and the window under the
        // pointer (docs/design/PEN.md). The pen itself has been here already.
        if (IsPensMouse(evt)) return true;
        if (_mouse is { } mouse)
        {
            switch ((SDL_EventType)evt->type)
            {
                case >= SDL_EventType.SDL_EVENT_PEN_PROXIMITY_IN and <= SDL_EventType.SDL_EVENT_PEN_AXIS:
                    SendRead();
                    return true;
                case SDL_EventType.SDL_EVENT_MOUSE_MOTION:
                    return !mouse.Moved(evt->motion.x, evt->motion.y);
                case SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN:
                    mouse.Pressed();
                    return false;
                case SDL_EventType.SDL_EVENT_WINDOW_MOUSE_LEAVE:
                    return !mouse.Left();
                default:
                    return false;
            }
        }
        bool belongs = evt->type == (uint)SDL_EventType.SDL_EVENT_PEN_AXIS && IsOfTheReport(evt->paxis);
        if (!belongs) Send();

        switch ((SDL_EventType)evt->type)
        {
            case SDL_EventType.SDL_EVENT_PEN_MOTION:
                Begin(evt->pmotion.which, evt->pmotion.pen_state, evt->pmotion.x, evt->pmotion.y);
                break;

            case SDL_EventType.SDL_EVENT_PEN_DOWN:
            case SDL_EventType.SDL_EVENT_PEN_UP:
            {
                ref var touch = ref evt->ptouch;
                var pen = Begin(touch.which, touch.pen_state, touch.x, touch.y);
                pen.LostRelease = false;
                // SDL says so again when the pen is turned over, in the air too: no press or release.
                if ((bool)touch.down != pen.IsInContact) Tip(pen, touch.down);
                break;
            }

            case SDL_EventType.SDL_EVENT_PEN_BUTTON_DOWN:
            case SDL_EventType.SDL_EVENT_PEN_BUTTON_UP:
            {
                ref var button = ref evt->pbutton;
                Begin(button.which, button.pen_state, button.x, button.y);
                _reportPhase = button.down ? PenPhase.Down : PenPhase.Up;
                _reportButton = Presses(button.button, Barrel);
                break;
            }

            case SDL_EventType.SDL_EVENT_PEN_AXIS:
            {
                ref var axis = ref evt->paxis;
                // One with no place before it: the pen is held still and pressed harder.
                var pen = belongs ? _report! : Begin(axis.which, axis.pen_state, axis.x, axis.y);
                _reportAxes |= 1u << (int)axis.axis;
                SetAxis(pen, axis.axis, axis.value);
                if (pen is { LostRelease: true, IsInContact: false, Pressure: > 0 }) Tip(pen, down: true);
                break;
            }

            case SDL_EventType.SDL_EVENT_PEN_PROXIMITY_IN:
                return true;
            case SDL_EventType.SDL_EVENT_PEN_PROXIMITY_OUT:
                Leave(evt->pproximity.which);
                return true;
            default:
                return false;
        }

        if (!AnAxisFollows()) Send();
        return true;
    }

    private static bool IsPensMouse(SDL_Event* evt) => (SDL_EventType)evt->type switch
    {
        SDL_EventType.SDL_EVENT_MOUSE_MOTION => evt->motion.which == SDL_PEN_MOUSEID,
        SDL_EventType.SDL_EVENT_MOUSE_BUTTON_DOWN or SDL_EventType.SDL_EVENT_MOUSE_BUTTON_UP => evt->button.which == SDL_PEN_MOUSEID,
        _ => false,
    };

    private bool IsOfTheReport(in SDL_PenAxisEvent axis) =>
        _report is not null && axis.which == _reportPen && (_reportAxes & (1u << (int)axis.axis)) == 0;

    private Pen Begin(SDL_PenID id, SDL_PenInputFlags state, float x, float y)
    {
        if (!s_pens.TryGetValue(id, out var pen)) s_pens[id] = pen = new Pen();
        (pen.X, pen.Y) = (x, y);
        pen.IsEraser = (state & SDL_PenInputFlags.SDL_PEN_INPUT_ERASER_TIP) != 0;
        pen.Buttons = PenButtons.None;
        if ((state & SDL_PenInputFlags.SDL_PEN_INPUT_BUTTON_1) != 0) pen.Buttons |= PenButtons.Barrel;
        if ((state & SDL_PenInputFlags.SDL_PEN_INPUT_BUTTON_2) != 0) pen.Buttons |= PenButtons.SecondBarrel;
        if ((state & SDL_PenInputFlags.SDL_PEN_INPUT_BUTTON_3) != 0) pen.Buttons |= PenButtons.ThirdBarrel;

        _report = pen;
        _reportPen = id;
        _reportPhase = PenPhase.Move;
        _reportButton = PointerEvent.LeftButton;
        _reportAxes = 0;
        return pen;
    }

    /// <summary>The report at hand is the tip's coming down, or its lifting.</summary>
    private void Tip(Pen pen, bool down)
    {
        pen.IsInContact = down;
        _reportPhase = down ? PenPhase.Down : PenPhase.Up;
    }

    private static int Presses(byte button, BarrelUse use) => (button, use) switch
    {
        (1, BarrelUse.MiddleThenRight) or (2, BarrelUse.RightThenMiddle) => PointerEvent.MiddleButton,
        (1 or 2, _) => PointerEvent.RightButton,
        (3, _) => PointerEvent.BackButton,
        _ => PointerEvent.ForwardButton,
    };

    private void SetAxis(Pen pen, SDL_PenAxis axis, float value)
    {
        switch (axis)
        {
            case SDL_PenAxis.SDL_PEN_AXIS_PRESSURE:
                pen.Pressure = Math.Clamp(value, 0f, 1f);
                pen.MeasuresPressure = true;
                break;
            case SDL_PenAxis.SDL_PEN_AXIS_XTILT: pen.TiltX = value * TiltUnit; break;
            case SDL_PenAxis.SDL_PEN_AXIS_YTILT: pen.TiltY = value * TiltUnit; break;
            // Windows counts from 0 to 359 and the others from -180 to 180.
            case SDL_PenAxis.SDL_PEN_AXIS_ROTATION: pen.Twist = value < 0 ? value + 360f : value; break;
            // The wheel on an airbrush; the other is a pressure some pens measure on their barrel.
            case SDL_PenAxis.SDL_PEN_AXIS_SLIDER:
            case SDL_PenAxis.SDL_PEN_AXIS_TANGENTIAL_PRESSURE: pen.TangentialPressure = value; break;
        }
    }

    private void Send()
    {
        if (_report is not { } pen) return;
        _report = null;
        _near = _reportPen;
        translator.SendPen((long)(uint)_reportPen, _reportPhase, pen.X, pen.Y, new PenState
        {
            IsInContact = pen.IsInContact,
            // A pen in the air presses nothing, and one that cannot tell presses half, as on the web.
            Pressure = !pen.IsInContact ? 0f : pen.MeasuresPressure ? pen.Pressure : 0.5f,
            TiltX = pen.TiltX,
            TiltY = pen.TiltY,
            Twist = pen.Twist,
            TangentialPressure = pen.TangentialPressure,
            IsEraser = pen.IsEraser,
            Buttons = pen.Buttons,
        }, _reportButton);
    }

    private void Leave(SDL_PenID id)
    {
        if (s_pens.TryGetValue(id, out var pen) && pen.IsInContact) (pen.IsInContact, pen.LostRelease) = (false, true);
        if (_near != id || pen is null) return;
        _near = 0;
        translator.SendPen((long)(uint)id, PenPhase.Leave, pen.X, pen.Y, PenState.Hovering, PointerEvent.LeftButton);
    }

    /// <summary>Whether the next of SDL's events, but for the mouse's it makes of the pen, is an axis of the
    /// report at hand.</summary>
    private bool AnAxisFollows()
    {
        const int look = 6;
        var next = stackalloc SDL_Event[look];
        int found = SDL_PeepEvents(next, look, SDL_EventAction.SDL_PEEKEVENT,
            (uint)SDL_EventType.SDL_EVENT_FIRST, (uint)SDL_EventType.SDL_EVENT_LAST);
        for (int i = 0; i < found; i++)
            if (!IsPensMouse(&next[i]))
                return next[i].type == (uint)SDL_EventType.SDL_EVENT_PEN_AXIS && IsOfTheReport(next[i].paxis);
        return false;
    }
}
