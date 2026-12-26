using HultUI.Core.Events;
using GKey = Godot.Key;
using GMask = Godot.KeyModifierMask;

namespace GodotHello;

/// <summary>Godot's keys as HultUI's. Plain values in and out, so it can be tested without the engine.</summary>
internal static class GodotKeys
{
    /// <param name="physical">The key by its place on a US keyboard, as HultUI names keys.</param>
    /// <param name="right">The right one of a pair (Shift, Ctrl, Alt, Meta).</param>
    public static KeyCode ToKeyCode(GKey physical, bool right) => physical switch
    {
        >= GKey.A and <= GKey.Z => KeyCode.A + (ushort)(physical - GKey.A),
        >= GKey.Key0 and <= GKey.Key9 => KeyCode.Digit0 + (ushort)(physical - GKey.Key0),
        >= GKey.F1 and <= GKey.F12 => KeyCode.F1 + (ushort)(physical - GKey.F1),
        >= GKey.F13 and <= GKey.F24 => KeyCode.F13 + (ushort)(physical - GKey.F13),
        >= GKey.Kp0 and <= GKey.Kp9 => KeyCode.Numpad0 + (ushort)(physical - GKey.Kp0),
        GKey.Up => KeyCode.Up,
        GKey.Down => KeyCode.Down,
        GKey.Left => KeyCode.Left,
        GKey.Right => KeyCode.Right,
        GKey.Home => KeyCode.Home,
        GKey.End => KeyCode.End,
        GKey.Pageup => KeyCode.PageUp,
        GKey.Pagedown => KeyCode.PageDown,
        GKey.Backspace => KeyCode.Backspace,
        GKey.Delete => KeyCode.Delete,
        GKey.Insert => KeyCode.Insert,
        GKey.Enter => KeyCode.Enter,
        GKey.Tab or GKey.Backtab => KeyCode.Tab,
        GKey.Escape => KeyCode.Escape,
        GKey.Space => KeyCode.Space,
        GKey.Shift => right ? KeyCode.ShiftRight : KeyCode.ShiftLeft,
        GKey.Ctrl => right ? KeyCode.CtrlRight : KeyCode.CtrlLeft,
        GKey.Alt => right ? KeyCode.AltRight : KeyCode.AltLeft,
        GKey.Meta => right ? KeyCode.SuperRight : KeyCode.SuperLeft,
        GKey.Comma => KeyCode.Comma,
        GKey.Period => KeyCode.Period,
        GKey.Slash => KeyCode.Slash,
        GKey.Backslash => KeyCode.Backslash,
        GKey.Semicolon => KeyCode.Semicolon,
        GKey.Apostrophe => KeyCode.Quote,
        GKey.Bracketleft => KeyCode.BracketLeft,
        GKey.Bracketright => KeyCode.BracketRight,
        GKey.Minus => KeyCode.Minus,
        GKey.Equal => KeyCode.Equals,
        GKey.Quoteleft => KeyCode.Backtick,
        GKey.Capslock => KeyCode.CapsLock,
        GKey.Numlock => KeyCode.NumLock,
        GKey.Scrolllock => KeyCode.ScrollLock,
        GKey.Print => KeyCode.PrintScreen,
        GKey.Pause => KeyCode.Pause,
        GKey.Menu => KeyCode.Menu,
        GKey.KpPeriod => KeyCode.NumpadDecimal,
        GKey.KpAdd => KeyCode.NumpadAdd,
        GKey.KpSubtract => KeyCode.NumpadSubtract,
        GKey.KpMultiply => KeyCode.NumpadMultiply,
        GKey.KpDivide => KeyCode.NumpadDivide,
        GKey.KpEnter => KeyCode.NumpadEnter,
        GKey.Back => KeyCode.Back,
        _ => KeyCode.Unknown,
    };

    /// <summary>The gamepad map plan 26 §4.4 proposes: the D-pad is arrows, A is Enter, B is Escape.</summary>
    public static KeyCode ToKeyCode(Godot.JoyButton button) => button switch
    {
        Godot.JoyButton.DpadUp => KeyCode.Up,
        Godot.JoyButton.DpadDown => KeyCode.Down,
        Godot.JoyButton.DpadLeft => KeyCode.Left,
        Godot.JoyButton.DpadRight => KeyCode.Right,
        Godot.JoyButton.A => KeyCode.Enter,
        Godot.JoyButton.B => KeyCode.Escape,
        _ => KeyCode.Unknown,
    };

    public static KeyModifiers ToModifiers(GMask mask)
    {
        var m = KeyModifiers.None;
        if ((mask & GMask.MaskShift) != 0) m |= KeyModifiers.Shift;
        if ((mask & GMask.MaskCtrl) != 0) m |= KeyModifiers.Ctrl;
        if ((mask & GMask.MaskAlt) != 0) m |= KeyModifiers.Alt;
        if ((mask & GMask.MaskMeta) != 0) m |= KeyModifiers.Super;
        return m;
    }

    /// <summary>Godot counts buttons from 1 with right before middle; HultUI from 0 with middle before right.</summary>
    public static int ToButton(Godot.MouseButton button) => button switch
    {
        Godot.MouseButton.Left => PointerEvent.LeftButton,
        Godot.MouseButton.Right => PointerEvent.RightButton,
        Godot.MouseButton.Middle => PointerEvent.MiddleButton,
        Godot.MouseButton.Xbutton1 => PointerEvent.BackButton,
        Godot.MouseButton.Xbutton2 => PointerEvent.ForwardButton,
        _ => -1,
    };
}
