using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Dialogs;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Styling;
using Button = HultUI.Core.Builders.Button;
using Color = HultUI.Core.Primitives.Color;
using GButton = Godot.Button;
using Slider = HultUI.Core.Builders.Slider;

namespace HultUI.Godot.EngineTests;

using Text = HultUI.Core.Builders.Text;

/// <summary>A panel in the 3D world: what the mouse, a finger, the keys and the game's own pointer do with it.</summary>
public partial class PanelTests : Stage
{
    private static readonly Vector3 Ahead = new(0, 0, -1), Turned = new(10, 35, 5);

    private int _clicks;
    private ButtonElement _button = null!;

    /// <summary>A button in the middle, and nothing around it.</summary>
    private Element OneButton()
    {
        _clicks = 0;
        return Flex.Column().Width(800).Height(450).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Children(_button = Button.New("Go").Width(120).Height(60).OnClick(_ => _clicks++));
    }

    [EngineTest]
    public async Task A_click_is_the_panels_or_the_games()
    {
        var panel = await ShowPanel(OneButton, Ahead, Turned);
        await Click(Middle(panel, _button));
        Equal((1, 0), (_clicks, GameClicks));
        // On the panel, where it draws nothing; and beside it.
        await Click(On(panel, new Vector2(100, 100)));
        Equal((1, 1), (_clicks, GameClicks));
        await Click(new Vector2(3, 3));
        Equal((1, 2), (_clicks, GameClicks));
        // One that is not see-through takes all that is on it.
        panel.TransparentBackground = false;
        await Click(On(panel, new Vector2(100, 100)));
        Equal((1, 2), (_clicks, GameClicks));
        await Click(new Vector2(3, 3));
        Equal((1, 3), (_clicks, GameClicks));
        // From behind there is nothing to see, and nothing to click.
        panel.RotationDegrees = new Vector3(0, 180, 0);
        await Click(On(panel, new Vector2(400, 225)));
        Equal((1, 4), (_clicks, GameClicks));
    }

    [EngineTest]
    public async Task What_is_under_the_mouse_is_what_the_player_sees_there()
    {
        var panel = await ShowPanel(OneButton, Ahead);
        var camera = GetViewport().GetCamera3D();
        var control = panel.Control;
        foreach (var kind in new[] { Camera3D.ProjectionType.Perspective, Camera3D.ProjectionType.Orthogonal })
        foreach (var turn in new Vector3[] { default, Turned, new(-40, -50, 20) })
        foreach (float scale in new[] { 1f, 0.4f, -0.7f })
        {
            camera.Projection = kind;
            panel.RotationDegrees = turn;
            // The last is a mirror's.
            panel.Scale = new Vector3(scale, Math.Abs(scale), Math.Abs(scale));
            foreach (var at in new Vector2[] { new(1, 1), new(799, 1), new(799, 449), new(1, 449), new(400, 225), new(123, 321) })
            {
                var seen = control.ToArea(On(panel, at));
                Check(seen.DistanceTo(at) < 0.5f, $"{kind}, turned {turn}, scale {scale}: {at} is seen at {seen}");
            }
        }
    }

    [EngineTest]
    public async Task The_players_zoom()
    {
        var panel = await ShowPanel(OneButton, Ahead, Turned, p => p.UserScale = 0.75f);
        // The tree's 800 by 450 are three quarters of the panel: its middle is not the panel's.
        await Click(On(panel, new Vector2(300, 169)));
        Equal((1, 0), (_clicks, GameClicks));
        await Click(On(panel, new Vector2(400, 225)));
        Equal((1, 1), (_clicks, GameClicks));
        Check(panel.Point(new Vector2(300, 169), pressed: false) && !panel.Point(new Vector2(400, 225), pressed: false));
        panel.UserScale = 1;
        await Click(On(panel, new Vector2(400, 225)));
        Equal((2, 1), (_clicks, GameClicks));
    }

    [EngineTest]
    public async Task What_is_dragged_past_the_edge_goes_on()
    {
        float value = 0;
        SliderElement slider = null!;
        var panel = await ShowPanel(() => Flex.Column().Padding(200).Children(slider = Slider.New(50, 0, 100).Width(400).OnValueChanged(v => value = (float)v)), Ahead, new Vector3(0, 40, 0));
        await Move(Middle(panel, slider));
        await MouseKey(Middle(panel, slider), true);
        await Move(On(panel, new Vector2(300, 220)), held: MouseButtonMask.Left);
        Check(value is > 20 and < 30, $"{value} in the middle of its left half");
        // Over the wall beside the panel, as far as the window goes.
        await Move(new Vector2(999, 300), held: MouseButtonMask.Left);
        Equal(100f, value);
        await Move(new Vector2(1, 300), held: MouseButtonMask.Left);
        Equal(0f, value);
        await MouseKey(new Vector2(1, 300), false);
        await Move(On(panel, new Vector2(500, 220)));
        Equal(0f, value);
        Equal(0, GameClicks);
    }

    [EngineTest]
    public async Task The_nearer_panel_is_first()
    {
        // Added after the far one and before it: Godot asks the last one first.
        for (int round = 0; round < 2; round++)
        {
            int near = 0, far = 0;
            Element Button_(Action click) => Flex.Column().Padding(new Core.Primitives.Thickness(150, 200)).Children(Button.New("Go").Width(400).Height(150).OnClick(_ => click()));
            HultUIPanel3D? front = null;
            if (round == 0) front = await ShowPanel(() => Button_(() => near++), Ahead);
            var back = await ShowPanel(() => Button_(() => far++), Ahead * 1.5f);
            front ??= await ShowPanel(() => Button_(() => near++), Ahead);
            await Click(On(front, new Vector2(400, 225)));
            Equal((1, 0), (near, far), $"round {round}");
            // Through the empty part of the front one: a quarter of it is over the back one's button.
            front.Position += new Vector3(0.5f, 0, 0);
            await Click(On(back, new Vector2(400, 225)));
            Equal((1, 1), (near, far), $"round {round}");
            front.Visible = false;
            front.Position = Ahead;
            await Click(On(back, new Vector2(400, 225)));
            Equal((1, 2), (near, far), $"round {round}");
            front.QueueFree();
            back.QueueFree();
            await Frames(3);
        }
    }

    [EngineTest]
    public async Task Not_through_a_wall()
    {
        var panel = await ShowPanel(OneButton, Ahead * 2);
        var wall = new StaticBody3D { Position = Ahead };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(3, 3, 0.1f) } });
        World.AddChild(wall);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        var at = Middle(panel, _button);
        await Click(at);
        Equal((0, 1), (_clicks, GameClicks));
        panel.CollisionMask = 0;
        await Click(at);
        Equal((1, 1), (_clicks, GameClicks));
        // One it hangs on is no wall, though it is as near.
        panel.CollisionMask = 1;
        wall.Position = Ahead * 2;
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        wall.Position = Ahead * 2 + new Vector3(0, 0, -0.04f);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Click(at);
        Equal((2, 1), (_clicks, GameClicks));
        // Too far for the player.
        panel.Reach = 1.9f;
        await Click(at);
        Equal((2, 2), (_clicks, GameClicks));
        panel.Reach = 2.1f;
        await Click(at);
        Equal((3, 2), (_clicks, GameClicks));
    }

    [EngineTest]
    public async Task What_is_on_the_screen_comes_first()
    {
        int presses = 0;
        var hud = new GButton { Text = "HUD", Position = new Vector2(400, 250), Size = new Vector2(200, 200) };
        hud.Pressed += () => presses++;
        // On the game's own canvas, under the one every other test here has; and there before the panel.
        AddChild(hud);
        var panel = await ShowPanel(OneButton, Ahead);
        await Click(Middle(panel, _button));
        Equal((1, 0), (presses, _clicks));
        hud.Visible = false;
        await Click(Middle(panel, _button));
        Equal((1, 1), (presses, _clicks));
        hud.QueueFree();
    }

    [EngineTest]
    public async Task The_keys_are_the_panels_after_a_click()
    {
        TextInputElement field = null!, second = null!;
        var panel = await ShowPanel(() => Flex.Column(gap: 20).Padding(100).AlignItems(AlignItems.FlexStart).Children(
            field = TextInput.New("").Width(300).Height(40), second = TextInput.New("").Width(300).Height(40)), Ahead, Turned);
        await Type("w");
        Equal(1, GameKeys.Count);
        await Click(Middle(panel, field));
        Check(panel.HasFocus() && HultUIApplicationHost.IsTyping);
        await Type("door 7");
        Equal("door 7", field.Text);
        Equal(1, GameKeys.Count);
        // Round and round: a panel is not beside a control of the game's.
        await Press(Key.Tab);
        await Type("a");
        await Press(Key.Tab);
        await Type("b");
        Equal(("door 7b", "a"), (field.Text, second.Text));
        // Beside the panel, and the player walks again.
        await Click(new Vector2(3, 3));
        Check(!panel.HasFocus() && !HultUIApplicationHost.IsTyping);
        await Type("w");
        Equal(2, GameKeys.Count);
    }

    [EngineTest]
    public async Task The_gamepad_works_the_panel_that_has_the_focus()
    {
        List<string> pressed = [];
        Element Keys(string name) => Flex.Row(gap: 20).Padding(100).AlignItems(AlignItems.FlexStart).Children(
            Button.New("1").OnClick(_ => pressed.Add(name + 1)), Button.New("2").OnClick(_ => pressed.Add(name + 2)));
        var left = await ShowPanel(() => Keys("left"), Ahead * 2 + new Vector3(-0.6f, 0, 0));
        var right = await ShowPanel(() => Keys("right"), Ahead * 2 + new Vector3(0.6f, 0, 0));
        // And a menu's button on the screen beside them, which an arrow could go to.
        var menu = new GButton { Text = "Menu", Position = new Vector2(900, 300), Size = new Vector2(80, 40) };
        Layer.AddChild(menu);
        await Pad(JoyButton.A);
        Equal(2, GamePad.Count);
        left.GrabFocus();
        await Pad(JoyButton.A, JoyButton.DpadRight, JoyButton.A, JoyButton.DpadRight, JoyButton.DpadRight, JoyButton.A);
        Equal("left1 left2 left2", string.Join(' ', pressed));
        right.GrabFocus();
        await Pad(JoyButton.A);
        Equal("left1 left2 left2 right1", string.Join(' ', pressed));
        // And the other way: from the menu an arrow does not go to a panel.
        menu.GrabFocus();
        await Pad(JoyButton.DpadLeft);
        Equal(menu, FocusOwner(this));
        await Press(Key.Tab);
        Equal(menu, FocusOwner(this));
        right.GrabFocus();
        right.ReleaseFocus();
        Equal(null, FocusOwner(this));
    }

    [EngineTest]
    public async Task A_finger_presses_and_scrolls()
    {
        ScrollViewElement scroll = null!;
        var panel = await ShowPanel(() => Flex.Row(gap: 40).AlignItems(AlignItems.FlexStart).Children(
            scroll = ScrollView.New().Children(Box.New().Width(300).Height(2000).Background(Color.White)).Width(300).Height(400),
            _button = Button.New("Go").Width(120).Height(60).OnClick(_ => _clicks++)), Ahead, new Vector3(0, 20, 0));
        await Touch(Middle(panel, _button), true);
        await Touch(Middle(panel, _button), false);
        Equal((1, 0), (_clicks, GameClicks));
        Vector2 from = On(panel, new Vector2(150, 350)), to = On(panel, new Vector2(150, 50));
        await Touch(from, true);
        await DragFinger(from, to);
        await Touch(to, false);
        Check(scroll.ScrollOffsetY > 100, $"scrolled {scroll.ScrollOffsetY}");
        await Wheel(On(panel, new Vector2(150, 100)), MouseButton.WheelUp, factor: 40);
        await Until(() => scroll.ScrollOffsetY == 0);
        Equal((0, 0), (GameWheels, GameClicks));
        // Where the panel is empty it is the game's finger, unless the panel is solid.
        var empty = On(panel, new Vector2(700, 400));
        foreach (bool seeThrough in new[] { true, false })
        {
            panel.TransparentBackground = seeThrough;
            _touches = 0;
            await Touch(empty, true);
            await DragFinger(empty, empty + new Vector2(0, -20), steps: 2);
            await Touch(empty, false);
            Check(seeThrough ? _touches > 0 : _touches == 0, $"see-through {seeThrough}: the game has {_touches} touches");
        }
    }

    [EngineTest]
    public async Task A_menu_and_a_dialog_open_on_the_panel()
    {
        int chosen = 0, asked = 0;
        DropdownElement choice = null!;
        var panel = await ShowPanel(() => Flex.Column(gap: 20).Padding(40).AlignItems(AlignItems.FlexStart).Children(
            choice = Dropdown.New(["Low", "Medium", "High"], 0).Changed(i => chosen = i).Width(160).Height(40),
            _button = Button.New("Ask").Width(120).Height(60).OnClick(_ => asked++)), Ahead, Turned);
        await Click(Middle(panel, choice));
        // It is open, and a press beside it only closes it.
        await Click(On(panel, new Vector2(700, 400)));
        Equal((0, 0, 0), (chosen, asked, GameClicks));
        await Click(Middle(panel, choice));
        await Press(Key.Down);
        await Press(Key.Enter);
        Equal(1, chosen);
        await Click(Middle(panel, _button));
        Equal(1, asked);
    }

    [EngineTest]
    public async Task On_a_curved_screen_too()
    {
        // A quarter of a pipe, seen from its inside, in 16 parts, and its triangles without an index.
        List<Vector3> corners = [];
        List<Vector2> on = [];
        void Corner(float x, float y)
        {
            float angle = Mathf.DegToRad(-45 + 90 * x);
            corners.Add(new Vector3(Mathf.Sin(angle), 0.4f - 0.8f * y, 1 - Mathf.Cos(angle)));
            on.Add(new Vector2(x, y));
        }
        for (int i = 0; i < 16; i++)
        {
            float left = i / 16f, right = (i + 1) / 16f;
            foreach (var (x, y) in new[] { (left, 0f), (right, 0f), (right, 1f), (left, 0f), (right, 1f), (left, 1f) }) Corner(x, y);
        }
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = corners.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = on.ToArray();
        var pipe = new ArrayMesh();
        pipe.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        List<int> pressed = [];
        List<ButtonElement> keys = [];
        var panel = await ShowPanel(() => Flex.Row(gap: 20).Padding(20).Children([.. Enumerable.Range(0, 8).Select(i =>
        {
            var key = Button.New($"{i}").Width(75).Height(75).OnClick(_ => pressed.Add(i));
            keys.Add(key);
            return key;
        })]), Ahead, with: p => p.Mesh = pipe);
        foreach (var key in keys) await Click(Middle(panel, key));
        Equal("0 1 2 3 4 5 6 7", string.Join(' ', pressed));
        // Another mesh in the middle of it.
        panel.Mesh = new PlaneMesh { Size = new Vector2(1.6f, 0.9f), Orientation = PlaneMesh.OrientationEnum.Z };
        // Where it is by the mesh's size, and not by what the panel made of it.
        Vector2 Seen(Element key, Vector2 size)
        {
            var box = key.WindowBorderBox;
            var at = new Vector2((box.X + box.Width / 2) / 800 - 0.5f, 0.5f - (box.Y + box.Height / 2) / 450) * size;
            return GetViewport().GetCamera3D().UnprojectPosition(panel.GlobalTransform * new Vector3(at.X, at.Y, 0));
        }
        await Click(Seen(keys[7], new Vector2(1.6f, 0.9f)));
        // The same one changed.
        ((PlaneMesh)panel.Mesh).Size = new Vector2(0.8f, 0.45f);
        await Click(Seen(keys[6], new Vector2(0.8f, 0.45f)));
        Equal("0 1 2 3 4 5 6 7 7 6", string.Join(' ', pressed));
    }

    [EngineTest]
    public async Task A_pointer_of_the_games_own()
    {
        float value = 0;
        SliderElement slider = null!;
        var panel = await ShowPanel(() => Flex.Column(gap: 40).Padding(100).AlignItems(AlignItems.FlexStart).Children(
            _button = Button.New("Go").Width(120).Height(60).OnClick(_ => _clicks++),
            slider = Slider.New(0, 0, 100).Width(400).OnValueChanged(v => value = (float)v)), Ahead, Turned, p => p.Reach = 0);
        // The mouse does nothing there.
        await Click(Middle(panel, _button));
        Equal((0, 1), (_clicks, GameClicks));

        // From a hand somewhere else than the camera.
        var hand = new Vector3(0.3f, -0.4f, -0.1f);
        Vector2? Aim(Vector2 at)
        {
            var target = panel.GlobalTransform * new Vector3(at.X / 800 - 0.5f, (0.5f - at.Y / 450) * 450 / 800, 0);
            return panel.PointOn(hand, (target - hand).Normalized());
        }
        Vector2 go = new(160, 130);
        Check(Aim(go)!.Value.DistanceTo(go) < 0.5f, $"{Aim(go)}");
        Equal(null, Aim(new Vector2(900, 100)));

        Check(panel.Point(Aim(go), pressed: false));
        Check(!panel.Point(Aim(new Vector2(700, 400)), pressed: false));
        Check(!panel.Point(null, pressed: false));
        // Pressed elsewhere, and brought here.
        panel.Point(null, pressed: true);
        panel.Point(Aim(go), pressed: true);
        await Frames(1);
        Check(!_button.IsHovered, "a pointer that holds something else is over the button");
        panel.Point(Aim(go), pressed: false);
        await Frames(1);
        Check(_button.IsHovered);
        Equal(0, _clicks);
        // Pressed here, and let go of elsewhere: beside the panel, and with the hand turned away.
        Check(panel.Point(Aim(go), pressed: true));
        Check(panel.HasFocus());
        Vector2 beside = new(900, 100);
        Check(Aim(beside)!.Value.DistanceTo(beside) < 0.5f, $"{Aim(beside)}");
        Check(panel.Point(Aim(beside), pressed: true));
        panel.Point(Aim(beside), pressed: false);
        panel.Point(Aim(go), pressed: true);
        Check(panel.Point(null, pressed: true));
        panel.Point(null, pressed: false);
        await Frames(1);
        Equal(0, _clicks);
        // And there, however long that takes.
        for (int i = 0; i < 3; i++) panel.Point(Aim(go), pressed: true);
        panel.Point(Aim(go), pressed: false);
        await Frames(1);
        Equal(1, _clicks);

        var box = slider.WindowBorderBox;
        float y = box.Y + box.Height / 2;
        panel.Point(new Vector2(box.X + 100, y), pressed: true);
        for (int i = 0; i < 9; i++)
        {
            panel.Point(Aim(new Vector2(box.X + 100 + i * 100, y)), pressed: true);
            await Frames(1);
            if (i == 1) Near(50, value, 5);
        }
        Equal(100f, value);
        panel.Point(new Vector2(box.X, y), pressed: false);
        // Where there is nothing, a press gives the keys back.
        panel.Point(Aim(new Vector2(700, 400)), pressed: true);
        Check(!panel.HasFocus());
        panel.Point(null, pressed: false);
    }

    [EngineTest]
    public async Task It_comes_and_goes_as_a_control_does()
    {
        TextInputElement field = null!;
        int built = 0;
        var panel = await ShowPanel(() =>
        {
            built++;
            return field = TextInput.New("").Width(300).Height(40);
        }, Ahead);
        var window = panel.Window;
        Check(panel.Mesh is QuadMesh { Size: var size } && size == new Vector2(1, 0.5625f), "a mesh of its own");
        Check(panel.MaterialOverride is not null);
        field.Text = "kept";
        Check(panel.PointOn(Vector3.Zero, Vector3.Forward) is not null);
        World.RemoveChild(panel);
        Equal(null, panel.PointOn(Vector3.Zero, Vector3.Forward));
        await Frames(3);
        World.AddChild(panel);
        await Frames(3);
        Equal((1, window, "kept"), (built, panel.Window, field.Text));
        await Click(Middle(panel, field));
        Check(HultUIApplicationHost.IsTyping);

        // Hidden with what it is in.
        World.Visible = false;
        await Frames(2);
        Check(window!.IsHidden && !HultUIApplicationHost.IsTyping);
        await Click(Middle(panel, field));
        Equal(1, GameClicks);
        World.Visible = true;
        await Frames(2);
        Check(!window.IsHidden);

        // The app does it.
        window.Hide();
        Check(!panel.Visible);
        window.Show();
        Check(panel.Visible);
        window.Close();
        await Frames(3);
        Equal((null, null, null), (panel.Window, panel.Mesh, panel.MaterialOverride));

        panel.RootFactory = OneButton;
        await Frames(3);
        await Click(Middle(panel, _button));
        Equal(1, _clicks);
        World.RemoveChild(panel);
        panel.Free();
        await Frames(2);
        Equal(0, HultUIApplicationHost.Application!.Windows.Count);
    }

    [EngineTest]
    public async Task From_a_scene_and_its_copy()
    {
        World.AddChild(new Camera3D { Current = true });
        var scene = GD.Load<PackedScene>("res://DoorPanel.tscn");
        for (int i = 0; i < 2; i++)
        {
            var first = scene.Instantiate<DoorPanel>();
            World.AddChild(first);
            // As a spawner does, and what is inside stays inside.
            var copy = (DoorPanel)first.Duplicate();
            copy.Position = new Vector3(-0.7f, 0, -1);
            World.AddChild(copy);
            Equal((0, 0), (first.GetChildCount(), copy.GetChildCount()));
            Equal((1, 1), (first.GetChildCount(includeInternal: true), copy.GetChildCount(includeInternal: true)));
            await Frames(3);
            await Click(Middle(first, first.Open));
            Equal((1, 0), (first.Clicks, copy.Clicks));
            await Click(Middle(copy, copy.Open));
            Equal((1, 1), (first.Clicks, copy.Clicks));
            // Godot sorts its layers when a node gets a child, and when it moves.
            copy.AddChild(new CanvasLayer());
            copy.AddChild(new Node3D());
            World.MoveChild(copy, 0);
            World.RemoveChild(first);
            World.AddChild(first);
            World.RemoveChild(first);
            World.AddChild(first);
            await Frames(3);
            await Click(Middle(first, first.Open));
            Equal((2, 1), (first.Clicks, copy.Clicks));
            first.QueueFree();
            copy.QueueFree();
            await Frames(3);
        }
    }

    [EngineTest]
    public async Task A_paused_game_has_its_panels_stand_still_unless_told()
    {
        var panel = await ShowPanel(OneButton, Ahead, with: p => p.ProcessMode = ProcessModeEnum.Pausable);
        GetTree().Paused = true;
        await Click(Middle(panel, _button));
        Equal(0, _clicks);
        panel.ProcessMode = ProcessModeEnum.Always;
        await Click(Middle(panel, _button));
        Equal(1, _clicks);
        GetTree().Paused = false;
    }

    [EngineTest]
    public async Task In_a_viewport_of_its_own()
    {
        // As on a split screen, with a world and a camera of its own.
        var half = new SubViewportContainer { Position = new Vector2(500, 0), Size = new Vector2(500, 700), Stretch = true };
        var viewport = new SubViewport { OwnWorld3D = true, HandleInputLocally = false };
        half.AddChild(viewport);
        Layer.AddChild(half);
        viewport.AddChild(new Camera3D { Current = true });
        var panel = new HultUIPanel3D { RootFactory = OneButton, Position = Ahead, RotationDegrees = Turned };
        viewport.AddChild(panel);
        await Frames(4);
        await Click(new Vector2(500, 0) + Middle(panel, _button));
        Equal(1, _clicks);
        // The same place of the whole screen is another of this one.
        await Click(Middle(panel, _button));
        Equal(1, _clicks);
    }

    [EngineTest]
    public async Task Without_a_camera_it_is_nowhere()
    {
        var panel = await ShowPanel(OneButton, Ahead);
        var at = Middle(panel, _button);
        var camera = GetViewport().GetCamera3D();
        camera.CullMask = 2;
        await Click(at);
        Equal((0, 1), (_clicks, GameClicks));
        camera.CullMask = 1;
        await Click(at);
        Equal((1, 1), (_clicks, GameClicks));
        camera.Free();
        await Click(at);
        Equal((1, 2), (_clicks, GameClicks));
        // Scaled to nothing.
        World.AddChild(new Camera3D { Current = true });
        panel.Scale = Vector3.Zero;
        await Click(at);
        Equal((1, 3), (_clicks, GameClicks));
        // An empty mesh.
        panel.Scale = Vector3.One;
        panel.Mesh = new ArrayMesh();
        await Click(at);
        Equal((1, 4), (_clicks, GameClicks));
    }

    // Godot goes by the last event only where there is no display: with one it asks the system where the pointer is.
    [EngineTest]
    public async Task The_player_walks_and_the_mouse_lies_still()
    {
        if (DisplayServer.GetName() != "headless") return;
        await Walks(at => Input.ParseInputEvent(new InputEventMouseMotion { Position = GetViewport().GetScreenTransform() * at, GlobalPosition = at }));
    }

    [EngineTest(Alone = true)]
    public async Task The_player_walks_with_the_mouse_caught()
    {
        Input.MouseMode = Input.MouseModeEnum.Captured;
        await Walks(at => Push(new InputEventMouseMotion { Position = at, GlobalPosition = at }));
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    // Many a game turns the player's head in _UnhandledInput: looking at a panel must not hold it still.
    [EngineTest(Alone = true)]
    public async Task A_caught_mouse_is_the_games_too()
    {
        double value = 0;
        var panel = await ShowPanel(() => Flex.Column().Width(800).Height(450).AlignItems(AlignItems.Center).JustifyContent(JustifyContent.Center)
            .Children(Slider.New(50, 0, 100).Width(400).OnValueChanged(v => value = v)), Ahead);
        var middle = GetViewport().GetVisibleRect().GetCenter();
        var camera = GetViewport().GetCamera3D();
        foreach (bool caught in new[] { true, false, true })
        {
            Input.MouseMode = caught ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
            await Frames(3);
            await Move(middle);
            _turned = 0;
            await Move(middle, new Vector2(7, 0));
            await MouseKey(middle, true);
            await Move(middle, new Vector2(5, 0), MouseButtonMask.Left);
            // The knob is dragged by turning the head: the crosshair stays in the middle.
            camera.RotationDegrees = new Vector3(0, -5, 0);
            await Frames(3);
            if (caught) Check(value is > 55 and < 90, $"{value} after a turn to the right");
            await MouseKey(middle, false);
            camera.RotationDegrees = Vector3.Zero;
            await Frames(3);
            Equal((caught ? 12f : 0f, 0), (_turned, GameClicks), $"caught {caught}");
        }
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }

    private float _turned;
    private int _touches;

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is InputEventMouseMotion motion) _turned += motion.Relative.X;
        if (e is InputEventScreenTouch or InputEventScreenDrag) _touches++;
    }

    private async Task Walks(Action<Vector2> point)
    {
        var panel = await ShowPanel(OneButton, Ahead);
        var camera = GetViewport().GetCamera3D();
        var middle = GetViewport().GetVisibleRect().GetCenter();
        bool Hovered() => _button.IsHovered;
        camera.RotationDegrees = new Vector3(0, 60, 0);
        await Frames(3);
        point(middle);
        await Frames(3);
        Check(!Hovered(), "looking away");
        camera.RotationDegrees = Vector3.Zero;
        await Until(Hovered);
        // Within the panel, off the button.
        camera.RotationDegrees = new Vector3(0, 15, 0);
        await Until(() => !Hovered());
        // The panel moves.
        camera.RotationDegrees = Vector3.Zero;
        await Until(Hovered);
        panel.Position += new Vector3(0.3f, 0, 0);
        await Until(() => !Hovered());
        panel.Position = Ahead;
        await Until(Hovered);
        await MouseKey(middle, true);
        await MouseKey(middle, false);
        await Frames(1);
        Equal(1, _clicks);
        // With nothing moving, no motion is made up.
        await Frames(3);
        _motions = 0;
        await Frames(10);
        Equal(0, _motions, "motions with all at rest");
    }

    private int _motions;

    public override void _Input(InputEvent e)
    {
        base._Input(e);
        if (e is InputEventMouseMotion) _motions++;
    }
}
