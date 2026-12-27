using HultUI.Core.Events;

namespace WasmHello;

/// <summary>The browser's names for keys by their place (KeyboardEvent.code) as HultUI's.</summary>
internal static class BrowserKeys
{
    public static KeyCode ToKeyCode(string code)
    {
        if (code.Length == 4 && code.StartsWith("Key", StringComparison.Ordinal) && code[3] is >= 'A' and <= 'Z')
            return KeyCode.A + (ushort)(code[3] - 'A');
        if (code.Length == 6 && code.StartsWith("Digit", StringComparison.Ordinal) && char.IsAsciiDigit(code[5]))
            return KeyCode.Digit0 + (ushort)(code[5] - '0');
        if (code.Length == 7 && code.StartsWith("Numpad", StringComparison.Ordinal) && char.IsAsciiDigit(code[6]))
            return KeyCode.Numpad0 + (ushort)(code[6] - '0');
        if (code.Length is 2 or 3 && code[0] == 'F' && int.TryParse(code.AsSpan(1), out int f) && f is >= 1 and <= 24)
            return f <= 12 ? KeyCode.F1 + (ushort)(f - 1) : KeyCode.F13 + (ushort)(f - 13);
        return code switch
        {
            "ArrowUp" => KeyCode.Up,
            "ArrowDown" => KeyCode.Down,
            "ArrowLeft" => KeyCode.Left,
            "ArrowRight" => KeyCode.Right,
            "Home" => KeyCode.Home,
            "End" => KeyCode.End,
            "PageUp" => KeyCode.PageUp,
            "PageDown" => KeyCode.PageDown,
            "Backspace" => KeyCode.Backspace,
            "Delete" => KeyCode.Delete,
            "Insert" => KeyCode.Insert,
            "Enter" => KeyCode.Enter,
            "Tab" => KeyCode.Tab,
            "Escape" => KeyCode.Escape,
            "Space" => KeyCode.Space,
            "ShiftLeft" => KeyCode.ShiftLeft,
            "ShiftRight" => KeyCode.ShiftRight,
            "ControlLeft" => KeyCode.CtrlLeft,
            "ControlRight" => KeyCode.CtrlRight,
            "AltLeft" => KeyCode.AltLeft,
            "AltRight" => KeyCode.AltRight,
            "MetaLeft" => KeyCode.SuperLeft,
            "MetaRight" => KeyCode.SuperRight,
            "Comma" => KeyCode.Comma,
            "Period" => KeyCode.Period,
            "Slash" => KeyCode.Slash,
            "Backslash" => KeyCode.Backslash,
            "Semicolon" => KeyCode.Semicolon,
            "Quote" => KeyCode.Quote,
            "BracketLeft" => KeyCode.BracketLeft,
            "BracketRight" => KeyCode.BracketRight,
            "Minus" => KeyCode.Minus,
            "Equal" => KeyCode.Equals,
            "Backquote" => KeyCode.Backtick,
            "CapsLock" => KeyCode.CapsLock,
            "NumLock" => KeyCode.NumLock,
            "ScrollLock" => KeyCode.ScrollLock,
            "PrintScreen" => KeyCode.PrintScreen,
            "Pause" => KeyCode.Pause,
            "ContextMenu" => KeyCode.Menu,
            "NumpadDecimal" => KeyCode.NumpadDecimal,
            "NumpadAdd" => KeyCode.NumpadAdd,
            "NumpadSubtract" => KeyCode.NumpadSubtract,
            "NumpadMultiply" => KeyCode.NumpadMultiply,
            "NumpadDivide" => KeyCode.NumpadDivide,
            "NumpadEnter" => KeyCode.NumpadEnter,
            "NumpadEqual" => KeyCode.NumpadEquals,
            _ => KeyCode.Unknown,
        };
    }
}
