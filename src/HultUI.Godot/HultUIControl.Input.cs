using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using G = global::Godot;
using GDisplay = global::Godot.DisplayServer;
using HInput = HultUI.Core.Events.InputEvent;

namespace HultUI.Godot;

// What Godot tells the control, and what HultUI asks of Godot in return.
public partial class HultUIControl
{
    private static readonly G.StringName FocusNextAction = "ui_focus_next", FocusPreviousAction = "ui_focus_prev";

    /// <summary>Whether the player is typing here: a text field has the keyboard. See
    /// <see cref="HultUIApplicationHost.IsTyping"/>, which asks every control.</summary>
    public bool IsTyping => _platform is { TextInput.Active: true } && HasFocus();

    /// <summary>Godot asks who a click or the pointer belongs to: HultUI where it has something, else the game or the
    /// control behind.</summary>
    public override bool _HasPoint(G.Vector2 point) => HasUiAt(point);

    /// <param name="at">In the tree's room (<see cref="Area"/>).</param>
    internal bool HasUiAt(G.Vector2 at)
    {
        if (_window is null || _platform is not { IsHidden: false }) return false;
        return _transparentBackground ? _window.HasUiAt(InLayout(at)) : new G.Rect2(G.Vector2.Zero, Area).HasPoint(at);
    }

    private void OnGuiInput(G.InputEvent e)
    {
        if (_window is not { } window) return;
        bool used = Send(window, e);
        // Does nothing when a handler has taken the control out of the scene.
        if (Keeps(e, used)) AcceptEvent();
    }

    /// <summary>Whether an event goes no further. One of the mouse or a finger does not anyway, by this control's mouse
    /// filter.</summary>
    private protected virtual bool Keeps(G.InputEvent e, bool used) => used;

    private bool Send(Window window, G.InputEvent e)
    {
        // Godot repeats a touch as a mouse, or a mouse as a touch where the project asks for it. One of the two is enough.
        if (e.Device == G.InputEvent.DeviceIdEmulation) return false;

        bool used = false;
        switch (e)
        {
            case G.InputEventMouseMotion motion:
            {
                var at = ToLayout(motion.Position);
                var by = InLayout(motion.Relative);
                used = window.SendInput(new HInput.MouseMoveInput(at.X, at.Y, by.X, by.Y, Modifiers(motion)));
                break;
            }
            case G.InputEventMouseButton button when GodotInput.ToWheel(button.ButtonIndex, button.Factor) is { } turn:
                if (button.Pressed)
                    used = SendWheel(window, button.Position, turn.X, turn.Y, Modifiers(button));
                break;

            case G.InputEventMouseButton button when GodotInput.ToButton(button.ButtonIndex) is >= 0 and var index:
            {
                var at = ToLayout(button.Position);
                if (button.Pressed) GamepadInUse(false);
                used = window.SendInput(new HInput.MouseButtonInput(at.X, at.Y, index, button.Pressed, Modifiers(button)));
                if (button.Pressed) FollowPress();
                break;
            }
            // Two fingers on a touchpad, where the system tells them from a wheel (Wayland, macOS). Down is positive.
            case G.InputEventPanGesture pan:
                used = SendWheel(window, pan.Position, pan.Delta.X, -pan.Delta.Y, Modifiers(pan));
                break;

            case G.InputEventScreenTouch touch:
                if (touch.Pressed) GamepadInUse(false);
                used = SendTouch(window, touch.Index, touch.Position,
                    touch.Pressed ? TouchPhase.Down : touch.Canceled ? TouchPhase.Cancel : TouchPhase.Up);
                if (!touch.Pressed) FollowPress();
                break;

            case G.InputEventScreenDrag drag:
                used = SendTouch(window, drag.Index, drag.Position, TouchPhase.Move);
                break;

            case G.InputEventKey key:
                if (key.Pressed) KeyboardInUse(window);
                used = SendKey(window, key) || GoesRound(window, key);
                break;

            case var _ when ButtonOf(e) is { } button:
                used = SendGamepad(window, e, button);
                break;
        }
        return used;
    }

    private static KeyModifiers Modifiers(G.InputEventWithModifiers e) => GodotInput.ToModifiers(e.GetModifiersMask());

    private bool SendWheel(Window window, G.Vector2 position, float x, float y, KeyModifiers modifiers)
    {
        var at = ToLayout(position);
        return window.SendInput(new HInput.MouseWheelInput(at.X, at.Y, x, y, modifiers));
    }

    private bool SendTouch(Window window, int finger, G.Vector2 position, TouchPhase phase)
    {
        var at = ToLayout(position);
        return window.SendInput(new HInput.TouchInput(finger, phase, at.X, at.Y, KeyModifiers.None));
    }

    private static bool SendKey(Window window, G.InputEventKey key)
    {
        var modifiers = Modifiers(key);
        var code = GodotInput.ToKeyCode(key.PhysicalKeycode, key.Keycode, key.Location == G.KeyLocation.Right);
        string? text = key.Pressed ? GodotInput.ToText(key.Unicode, modifiers, altTypes: OperatingSystem.IsMacOS()) : null;
        bool used = false;
        // Without a key, only text: an input method's.
        if (code != KeyCode.Unknown)
            used = window.SendInput(new HInput.KeyInput(code, modifiers, key.Pressed, key.Echo, ScanCode: 0,
                GodotInput.ToLayoutKey(key.Keycode, key.KeyLabel), ModifierKeys.None, text));
        if (text is not null) used |= window.SendInput(new HInput.TextInputInput(text));
        return used;
    }

    // ──── focus: Godot has one for the whole game ────

    // Tab past the last element is Godot's, for its next control. With no other one, as with a menu over the whole screen,
    // that is this control again, and Godot leaves the focus where it is.
    private bool GoesRound(Window window, G.InputEventKey key)
    {
        bool next = key.IsActionPressed(FocusNextAction, allowEcho: true, exactMatch: true);
        if (!next && !key.IsActionPressed(FocusPreviousAction, allowEcho: true, exactMatch: true)) return false;
        var other = next ? FindNextValidFocus() : FindPrevValidFocus();
        return (other is null || other == this) && window.FocusEdge(first: next);
    }

    // Godot moves the focus for the left button alone, and not for a finger it does not repeat as a mouse.
    private protected void FollowPress()
    {
        if (_window?.FocusedElement is not null && !HasFocus() && CanHaveFocus) GrabFocus(hideFocus: true);
    }

    private bool CanHaveFocus => IsInsideTree() && GetFocusModeWithOverride() != FocusModeEnum.None;

    // HultUI can take its focus on its own: a dialog that finishes closing gives it back to what had it before. With
    // nobody holding Godot's, this control takes it; with another control holding it, HultUI lets go.
    private void KeepOneFocus()
    {
        bool asked = _readerActed;
        _readerActed = false;
        if (_window?.FocusedElement is null || HasFocus()) return;
        if (CanHaveFocus && (asked || GetViewport().GuiGetFocusOwner() is null)) GrabFocus();
        else _window.ClearFocus();
    }

    private void OnFocusEntered()
    {
        _events.SetProcessInput(true);
        if (_window is not { } window) return;
        if (_platform is { TextInput.Composes: true }) SetInputMethod(true);
        // By a click the press that follows picks the element; by an arrow it is the nearest, and by Tab the end the focus
        // came from.
        if (window.FocusedElement is not null || !HasFocus(ignoreHiddenFocus: true) || G.Input.IsMouseButtonPressed(G.MouseButton.Left)) return;
        if (!ComesByArrow(window)) window.FocusEdge(first: !G.Input.IsActionPressed(FocusPreviousAction, exactMatch: true));
    }

    private void OnFocusExited()
    {
        _events.SetProcessInput(false);
        // At once: the field that gets the focus next turns it on for itself.
        SetInputMethod(false);
        _held.Clear();
        GamepadInUse(false);
        if (_window is not { } window) return;
        NoteWhereItLeft(window);
        window.ClearFocus();
    }

    /// <summary>A press somewhere in the game while this control has the focus. One that is not HultUI's gives the keys back
    /// to the game, as a click beside a chat field should.</summary>
    internal void PressedInGame(G.Vector2 inViewport)
    {
        if (!HasFocus()) return;
        if (!_HasPoint(GetGlobalTransformWithCanvas().AffineInverse() * inViewport)) ReleaseFocus();
    }

    internal void GameWindowActivated(bool active)
    {
        if (_platform is null) return;
        if (active) _platform.ActivatedPending = true;
        else _platform.DeactivatedPending = true;
    }

    // ──── input method ────

    private bool _inputMethodOn;
    private G.Rect2 _caret;

    /// <summary>Lets the system's input method compose for the field that has the keyboard, or not.</summary>
    internal void SetInputMethod(bool on)
    {
        // Not over a field of Godot's own, which has turned it on for itself.
        if (on && !HasFocus()) return;
        if (on == _inputMethodOn || !GDisplay.HasFeature(GDisplay.Feature.Ime) || WindowId is not { } id) return;
        _inputMethodOn = on;
        GDisplay.WindowSetImeActive(on, id);
        if (on) PlaceInputMethod();
    }

    /// <summary>Where the caret is, in HultUI's units: the candidates show under it.</summary>
    internal void PlaceInputMethod(Rect caret, int cursorOffset)
    {
        _caret = new G.Rect2((caret.X + cursorOffset) * _userScale, caret.Y * _userScale, caret.Width * _userScale, caret.Height * _userScale);
        PlaceInputMethod();
    }

    private void PlaceInputMethod()
    {
        if (!_inputMethodOn || WindowId is not { } id) return;
        // Pixels of the window, the enlarging of the finished picture included.
        var onScreen = GetViewport().GetScreenTransform() * ToViewport(_caret);
        InputMethodAt = (G.Vector2I)new G.Vector2(onScreen.Position.X, onScreen.End.Y).Round();
        GDisplay.WindowSetImePosition(InputMethodAt, id);
        GDisplay.WindowSetImeRect((G.Rect2I)onScreen, id);
    }

    /// <summary>Where in the window the candidates were last asked to be, in pixels.</summary>
    internal G.Vector2I InputMethodAt { get; private set; }

    private int? WindowId => IsInsideTree() && GetWindow().GetWindowId() is >= 0 and var id ? id : null;

    internal void InputMethodUpdated()
    {
        if (_inputMethodOn) Compose(GDisplay.ImeGetText(), GDisplay.ImeGetSelection());
    }

    /// <param name="text">What the input method has composed so far; empty when it is done.</param>
    /// <param name="part">Where the caret is in it, and how many characters after that are being converted.</param>
    internal void Compose(string text, G.Vector2I part)
    {
        if (_window is null) return;
        int start = GodotInput.ToUtf16(text, part.X);
        int end = GodotInput.ToUtf16(text, part.X + part.Y);
        _window.SendInput(new HInput.TextEditingInput(text, start, end - start));
    }

    // ──── the pointer's shape ────

    private CursorType _cursor;
    private bool _mouseHidden;

    internal void ShowCursor(CursorType cursor)
    {
        _cursor = cursor;
        // The property and not _GetCursorShape: Godot asks that only when the mouse moves, and shows a new value of
        // this at once.
        MouseDefaultCursorShape = GodotInput.ToShape(cursor);
        if (cursor == CursorType.None) HideMouse();
        else ShowMouse();
    }

    private void OnMouseEntered()
    {
        if (_cursor == CursorType.None) HideMouse();
    }

    private void OnMouseExited()
    {
        ShowMouse();
        _window?.SendInput(new HInput.PointerLeftWindowInput());
    }

    // Godot has no shape for "none". A game that has hidden or caught the mouse itself is left alone.
    private void HideMouse()
    {
        if (_mouseHidden || G.Input.MouseMode != G.Input.MouseModeEnum.Visible) return;
        _mouseHidden = true;
        G.Input.MouseMode = G.Input.MouseModeEnum.Hidden;
    }

    private void ShowMouse()
    {
        if (!_mouseHidden) return;
        _mouseHidden = false;
        if (G.Input.MouseMode == G.Input.MouseModeEnum.Hidden) G.Input.MouseMode = G.Input.MouseModeEnum.Visible;
    }
}

/// <summary>What a control hears only by overriding a method, kept out of <see cref="HultUIControl"/>, where a class
/// derived from it would override it again.</summary>
internal sealed partial class HultUIControlEvents : G.Node
{
    private readonly HultUIControl? _control;

    /// <summary>For Godot, which makes one of every class it knows to ask for its properties.</summary>
    public HultUIControlEvents() { }

    public HultUIControlEvents(HultUIControl control)
    {
        _control = control;
        // Also in a paused game: a press beside a pause menu's field.
        ProcessMode = ProcessModeEnum.Always;
    }

    public override void _Ready() => SetProcessInput(_control?.HasFocus() == true);

    public override void _Input(G.InputEvent e)
    {
        if (e.Device == G.InputEvent.DeviceIdEmulation) return;
        if (e is G.InputEventMouseButton { Pressed: true } button && GodotInput.ToButton(button.ButtonIndex) >= 0)
            _control?.PressedInGame(button.Position);
        else if (e is G.InputEventScreenTouch { Pressed: true } touch)
            _control?.PressedInGame(touch.Position);
    }

    public override void _Notification(int what)
    {
        switch ((long)what)
        {
            case NotificationOsImeUpdate:
                _control?.InputMethodUpdated();
                break;
            case NotificationWMWindowFocusIn:
                _control?.GameWindowActivated(true);
                break;
            case NotificationWMWindowFocusOut:
                _control?.GameWindowActivated(false);
                break;
            case NotificationAccessibilityUpdate:
                _control?.TellReaders();
                break;
            case NotificationAccessibilityInvalidate:
                _control?.ForgetReaders();
                break;
        }
    }
}
