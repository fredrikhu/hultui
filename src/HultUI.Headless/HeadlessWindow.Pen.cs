using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI.Headless;

// ──── Pen driver ────
// One pen, as the platform reports it (docs/PEN.md, docs/design/PEN.md). Coordinates are layout units,
// as for the mouse, and nothing here advances virtual time. Whether the tip touches is the call's to
// say: a PenState passed in is what the pen measures besides.
public sealed partial class HeadlessWindow
{
    private const long ThePen = 1;
    private Point _penAt;
    private bool _penTouches;

    /// <summary>The pen moves to (<paramref name="x"/>, <paramref name="y"/>), in one step: over the
    /// window, or on it after <see cref="PenDown"/>. <paramref name="state"/> is how it is held there;
    /// left out, upright, and pressing 0.5 while the tip touches.</summary>
    public void PenMove(float x, float y, PenState? state = null, KeyModifiers modifiers = KeyModifiers.None) =>
        RaisePen(PenPhase.Move, x, y, state, MouseButton.Left, modifiers);

    /// <summary>The tip comes down at (<paramref name="x"/>, <paramref name="y"/>), without a hover before
    /// it: <see cref="PenMove"/> there first for a pen seen in the air. With another
    /// <paramref name="button"/>, one on the barrel is pressed, the pen in the air.</summary>
    public void PenDown(float x, float y, PenState? state = null, MouseButton button = MouseButton.Left,
        KeyModifiers modifiers = KeyModifiers.None)
    {
        if (button == MouseButton.Left) _penTouches = true;
        RaisePen(PenPhase.Down, x, y, state ?? Held(button), button, modifiers);
    }

    /// <summary>The tip lifts, or the barrel's <paramref name="button"/> is let go, where the pen last was.
    /// The pen is still over the window: <see cref="PenLeave"/> takes it away.</summary>
    public void PenUp(PenState? state = null, MouseButton button = MouseButton.Left, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (button == MouseButton.Left) _penTouches = false;
        RaisePen(PenPhase.Up, _penAt.X, _penAt.Y, state, button, modifiers);
    }

    /// <summary>The pen is lifted out of the tablet's reach, or moves out of the window.</summary>
    public void PenLeave(KeyModifiers modifiers = KeyModifiers.None)
    {
        _penTouches = false;
        RaisePen(PenPhase.Leave, _penAt.X, _penAt.Y, null, MouseButton.Left, modifiers);
    }

    /// <summary>The system takes the pen in the middle of a stroke: no release follows.</summary>
    public void PenCancel(KeyModifiers modifiers = KeyModifiers.None)
    {
        _penTouches = false;
        RaisePen(PenPhase.Cancel, _penAt.X, _penAt.Y, null, MouseButton.Left, modifiers);
    }

    /// <summary>The pen hovers over a point, touches it, lifts, and is taken away, with no virtual time
    /// between. With another <paramref name="button"/>, that one on the barrel is clicked in the air.</summary>
    public void PenTap(float x, float y, MouseButton button = MouseButton.Left, KeyModifiers modifiers = KeyModifiers.None)
    {
        PenMove(x, y, modifiers: modifiers);
        PenDown(x, y, button: button, modifiers: modifiers);
        PenUp(button: button, modifiers: modifiers);
        PenLeave(modifiers);
    }

    /// <summary>Taps the center of the element's laid-out bounds, as <see cref="Click(Element, MouseButton, KeyModifiers)"/>
    /// aims (resolved at call time — layout must have run).</summary>
    public void PenTap(Element element, MouseButton button = MouseButton.Left, KeyModifiers modifiers = KeyModifiers.None)
    {
        var center = CenterOf(element);
        PenTap(center.X, center.Y, button, modifiers);
    }

    private static PenState? Held(MouseButton button) => button switch
    {
        MouseButton.Left => null,
        MouseButton.Right => new PenState { Buttons = PenButtons.Barrel },
        _ => new PenState { Buttons = PenButtons.SecondBarrel },
    };

    private void RaisePen(PenPhase phase, float x, float y, PenState? state, MouseButton button, KeyModifiers modifiers)
    {
        _penAt = new Point(x, y);
        state = _penTouches
            ? (state ?? new PenState { Pressure = 0.5f }) with { IsInContact = true }
            : (state ?? PenState.Hovering) with { IsInContact = false, Pressure = 0 };
        _platform.RaiseInput(new InputEvent.PenInput(ThePen, phase, x, y, state, modifiers, (int)button));
    }
}
