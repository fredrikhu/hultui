using System.Runtime.CompilerServices;
using Godot;
using HultUI.Core.Elements;

namespace HultUI.Godot.EngineTests;

/// <summary>What a test has to itself: a layer of controls over an empty game that counts what reaches it, and Godot's
/// input path to push events into.</summary>
/// <remarks>A test case is one node here, freed after it, so each begins without a control.</remarks>
public abstract partial class Stage : Node
{
    private Game _game = null!;

    protected Control Layer { get; private set; } = null!;
    protected Node3D World { get; private set; } = null!;
    protected int GameClicks => _game.Clicks;
    protected int GameWheels => _game.Wheels;
    protected List<Key> GameKeys => _game.Keys;
    protected List<Key> GameKeyUps => _game.KeyUps;
    /// <summary>What of the gamepad reaches the game: "A", "-A" for its release, "LeftY 0.7".</summary>
    protected List<string> GamePad => _game.Pad;

    public override void _Ready()
    {
        ProcessMode = ProcessModeEnum.Always;
        AddChild(_game = new Game { ProcessMode = ProcessModeEnum.Always });
        var canvas = new CanvasLayer();
        AddChild(canvas);
        // One parent for all: Godot moves the focus by Tab only inside one tree of controls.
        Layer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        Layer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(Layer);
        AddChild(World = new Node3D());
    }

    public Task Settle() => Frames(2);

    /// <summary>Takes away what the test put up. Nothing of HultUI's is left after it.</summary>
    public async Task Clear()
    {
        foreach (var child in Layer.GetChildren().Concat(World.GetChildren())) child.QueueFree();
        await Frames(3);
        Equal(0, HultUIApplicationHost.Application?.Windows.Count ?? 0, "windows left");
        Equal(Input.MouseModeEnum.Visible, Input.MouseMode);
        Check(!HultUIApplicationHost.IsTyping);
    }

    // ──── a control ────

    /// <summary>A control over the whole screen, or in <paramref name="place"/>, that shows <paramref name="root"/>.</summary>
    protected async Task<HultUIControl> Show(Func<Element> root, Rect2? place = null, Action<HultUIControl>? with = null)
    {
        var ui = new HultUIControl { Name = "Ui", RootFactory = root };
        if (place is { } at) (ui.Position, ui.Size) = (at.Position, at.Size);
        else ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        with?.Invoke(ui);
        Layer.AddChild(ui);
        await Frames(3);
        return ui;
    }

    /// <summary>A panel in the 3D world that shows <paramref name="root"/>, and a camera at the world's middle that looks along
    /// -Z, if there is none yet.</summary>
    protected async Task<HultUIPanel3D> ShowPanel(Func<Element> root, Vector3 position, Vector3 turned = default, Action<HultUIPanel3D>? with = null)
    {
        if (GetViewport().GetCamera3D() is null) World.AddChild(new Camera3D { Current = true });
        var panel = new HultUIPanel3D { RootFactory = root, Position = position, RotationDegrees = turned };
        with?.Invoke(panel);
        World.AddChild(panel);
        await Frames(3);
        return panel;
    }

    /// <summary>The middle of an element on a panel, in the root viewport's units.</summary>
    protected static Vector2 Middle(HultUIPanel3D panel, Element element)
    {
        var box = element.WindowBorderBox;
        return On(panel, new Vector2(box.X + box.Width / 2, box.Y + box.Height / 2) * panel.UserScale);
    }

    /// <summary>Where the player sees a place on a panel.</summary>
    protected static Vector2 On(HultUIPanel3D panel, Vector2 at) =>
        panel.OnScreen(at / panel.LayoutSize) ?? throw new CheckFailed($"{at} is behind the camera");

    protected static Control? FocusOwner(Node node) => node.GetViewport().GuiGetFocusOwner();

    /// <summary>The middle of an element, in the root viewport's units.</summary>
    protected static Vector2 Middle(HultUIControl ui, Element element)
    {
        var box = element.WindowBorderBox;
        return ui.GetGlobalTransformWithCanvas() * (new Vector2(box.X + box.Width / 2, box.Y + box.Height / 2) * ui.UserScale);
    }

    // ──── time ────

    /// <summary>Waits until HultUI has run that many frames.</summary>
    protected async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    protected async Task Until(Func<bool> done, double seconds = 5, [CallerArgumentExpression(nameof(done))] string? what = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new CheckFailed($"not within {seconds} s: {what}");
            await Frames(1);
        }
    }

    /// <summary>Until nothing has been drawn for a while.</summary>
    protected async Task Still(HultUIControl ui)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int uploads = ui.Picture!.Uploads;
        while (clock.Elapsed.TotalSeconds < 0.3)
        {
            await Frames(1);
            if (ui.Picture!.Uploads == uploads) continue;
            uploads = ui.Picture.Uploads;
            clock.Restart();
        }
    }

    // ──── input, as Godot hands it on from the window ────

    /// <summary>In the root viewport's units: after the stretch is undone.</summary>
    protected void Push(InputEvent e) => GetViewport().PushInput(e, inLocalCoords: true);

    protected async Task Move(Vector2 to, Vector2 by = default, MouseButtonMask held = 0)
    {
        Push(new InputEventMouseMotion { Position = to, GlobalPosition = to, Relative = by, ButtonMask = held });
        await Frames(1);
    }

    protected async Task MouseKey(Vector2 at, bool pressed, MouseButton button = MouseButton.Left)
    {
        Push(new InputEventMouseButton
        {
            ButtonIndex = button, Pressed = pressed, Position = at, GlobalPosition = at,
            ButtonMask = pressed ? (MouseButtonMask)(1 << ((int)button - 1)) : 0,
        });
        await Frames(1);
    }

    protected async Task Click(Vector2 at, MouseButton button = MouseButton.Left)
    {
        await Move(at);
        await MouseKey(at, true, button);
        await MouseKey(at, false, button);
        await Frames(1);
    }

    protected async Task Wheel(Vector2 at, MouseButton turn = MouseButton.WheelDown, float factor = 1)
    {
        Push(new InputEventMouseButton { ButtonIndex = turn, Pressed = true, Factor = factor, Position = at, GlobalPosition = at });
        Push(new InputEventMouseButton { ButtonIndex = turn, Pressed = false, Factor = factor, Position = at, GlobalPosition = at });
        await Frames(2);
    }

    /// <summary>A finger, and the mouse Godot makes of it unless a project says no.</summary>
    protected async Task Touch(Vector2 at, bool pressed, int finger = 0, bool canceled = false)
    {
        Push(new InputEventScreenTouch { Index = finger, Pressed = pressed, Position = at, Canceled = canceled });
        if (finger == 0)
            Push(new InputEventMouseButton { Device = (int)InputEvent.DeviceIdEmulation, ButtonIndex = MouseButton.Left, Pressed = pressed, Position = at, GlobalPosition = at, Canceled = canceled });
        await Frames(1);
    }

    protected async Task DragFinger(Vector2 from, Vector2 to, int steps = 8, int finger = 0)
    {
        for (int i = 1; i <= steps; i++)
        {
            var at = from.Lerp(to, i / (float)steps);
            Push(new InputEventScreenDrag { Index = finger, Position = at, Relative = (to - from) / steps });
            if (finger == 0)
                Push(new InputEventMouseMotion { Device = (int)InputEvent.DeviceIdEmulation, Position = at, GlobalPosition = at, Relative = (to - from) / steps, ButtonMask = MouseButtonMask.Left });
            await Frames(1);
        }
    }

    protected async Task Down(Key key, bool shift = false, bool ctrl = false, bool echo = false, long unicode = 0)
    {
        Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, KeyLabel = key, Pressed = true, Echo = echo, ShiftPressed = shift, CtrlPressed = ctrl, Unicode = unicode });
        await Frames(1);
    }

    protected async Task Up(Key key, bool shift = false, bool ctrl = false)
    {
        Push(new InputEventKey { PhysicalKeycode = key, Keycode = key, KeyLabel = key, Pressed = false, ShiftPressed = shift, CtrlPressed = ctrl });
        await Frames(1);
    }

    protected async Task Press(Key key, bool shift = false, bool ctrl = false)
    {
        await Down(key, shift, ctrl);
        await Up(key, shift, ctrl);
    }

    protected async Task Type(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            // A letter of the keyboard comes with its key, one an input method made without.
            var key = rune.Value is >= 'a' and <= 'z' ? (Key)(rune.Value - 32) : rune.Value == ' ' ? Key.Space : Key.None;
            await Down(key, unicode: rune.Value);
            if (key != Key.None) await Up(key);
        }
    }

    /// <summary>A gamepad's button, and the stick below, from the computer's side: what is held down is asked for there.</summary>
    protected async Task Pad(JoyButton button, bool pressed, int device = 0)
    {
        Input.ParseInputEvent(new InputEventJoypadButton { Device = device, ButtonIndex = button, Pressed = pressed, Pressure = pressed ? 1 : 0 });
        await Frames(2);
    }

    protected async Task Pad(params JoyButton[] buttons)
    {
        foreach (var button in buttons)
        {
            await Pad(button, true);
            await Pad(button, false);
        }
    }

    protected async Task Stick(JoyAxis axis, params float[] values)
    {
        foreach (float value in values)
        {
            Input.ParseInputEvent(new InputEventJoypadMotion { Axis = axis, AxisValue = value });
            await Frames(2);
        }
    }

    /// <summary>What the window shows, as sRGB bytes.</summary>
    protected async Task<Image> Screen()
    {
        await Frames(2);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = GetViewport().GetTexture().GetImage();
        // With HDR 2D the picture is in linear light, and half floats.
        if (GetViewport().UseHdr2D && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility") image.LinearToSrgb();
        image.Convert(Image.Format.Rgba8);
        return image;
    }

    // ──── checks ────

    protected static void Check(bool ok, [CallerArgumentExpression(nameof(ok))] string? what = null)
    {
        if (!ok) throw new CheckFailed($"not so: {what}");
    }

    protected static void Equal<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string? what = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new CheckFailed($"{what}: expected {expected}, got {actual}");
    }

    protected static void Near(float expected, float actual, float within = 0.01f, [CallerArgumentExpression(nameof(actual))] string? what = null)
    {
        if (MathF.Abs(expected - actual) > within) throw new CheckFailed($"{what}: expected {expected}, got {actual}");
    }

    /// <summary>The game under the UI: what no control took ends up here.</summary>
    private sealed partial class Game : Node
    {
        public int Clicks { get; private set; }
        public int Wheels { get; private set; }
        public List<Key> Keys { get; } = [];
        public List<Key> KeyUps { get; } = [];
        public List<string> Pad { get; } = [];

        public override void _UnhandledInput(InputEvent e)
        {
            switch (e)
            {
                case InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left or MouseButton.Right } b when b.Device != InputEvent.DeviceIdEmulation:
                    Clicks++;
                    break;
                case InputEventMouseButton { Pressed: true, ButtonIndex: >= MouseButton.WheelUp and <= MouseButton.WheelRight }:
                    Wheels++;
                    break;
                case InputEventScreenTouch { Pressed: true }:
                    Clicks++;
                    break;
                case InputEventKey { Pressed: true, Echo: false } key:
                    Keys.Add(key.PhysicalKeycode);
                    break;
                case InputEventKey { Pressed: false } key:
                    KeyUps.Add(key.PhysicalKeycode);
                    break;
                case InputEventJoypadButton button:
                    Pad.Add((button.Pressed ? "" : "-") + button.ButtonIndex);
                    break;
                case InputEventJoypadMotion stick:
                    Pad.Add(FormattableString.Invariant($"{stick.Axis} {stick.AxisValue:0.##}"));
                    break;
            }
        }
    }
}
