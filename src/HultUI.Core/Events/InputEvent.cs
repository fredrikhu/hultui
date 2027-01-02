namespace HultUI.Core.Events;

/// <summary>
/// Platform-level input events, before hit-testing. Positions and deltas are in
/// layout units — converting from native pixel coordinates is the platform
/// window's job (see the SDL3 EventTranslator's InputScale), so everything from
/// hit-testing onward is DPI-agnostic. Wheel deltas are scroll amounts, not
/// positions, and are never scaled.
/// </summary>
public abstract record InputEvent
{
    public record MouseButtonInput(float X, float Y, int Button, bool IsDown, KeyModifiers Modifiers) : InputEvent;
    public record MouseMoveInput(float X, float Y, float DeltaX, float DeltaY, KeyModifiers Modifiers) : InputEvent;
    public record MouseWheelInput(float MouseX, float MouseY, float DeltaX, float DeltaY, KeyModifiers Modifiers) : InputEvent;
    /// <summary>The pointer left the window. No position: it is somewhere else now.</summary>
    public record PointerLeftWindowInput() : InputEvent;
    /// <summary>A finger touching, moving on, leaving or being taken from the window
    /// (docs/design/POINTER-IDENTITY.md).</summary>
    /// <param name="FingerId">The platform's finger, stable from Down to Up or Cancel.</param>
    /// <param name="Phase">What the finger did.</param>
    /// <param name="X">In layout units from the window's top left, as the mouse records.</param>
    /// <param name="Y">In layout units from the window's top left.</param>
    /// <param name="Modifiers">The keyboard's modifiers.</param>
    public record TouchInput(long FingerId, TouchPhase Phase, float X, float Y, KeyModifiers Modifiers) : InputEvent;
    /// <summary>A pen over the window or on it (docs/design/PEN.md). One record for each report of the
    /// pen: where it is and how it is held go together.</summary>
    /// <param name="PenId">The platform's pen, the same for as long as the platform knows it.</param>
    /// <param name="Phase">What the pen did.</param>
    /// <param name="X">In layout units from the window's top left, as the mouse records.</param>
    /// <param name="Y">In layout units from the window's top left.</param>
    /// <param name="State">How the pen is held, after what it did.</param>
    /// <param name="Modifiers">The keyboard's modifiers.</param>
    /// <param name="Button">What a <see cref="PenPhase.Down"/> presses and a <see cref="PenPhase.Up"/>
    /// lets go of, as <see cref="PointerEvent.Button"/> counts them: the left button for the tip, and
    /// what the platform makes of a barrel button. 0 for the other phases.</param>
    public record PenInput(long PenId, PenPhase Phase, float X, float Y, PenState State, KeyModifiers Modifiers,
        int Button = PointerEvent.LeftButton) : InputEvent;
    /// <param name="KeyCode">The key, by its position on a US layout.</param>
    /// <param name="Modifiers">The modifiers held with it.</param>
    /// <param name="IsDown">Pressed rather than released.</param>
    /// <param name="IsRepeat">The key held down, repeating.</param>
    /// <param name="ScanCode">The physical key as the platform reports it: SDL's scancode, which
    /// is the USB HID usage on the keyboard page. 0 when the platform gave none.</param>
    /// <param name="LayoutKey">The character the key types on the layout; see
    /// <see cref="KeyDownEvent.LayoutKey"/>. 0 for none, or not known.</param>
    /// <param name="ModifierKeys">The modifier keys held, left and right apart; see
    /// <see cref="KeyDownEvent.ModifierKeys"/>.</param>
    /// <param name="Text">The text this keystroke typed, which the platform sends next as a
    /// <see cref="TextInputInput"/>; see <see cref="KeyDownEvent.Text"/>. Null when not known.</param>
    public record KeyInput(KeyCode KeyCode, KeyModifiers Modifiers, bool IsDown, bool IsRepeat, ushort ScanCode = 0,
        int LayoutKey = 0, ModifierKeys ModifierKeys = ModifierKeys.None, string? Text = null) : InputEvent;
    public record TextInputInput(string Text) : InputEvent;
    public record TextEditingInput(string Text, int SegmentStart, int SegmentLength) : InputEvent;

    /// <summary>
    /// An edit an input method made in its copy of the focused field (docs/design/SOFT-KEYBOARD.md
    /// §11): [<paramref name="Start"/>, <paramref name="End"/>) of the text it was told
    /// (<see cref="Platform.ITextInputHost.SyncTextInput"/>) became <paramref name="Text"/>, and the
    /// selection is then <paramref name="SelectionStart"/> (its anchor) to <paramref name="SelectionEnd"/>
    /// (the caret). UTF-16 offsets. The copy's text before the edit is named by its length and its Java
    /// string hash (<c>31 * h + c</c> over the UTF-16 units), so the window applies the edit only to the
    /// text it was made on.
    /// </summary>
    internal sealed record InputMethodEditInput(int Start, int End, string Text, int SelectionStart, int SelectionEnd,
        int BaseLength, int BaseHash) : InputEvent
    {
        /// <summary>Java's <c>String.hashCode</c> of <paramref name="text"/>, which an Android input
        /// connection names the text its edit was made on by.</summary>
        public static int JavaHash(string text)
        {
            int h = 0;
            foreach (char c in text) h = unchecked(31 * h + c);
            return h;
        }
    }
    /// <summary>An OS drag entered the window.</summary>
    /// <param name="NativeData">The platform's own data object for the drag, when the platform
    /// has one to give (<see cref="DragData.NativeData"/>); zero otherwise.</param>
    public record DropBeginInput(nint NativeData = 0) : InputEvent;
    /// <summary>Modifiers are sampled from the live keyboard state, not from a key
    /// event: during an OS drag the source application owns the input stream, so no
    /// key press reaches us — but Shift/Ctrl still decide copy-vs-move.</summary>
    /// <param name="X">The pointer, in layout units from the window's top left.</param>
    /// <param name="Y">The pointer, in layout units from the window's top left.</param>
    /// <param name="Modifiers">The keyboard's modifiers at this step.</param>
    /// <param name="Feedback">Filled in while the window handles the event: whether an element
    /// under the point accepts the drag, which a platform that must answer the OS at once
    /// (Windows' drop target) passes on.</param>
    public record DropPositionInput(float X, float Y, KeyModifiers Modifiers = KeyModifiers.None, DropFeedback? Feedback = null) : InputEvent;
    public record DropFileInput(string Path) : InputEvent;
    public record DropTextInput(string Text) : InputEvent;
    /// <summary>The drag was dropped at the last position.</summary>
    /// <param name="Modifiers">The keyboard's modifiers at the drop.</param>
    /// <param name="Feedback">Filled in while the window handles the event: whether an element took the drop.</param>
    public record DropCompleteInput(KeyModifiers Modifiers = KeyModifiers.None, DropFeedback? Feedback = null) : InputEvent;
    /// <summary>The drag left the window, or was called off, without a drop.</summary>
    public record DropCancelInput() : InputEvent;
}

/// <summary>What a finger did (<see cref="InputEvent.TouchInput"/>).</summary>
public enum TouchPhase
{
    /// <summary>It touched the window.</summary>
    Down,
    /// <summary>It moved.</summary>
    Move,
    /// <summary>It left the window: lifted.</summary>
    Up,
    /// <summary>The system took it: a system gesture, a call. No release follows.</summary>
    Cancel,
}

/// <summary>What a pen did (<see cref="InputEvent.PenInput"/>).</summary>
public enum PenPhase
{
    /// <summary>It moved, in the air or along the surface, or it is held another way: harder, at another
    /// angle, with a button down.</summary>
    Move,
    /// <summary>It pressed a button: the tip touched, or a button on the barrel was pressed where the
    /// platform makes that a click of its own.</summary>
    Down,
    /// <summary>It let that button go.</summary>
    Up,
    /// <summary>It was lifted out of reach, or left the window.</summary>
    Leave,
    /// <summary>The system took it while it pressed. No release follows.</summary>
    Cancel,
}
