using HultUI.Core.Events;
using HultUI.Core.Styling;
using CursorShape = global::Godot.Control.CursorShape;
using GKey = global::Godot.Key;
using GMask = global::Godot.KeyModifierMask;
using GJoyButton = global::Godot.JoyButton;
using GMouseButton = global::Godot.MouseButton;

namespace HultUI.Godot;

/// <summary>Godot's keys, buttons and pointer shapes as HultUI's. Plain values in and out, so it is tested without the
/// engine.</summary>
internal static class GodotInput
{
    /// <param name="physical">The key by its place on a US keyboard, as HultUI names keys.</param>
    /// <param name="keycode">The key by the layout: used where Godot was not told the place (an on-screen
    /// keyboard, an event a program made).</param>
    /// <param name="right">The right one of a pair (Shift, Ctrl, Alt, Meta).</param>
    public static KeyCode ToKeyCode(GKey physical, GKey keycode, bool right) =>
        ToKeyCode(physical == GKey.None ? keycode : physical, right);

    private static KeyCode ToKeyCode(GKey key, bool right) => key switch
    {
        >= GKey.A and <= GKey.Z => KeyCode.A + (ushort)(key - GKey.A),
        >= GKey.Key0 and <= GKey.Key9 => KeyCode.Digit0 + (ushort)(key - GKey.Key0),
        >= GKey.F1 and <= GKey.F12 => KeyCode.F1 + (ushort)(key - GKey.F1),
        >= GKey.F13 and <= GKey.F24 => KeyCode.F13 + (ushort)(key - GKey.F13),
        >= GKey.Kp0 and <= GKey.Kp9 => KeyCode.Numpad0 + (ushort)(key - GKey.Kp0),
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
        // One key on a keyboard, that starts and pauses.
        GKey.Mediaplay => KeyCode.MediaPlayPause,
        GKey.Mediastop => KeyCode.MediaStop,
        GKey.Medianext => KeyCode.MediaNext,
        GKey.Mediaprevious => KeyCode.MediaPrevious,
        _ => KeyCode.Unknown,
    };

    /// <summary>The buttons that confirm and go back where the project does not say: A and B of an Xbox gamepad, cross and
    /// circle of a PlayStation's. By their place, as Godot names them.</summary>
    public static KeyCode ToKeyCode(GJoyButton button) => button switch
    {
        GJoyButton.A => KeyCode.Enter,
        GJoyButton.B => KeyCode.Escape,
        _ => KeyCode.Unknown,
    };

    /// <summary>
    /// The character the key types on the user's layout with nothing held, which shortcuts go by
    /// (<see cref="KeyDownEvent.LayoutKey"/>); 0 for a key that types none.
    /// </summary>
    /// <param name="keycode">The layout's key. A Latin letter also on a layout of another script, so that Ctrl+C is
    /// Ctrl+C on a Russian keyboard.</param>
    /// <param name="label">What is printed on it, in upper case: Ö, which <paramref name="keycode"/> cannot say.</param>
    public static int ToLayoutKey(GKey keycode, GKey label)
    {
        if (keycode is >= GKey.A and <= GKey.Z) return (int)keycode + ('a' - 'A');
        if ((long)label is > 127 and < 0x10000 && char.IsLetter((char)label)) return char.ToLowerInvariant((char)label);
        return (long)keycode is >= ' ' and < 127 ? (int)keycode : 0;
    }

    /// <summary>The text a key down typed; null for a key that types none and for a shortcut.</summary>
    /// <param name="unicode">The code point Godot gives, 0 for none.</param>
    /// <param name="modifiers">What is held. Ctrl and Alt together is AltGr on Windows, which types.</param>
    /// <param name="altTypes">Alt alone types too: macOS, where Option is what AltGr is elsewhere.</param>
    public static string? ToText(long unicode, KeyModifiers modifiers, bool altTypes = false)
    {
        if (unicode is < 32 or 127 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF)) return null;
        bool ctrl = (modifiers & KeyModifiers.Ctrl) != 0, alt = (modifiers & KeyModifiers.Alt) != 0;
        if ((modifiers & KeyModifiers.Super) != 0 || (ctrl && !alt) || (alt && !ctrl && !altTypes)) return null;
        return char.ConvertFromUtf32((int)unicode);
    }

    public static KeyModifiers ToModifiers(GMask mask)
    {
        var modifiers = KeyModifiers.None;
        if ((mask & GMask.MaskShift) != 0) modifiers |= KeyModifiers.Shift;
        if ((mask & GMask.MaskCtrl) != 0) modifiers |= KeyModifiers.Ctrl;
        if ((mask & GMask.MaskAlt) != 0) modifiers |= KeyModifiers.Alt;
        if ((mask & GMask.MaskMeta) != 0) modifiers |= KeyModifiers.Super;
        return modifiers;
    }

    /// <summary>Godot counts buttons from 1 with right before middle; HultUI from 0 with middle before right.
    /// -1 for one HultUI has no name for, the wheel's among them.</summary>
    public static int ToButton(GMouseButton button) => button switch
    {
        GMouseButton.Left => PointerEvent.LeftButton,
        GMouseButton.Right => PointerEvent.RightButton,
        GMouseButton.Middle => PointerEvent.MiddleButton,
        GMouseButton.Xbutton1 => PointerEvent.BackButton,
        GMouseButton.Xbutton2 => PointerEvent.ForwardButton,
        _ => -1,
    };

    /// <summary>A turn of the wheel as HultUI's: up and right are positive. Null for a button that is no wheel. The factor
    /// is how far, for a wheel finer than a notch; 0 where the platform does not say.</summary>
    public static (float X, float Y)? ToWheel(GMouseButton button, float factor)
    {
        float step = factor > 0 ? factor : 1f;
        return button switch
        {
            GMouseButton.WheelUp => (0f, step),
            GMouseButton.WheelDown => (0f, -step),
            GMouseButton.WheelLeft => (-step, 0f),
            GMouseButton.WheelRight => (step, 0f),
            _ => null,
        };
    }

    public static CursorShape ToShape(CursorType cursor) => cursor switch
    {
        CursorType.Pointer => CursorShape.PointingHand,
        CursorType.Text => CursorShape.Ibeam,
        CursorType.Crosshair => CursorShape.Cross,
        CursorType.Move => CursorShape.Move,
        CursorType.ResizeNS => CursorShape.Vsize,
        CursorType.ResizeEW => CursorShape.Hsize,
        CursorType.ResizeNESW => CursorShape.Bdiagsize,
        CursorType.ResizeNWSE => CursorShape.Fdiagsize,
        CursorType.ColResize => CursorShape.Hsplit,
        CursorType.RowResize => CursorShape.Vsplit,
        CursorType.NotAllowed => CursorShape.Forbidden,
        CursorType.Wait => CursorShape.Wait,
        CursorType.Progress => CursorShape.Busy,
        // A picture of the app's own too: Godot sets those for the whole game, by shape.
        _ => CursorShape.Arrow,
    };

    /// <summary>Where a caret Godot counts in code points is in <paramref name="text"/>'s UTF-16 units.</summary>
    public static int ToUtf16(string text, int codePoints)
    {
        int at = 0;
        for (; codePoints > 0 && at < text.Length; codePoints--)
            at += char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1;
        return at;
    }

    /// <summary>How many code points there are before <paramref name="utf16"/> in <paramref name="text"/>.</summary>
    public static int ToCodePoints(string text, int utf16)
    {
        int count = 0;
        for (int at = 0; at < utf16; count++)
            at += char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1;
        return count;
    }
}
