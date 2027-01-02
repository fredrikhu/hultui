namespace HultUI.Core.Events;

/// <summary>
/// Which pointer the input being handled on this thread comes from (docs/design/POINTER-IDENTITY.md).
/// The window enters it around a touch or a pen's input, and every <see cref="PointerEvent"/> made meanwhile takes
/// its <see cref="PointerEvent.PointerId"/>, <see cref="PointerEvent.PointerType"/> and
/// <see cref="PointerEvent.IsPrimary"/> from here, and its <see cref="PointerEvent.Pen"/>. So the paths a primary touch shares with the
/// mouse (hover, press, click, capture, the drags) stamp it without each of their seventeen event
/// sites knowing. Outside a scope it is the mouse.
/// </summary>
internal static class PointerContext
{
    [ThreadStatic] private static int t_id;
    [ThreadStatic] private static PointerType t_type;
    [ThreadStatic] private static bool t_secondary;
    [ThreadStatic] private static bool t_cancelling;
    [ThreadStatic] private static bool t_touch;
    [ThreadStatic] private static PenState? t_pen;

    /// <summary>The pointer's ID; <see cref="PointerEvent.MousePointerId"/> for the mouse.</summary>
    public static int Id => t_id == 0 ? PointerEvent.MousePointerId : t_id;

    public static PointerType Type => t_type;

    public static bool IsPrimary => !t_secondary;

    /// <summary>The touch rules go for it: a finger, or a pen that acts as one.</summary>
    public static bool IsTouch => t_touch;

    /// <summary>A pen that acts as a finger: it scrolls what it is dragged over.</summary>
    public static bool PenActsAsTouch => t_touch && t_type == PointerType.Pen;

    /// <summary>How the pen is held; null for a mouse or a finger.</summary>
    public static PenState? Pen => t_pen;

    /// <summary>The press is being cancelled, not released: the release path sends
    /// <see cref="PointerCancelEvent"/> where it would send <see cref="PointerUpEvent"/>, and
    /// synthesizes no click.</summary>
    public static bool Cancelling => t_cancelling;

    /// <summary>Enters a pointer for the input handled until the scope is disposed.</summary>
    public static Scope Enter(int id, PointerType type, bool primary, bool cancelling = false) =>
        Enter(id, type, primary, cancelling, type == PointerType.Touch, pen: null);

    /// <summary>Enters a pen for the input handled until the scope is disposed.</summary>
    public static Scope EnterPen(int id, PenState pen, bool actsAsTouch, bool cancelling = false) =>
        Enter(id, PointerType.Pen, primary: true, cancelling, actsAsTouch, pen);

    private static Scope Enter(int id, PointerType type, bool primary, bool cancelling, bool touch, PenState? pen)
    {
        var saved = new Scope(t_id, t_type, t_secondary, t_cancelling, t_touch, t_pen);
        t_id = id;
        t_type = type;
        t_secondary = !primary;
        t_cancelling = cancelling;
        t_touch = touch;
        t_pen = pen;
        return saved;
    }

    /// <summary>Puts back the pointer that was current before <see cref="Enter(int, PointerType, bool, bool)"/>.</summary>
    public readonly struct Scope(int id, PointerType type, bool secondary, bool cancelling, bool touch, PenState? pen) : IDisposable
    {
        public void Dispose()
        {
            t_id = id;
            t_type = type;
            t_secondary = secondary;
            t_cancelling = cancelling;
            t_touch = touch;
            t_pen = pen;
        }
    }
}
