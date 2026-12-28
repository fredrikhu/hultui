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

namespace HultUI.Godot.EngineTests;

/// <summary>Keys, and the one focus Godot has for the whole game.</summary>
public partial class KeyTests : Stage
{
    private static readonly Vector2 Empty = new(700, 500);
    private GButton _before = null!;
    private LineEdit _after = null!;
    private ButtonElement _first = null!;
    private TextInputElement _field = null!;
    private ButtonElement _last = null!;
    private int _clicks;

    /// <summary>A Godot button, a control with a button, a field and a button, and a Godot field.</summary>
    private async Task<HultUIControl> Form()
    {
        Layer.AddChild(_before = new GButton { Text = "Before", Position = new Vector2(500, 0) });
        var ui = await Show(() => Flex.Column(gap: 8).Children(
            _first = Button.New("First").OnClick(_ => _clicks++),
            _field = TextInput.New("").Width(200).Height(34),
            _last = Button.New("Last")));
        Layer.AddChild(_after = new LineEdit { Position = new Vector2(500, 60), Size = new Vector2(160, 32) });
        await Frames(2);
        return ui;
    }

    [EngineTest]
    public async Task What_is_typed_in_a_field_is_not_the_games()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        Equal(_field, ui.Window!.FocusedElement);
        await Type("Åse 東京 😀 wasd");
        Equal("Åse 東京 😀 wasd", _field.Text);
        Equal(0, GameKeys.Count);
        Equal(0, GameKeyUps.Count);
        await Press(Key.Backspace);
        await Press(Key.Left);
        await Press(Key.Delete);
        Equal("Åse 東京 😀 wa", _field.Text);
        Equal(0, GameKeys.Count);
    }

    [EngineTest]
    public async Task What_nobody_uses_is_the_games()
    {
        var ui = await Form();
        await Press(Key.W);
        await Click(Middle(ui, _first));
        await Press(Key.F5);
        await Press(Key.Escape);
        await Press(Key.W);
        Check(GameKeys.SequenceEqual([Key.W, Key.F5, Key.Escape, Key.W]), string.Join(",", GameKeys));
        Check(GameKeyUps.SequenceEqual([Key.W, Key.F5, Key.Escape, Key.W]), string.Join(",", GameKeyUps));
        GameKeys.Clear();
        // The button's own keys are not.
        await Press(Key.Space);
        Equal(2, _clicks);
        Equal(0, GameKeys.Count);
    }

    [EngineTest]
    public async Task Shortcuts_go_by_the_layout()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        await Type("abc");
        // Ctrl+A on a French keyboard, where A is in Q's place.
        Push(new InputEventKey { PhysicalKeycode = Key.Q, Keycode = Key.A, KeyLabel = Key.A, Pressed = true, CtrlPressed = true });
        await Frames(1);
        await Press(Key.Delete);
        Equal("", _field.Text);
    }

    [EngineTest]
    public async Task Tab_goes_in_through_and_out()
    {
        var ui = await Form();
        _before.GrabFocus();
        await Press(Key.Tab);
        Equal<Control?>(ui, FocusOwner(this));
        Equal(_first, ui.Window!.FocusedElement);
        await Press(Key.Tab);
        Equal(_field, ui.Window.FocusedElement);
        Check(ui.IsTyping);
        await Press(Key.Tab);
        Equal(_last, ui.Window.FocusedElement);
        await Press(Key.Tab);
        Equal<Control?>(_after, FocusOwner(this));
        Check(ui.Window.FocusedElement is null);

        // And back, where the end it comes in at is told by the keys that are held.
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = true, ShiftPressed = true });
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Tab, Keycode = Key.Tab, Pressed = true, ShiftPressed = true });
        await Frames(2);
        Equal<Control?>(ui, FocusOwner(this));
        Equal(_last, ui.Window.FocusedElement);
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Tab, Keycode = Key.Tab, Pressed = false, ShiftPressed = true });
        for (int i = 0; i < 3; i++) await Press(Key.Tab, shift: true);
        Equal<Control?>(_before, FocusOwner(this));
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = false });
        await Frames(2);
        Equal(0, GameKeys.Count(k => k == Key.Tab));
    }

    [EngineTest]
    public async Task Tab_goes_round_where_there_is_no_other_control()
    {
        var ui = await Form();
        _before.Hide();
        _after.Hide();
        ui.GrabFocus();
        await Frames(1);
        Equal(_first, ui.Window!.FocusedElement);
        foreach (var next in (Element[])[_field, _last, _first, _field])
        {
            await Press(Key.Tab);
            Equal(next, ui.Window.FocusedElement);
        }
        foreach (var previous in (Element[])[_first, _last, _field])
        {
            await Press(Key.Tab, shift: true);
            Equal(previous, ui.Window.FocusedElement);
        }
        Equal(0, GameKeys.Count(k => k == Key.Tab));
    }

    [EngineTest]
    public async Task A_click_in_the_game_gives_it_the_keys()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        Check(ui.IsTyping && HultUIApplicationHost.IsTyping);
        await Click(Empty);
        Check(!ui.IsTyping && !HultUIApplicationHost.IsTyping);
        Check(ui.Window!.FocusedElement is null);
        Equal<Control?>(null, FocusOwner(this));
        await Press(Key.W);
        Check(GameKeys.SequenceEqual([Key.W]), string.Join(",", GameKeys));
        Equal("", _field.Text);

        // One on a panel that takes no keys does not.
        await Click(Middle(ui, _field));
        await Click(Middle(ui, _field));
        Check(ui.IsTyping);
    }

    // Godot focuses the control before the press reaches it, and a control reached by Tab begins at its first element.
    [EngineTest]
    public async Task A_click_goes_straight_to_what_was_clicked()
    {
        const string setting = "gui/common/show_focus_state_on_pointer_event";
        var before = ProjectSettings.GetSetting(setting);
        try
        {
            // 1 is Godot's own way, a focus from a click does not show. 2 is a project that wants to see it.
            // A game can also hand a viewport events of its own making: then no button is down as Input sees it.
            foreach (var (shown, pushed) in new[] { (1, false), (2, false), (1, true) })
            {
                ProjectSettings.SetSetting(setting, shown);
                var ui = await Form();
                int first = 0;
                _first.On<FocusEvent>(_ => first++);
                var at = Middle(ui, _field);
                await Move(at);
                // From the window's side: what is held down is asked for there.
                if (pushed) await Click(at);
                at = GetWindow().GetFinalTransform() * at;
                foreach (bool pressed in pushed ? [] : new[] { true, false })
                {
                    Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at, ButtonMask = pressed ? MouseButtonMask.Left : 0 });
                    await Frames(2);
                }
                Equal(_field, ui.Window!.FocusedElement);
                Equal(0, first, $"times the first element had the focus, with {shown}, {pushed}");
                foreach (var child in Layer.GetChildren()) child.QueueFree();
                await Frames(3);
            }
        }
        finally { ProjectSettings.SetSetting(setting, before); }
    }

    [EngineTest]
    public async Task Typing_is_only_in_a_field()
    {
        var ui = await Form();
        await Click(Middle(ui, _first));
        Equal(_first, ui.Window!.FocusedElement);
        Check(!ui.IsTyping);
        await Click(Middle(ui, _field));
        Check(ui.IsTyping);
        ui.Visible = false;
        Check(!ui.IsTyping);
        ui.Visible = true;
        await Click(Middle(ui, _field));
        Check(ui.IsTyping);
        _after.GrabFocus();
        Check(!ui.IsTyping);
    }

    [EngineTest]
    public async Task Escape_closes_a_dialog_and_is_not_the_games()
    {
        var ui = await Form();
        bool? answer = null;
        Application.InvokeOnMainThread(async () => answer = await Dialog.Confirm(ui.Window!, "Quit?", "Really?", "Quit", "Stay"));
        await Still(ui);
        // It takes the focus on its own: nobody else had it.
        Equal<Control?>(ui, FocusOwner(this));
        await Press(Key.Escape);
        await Until(() => answer == false);
        Equal(0, GameKeys.Count);
    }

    [EngineTest]
    public async Task There_is_one_focus()
    {
        var ui = await Form();
        // With nobody holding Godot's, HultUI's takes it along.
        _field.Focus();
        await Frames(2);
        Equal<Control?>(ui, FocusOwner(this));
        Check(ui.IsTyping);
        // With another control holding it, that one keeps it.
        _after.GrabFocus();
        Check(ui.Window!.FocusedElement is null);
        _field.Focus();
        await Frames(2);
        Equal<Control?>(_after, FocusOwner(this));
        Check(ui.Window.FocusedElement is null);
        // Asked for by code: the first element, or the one that was picked.
        ui.GrabFocus();
        Equal(_first, ui.Window.FocusedElement);
        _field.Focus();
        await Frames(2);
        Equal(_field, ui.Window.FocusedElement);
        await Type("x");
        Equal("x", _field.Text);
    }

    [EngineTest]
    public async Task A_control_that_takes_no_focus_gets_no_keys()
    {
        var ui = await Form();
        ui.FocusMode = Control.FocusModeEnum.None;
        await Click(Middle(ui, _first));
        Equal(1, _clicks);
        await Click(Middle(ui, _field));
        await Frames(2);
        await Type("w");
        Equal("", _field.Text);
        Check(!ui.IsTyping);
        Check(GameKeys.SequenceEqual([Key.W]), string.Join(",", GameKeys));
    }

    [EngineTest]
    public async Task A_key_held_down_repeats()
    {
        var ui = await Form();
        await Click(Middle(ui, _field));
        await Down(Key.A, unicode: 'a');
        await Down(Key.A, echo: true, unicode: 'a');
        await Down(Key.A, echo: true, unicode: 'a');
        await Up(Key.A);
        Equal("aaa", _field.Text);
    }

    [EngineTest]
    public async Task A_password_is_typed_too()
    {
        TextInputElement secret = null!;
        var ui = await Show(() => secret = TextInput.New("").Password().Width(200).Height(34));
        await Click(Middle(ui, secret));
        await Type("abc");
        Equal("abc", secret.Text);
        Check(ui.IsTyping && !ui.PlatformWindow!.TextInput.Composes);
    }

    [EngineTest]
    public async Task Without_a_clipboard_or_dialogs_nothing_breaks()
    {
        if (DisplayServer.GetName() != "headless") return;
        var ui = await Form();
        await Click(Middle(ui, _field));
        await Type("abc");
        await Press(Key.A, ctrl: true);
        await Press(Key.C, ctrl: true);
        await Press(Key.V, ctrl: true);
        Equal("abc", _field.Text);
        Check(!ui.PlatformWindow!.FileDialogs.IsAvailable);
        Equal(null, await ui.PlatformWindow.FileDialogs.OpenFileAsync());
    }
}
