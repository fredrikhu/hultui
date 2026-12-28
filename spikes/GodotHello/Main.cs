using Godot;

namespace GodotHello;

/// <summary>The game: a 3D scene that never stands still, HultUI over all of it, and two Godot controls beside it.</summary>
public partial class Main : Node3D
{
    private readonly List<MeshInstance3D> _boxes = [];

    public Pages Pages { get; private set; } = null!;
    public HultUIControl Ui { get; set; } = null!;
    public Control Layer { get; private set; } = null!;
    public Button Before { get; private set; } = null!;
    public LineEdit After { get; private set; } = null!;
    public int GameClicks { get; private set; }
    public List<Key> GameKeys { get; } = [];
    public bool Still { get; set; }

    public static string? Arg(string name) =>
        OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];

    public override void _Ready()
    {
        World();
        // One parent control for all of them: Godot moves the focus by Tab only inside one tree of controls.
        var canvas = new CanvasLayer();
        AddChild(canvas);
        Layer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        Layer.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        canvas.AddChild(Layer);

        Before = new Button { Text = "Godot button", Position = new Vector2(560, 24), FocusMode = Control.FocusModeEnum.All };
        Layer.AddChild(Before);
        if (Arg("prepare") is null) Ui = AddUi();   // with it, the probe adds it when the shaders are made
        After = new LineEdit { PlaceholderText = "Godot field", Position = new Vector2(560, 72), Size = new Vector2(160, 32) };
        Layer.AddChild(After);

        if (Arg("probe") is { } probe) AddChild(new Probe { Main = this, What = probe });
    }

    /// <summary>A new control over the whole screen, with pages of its own.</summary>
    public HultUIControl AddUi()
    {
        Pages = new Pages();
        var ui = new HultUIControl
        {
            Name = "Ui",
            RootFactory = Pages.Build,
            Route = Arg("route") switch { "device" => UploadRoute.Device, "tiles" => UploadRoute.Tiles, "gpu" => UploadRoute.Gpu, _ => UploadRoute.Image },
        };
        ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        Layer.AddChild(ui);
        return ui;
    }

    private void World()
    {
        AddChild(new Camera3D { Position = new Vector3(0, 6, 16), RotationDegrees = new Vector3(-18, 0, 0), Current = true });
        AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 40, 0), ShadowEnabled = true });
        AddChild(new WorldEnvironment
        {
            Environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new Color(0.30f, 0.45f, 0.62f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.6f, 0.6f, 0.7f),
            },
        });
        var mesh = new BoxMesh { Size = new Vector3(0.7f, 0.7f, 0.7f) };
        for (int i = 0; i < 400; i++)
        {
            var box = new MeshInstance3D
            {
                Mesh = mesh,
                Position = new Vector3((i % 20 - 9.5f) * 1.2f, 0, (i / 20 - 9.5f) * 1.2f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = Color.FromHsv(i / 400f, 0.6f, 0.9f) },
            };
            AddChild(box);
            _boxes.Add(box);
        }
    }

    /// <summary>The scene of one moment, the same each time it is asked for.</summary>
    public void Pose(int step)
    {
        for (int i = 0; i < _boxes.Count; i++) _boxes[i].Rotation = new Vector3(0, step * 0.13f * (0.5f + i % 5 * 0.3f), 0);
    }

    public override void _Process(double delta)
    {
        if (Still) return;
        for (int i = 0; i < _boxes.Count; i++) _boxes[i].RotateObjectLocal(Vector3.Up, (float)delta * (0.5f + i % 5 * 0.3f));
    }

    // What the UI left over is the game's: the clicks between the panels and the keys nobody used.
    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left }) GameClicks++;
        if (@event is InputEventKey { Pressed: true, Echo: false } key) GameKeys.Add(key.PhysicalKeycode);
    }
}
