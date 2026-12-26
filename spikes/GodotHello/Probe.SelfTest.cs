using Godot;
using HultUI.Core.Elements;

namespace GodotHello;

// Input through Godot's own path (Viewport.PushInput): what reaches HultUI, what the game gets, and where the focus goes.
public partial class Probe
{
    private async Task SelfTest()
    {
        var ui = Main.Ui;
        var pages = Main.Pages;

        // Pointer.
        await Click(Centre(pages.First));
        Check("a click on a HultUI button presses it", pages.Clicks == 1, pages.Status);
        Check("and the game does not see it", Main.GameClicks == 0, Main.GameClicks);
        var empty = new Vector2(GetViewport().GetVisibleRect().Size.X / 2 - 60, GetViewport().GetVisibleRect().Size.Y - 60);
        await Click(empty);
        Check("a click between the panels is the game's", Main.GameClicks == 1, Main.GameClicks);
        Check("and presses nothing in HultUI", pages.Clicks == 1, pages.Clicks);
        await Click(Main.Before.GetGlobalRect().GetCenter());
        Check("a Godot button under the see-through part is reached", GetViewport().GuiGetFocusOwner() == Main.Before, GetViewport().GuiGetFocusOwner()?.Name);

        // Wheel, and nothing drawn when nothing changes.
        float before = pages.List.ScrollOffsetY;
        Push(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 3, Position = Centre(pages.List), GlobalPosition = Centre(pages.List) });
        await Frames(40);
        Check("the wheel scrolls the list", pages.List.ScrollOffsetY > before, pages.List.ScrollOffsetY);
        await Click(empty);
        await Frames(90);
        int uploads = ui.Uploads;
        await Frames(30);
        Check("an unchanged UI uploads nothing in 30 frames", ui.Uploads == uploads, ui.Uploads - uploads);

        // Text.
        await Click(Centre(pages.Name));
        Check("a click focuses the field", ui.Window.FocusedElement == pages.Name, ui.Window.FocusedElement?.GetType().Name);
        Check("the pointer over the field is a text cursor", ui.MouseDefaultCursorShape == Control.CursorShape.Ibeam, ui.MouseDefaultCursorShape);
        Main.GameKeys.Clear();
        await Type("Åse 東京 x");
        Check("typed text arrives", pages.Name.Text == "Åse 東京 x", pages.Name.Text);
        Check("and none of it reaches the game", Main.GameKeys.Count == 0, string.Join(",", Main.GameKeys));
        await Press(Key.Backspace);
        await Press(Key.Backspace);
        Check("Backspace deletes", pages.Name.Text == "Åse 東京", pages.Name.Text);
        // Only when asked for: this is the clipboard of whoever sits at the computer.
        if (Main.Arg("clipboard") == "yes")
        {
            await Press(Key.A, ctrl: true);
            await Press(Key.C, ctrl: true);
            Check("Ctrl+A and Ctrl+C copy", DisplayServer.ClipboardGet() == "Åse 東京", DisplayServer.ClipboardGet());
        }

        // Keys nobody used.
        Main.GameKeys.Clear();
        await Press(Key.F5);
        Check("a key HultUI does not use is the game's", Main.GameKeys.Contains(Key.F5), string.Join(",", Main.GameKeys));
        Main.GameKeys.Clear();
        await Press(Key.Escape);
        Check("Escape with nothing open is the game's", Main.GameKeys.Contains(Key.Escape), string.Join(",", Main.GameKeys));

        // A dialog takes the pointer and Escape.
        await Click(Centre(pages.Quit));
        await Frames(40);
        int clicks = Main.GameClicks;
        await Click(empty);
        Check("an open dialog takes the clicks beside it", Main.GameClicks == clicks, Main.GameClicks - clicks);
        await Frames(10);
        Check("a click beside the dialog closed it", pages.DialogAnswer == false, pages.DialogAnswer);
        await Click(Centre(pages.Quit));
        await Frames(40);
        Main.GameKeys.Clear();
        await Press(Key.Escape);
        await Frames(40);
        Check("Escape closes a dialog, and is not the game's too", pages.DialogAnswers == 2 && Main.GameKeys.Count == 0, $"{pages.DialogAnswers} answers, game saw {Main.GameKeys.Count}");
        Check("the await after the dialog resumed on Godot's thread", pages.DialogThread == System.Environment.CurrentManagedThreadId, pages.DialogThread);

        // Focus across the edge, by Tab.
        Main.Before.GrabFocus();
        var focus = new List<string>();
        for (int i = 0; i < 30; i++) { if (focus.LastOrDefault() != Called(ui.Window.FocusedElement)) focus.Add(Called(ui.Window.FocusedElement)); await Frames(1); }
        Check("nothing in HultUI keeps the focus while Godot has it", ui.Window.FocusedElement is null, string.Join(" > ", focus));
        await Press(Key.Tab);
        Check("Tab goes from Godot's button into HultUI, first element", GetViewport().GuiGetFocusOwner() == ui && ui.Window.FocusedElement == pages.Name,
            $"{GetViewport().GuiGetFocusOwner()?.Name}, {ui.Window.FocusedElement?.GetType().Name}");
        Main.GameKeys.Clear();
        pages.Name.Text = "";
        await Type("wasd");
        Check("typing in a field reached by Tab does not move the player", pages.Name.Text == "wasd" && Main.GameKeys.Count == 0, $"{pages.Name.Text}, game saw {Main.GameKeys.Count}");
        int stops = 1;
        while (GetViewport().GuiGetFocusOwner() == ui && stops < 40) { await Press(Key.Tab); stops++; }
        Check("Tab leaves HultUI at its end for Godot's field", GetViewport().GuiGetFocusOwner() == Main.After, $"{GetViewport().GuiGetFocusOwner()?.Name} after {stops}");
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = true, ShiftPressed = true });
        await Frames(2);
        await Press(Key.Tab, shift: true);
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = false });
        Check("Shift+Tab comes back to HultUI's last element", GetViewport().GuiGetFocusOwner() == ui && ui.Window.FocusedElement == pages.List, ui.Window.FocusedElement?.GetType().Name);

        // Gamepad.
        await Click(Centre(pages.Name));
        await Frames(2);
        var path = new List<string> { Called(ui.Window.FocusedElement) };
        for (int i = 0; i < 12 && ui.Window.FocusedElement != pages.Quit; i++)
        {
            await Pad(JoyButton.DpadDown);
            path.Add(Called(ui.Window.FocusedElement));
        }
        await Pad(JoyButton.DpadLeft);
        path.Add(Called(ui.Window.FocusedElement));
        Check("the D-pad walks down to Quit and left to Apply", ui.Window.FocusedElement == pages.First, string.Join(" > ", path));
        int applied = pages.Clicks;
        await Pad(JoyButton.A);
        Check("A presses it", pages.Clicks == applied + 1, pages.Clicks - applied);

        // The control taken out and put back, as a scene change does.
        Main.Layer.RemoveChild(ui);
        ui.QueueFree();
        await Frames(5);
        Check("the control leaves", HultUIHost.ControlCount == 0, HultUIHost.ControlCount);
        var again = Main.AddUi();
        await Frames(10);
        await Click(Centre(Main.Pages.First));
        Check("a second control works after the first is gone", Main.Pages.Clicks == 1 && again.Uploads > 0, $"{Main.Pages.Clicks}, {again.Uploads}");
    }

    private string Called(Element? e) => e is null ? "nothing" : e == Main.Pages.First ? "Apply" : e == Main.Pages.Quit ? "Quit" : e.GetType().Name.Replace("Element", "");

    private static Vector2 Centre(Element e)
    {
        var box = e.WindowBorderBox;
        return new Vector2(box.X + box.Width / 2, box.Y + box.Height / 2);
    }

    // In the root viewport's units, as the event comes from the window before the stretch is undone.
    private void Push(InputEvent e) => GetViewport().PushInput(e, inLocalCoords: true);

    private async Task Click(Vector2 at)
    {
        Push(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await Frames(2);
        Push(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, ButtonMask = MouseButtonMask.Left, Position = at, GlobalPosition = at });
        await Frames(1);
        Push(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at });
        await Frames(2);
    }

    private async Task Press(Key key, bool shift = false, bool ctrl = false)
    {
        Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true, ShiftPressed = shift, CtrlPressed = ctrl });
        await Frames(1);
        Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false, ShiftPressed = shift, CtrlPressed = ctrl });
        await Frames(2);
    }

    private async Task Type(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            // A letter of the keyboard comes with its key, one an input method made without.
            var key = rune.Value is >= 'a' and <= 'z' ? (Key)(rune.Value - 32) : rune.Value == ' ' ? Key.Space : Key.None;
            Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, Unicode = rune.Value, Pressed = true });
            await Frames(1);
            Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = false });
            await Frames(1);
        }
    }

    private async Task Pad(JoyButton button)
    {
        Push(new InputEventJoypadButton { ButtonIndex = button, Pressed = true });
        await Frames(1);
        Push(new InputEventJoypadButton { ButtonIndex = button, Pressed = false });
        await Frames(2);
    }
}
