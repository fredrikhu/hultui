using HultUI.Core.Events;
using HultUI.Core.Primitives;
using G = global::Godot;
using HInput = HultUI.Core.Events.InputEvent;

namespace HultUI.Godot;

// A gamepad, as the keys its buttons and its stick stand for, and the focus that comes from Godot's other controls by an arrow.
public partial class HultUIControl
{
    /// <summary>
    /// The keys by Godot's own actions, as its controls go by them: the D-pad and the left stick are the arrows in every
    /// project, and one that lets a shoulder button page, or confirms with another button, has HultUI follow.
    /// </summary>
    private static readonly (G.StringName Action, KeyCode Key, KeyModifiers Modifiers, bool Repeats)[] Actions =
    [
        ("ui_up", KeyCode.Up, KeyModifiers.None, true),
        ("ui_down", KeyCode.Down, KeyModifiers.None, true),
        ("ui_left", KeyCode.Left, KeyModifiers.None, true),
        ("ui_right", KeyCode.Right, KeyModifiers.None, true),
        ("ui_accept", KeyCode.Enter, KeyModifiers.None, false),
        ("ui_cancel", KeyCode.Escape, KeyModifiers.None, false),
        ("ui_page_up", KeyCode.PageUp, KeyModifiers.None, true),
        ("ui_page_down", KeyCode.PageDown, KeyModifiers.None, true),
        ("ui_home", KeyCode.Home, KeyModifiers.None, false),
        ("ui_end", KeyCode.End, KeyModifiers.None, false),
        ("ui_focus_next", KeyCode.Tab, KeyModifiers.None, false),
        ("ui_focus_prev", KeyCode.Tab, KeyModifiers.Shift, false),
        ("ui_menu", KeyCode.Menu, KeyModifiers.None, false),
    ];

    private readonly HeldButtons _held = new();
    private G.Viewport? _viewport;
    private G.Control? _focusedBefore;
    private G.Rect2? _leftFrom;

    // ──── buttons and sticks ────

    private bool SendGamepad(Window window, G.InputEvent e, int button)
    {
        int action = PressedAction(e);
        if (_held.Find(e.Device, button) is { } held)
        {
            // A stick tells where it is again and again.
            if (action == held.Key || StillHeld(e, held.Key)) return held.Used;
            _held.Release(e.Device, button);
            window.SendInput(KeyOf(held.Key, pressed: false));
            // The stick coming back is also the game's to see: it may have seen it go.
            if (action < 0) return held.Used && e is not G.InputEventJoypadMotion;
        }
        if (action < 0 || _window != window) return false;
        // Not one that was over before: it has just moved the focus here, or the control was shown under it.
        if (e is G.InputEventJoypadMotion && !G.Input.IsActionJustPressedByEvent(Actions[action].Action, e)) return false;

        GamepadInUse(true);
        bool used = window.SendInput(KeyOf(action, pressed: true));
        // Not when it has closed this, or sent the focus elsewhere: the control does not hear the release then.
        if (_window == window && HasFocus()) _held.Press(e.Device, button, action, used, Actions[action].Repeats);
        return used;
    }

    /// <summary>A number for what the event is of; null for one that is no gamepad's.</summary>
    private static int? ButtonOf(G.InputEvent e) => e switch
    {
        G.InputEventJoypadButton button => (int)button.ButtonIndex,
        G.InputEventJoypadMotion stick => 1000 + (int)stick.Axis,
        // What the game itself or an on-screen gamepad makes.
        G.InputEventAction made => 2000 + Array.FindIndex(Actions, a => a.Action == made.Action),
        _ => null,
    };

    /// <summary>Which of <see cref="Actions"/> the event presses, or -1.</summary>
    private static int PressedAction(G.InputEvent e)
    {
        for (int i = 0; i < Actions.Length; i++)
            if (e.IsActionPressed(Actions[i].Action)) return i;
        // A new project has a button for the arrows and none for these two.
        if (e is not G.InputEventJoypadButton { Pressed: true } button) return -1;
        var key = GodotInput.ToKeyCode(button.ButtonIndex);
        if (key == KeyCode.Unknown) return -1;
        int own = Array.FindIndex(Actions, a => a.Key == key);
        foreach (var bound in G.InputMap.ActionGetEvents(Actions[own].Action))
            if (bound is G.InputEventJoypadButton or G.InputEventJoypadMotion) return -1;
        return own;
    }

    // One that trembles about where it begins to count would press again and again.
    private static bool StillHeld(G.InputEvent e, int action) =>
        e is G.InputEventJoypadMotion stick && PressedAction(e) < 0
        && Math.Abs(stick.AxisValue) >= 0.8f * G.InputMap.ActionGetDeadzone(Actions[action].Action);

    private static HInput.KeyInput KeyOf(int action, bool pressed, bool again = false) =>
        new(Actions[action].Key, Actions[action].Modifiers, pressed, again);

    /// <summary>Before each frame.</summary>
    internal void RepeatGamepad(TimeSpan elapsed)
    {
        if (_window is not { } window || _held.Repeat(elapsed) is not { } action) return;
        // Let go of where the control did not hear it: the gamepad was unplugged, or the game paused.
        if (CanProcess() && G.Input.IsActionPressed(Actions[action].Action)) window.SendInput(KeyOf(action, pressed: true, again: true));
        else _held.Clear();
    }

    /// <summary>
    /// The arrows move the focus while the player uses the gamepad, and it is all there is to see where they are. Not for a
    /// keyboard or a mouse, where a list and a field have the arrows, and not without Godot's focus: HultUI would keep one of
    /// its own, against the control that has it.
    /// </summary>
    private protected void GamepadInUse(bool yes)
    {
        if (_window is not null) _window.ArrowKeysMoveFocus = yes;
    }

    // The first key after the gamepad: a field it was moved to waited for the button that opens it.
    private void KeyboardInUse(Window window)
    {
        if (!window.ArrowKeysMoveFocus) return;
        GamepadInUse(false);
        if (window.FocusedElement is { } focused) window.TextInputAgain(focused);
    }

    // ──── the focus from Godot's other controls ────

    private void WatchFocus(bool watch)
    {
        if (_viewport is not null) _viewport.GuiFocusChanged -= NoteFocus;
        _viewport = watch ? GetViewport() : null;
        _focusedBefore = null;
        if (_viewport is not null) _viewport.GuiFocusChanged += NoteFocus;
    }

    // Godot says it just before the control itself hears that it has the focus.
    private void NoteFocus(G.Control now)
    {
        if (now != this) _focusedBefore = now;
    }

    /// <summary>The focus came by an arrow of the keyboard or the gamepad, from a control that is beside this one: it goes to
    /// what is nearest that way, and not to the first element.</summary>
    private bool ComesByArrow(Window window)
    {
        if (!IsInstanceValid(_focusedBefore) || _focusedBefore is not { } before || !before.IsVisibleInTree()) return false;
        foreach (var (action, key, _, _) in Actions)
        {
            if (key is not (KeyCode.Up or KeyCode.Down or KeyCode.Left or KeyCode.Right) || !G.Input.IsActionPressed(action)) continue;
            GamepadInUse(!IsKeyDown(action));
            // Of another of HultUI's, the element.
            var place = (before as HultUIControl)?._leftFrom ?? new G.Rect2(G.Vector2.Zero, before.Size);
            place = GetGlobalTransformWithCanvas().AffineInverse() * before.GetGlobalTransformWithCanvas() * place;
            var at = ToLayout(place.Position);
            return window.FocusFrom(new Rect(at.X, at.Y, place.Size.X / _userScale, place.Size.Y / _userScale), key);
        }
        return false;
    }

    private static bool IsKeyDown(G.StringName action)
    {
        foreach (var bound in G.InputMap.ActionGetEvents(action))
            if (bound is G.InputEventKey key
                && (key.PhysicalKeycode != G.Key.None ? G.Input.IsPhysicalKeyPressed(key.PhysicalKeycode) : G.Input.IsKeyPressed(key.Keycode)))
                return true;
        return false;
    }

    /// <summary>Where the focus is as it goes, in this control's units, for the control it goes to.</summary>
    private void NoteWhereItLeft(Window window)
    {
        _leftFrom = window.FocusedElement?.WindowBorderBox is { } box
            ? new G.Rect2(box.X * _userScale, box.Y * _userScale, box.Width * _userScale, box.Height * _userScale)
            : null;
    }
}
