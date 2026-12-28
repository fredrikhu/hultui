using System.Text;
using HultUI.Core.Localization;

namespace HultUI.Core.Events;

/// <summary>
/// A keyboard shortcut: a key and the modifiers held with it. Matches a <see cref="KeyDownEvent"/>
/// exactly, reads back from the text it writes (<see cref="ToString"/>), and is shown in the app's
/// language (<see cref="ToDisplayString"/>).
/// </summary>
/// <remarks>
/// <para><b>The modifiers must be exactly the chord's.</b> Ctrl+C is not C: a view that switched on the bare key, as several did, checked out a branch on Ctrl+C. On macOS Super counts as Ctrl, so the Mac's ⌘ works wherever the PC's Ctrl does (<see cref="SuperIsCtrl"/>); on Linux and Windows Super is a modifier of its own, and Super+F5 is not Ctrl+F5. AltGr is not Alt (the platform already reports it apart), and CapsLock and NumLock never count.</para>
/// <para><b>A letter is the letter printed on the key</b>, on whatever layout: Ctrl+Z is where
/// the Z is on a German keyboard — <see cref="KeyDownEvent.LayoutKey"/>, the same rule the
/// framework's text fields use. <b>Any other key is a position</b>: <see cref="KeyCode.Slash"/>
/// is the key a US keyboard has / on, which is always reachable but may carry another symbol.
/// <b>A character chord</b> (<see cref="Of(char, KeyModifiers)"/>) is the character the layout
/// types, whatever key and Shift it takes: Ctrl and + zooms in on a Swedish keyboard, where +
/// is a key of its own, as on a US one, where it is Shift and =. Shift is not compared for one.
/// A digit matches the number row and, with NumLock on, the keypad; Enter matches the keypad's
/// Enter.</para>
/// </remarks>
public readonly record struct KeyChord
{
    private const KeyModifiers Compared = KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Shift | KeyModifiers.Super;

    /// <summary>
    /// Whether <see cref="KeyModifiers.Super"/> counts as Ctrl: true on macOS, so ⌘ works
    /// wherever the PC's Ctrl does; false elsewhere, where Super is a modifier of its own and
    /// Super+F5 is not Ctrl+F5. Set it, if at all, at startup before any chord is made: a chord
    /// keeps the rule it was made under. Tests set it to try the other platform's rule.
    /// </summary>
    public static bool SuperIsCtrl { get; set; } = OperatingSystem.IsMacOS();

    /// <summary>
    /// Whether the platform's command modifier is held: Ctrl, or ⌘ on a Mac
    /// (<see cref="SuperIsCtrl"/>). For a handler that reads the modifier itself rather than
    /// through a chord (Ctrl-click, Ctrl with an arrow), so that it agrees with
    /// <see cref="Matches"/>. Other modifiers held as well do not change the answer.
    /// </summary>
    public static bool IsPrimaryHeld(KeyModifiers modifiers) => (Normalize(modifiers) & KeyModifiers.Ctrl) != 0;

    /// <summary>The key, or <see cref="KeyCode.Unknown"/> for a character chord.</summary>
    public KeyCode Key { get; }

    /// <summary>The character, for a character chord; '\0' for a key.</summary>
    public char Char { get; }

    /// <summary>Ctrl, Alt, Shift and Super (Super only where it is not taken as Ctrl); nothing else is kept.</summary>
    public KeyModifiers Modifiers { get; }

    /// <summary>A key with modifiers. On macOS <see cref="KeyModifiers.Super"/> is taken as Ctrl (<see cref="SuperIsCtrl"/>).</summary>
    public KeyChord(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (key == KeyCode.Unknown) throw new ArgumentOutOfRangeException(nameof(key), "A chord needs a key.");
        Key = key;
        Modifiers = Normalize(modifiers);
    }

    private KeyChord(char c, KeyModifiers modifiers)
    {
        Char = c;
        Modifiers = Normalize(modifiers) & ~KeyModifiers.Shift;
    }

    /// <summary>
    /// The chord for a character as the layout types it — for a shortcut that means the symbol,
    /// as zoom means +, rather than a position. A letter or a digit is the key chord for it.
    /// </summary>
    public static KeyChord Of(char c, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (c is >= 'a' and <= 'z') return new(Offset(KeyCode.A, c - 'a'), modifiers);
        if (c is >= 'A' and <= 'Z') return new(Offset(KeyCode.A, c - 'A'), modifiers);
        if (c is >= '0' and <= '9') return new(Offset(KeyCode.Digit0, c - '0'), modifiers);
        if (char.IsControl(c) || char.IsWhiteSpace(c))
            throw new ArgumentOutOfRangeException(nameof(c), "A character chord needs a character that is typed.");
        return new KeyChord(c, modifiers);
    }

    /// <summary>True for a chord that names a character rather than a key.</summary>
    public bool IsCharacter => Char != '\0';

    // A chord whose key types a character when no Ctrl, Alt or Super is held: a letter, a digit, Space,
    // a character chord.
    private bool IsTypedChord =>
        IsCharacter || Key is (>= KeyCode.A and <= KeyCode.Z) or (>= KeyCode.Digit0 and <= KeyCode.Digit9) or KeyCode.Space;

    private static KeyModifiers Normalize(KeyModifiers m) =>
        (SuperIsCtrl && (m & KeyModifiers.Super) != 0 ? (m | KeyModifiers.Ctrl) & ~KeyModifiers.Super : m) & Compared;

    /// <summary>Whether <paramref name="e"/> is this chord.</summary>
    public bool Matches(KeyDownEvent e)
    {
        var held = Normalize(e.Modifiers);
        // Typing, not a shortcut: a character typed (no Ctrl, Alt or Super) into an element that types
        // text (KeyDownEvent.TargetTakesText). A one-letter shortcut of the window fired as the
        // user typed it into a field. A key the platform says types nothing ("") is no typing.
        if (e.TargetTakesText && (held & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0
            && IsTypedChord && e.Text is not "")
            return false;
        if (IsCharacter)
            return (held & ~KeyModifiers.Shift) == Modifiers && Typed(e) == Char;
        if (held != Modifiers) return false;
        return Key switch
        {
            >= KeyCode.A and <= KeyCode.Z => e.ShortcutLetter == (char)('a' + (Key - KeyCode.A)),
            >= KeyCode.Digit0 and <= KeyCode.Digit9 => e.Digit == Key - KeyCode.Digit0,
            KeyCode.Enter => e.Key is KeyCode.Enter or KeyCode.NumpadEnter,
            _ => e.Key == Key,
        };
    }

    /// <summary>The character the key typed: the layout's, else the US one at its position.</summary>
    private static char Typed(KeyDownEvent e)
    {
        if (e.LayoutKey is > 0 and < 0x10000) return (char)e.LayoutKey;
        bool shift = (e.Modifiers & KeyModifiers.Shift) != 0;
        return UsCharacter(e.Key, shift);
    }

    /// <summary>A modifier key on its own — what a shortcut capture ignores while it waits for
    /// the real key.</summary>
    public static bool IsModifierKey(KeyCode key) => key is
        KeyCode.ShiftLeft or KeyCode.ShiftRight or KeyCode.CtrlLeft or KeyCode.CtrlRight
        or KeyCode.AltLeft or KeyCode.AltRight or KeyCode.SuperLeft or KeyCode.SuperRight
        or KeyCode.CapsLock or KeyCode.NumLock;

    /// <summary>The chord a key press is, for capturing a new binding; null for a modifier on
    /// its own. Always a key chord: a press is a position.</summary>
    public static KeyChord? From(KeyDownEvent e) =>
        IsModifierKey(e.Key) || e.Key == KeyCode.Unknown ? null : new KeyChord(e.Key, e.Modifiers);

    // ──── Text ────

    /// <summary>
    /// The chord as settings store it, the same in every language: <c>Ctrl+Shift+P</c>, <c>Alt+↑</c>,
    /// <c>Ctrl+,</c>, <c>Super+F5</c>, and a bare letter as typed, <c>m</c>. <see cref="Parse"/> reads it
    /// back. What people are shown is <see cref="ToDisplayString"/>.
    /// </summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        if ((Modifiers & KeyModifiers.Super) != 0) sb.Append("Super+");
        if ((Modifiers & KeyModifiers.Ctrl) != 0) sb.Append("Ctrl+");
        if ((Modifiers & KeyModifiers.Alt) != 0) sb.Append("Alt+");
        if ((Modifiers & KeyModifiers.Shift) != 0) sb.Append("Shift+");
        return sb.Append(OwnName ?? Name(Key)).ToString();
    }

    /// <summary>
    /// The chord as a menu, a tooltip or a key chip shows it, with the keys' names in the app's language
    /// (<see cref="HultUIStrings.KeyCtrl"/> and those after it): <c>Strg+Umschalt+P</c>. In English it is
    /// what <see cref="ToString"/> writes. On a Mac it is written as one does: <c>⇧⌘P</c>. Not for a
    /// settings file: <see cref="Parse"/> does not read it.
    /// </summary>
    public string ToDisplayString()
    {
        var words = HultUIStrings.Current;
        var sb = new StringBuilder();
        if (SuperIsCtrl)
        {
            if ((Modifiers & KeyModifiers.Alt) != 0) sb.Append('⌥');
            if ((Modifiers & KeyModifiers.Shift) != 0) sb.Append('⇧');
            if ((Modifiers & KeyModifiers.Ctrl) != 0) sb.Append('⌘');
        }
        else
        {
            if ((Modifiers & KeyModifiers.Super) != 0) sb.Append(words.KeySuper).Append('+');
            if ((Modifiers & KeyModifiers.Ctrl) != 0) sb.Append(words.KeyCtrl).Append('+');
            if ((Modifiers & KeyModifiers.Alt) != 0) sb.Append(words.KeyAlt).Append('+');
            if ((Modifiers & KeyModifiers.Shift) != 0) sb.Append(words.KeyShift).Append('+');
        }
        return sb.Append(OwnName ?? ShownName(Key, words)).ToString();
    }

    /// <summary>The name of a key that depends on the chord: a character, and a letter on its own, which
    /// is written in lower case, as typed: "m" reads as the key, where "M" reads as Shift and m. Null
    /// for the rest.</summary>
    private string? OwnName =>
        IsCharacter ? Char.ToString()
        : Modifiers == KeyModifiers.None && Key is >= KeyCode.A and <= KeyCode.Z ? ((char)('a' + (Key - KeyCode.A))).ToString()
        : null;

    /// <summary>
    /// Reads a chord written by <see cref="ToString"/>, and the older spellings settings files
    /// hold: modifier names in any case, <c>Control</c>, <c>Cmd</c> or <c>⌘</c> for Ctrl (the Mac's command key is the PC's Ctrl), and <c>Win</c> or <c>Meta</c> for Super, key
    /// names as <see cref="KeyCode"/> spells them (<c>Digit1</c>, <c>PageUp</c>), and
    /// <c>PgUp</c>/<c>PgDn</c>. A single character that is a US key's unshifted symbol is that
    /// key; any other is a character chord. Null for anything else.
    /// </summary>
    public static KeyChord? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var rest = text.Trim();
        var modifiers = KeyModifiers.None;
        while (true)
        {
            int plus = rest.IndexOf('+');
            if (plus <= 0 || plus == rest.Length - 1) break;   // "+" alone, or a trailing key of "+"
            var name = rest[..plus].Trim();
            var m = name.ToLowerInvariant() switch
            {
                "ctrl" or "control" or "cmd" or "⌘" => KeyModifiers.Ctrl,
                "super" or "win" or "meta" => KeyModifiers.Super,
                "alt" or "option" or "⌥" => KeyModifiers.Alt,
                "shift" or "⇧" => KeyModifiers.Shift,
                _ => KeyModifiers.None,
            };
            if (m == KeyModifiers.None) break;
            modifiers |= m;
            rest = rest[(plus + 1)..].Trim();
        }

        if (KeyFromName(rest) is { } key) return new KeyChord(key, modifiers);
        if (rest.Length == 1 && !char.IsControl(rest[0]) && !char.IsWhiteSpace(rest[0]))
            return Of(rest[0], modifiers);
        return null;
    }

    /// <summary>A key's name in the language of <paramref name="words"/>. A letter, a digit, a symbol, an
    /// arrow and an F key have the same one everywhere.</summary>
    private static string ShownName(KeyCode key, HultUIStrings words) => key switch
    {
        KeyCode.Enter => words.KeyEnter,
        KeyCode.Escape => words.KeyEscape,
        KeyCode.Tab => words.KeyTab,
        KeyCode.Space => words.KeySpace,
        KeyCode.Backspace => words.KeyBackspace,
        KeyCode.Delete => words.KeyDelete,
        KeyCode.Insert => words.KeyInsert,
        KeyCode.Home => words.KeyHome,
        KeyCode.End => words.KeyEnd,
        KeyCode.PageUp => words.KeyPageUp,
        KeyCode.PageDown => words.KeyPageDown,
        KeyCode.CapsLock => words.KeyCapsLock,
        KeyCode.NumLock => words.KeyNumLock,
        KeyCode.ScrollLock => words.KeyScrollLock,
        KeyCode.PrintScreen => words.KeyPrintScreen,
        KeyCode.Pause => words.KeyPause,
        KeyCode.Menu => words.KeyMenu,
        KeyCode.Back => words.KeyBack,
        KeyCode.NumpadEnter => words.KeyNumpad(words.KeyEnter),
        (>= KeyCode.Numpad0 and <= KeyCode.Numpad9) or KeyCode.NumpadDecimal or KeyCode.NumpadAdd or KeyCode.NumpadSubtract
            or KeyCode.NumpadMultiply or KeyCode.NumpadDivide or KeyCode.NumpadEquals => words.KeyNumpad(UsCharacter(key, shift: false).ToString()),
        KeyCode.MediaPlayPause => words.KeyMediaPlayPause,
        KeyCode.MediaPlay => words.KeyMediaPlay,
        KeyCode.MediaPause => words.KeyMediaPause,
        KeyCode.MediaStop => words.KeyMediaStop,
        KeyCode.MediaNext => words.KeyMediaNext,
        KeyCode.MediaPrevious => words.KeyMediaPrevious,
        KeyCode.MediaFastForward => words.KeyMediaFastForward,
        KeyCode.MediaRewind => words.KeyMediaRewind,
        _ => Name(key),
    };

    private static string Name(KeyCode key) => key switch
    {
        >= KeyCode.A and <= KeyCode.Z => ((char)('A' + (key - KeyCode.A))).ToString(),
        >= KeyCode.Digit0 and <= KeyCode.Digit9 => ((char)('0' + (key - KeyCode.Digit0))).ToString(),
        >= KeyCode.Numpad0 and <= KeyCode.Numpad9 => "Num " + (char)('0' + (key - KeyCode.Numpad0)),
        KeyCode.Up => "↑",
        KeyCode.Down => "↓",
        KeyCode.Left => "←",
        KeyCode.Right => "→",
        KeyCode.PageUp => "PgUp",
        KeyCode.PageDown => "PgDn",
        KeyCode.Escape => "Esc",
        KeyCode.NumpadDecimal => "Num .",
        KeyCode.NumpadAdd => "Num +",
        KeyCode.NumpadSubtract => "Num -",
        KeyCode.NumpadMultiply => "Num *",
        KeyCode.NumpadDivide => "Num /",
        KeyCode.NumpadEnter => "Num Enter",
        KeyCode.NumpadEquals => "Num =",
        KeyCode.MediaPlayPause => "Play/Pause",
        KeyCode.MediaPlay => "Media Play",
        KeyCode.MediaPause => "Media Pause",
        KeyCode.MediaStop => "Media Stop",
        KeyCode.MediaNext => "Next Track",
        KeyCode.MediaPrevious => "Previous Track",
        KeyCode.MediaFastForward => "Fast Forward",
        KeyCode.MediaRewind => "Rewind",
        _ when UsCharacter(key, shift: false) is not '\0' and var c => c.ToString(),
        _ => key.ToString(),
    };

    private static KeyCode? KeyFromName(string name)
    {
        if (name.Length == 1)
        {
            char c = name[0];
            if (c is >= 'a' and <= 'z') return Offset(KeyCode.A, c - 'a');
            if (c is >= 'A' and <= 'Z') return Offset(KeyCode.A, c - 'A');
            if (c is >= '0' and <= '9') return Offset(KeyCode.Digit0, c - '0');
            foreach (var (k, symbol) in UsSymbols)
                if (symbol == c) return k;
            return c switch { '↑' => KeyCode.Up, '↓' => KeyCode.Down, '←' => KeyCode.Left, '→' => KeyCode.Right, _ => null };
        }
        switch (name.ToLowerInvariant())
        {
            case "pgup": return KeyCode.PageUp;
            case "pgdn": return KeyCode.PageDown;
            case "esc": return KeyCode.Escape;
            case "del": return KeyCode.Delete;
            case "ins": return KeyCode.Insert;
            case "return" or "↵": return KeyCode.Enter;
            case "play/pause": return KeyCode.MediaPlayPause;
            case "media play": return KeyCode.MediaPlay;
            case "media pause": return KeyCode.MediaPause;
            case "media stop": return KeyCode.MediaStop;
            case "next track": return KeyCode.MediaNext;
            case "previous track": return KeyCode.MediaPrevious;
            case "fast forward": return KeyCode.MediaFastForward;
            case "rewind": return KeyCode.MediaRewind;
        }
        if (name.StartsWith("Num ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = name[4..].Trim();
            if (rest.Length == 1 && rest[0] is >= '0' and <= '9') return Offset(KeyCode.Numpad0, rest[0] - '0');
            return rest switch
            {
                "." => KeyCode.NumpadDecimal, "+" => KeyCode.NumpadAdd, "-" => KeyCode.NumpadSubtract,
                "*" => KeyCode.NumpadMultiply, "/" => KeyCode.NumpadDivide, "=" => KeyCode.NumpadEquals,
                _ when rest.Equals("Enter", StringComparison.OrdinalIgnoreCase) => KeyCode.NumpadEnter,
                _ => null,
            };
        }
        return Enum.TryParse<KeyCode>(name, ignoreCase: true, out var key) && key != KeyCode.Unknown
               && !char.IsDigit(name[0]) ? key : null;
    }

    private static KeyCode Offset(KeyCode first, int n) => (KeyCode)((int)first + n);

    private static readonly (KeyCode Key, char Symbol)[] UsSymbols =
    [
        (KeyCode.Comma, ','), (KeyCode.Period, '.'), (KeyCode.Slash, '/'), (KeyCode.Backslash, '\\'),
        (KeyCode.Semicolon, ';'), (KeyCode.Quote, '\''), (KeyCode.BracketLeft, '['),
        (KeyCode.BracketRight, ']'), (KeyCode.Minus, '-'), (KeyCode.Equals, '='), (KeyCode.Backtick, '`'),
    ];

    /// <summary>The character a key types on a US layout — what a press is taken to type when
    /// the platform did not say (headless input).</summary>
    private static char UsCharacter(KeyCode key, bool shift) => key switch
    {
        >= KeyCode.Digit0 and <= KeyCode.Digit9 => shift ? ")!@#$%^&*("[key - KeyCode.Digit0] : (char)('0' + (key - KeyCode.Digit0)),
        >= KeyCode.Numpad0 and <= KeyCode.Numpad9 => (char)('0' + (key - KeyCode.Numpad0)),
        KeyCode.Comma => shift ? '<' : ',',
        KeyCode.Period => shift ? '>' : '.',
        KeyCode.Slash => shift ? '?' : '/',
        KeyCode.Backslash => shift ? '|' : '\\',
        KeyCode.Semicolon => shift ? ':' : ';',
        KeyCode.Quote => shift ? '"' : '\'',
        KeyCode.BracketLeft => shift ? '{' : '[',
        KeyCode.BracketRight => shift ? '}' : ']',
        KeyCode.Minus => shift ? '_' : '-',
        KeyCode.Equals => shift ? '+' : '=',
        KeyCode.Backtick => shift ? '~' : '`',
        KeyCode.NumpadDecimal => '.',
        KeyCode.NumpadAdd => '+',
        KeyCode.NumpadSubtract => '-',
        KeyCode.NumpadMultiply => '*',
        KeyCode.NumpadDivide => '/',
        KeyCode.NumpadEquals => '=',
        _ => '\0',
    };
}
