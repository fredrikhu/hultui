using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using Color = HultUI.Core.Primitives.Color;
using GButton = Godot.Button;
using InputEvent = Godot.InputEvent;
using Slider = HultUI.Core.Builders.Slider;

namespace HultUI.Godot.EngineTests;

/// <summary>Mouse and touch: what HultUI takes, and what the game gets.</summary>
public partial class PointerTests : Stage
{
    private static readonly Vector2 Empty = new(700, 500);

    [EngineTest]
    public async Task A_click_is_HultUIs_or_the_games()
    {
        int clicks = 0;
        ButtonElement button = null!;
        var ui = await Show(() => Box.New().Padding(40).Children(button = Button.New("Go").OnClick(_ => clicks++)));
        await Click(Middle(ui, button));
        Equal((1, 0), (clicks, GameClicks));
        await Click(Empty);
        Equal((1, 1), (clicks, GameClicks));
    }

    [EngineTest]
    public async Task A_control_of_Godot_behind_what_is_empty_is_reached()
    {
        int presses = 0;
        var behind = new GButton { Text = "Behind", Position = new Vector2(600, 450), Size = new Vector2(200, 100) };
        behind.Pressed += () => presses++;
        Layer.AddChild(behind);
        var ui = await Show(() => Box.New().Children(Button.New("Go")));
        await Click(Empty);
        Equal(1, presses);
        // With a background of its own the control has no such places.
        ui.TransparentBackground = false;
        await Frames(2);
        await Click(Empty);
        Equal((1, 0), (presses, GameClicks));
    }

    [EngineTest]
    public async Task The_wheel_scrolls_and_what_nobody_uses_is_the_games()
    {
        ScrollViewElement scroll = null!;
        ButtonElement button = null!;
        var ui = await Show(() => Flex.Row(gap: 40).AlignItems(AlignItems.FlexStart).Children(
            scroll = ScrollView.New().Children(Box.New().Width(200).Height(1000)).Width(200).Height(200), button = Button.New("Go")));
        await Wheel(Middle(ui, scroll));
        await Until(() => scroll.ScrollOffsetY > 0);
        Equal(0, GameWheels);
        await Wheel(Middle(ui, scroll), MouseButton.WheelUp, factor: 20);
        await Until(() => scroll.ScrollOffsetY == 0);
        // A panel is a panel, also where it does not scroll: the camera behind it stays.
        await Wheel(Middle(ui, button));
        Equal(0, GameWheels);
        await Wheel(Empty);
        Equal(1, GameWheels);
    }

    [EngineTest]
    public async Task Two_fingers_on_a_touchpad_scroll()
    {
        ScrollViewElement scroll = null!;
        var ui = await Show(() => scroll = ScrollView.New().Children(Box.New().Width(200).Height(1000)).Width(200).Height(200));
        Push(new InputEventPanGesture { Position = Middle(ui, scroll), Delta = new Vector2(0, 1) });
        await Until(() => scroll.ScrollOffsetY > 0);
    }

    [EngineTest]
    public async Task A_slider_is_dragged_past_its_end()
    {
        SliderElement slider = null!;
        var ui = await Show(() => Box.New().Padding(40).Children(slider = Slider.New(50).Width(200)));
        var at = Middle(ui, slider);
        await Move(at);
        await MouseKey(at, true);
        for (int i = 1; i <= 10; i++) await Move(at + new Vector2(i * 30, i * 20), new Vector2(30, 20), MouseButtonMask.Left);
        await MouseKey(at + new Vector2(300, 200), false);
        Equal(100f, (float)slider.Value);
        Equal(0, GameClicks);
        // The mouse is let go of.
        await Click(Empty);
        Equal(1, GameClicks);
    }

    [EngineTest]
    public async Task The_shape_of_the_pointer_follows()
    {
        TextInputElement field = null!;
        BoxElement edge = null!;
        var ui = await Show(() => Flex.Column(gap: 10).Children(
            field = TextInput.New("").Width(200).Height(34),
            edge = Box.New().Width(200).Height(34).Background(Color.White).Cursor(CursorType.ResizeEW)));
        await Move(Middle(ui, field));
        await Frames(1);
        Equal(Control.CursorShape.Ibeam, ui.MouseDefaultCursorShape);
        await Move(Middle(ui, edge));
        await Frames(1);
        Equal(Control.CursorShape.Hsize, ui.MouseDefaultCursorShape);
    }

    [EngineTest]
    public async Task What_the_pointer_left_is_not_hovered_any_more()
    {
        bool over = false;
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(100).Height(100).Background(Color.White).OnPointerEnter(_ => over = true).OnPointerLeave(_ => over = false));
        await Move(Middle(ui, box));
        Check(over);
        await Move(Empty);
        await Frames(1);
        Check(!over);
    }

    [EngineTest]
    public async Task Buttons_have_their_names()
    {
        var seen = new List<int>();
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(100).Height(100).Background(Color.White).OnPointerDown(e => seen.Add(e.Button)));
        foreach (var button in new[] { MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.Xbutton1 })
            await Click(Middle(ui, box), button);
        Check(seen.SequenceEqual([PointerEvent.LeftButton, PointerEvent.RightButton, PointerEvent.MiddleButton, PointerEvent.BackButton]), $"{string.Join(",", seen)}");
    }

    [EngineTest]
    public async Task A_dialog_takes_every_click()
    {
        HultUIControl ui = null!;
        ButtonElement quit = null!;
        bool? answer = null;
        int thread = 0;
        ui = await Show(() => Box.New().Children(quit = Button.New("Quit").OnClick(async _ =>
        {
            answer = await Dialog.Confirm(ui.Window!, "Quit?", "Really?", "Quit", "Stay");
            thread = System.Environment.CurrentManagedThreadId;
        })));
        await Click(Middle(ui, quit));
        await Still(ui);
        await Click(new Vector2(20, 650));
        Equal(0, GameClicks);
        await Until(() => answer == false);
        Equal(System.Environment.CurrentManagedThreadId, thread);
        await Still(ui);
        await Click(new Vector2(20, 650));
        Equal(1, GameClicks);
    }

    [EngineTest]
    public async Task A_dropdown_opens_over_the_game_and_closes()
    {
        DropdownElement dropdown = null!;
        int chosen = -1;
        var ui = await Show(() => Box.New().Padding(40).Children(
            dropdown = Dropdown.New(["Low", "Medium", "High"], 0).Changed(i => chosen = i).Width(200)));
        await Click(Middle(ui, dropdown));
        await Still(ui);
        await Press(Key.Down);
        await Press(Key.Enter);
        await Until(() => chosen == 1);
        Equal(0, GameKeys.Count);
        await Still(ui);
        await Click(Empty);
        Equal(1, GameClicks);
    }

    [EngineTest]
    public async Task A_tap_presses_once()
    {
        int clicks = 0;
        ButtonElement button = null!;
        var ui = await Show(() => Box.New().Padding(40).Children(button = Button.New("Go").OnClick(_ => clicks++)));
        await Touch(Middle(ui, button), true);
        await Touch(Middle(ui, button), false);
        await Frames(2);
        Equal((1, 0), (clicks, GameClicks));
        await Touch(Empty, true);
        await Touch(Empty, false);
        Equal((1, 1), (clicks, GameClicks));
    }

    [EngineTest]
    public async Task A_finger_that_is_gone_hovers_nothing()
    {
        bool over = false;
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(200).Height(200).Background(Color.White).OnPointerEnter(_ => over = true).OnPointerLeave(_ => over = false));
        var at = Middle(ui, box);
        await Touch(at, true);
        await DragFinger(at, at + new Vector2(20, 0));
        await Touch(at + new Vector2(20, 0), false);
        await Frames(2);
        Check(!over);
    }

    // The project setting "emulate touch from mouse": every click comes as a finger too.
    [EngineTest]
    public async Task A_click_that_is_also_a_finger_presses_once()
    {
        int clicks = 0, downs = 0;
        ButtonElement button = null!;
        var ui = await Show(() => Box.New().Padding(40).Children(button = Button.New("Go").OnClick(_ => clicks++).OnPointerDown(_ => downs++)));
        var at = Middle(ui, button);
        await Move(at);
        foreach (bool pressed in new[] { true, false })
        {
            Push(new InputEventScreenTouch { Device = (int)InputEvent.DeviceIdEmulation, Index = 0, Pressed = pressed, Position = at });
            await MouseKey(at, pressed);
        }
        await Frames(2);
        Equal((1, 1), (clicks, downs));
    }

    [EngineTest]
    public async Task A_finger_scrolls_a_list_and_presses_nothing()
    {
        ScrollViewElement scroll = null!;
        int clicks = 0;
        var ui = await Show(() => scroll = ScrollView.New().Children(Button.New("Tall").Width(200).Height(1000).OnClick(_ => clicks++)).Width(200).Height(200));
        var at = Middle(ui, scroll);
        await Touch(at, true);
        await DragFinger(at, at - new Vector2(0, 80));
        await Touch(at - new Vector2(0, 80), false);
        await Until(() => scroll.ScrollOffsetY > 40);
        Equal((0, 0), (clicks, GameClicks));
    }

    [EngineTest]
    public async Task A_finger_the_system_took_back_presses_nothing()
    {
        int clicks = 0;
        ButtonElement button = null!;
        var ui = await Show(() => button = Button.New("Go").OnClick(_ => clicks++));
        await Touch(Middle(ui, button), true);
        await Touch(Middle(ui, button), false, canceled: true);
        Equal(0, clicks);
        await Touch(Middle(ui, button), true);
        await Touch(Middle(ui, button), false);
        Equal(1, clicks);
    }

    [EngineTest]
    public async Task A_tap_in_a_field_types_there()
    {
        TextInputElement field = null!;
        var line = new LineEdit { Position = new Vector2(500, 60), Size = new Vector2(160, 32) };
        Layer.AddChild(line);
        // A second finger: Godot makes no mouse of it, and so leaves the focus where it is.
        foreach (int finger in new[] { 0, 1 })
        {
            var ui = await Show(() => field = TextInput.New("").Width(200).Height(34), new Rect2(0, 0, 300, 100));
            line.GrabFocus();
            await Touch(Middle(ui, field), true, finger);
            await Touch(Middle(ui, field), false, finger);
            await Type("abc");
            Equal("abc", field.Text);
            Check(ui.IsTyping);
            ui.QueueFree();
            await Frames(2);
        }
    }

    [EngineTest]
    public async Task It_is_found_where_it_is_drawn()
    {
        int clicks = 0;
        ButtonElement button = null!;
        Element Build() => Box.New().Padding(30).Children(button = Button.New("Go").OnClick(_ => clicks++));
        var ui = await Show(Build, new Rect2(200, 150, 300, 200));
        ui.Scale = new Vector2(1.5f, 1.5f);
        ui.Rotation = 0.3f;
        await Frames(2);
        await Click(Middle(ui, button));
        Equal(1, clicks);
        GetWindow().ContentScaleFactor = 1.25f;
        await Frames(2);
        await Click(Middle(ui, button));
        Equal(2, clicks);
        // The picture has the pixels it is shown in, whatever scales it.
        float scale = ui.GetViewport().GetStretchTransform().X.Length() * 1.5f;
        Near(300 * scale, ui.PlatformWindow!.PixelWidth, 1);
    }

    [EngineTest]
    public async Task Two_controls_are_two()
    {
        var clicks = new int[2];
        var buttons = new ButtonElement[2];
        var fields = new TextInputElement[2];
        Func<Element> Build(int i) => () => Flex.Column(gap: 8).Children(
            buttons[i] = Button.New("Go").OnClick(_ => clicks[i]++), fields[i] = TextInput.New("").Width(200).Height(34));
        var left = await Show(Build(0), new Rect2(0, 0, 300, 300));
        var right = await Show(Build(1), new Rect2(400, 0, 300, 300));
        await Click(Middle(left, buttons[0]));
        await Click(Middle(right, buttons[1]));
        await Click(Middle(right, buttons[1]));
        Equal((1, 2), (clicks[0], clicks[1]));

        await Click(Middle(left, fields[0]));
        await Type("ab");
        await Click(Middle(right, fields[1]));
        await Type("cd");
        Equal(("ab", "cd"), (fields[0].Text, fields[1].Text));
        Check(!left.IsTyping && right.IsTyping && HultUIApplicationHost.IsTyping);
        Check(left.Window!.FocusedElement is null);
    }

    [EngineTest]
    public async Task A_picture_in_a_picture_works()
    {
        // A SubViewportContainer has a viewport of its own, which is its own focus and its own units.
        var container = new SubViewportContainer { Position = new Vector2(100, 100), Size = new Vector2(400, 300), Stretch = true };
        var viewport = new SubViewport();
        container.AddChild(viewport);
        Layer.AddChild(container);
        int clicks = 0;
        ButtonElement button = null!;
        TextInputElement field = null!;
        var ui = new HultUIControl { RootFactory = () => Flex.Column(gap: 8).Children(
            button = Button.New("Go").OnClick(_ => clicks++), field = TextInput.New("").Width(200).Height(34)) };
        ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        viewport.AddChild(ui);
        await Frames(4);
        await Click(container.Position + Middle(ui, button));
        Equal(1, clicks);
        await Click(container.Position + Middle(ui, field));
        await Type("abc");
        Equal("abc", field.Text);
    }
}
