using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using GButton = Godot.Button;
using InputEvent = Godot.InputEvent;
using Slider = HultUI.Core.Builders.Slider;

namespace HultUI.Godot.EngineTests;

/// <summary>A game played with a gamepad: its menus, and the focus between them and Godot's own controls.</summary>
public partial class GamepadTests : Stage
{
    private readonly List<string> _clicked = [];
    private ButtonElement[] _keys = null!;

    private ButtonElement Key(string label) => Button.New(label).Width(100).Height(40).OnClick(_ => _clicked.Add(label));

    /// <summary>Buttons A to F in three rows of two, 100 by 40 with 20 between, in a control of their size.</summary>
    private async Task<HultUIControl> Menu(Vector2 at, string letters = "ABCDEF")
    {
        var keys = letters.Select(c => Key(c.ToString())).ToArray();
        _keys ??= keys;
        var ui = await Show(() => Flex.Column(gap: 20).Children(Enumerable.Range(0, letters.Length / 2)
            .Select(row => (Element)Flex.Row(gap: 20).Children(keys[row * 2], keys[row * 2 + 1])).ToArray()), new Rect2(at, new Vector2(220, 160)));
        return ui;
    }

    private GButton Other(string text, Vector2 at)
    {
        var button = new GButton { Text = text, Position = at, Size = new Vector2(100, 40) };
        Layer.AddChild(button);
        return button;
    }

    private static string? Focused(HultUIControl ui) => (ui.Window?.FocusedElement as ButtonElement)?.Label;

    [EngineTest]
    public async Task A_menu_is_played_with_the_D_pad_and_A()
    {
        var ui = await Menu(new Vector2(300, 200));
        // As for Godot's own menus: the game says where the player begins.
        ui.GrabFocus();
        await Frames(2);
        Equal("A", Focused(ui));
        await Pad(JoyButton.DpadDown);
        Equal("C", Focused(ui));
        await Pad(JoyButton.DpadRight);
        Equal("D", Focused(ui));
        await Pad(JoyButton.DpadUp, JoyButton.DpadLeft);
        Equal("A", Focused(ui));
        await Pad(JoyButton.DpadDown, JoyButton.DpadDown, JoyButton.A);
        Equal("E", string.Join(",", _clicked));
        // The game's own are those that are nobody's, and what HultUI had no use for.
        Equal("", string.Join(",", GamePad));
        await Pad(JoyButton.DpadDown);
        Equal("E", Focused(ui));
        await Pad(JoyButton.X, JoyButton.B, JoyButton.LeftShoulder);
        Equal("DpadDown,-DpadDown,X,-X,B,-B,LeftShoulder,-LeftShoulder", string.Join(",", GamePad));
    }

    [EngineTest]
    public async Task One_push_of_the_stick_is_one_step()
    {
        var ui = await Menu(new Vector2(300, 200));
        ui.GrabFocus();
        // It says where it is again and again on its way, and trembles about the half, where it begins to count.
        await Stick(JoyAxis.LeftY, 0.1f, 0.4f, 0.52f, 0.49f, 0.51f, 0.48f, 0.6f, 0.95f, 1f, 0.97f);
        Equal("C", Focused(ui));
        await Stick(JoyAxis.LeftY, 0.55f, 0.45f);
        await Stick(JoyAxis.LeftY, 0.3f, 0f);
        Equal("C", Focused(ui));
        await Stick(JoyAxis.LeftY, 0.7f, 0f);
        Equal("E", Focused(ui));
        // Across at one go, and sideways with the other axis at rest.
        await Stick(JoyAxis.LeftX, 0.8f);
        Equal("F", Focused(ui));
        await Stick(JoyAxis.LeftY, 0.02f, -0.01f);
        await Stick(JoyAxis.LeftX, -0.8f);
        Equal("E", Focused(ui));
        await Stick(JoyAxis.LeftX, 0f);
        // The game sees the stick at rest, and never where it was a menu's.
        Check(GamePad.All(p => float.Parse(p.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture) is > -0.45f and < 0.45f), string.Join(",", GamePad));
        Equal("LeftX 0", GamePad[^1]);
        GamePad.Clear();
        // The other stick is the game's, and so is this one past the edge.
        await Stick(JoyAxis.RightY, 1f, 0f);
        await Stick(JoyAxis.LeftY, 0.9f, 1f, 0f);
        Equal("E", Focused(ui));
        Equal("RightY 1,RightY 0,LeftY 0.9,LeftY 1,LeftY 0", string.Join(",", GamePad));
    }

    [EngineTest]
    public async Task Held_down_it_runs_on()
    {
        double value = 50;
        SliderElement slider = null!;
        var ui = await Show(() => Flex.Column(gap: 8).Children(
            slider = Slider.New(50, 0, 100).Step(1).Width(200).OnValueChanged(v => value = v), Key("Below")));
        ui.GrabFocus();
        await Frames(2);
        Equal<Element?>(slider, ui.Window!.FocusedElement);
        await Pad(JoyButton.DpadRight);
        Equal(51, value);
        await Pad(JoyButton.DpadRight, true);
        Equal(52, value);
        // Half a second, then twenty a second, by the clock and not by the game's time.
        Engine.TimeScale = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Until(() => value > 52);
        Check(clock.Elapsed.TotalSeconds is > 0.4 and < 0.75, $"the first after {clock.Elapsed.TotalSeconds:0.00} s");
        clock.Restart();
        await Until(() => value >= 63);
        Check(clock.Elapsed.TotalSeconds is > 0.4 and < 0.75, $"ten more in {clock.Elapsed.TotalSeconds:0.00} s");
        await Pad(JoyButton.DpadRight, false);
        double at = value;
        await Seconds(0.7);
        Equal(at, value);
        // Up and down leave a slider.
        await Pad(JoyButton.DpadDown);
        Equal("Below", Focused(ui));

        // A confirms once however long it is held.
        await Pad(JoyButton.A, true);
        await Seconds(0.8);
        await Pad(JoyButton.A, false);
        Equal("Below", string.Join(",", _clicked));
    }

    [EngineTest]
    public async Task It_stops_where_the_release_was_not_heard()
    {
        double value = 50;
        var ui = await Show(() => Slider.New(50, 0, 100).Step(1).Width(200).OnValueChanged(v => value = v));
        ui.GrabFocus();
        // The game is paused under it: a paused control hears nothing.
        ui.ProcessMode = ProcessModeEnum.Pausable;
        await Pad(JoyButton.DpadRight, true);
        await Until(() => value >= 53);
        GetTree().Paused = true;
        await Pad(JoyButton.DpadRight, false);
        double at = value;
        await Seconds(0.3);
        GetTree().Paused = false;
        await Seconds(0.7);
        Equal(at, value);
        // The focus goes while it is held.
        await Pad(JoyButton.DpadRight, true);
        await Until(() => value >= at + 3);
        ui.ReleaseFocus();
        at = value;
        await Seconds(0.3);
        ui.GrabFocus();
        await Seconds(0.7);
        Equal(at, value);
        await Pad(JoyButton.DpadRight, false);
    }

    [EngineTest]
    public async Task The_focus_comes_in_where_it_comes_from()
    {
        var ui = await Menu(new Vector2(300, 200));
        var above = Other("Above", new Vector2(420, 100));
        var left = Other("Left", new Vector2(100, 320));
        var right = Other("Right", new Vector2(620, 260));
        var below = Other("Below", new Vector2(300, 460));
        foreach (var (from, way, back, to) in new[]
        {
            (above, JoyButton.DpadDown, JoyButton.DpadUp, "B"),
            (left, JoyButton.DpadRight, JoyButton.DpadLeft, "E"),
            (right, JoyButton.DpadLeft, JoyButton.DpadRight, "D"),
            (below, JoyButton.DpadUp, JoyButton.DpadDown, "E"),
        })
        {
            from.GrabFocus();
            await Pad(way);
            Equal<Control?>(ui, FocusOwner(this));
            Equal(to, Focused(ui), $"from {from.Text}");
            Check(ui.Window!.ArrowKeysMoveFocus);
            // And out again: HultUI has nothing that way.
            await Pad(back);
            Equal<Control?>(from, FocusOwner(this));
            Check(ui.Window.FocusedElement is null);
        }
        // The arrows of a keyboard come in the same way.
        below.GrabFocus();
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = global::Godot.Key.Up, Keycode = global::Godot.Key.Up, Pressed = pressed });
            await Frames(2);
        }
        Equal("E", Focused(ui));
        Check(!ui.Window!.ArrowKeysMoveFocus);
        // By Tab it is an end.
        below.GrabFocus();
        ui.GrabFocus();
        Equal("A", Focused(ui));
        // Godot lets the game hear the release of what moved its focus.
        Check(GamePad.All(p => p.StartsWith('-')), string.Join(",", GamePad));
    }

    [EngineTest]
    public async Task It_comes_in_there_at_any_size_too()
    {
        // The player's zoom and a parent's scale: the menu is four times as large, its rows 160 high and 80 apart.
        var ui = await Menu(Vector2.Zero);
        ui.UserScale = 2;
        ui.Size *= 2;
        ui.Scale = new Vector2(2, 2);
        ui.Position = new Vector2(100, 0);
        await Still(ui);
        foreach (var (y, to) in new[] { (60, "A"), (300, "C"), (540, "E") })
        {
            Other("Left", new Vector2(0, y)).GrabFocus();
            await Pad(JoyButton.DpadRight);
            Equal(to, Focused(ui), $"from {y}");
        }
    }

    // Godot looks beside the whole control, and beside one that covers the screen there is nothing.
    [EngineTest]
    public async Task A_control_over_everything_has_the_neighbours_the_game_gives_it()
    {
        var ui = await Show(() => Flex.Row(gap: 20).Children(Key("A"), Key("B")));
        var other = Other("Godot's", new Vector2(600, 0));
        int pressed = 0;
        other.Pressed += () => pressed++;
        ui.GrabFocus();
        await Pad(JoyButton.DpadRight, JoyButton.DpadRight);
        Equal("B", Focused(ui));
        ui.FocusNeighborRight = ui.GetPathTo(other);
        await Pad(JoyButton.DpadRight);
        Equal<Control?>(other, FocusOwner(this));
        // A new project has no button of the gamepad that presses one of Godot's.
        await Pad(JoyButton.A);
        Equal(0, pressed);
        await Pad(JoyButton.DpadLeft);
        Equal("B", Focused(ui));
        await Pad(JoyButton.A);
        Equal("B", string.Join(",", _clicked));
    }

    [EngineTest]
    public async Task One_push_of_the_stick_crosses_and_goes_no_further()
    {
        var ui = await Menu(new Vector2(300, 200));
        var above = Other("Above", new Vector2(300, 100));
        var below = Other("Below", new Vector2(300, 460));
        above.GrabFocus();
        await Stick(JoyAxis.LeftY, 0.3f, 0.6f, 0.8f, 1f, 0.9f);
        Equal("A", Focused(ui));
        // Nor does it run on: the push was another control's.
        await Seconds(0.8);
        Equal("A", Focused(ui));
        await Stick(JoyAxis.LeftY, 0f, 1f, 0f, 1f, 0f);
        Equal("E", Focused(ui));
        await Stick(JoyAxis.LeftY, 0.6f, 0.8f, 1f, 0f);
        Equal<Control?>(below, FocusOwner(this));
        await Stick(JoyAxis.LeftY, -0.6f, -0.8f, -1f, 0f);
        Equal("E", Focused(ui));
    }

    [EngineTest]
    public async Task Between_two_of_ours_it_stays_in_the_row()
    {
        var one = await Menu(new Vector2(100, 200));
        var two = await Menu(new Vector2(400, 200), "GHIJKL");
        one.GrabFocus();
        await Pad(JoyButton.DpadDown, JoyButton.DpadDown, JoyButton.DpadRight, JoyButton.DpadRight);
        Equal<Control?>(two, FocusOwner(this));
        Equal("K", Focused(two));
        Check(one.Window!.FocusedElement is null);
        await Pad(JoyButton.DpadUp, JoyButton.DpadUp, JoyButton.DpadLeft);
        Equal("B", Focused(one));
        Check(two.Window!.FocusedElement is null);
    }

    [EngineTest]
    public async Task B_closes_what_is_open_and_is_then_the_games()
    {
        var ui = await Menu(new Vector2(300, 200));
        bool? answer = null;
        Application.InvokeOnMainThread(async () => answer = await Dialog.Confirm(ui.Window!, "Quit?", "Really?", "Quit", "Stay"));
        await Still(ui);
        Equal<Control?>(ui, FocusOwner(this));
        // The dialog keeps it, whatever is beside.
        Other("Beside", new Vector2(620, 260));
        await Pad(JoyButton.DpadRight, JoyButton.DpadRight, JoyButton.DpadRight);
        Equal<Control?>(ui, FocusOwner(this));
        await Pad(JoyButton.B);
        await Until(() => answer == false);
        Equal("", string.Join(",", GamePad));
        await Still(ui);
        await Pad(JoyButton.B);
        Equal("B,-B", string.Join(",", GamePad));
    }

    [EngineTest]
    public async Task A_list_that_drops_down_is_opened_and_chosen_from()
    {
        int chosen = 0;
        var ui = await Show(() => Flex.Column(gap: 8).AlignItems(Core.Layout.AlignItems.FlexStart).Children(
            Dropdown.New(["Low", "Medium", "High"], 0).Changed(i => chosen = i).Width(160), Key("Below")));
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown);
        Equal("Below", Focused(ui));
        await Pad(JoyButton.DpadUp, JoyButton.A, JoyButton.DpadDown, JoyButton.DpadDown, JoyButton.A);
        Equal(2, chosen);
        await Still(ui);
        await Pad(JoyButton.DpadDown);
        Equal("Below", Focused(ui));
    }

    [EngineTest]
    public async Task A_field_waits_for_A_or_the_keyboard()
    {
        TextInputElement field = null!, other = null!;
        var ui = await Show(() => Flex.Column(gap: 8).Children(Key("Top"), field = TextInput.New("").Width(200).Height(34),
            other = TextInput.New("").Width(200).Height(34)));
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown);
        Equal<Element?>(field, ui.Window!.FocusedElement);
        // The player goes past it, and the game's own keys are not a field's.
        Check(!ui.IsTyping);
        await Pad(JoyButton.A);
        Check(ui.IsTyping);
        await Type("ab");
        Equal("ab", field.Text);

        await Pad(JoyButton.DpadDown);
        Equal<Element?>(other, ui.Window.FocusedElement);
        Check(!ui.IsTyping);
        await Type("w");
        Equal("w", other.Text);
        Check(ui.IsTyping);
        Equal(0, GameKeys.Count);
    }

    [EngineTest]
    public async Task The_keyboard_and_the_mouse_have_their_own_ways()
    {
        var ui = await Menu(new Vector2(300, 200));
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown);
        Equal("C", Focused(ui));
        Check(ui.Window!.ArrowKeysMoveFocus);
        // A keyboard walks with Tab, and an arrow nobody uses is Godot's.
        await Press(global::Godot.Key.Down);
        Equal("C", Focused(ui));
        Check(GameKeys.SequenceEqual([global::Godot.Key.Down]), string.Join(",", GameKeys));
        await Press(global::Godot.Key.Tab);
        Equal("D", Focused(ui));
        await Pad(JoyButton.DpadDown);
        Equal("F", Focused(ui));
        await Click(Middle(ui, _keys[0]));
        Check(!ui.Window.ArrowKeysMoveFocus);
        await Pad(JoyButton.DpadRight);
        Equal("B", Focused(ui));
        await Touch(Middle(ui, _keys[2]), true);
        await Touch(Middle(ui, _keys[2]), false);
        Check(!ui.Window.ArrowKeysMoveFocus);
    }

    // HultUI keeps something focused while the arrows move the focus: a television has nothing else to go by.
    [EngineTest]
    public async Task It_does_not_take_the_focus_back()
    {
        var ui = await Menu(new Vector2(300, 200));
        var other = Other("Other", new Vector2(700, 600));
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown);
        other.GrabFocus();
        await Still(ui);
        int drawn = ui.Picture!.Uploads;
        await Frames(20);
        Equal<Control?>(other, FocusOwner(this));
        Check(ui.Window!.FocusedElement is null && !ui.Window.ArrowKeysMoveFocus);
        Equal(drawn, ui.Picture.Uploads, "pictures drawn while nothing changes");
        // Nor from the game, with no control focused.
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown);
        ui.ReleaseFocus();
        await Frames(5);
        Equal<Control?>(null, FocusOwner(this));
        _clicked.Clear();
        GamePad.Clear();
        await Pad(JoyButton.A);
        Equal(0, _clicked.Count);
        Equal("A,-A", string.Join(",", GamePad));
    }

    [EngineTest]
    public async Task The_projects_own_buttons_go_first()
    {
        var a = new InputEventJoypadButton { ButtonIndex = JoyButton.A, Device = -1 };
        var b = new InputEventJoypadButton { ButtonIndex = JoyButton.B, Device = -1 };
        var shoulder = new InputEventJoypadButton { ButtonIndex = JoyButton.RightShoulder, Device = -1 };
        // As on a console that confirms with the right one, and a shoulder button for Tab.
        InputMap.ActionAddEvent("ui_accept", b);
        InputMap.ActionAddEvent("ui_cancel", a);
        InputMap.ActionAddEvent("ui_focus_next", shoulder);
        try
        {
            var ui = await Menu(new Vector2(300, 200));
            ui.GrabFocus();
            await Pad(JoyButton.B);
            Equal("A", string.Join(",", _clicked));
            await Pad(JoyButton.A);
            Equal("A", string.Join(",", _clicked));
            Equal("A,-A", string.Join(",", GamePad));
            await Pad(JoyButton.RightShoulder);
            Equal("B", Focused(ui));
            // Something else that confirms leaves A nothing to do.
            InputMap.ActionEraseEvent("ui_cancel", a);
            GamePad.Clear();
            await Pad(JoyButton.A);
            Equal("A", string.Join(",", _clicked));
            Equal("A,-A", string.Join(",", GamePad));
        }
        finally
        {
            foreach (var (action, bound) in new[] { ("ui_accept", b), ("ui_cancel", a), ("ui_focus_next", shoulder) })
                if (InputMap.ActionHasEvent(action, bound)) InputMap.ActionEraseEvent(action, bound);
        }
    }

    [EngineTest]
    public async Task An_action_the_game_makes_is_one_too()
    {
        var ui = await Menu(new Vector2(300, 200));
        ui.GrabFocus();
        foreach (string action in new[] { "ui_down", "ui_right", "ui_accept" })
        foreach (bool pressed in new[] { true, false })
        {
            Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = pressed });
            await Frames(2);
        }
        Equal("D", string.Join(",", _clicked));
    }

    [EngineTest]
    public async Task Resume_closes_the_menu()
    {
        HultUIControl ui = null!;
        int resumed = 0;
        ui = await Show(() => Button.New("Resume").OnClick(_ => { resumed++; ui.QueueFree(); }));
        ui.GrabFocus();
        await Pad(JoyButton.A, true);
        await Frames(3);
        Check(!IsInstanceValid(ui));
        await Pad(JoyButton.A, false);
        Equal(1, resumed);
        // Or hides it, or closes the window it is to HultUI, and the next time it is there again.
        ui = await Show(() => Flex.Column(gap: 8).Children(
            Button.New("Hide").OnClick(_ => { resumed++; ui.Visible = false; }),
            Button.New("Close").OnClick(_ => { resumed++; ui.Window!.Close(); })));
        ui.GrabFocus();
        await Pad(JoyButton.A);
        Equal(2, resumed);
        Equal<Control?>(null, FocusOwner(this));
        await Pad(JoyButton.A);
        Equal(2, resumed);
        ui.Visible = true;
        ui.GrabFocus();
        await Pad(JoyButton.DpadDown, JoyButton.A);
        Equal(3, resumed);
        Check(ui.Window is null);
        await Pad(JoyButton.DpadDown, JoyButton.A);
        Equal(3, resumed);
    }

    private async Task Seconds(double seconds)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds) await Frames(1);
    }
}
