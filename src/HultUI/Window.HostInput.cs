using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;

namespace HultUI;

// Input from a host that shows this window's content among things of its own, a game engine: whether a
// point is the UI's, and whether the UI used an input (docs/design/HOST-INPUT.md).
public sealed partial class Window
{
    /// <summary>The theme's background is not painted, so what the host has behind the window shows where the tree
    /// draws nothing (HultUI.Godot).</summary>
    internal bool IsSeeThrough
    {
        get => _isSeeThrough;
        set
        {
            if (value == _isSeeThrough) return;
            _isSeeThrough = value;
            _root?.MarkPaintDirty();
        }
    }
    private bool _isSeeThrough;

    /// <summary>SendInput is handling an input: the host has controls after the last element here.</summary>
    private bool _fromHost;

    /// <summary>Set by the key path where a key down came to its end with nothing that took it.</summary>
    private bool _keyUnused;

    // The presses the UI used, whose releases it uses too, wherever they come. A button counts only while
    // _buttonsDown has it as well: an OS drag swallows the release.
    private int _usedButtons;
    private readonly HashSet<long> _usedFingers = [];
    private bool _usedPen;
    private readonly HashSet<(KeyCode Key, ushort ScanCode)> _usedKeys = [];

    /// <summary>
    /// Whether a press at <paramref name="position"/> is this window's, rather than what is shown behind
    /// it: for a host that draws the window over a picture of its own (a game) and has to know who gets
    /// a click before it is sent. Changes nothing and asks for no frame.
    /// </summary>
    /// <remarks>
    /// <para>A point is the UI's where something there takes the pointer (a handler, a menu, a tooltip),
    /// fills its box (a background, a picture, a canvas) or scrolls. Boxes that only lay out others are
    /// not, nor is a label, a border or a shadow on its own. A modal dialog, and a popup that closes on a
    /// press outside it (a menu, a dropdown's list), take every point while they are open.</para>
    /// <para><see cref="Element.IsHitTestVisible"/> set to false leaves an element out: a canvas over the
    /// whole window needs that, or it takes every press.</para>
    /// <para>It goes by the last frame's layout, so before the first one there is nothing anywhere. UI
    /// thread.</para>
    /// </remarks>
    /// <param name="position">In layout units from the window's top left, as input is.</param>
    public bool HasUiAt(Point position)
    {
        if (_root is null || position.X < 0 || position.Y < 0
            || position.X >= PlatformWindow.LayoutWidth || position.Y >= PlatformWindow.LayoutHeight)
            return false;

        // What a click picked up follows the pointer with no button held, until the next one places it.
        if (_pointerHold is { } holding && _pointerCaptureTarget is not null && holding()) return true;
        if (_devTools.Inspector is { IsPicking: true }) return true;

        // A press outside a popup closes it, so it has to come here.
        foreach (var overlay in _overlays)
            if (overlay.IsPopup) return true;

        foreach (var overlay in _overlays)
            if (overlay.IsHitTestable
                && HitTester.HasUiAt(overlay.Content, new Point(position.X - overlay.X, position.Y - overlay.Y)))
                return true;
        return HitTester.HasUiAt(_root, position);
    }

    /// <summary>
    /// Handles one input as if the platform had delivered it
    /// (<see cref="Core.Platform.IPlatformWindow.InputReceived"/>), and returns whether the UI used it:
    /// false leaves it to the host, a game that shows the window among things of its own. Send each input
    /// here or raise it there, not both. Handlers have run when it returns. UI thread.
    /// </summary>
    /// <remarks>
    /// <para><b>The pointer:</b> a press, a wheel or a move is used where <see cref="HasUiAt"/> says, and a
    /// move also while a press the UI used is held. A release, a finger's move and its lift, and what a pen
    /// does while it presses go with their press, wherever they are.</para>
    /// <para><b>A key</b> is used when a handler set <see cref="ElementEvent.Handled"/> or
    /// <see cref="ElementEvent.StopPropagation"/>, when it did something here (moved the focus, scrolled,
    /// opened or closed something), while a modal dialog or a menu is open, and while the user types into
    /// a field, but for Escape, Enter, function keys and Ctrl, Alt and Super chords that nothing took. A
    /// handler that acts on a key and marks nothing leaves it to the host as well. A key's release goes
    /// with its first press.</para>
    /// <para><b>Two things differ from an input the platform delivers.</b> Tab does not wrap: past the last
    /// element nothing moves and it is not used, for the host to go on to its next control. And a
    /// finger that lands where there is no UI is not followed: it would be the pointer, and a finger on a
    /// button after it nothing.</para>
    /// </remarks>
    public bool SendInput(InputEvent input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (_root is null) return false;

        bool outer = _fromHost;
        _fromHost = true;
        try
        {
            return input switch
            {
                InputEvent.MouseButtonInput button => SendButton(button),
                InputEvent.MouseMoveInput move => SendAt(move, new Point(move.X, move.Y)),
                InputEvent.MouseWheelInput wheel => SendAt(wheel, new Point(wheel.MouseX, wheel.MouseY)),
                InputEvent.TouchInput touch => SendFinger(touch),
                InputEvent.PenInput pen => SendPen(pen),
                InputEvent.KeyInput key => SendKey(key),
                InputEvent.TextInputInput or InputEvent.TextEditingInput or InputEvent.InputMethodEditInput => SendText(input),
                InputEvent.DropPositionInput drag => SendDrop(drag.Feedback is null ? drag with { Feedback = new DropFeedback() } : drag),
                InputEvent.DropCompleteInput drop => SendDrop(drop.Feedback is null ? drop with { Feedback = new DropFeedback() } : drop),
                _ => SendUnused(input),
            };
        }
        finally
        {
            _fromHost = outer;
        }
    }

    /// <summary>The window lost the foreground, and with it the releases of what is held.</summary>
    private void ForgetSentPresses()
    {
        _usedButtons = 0;
        _usedFingers.Clear();
        _usedPen = false;
        _usedKeys.Clear();
    }

    private bool SendUnused(InputEvent input)
    {
        _inputHandler(input);
        return false;
    }

    // Asked before the input is handled, which may close or move what it is on.
    private bool SendAt(InputEvent input, Point at)
    {
        bool used = (input is InputEvent.MouseMoveInput && (_usedButtons & _buttonsDown) != 0) || HasUiAt(at);
        _inputHandler(input);
        return used;
    }

    private bool SendButton(InputEvent.MouseButtonInput button)
    {
        int bit = 1 << (button.Button & 31);
        bool used;
        if (button.IsDown)
        {
            used = (_usedButtons & _buttonsDown) != 0 || HasUiAt(new Point(button.X, button.Y));
            _usedButtons = used ? _usedButtons | bit : _usedButtons & ~bit;
        }
        else
        {
            used = (_usedButtons & _buttonsDown & bit) != 0;
            _usedButtons &= ~bit;
        }
        _inputHandler(button);
        return used;
    }

    private bool SendFinger(InputEvent.TouchInput touch)
    {
        bool used = touch.Phase switch
        {
            TouchPhase.Down => HasUiAt(new Point(touch.X, touch.Y)) && _usedFingers.Add(touch.FingerId),
            TouchPhase.Move => _usedFingers.Contains(touch.FingerId),
            _ => _usedFingers.Remove(touch.FingerId),
        };
        if (used) _inputHandler(touch);
        return used;
    }

    // As the mouse: a press is used where there is UI, and what the pen does until it lets go goes with it.
    private bool SendPen(InputEvent.PenInput pen)
    {
        bool over = pen.Phase is PenPhase.Down or PenPhase.Move && HasUiAt(new Point(pen.X, pen.Y));
        bool pressed = PenPresses;
        bool used = pressed ? _usedPen : over;
        _inputHandler(pen);
        if (!pressed && PenPresses) _usedPen = used;
        return used;
    }

    private bool SendKey(InputEvent.KeyInput key)
    {
        if (!key.IsDown)
        {
            _inputHandler(key);
            return _usedKeys.Remove((key.KeyCode, key.ScanCode));
        }

        var focused = _focusManager.FocusedElement;
        var top = _overlays.Count > 0 ? _overlays[^1] : null;
        int overlays = _overlays.Count;
        bool used = HasTheKeyboard || IsTyping(key);

        _keyUnused = false;
        _inputHandler(key);
        used |= !_keyUnused || !ReferenceEquals(focused, _focusManager.FocusedElement)
            || overlays != _overlays.Count || !ReferenceEquals(top, _overlays.Count > 0 ? _overlays[^1] : null);

        // A key held since before (W, to walk) that starts to repeat into a field is still the host's to
        // hear the release of.
        if (key.IsRepeat) return used;
        if (used) _usedKeys.Add((key.KeyCode, key.ScanCode));
        else _usedKeys.Remove((key.KeyCode, key.ScanCode));
        return used;
    }

    private bool SendText(InputEvent input)
    {
        // The text of a key PreviewKeyDown stopped is that key's, and dropped with it.
        bool used = HasTheKeyboard
            || (_previewStoppedText is { } stopped && input is InputEvent.TextInputInput typed && typed.Text == stopped)
            || (KeyTarget() is { IsEffectivelyEnabled: true } target
                && (target.TakesTypedText || target.AcceptsTextInput is not null));
        _inputHandler(input);
        return used;
    }

    private bool SendDrop(InputEvent input)
    {
        _inputHandler(input);
        return input is InputEvent.DropPositionInput { Feedback.Accepted: true }
            or InputEvent.DropCompleteInput { Feedback.Accepted: true };
    }

    /// <summary>Whether something open takes every key: a modal dialog, a context menu.</summary>
    private bool HasTheKeyboard => _contextMenuElement is not null || TopmostModalIndex() >= 0;

    /// <summary>Whether <paramref name="key"/> goes to a field the user types in and is one of the keys of
    /// typing: all but those that also mean something there to whatever is round the field.</summary>
    private bool IsTyping(InputEvent.KeyInput key)
    {
        if (KeyTarget() is not { TakesTypedText: true, IsEffectivelyEnabled: true }) return false;
        // The input method's: Enter takes a candidate, Escape drops it.
        if (_composing) return true;
        if (key.KeyCode is KeyCode.Escape or KeyCode.Enter or KeyCode.NumpadEnter or KeyCode.Tab or KeyCode.Back
            or (>= KeyCode.F1 and <= KeyCode.F12) or (>= KeyCode.F13 and <= KeyCode.F24)
            or KeyCode.PrintScreen or KeyCode.Pause or (>= KeyCode.MediaPlayPause and <= KeyCode.MediaRewind))
            return false;
        // AltGr is a chord to some platforms, but types.
        return key.Text is { Length: > 0 }
            || (key.Modifiers & (KeyModifiers.Ctrl | KeyModifiers.Alt | KeyModifiers.Super)) == 0;
    }
}
