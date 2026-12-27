using System.Diagnostics;
using Godot;

namespace GodotHello;

// What only the OpenGL way has to answer: does Godot's own drawing stay as it was, what does the change of contexts
// cost, and can the shaders be made beside a running game?
public partial class Probe
{
    // Twenty-four frames of a scene with something of everything, all of them known beforehand: with HultUI at rest, with
    // HultUI painting in every one of them, and at rest again. HultUI's own picture is out of sight, so Godot's has to
    // be the same to the last bit.
    private async Task Undisturbed()
    {
        Main.Still = true;
        Main.Ui.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
        Main.Ui.Position = new Vector2(0, 4000);
        Main.Before.Visible = Main.After.Visible = false;
        var scene = new EverythingScene(Main);
        await Frames(30);
        var first = await Play(false, "rest");
        var painted = await Play(true, "painting");
        var again = await Play(false, "rest again");
        int unsteady = 0, disturbed = 0, worst = 0;
        for (int i = 0; i < first.Count; i++)
        {
            unsteady += Differ(first[i], again[i], 0) > 0 ? 1 : 0;
            int off = Differ(first[i], painted[i], 0);
            if (off > 0) disturbed++;
            if (off > worst) { worst = off; Save(first[i], "undisturbed"); Save(painted[i], "disturbed"); }
        }
        Check("the scene is the same each time it is played", unsteady == 0, $"{unsteady} of {first.Count} frames differ");
        Check("the scene moves", Differ(first[0], first[^1], 0) > 1000, Differ(first[0], first[^1], 0));
        Check("Godot draws the same while HultUI paints", disturbed == 0, $"{disturbed} of {first.Count} frames differ, by {worst} values at most");
        Save(first[5], "scene");
        if (disturbed > 0)
            GD.Print("     each painted frame is nearest to frame " + string.Join(" ", painted.Select(p => first.Select((f, i) => (i, Differ(f, p, 0))).MinBy(x => x.Item2).i)));

        // At rest is not untouched: Skia painted the first picture before this probe began. So also against another
        // run, in which HultUI draws in memory and Skia never sees the card.
        if (Main.Arg("frames") is { } to) File.WriteAllBytes(to, [.. first.SelectMany(s => s.Rgb)]);
        if (Main.Arg("against") is { } reference)
        {
            byte[] untouched = File.ReadAllBytes(reference);
            int size = first[0].Rgb.Length, other = 0, most = 0, largest = 0;
            for (int i = 0; i < painted.Count; i++)
            {
                var was = new Shot(first[i].Width, first[i].Height, untouched[(i * size)..((i + 1) * size)]);
                int off = Differ(was, painted[i], 0);
                if (off > 0) other++;
                if (off <= most) continue;
                most = off;
                Save(was, "untouched");
                Save(painted[i], "touched");
                largest = was.Rgb.Zip(painted[i].Rgb, (a, b) => Math.Abs(a - b)).Max();
            }
            Check("Godot draws as in a game where Skia never touched the card, as nearly as two such games do", most < 500, $"{other} of {painted.Count} frames differ, by {most} values at most, of up to {largest}");
        }

        async Task<List<Shot>> Play(bool painting, string what)
        {
            var shots = new List<Shot>();
            int from = Main.Ui.Uploads;
            // Some of it shows a frame later, so the first three are not judged. Each is read as the next one begins, with
            // Godot's thread idle: where it draws on one of its own, its word that a frame is drawn comes late.
            for (int k = -3; k <= 24; k++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                if (k > 0)
                {
                    RenderingServer.ForceSync();
                    using var image = GetViewport().GetTexture().GetImage();
                    image.Convert(Image.Format.Rgb8);
                    shots.Add(new Shot(image.GetWidth(), image.GetHeight(), image.GetData()));
                }
                if (k == 24) break;
                Main.Pose(k);
                scene.Pose(k);
                if (painting) Main.Pages.List.ScrollOffsetY += 7;
                if (painting && k % 8 == 3) Main.Ui.Size = new Vector2(700 + k * 9, 500 + k * 5);   // and a new texture
            }
            int painted = Main.Ui.Uploads - from;
            Check($"{what}: HultUI paints {(painting ? "in every frame" : "in none")}", painting ? painted == 27 : painted == 0, painted);
            return shots;
        }
    }

    /// <summary>Whatever may lean on the state of the context: textures, meshes, letters and shaders made in the middle of
    /// it all, blending of every kind, lights, clipping, a picture within the picture and the glow over it.</summary>
    private sealed class EverythingScene
    {
        private readonly Node2D _flat = new();
        private readonly Sprite2D _sprite, _shaded;
        private readonly Label _label;
        private readonly MeshInstance3D _solid;
        private readonly MultiMesh _many;
        private readonly Node3D _inner = new();
        private readonly Polygon2D _polygon;
        private readonly ImageTexture _updated;

        public EverythingScene(Main main)
        {
            main.GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
            var environment = main.GetChildren().OfType<WorldEnvironment>().First().Environment;
            environment.GlowEnabled = true;
            environment.FogEnabled = true;
            environment.FogDensity = 0.01f;
            main.Layer.AddChild(_flat);
            main.Layer.MoveChild(_flat, 0);

            _updated = ImageTexture.CreateFromImage(Noise(31, 17, 1, Image.Format.Rgb8));
            _sprite = new Sprite2D { Position = new Vector2(120, 120), Scale = Vector2.One * 6 };
            _shaded = new Sprite2D { Position = new Vector2(330, 120), Scale = Vector2.One * 6 };
            _flat.AddChild(_sprite);
            _flat.AddChild(_shaded);
            int at = 0;
            foreach (var mode in Enum.GetValues<CanvasItemMaterial.BlendModeEnum>())
                _flat.AddChild(new Sprite2D
                {
                    Texture = _updated, Position = new Vector2(520 + at++ * 130, 120), Scale = Vector2.One * 4, Modulate = new Color(1, 1, 1, 0.7f),
                    Material = new CanvasItemMaterial { BlendMode = mode }, TextureFilter = at % 2 == 0 ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear,
                });
            _polygon = new Polygon2D { Polygon = [new(100, 300), new(300, 260), new(280, 420), new(120, 450)], UV = [new(0, 0), new(31, 0), new(31, 17), new(0, 17)], Texture = _updated };
            _flat.AddChild(_polygon);
            _flat.AddChild(new Line2D { Points = [new(350, 300), new(500, 420), new(620, 280)], Width = 9, Antialiased = true, DefaultColor = Colors.Orange });
            _flat.AddChild(new PointLight2D { Texture = new GradientTexture2D { Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), Width = 256, Height = 256 }, Position = new(200, 350), Color = Colors.Red });
            _label = new Label { Position = new Vector2(80, 560) };
            _label.AddThemeFontSizeOverride("font_size", 34);
            _flat.AddChild(_label);
            var clip = new Control { ClipContents = true, Position = new Vector2(700, 300), Size = new Vector2(140, 90) };
            clip.AddChild(new ColorRect { Color = new Color(0, 0.6f, 0.4f, 0.6f), Size = new Vector2(400, 60), Rotation = 0.3f });
            _flat.AddChild(clip);

            var inner = new SubViewport { Size = new Vector2I(220, 160), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            inner.AddChild(new Camera3D { Position = new Vector3(0, 0, 3), Current = true });
            inner.AddChild(new OmniLight3D { Position = new Vector3(2, 2, 2), ShadowEnabled = true });
            _inner.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 1f } });
            inner.AddChild(_inner);
            main.AddChild(inner);
            _flat.AddChild(new Sprite2D { Texture = inner.GetTexture(), Position = new Vector2(1000, 420) });

            _solid = new MeshInstance3D { Position = new Vector3(-4, 3, 4) };
            main.AddChild(_solid);
            _many = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = 60, Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f } };
            main.AddChild(new MultiMeshInstance3D
            {
                Multimesh = _many, Position = new Vector3(0, 4, 0),
                MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, AlbedoColor = new Color(1, 1, 1, 0.6f) },
            });
        }

        private static Image Noise(int w, int h, int seed, Image.Format format)
        {
            var bytes = new byte[w * h * (format == Image.Format.Rgb8 ? 3 : 4)];
            new Random(seed).NextBytes(bytes);
            return Image.CreateFromData(w, h, false, format, bytes);
        }

        public void Pose(int k)
        {
            // Sizes whose rows are no whole number of 4 bytes: what is left of a row length or an alignment shows here.
            _sprite.Texture = ImageTexture.CreateFromImage(Noise(13 + (k + 4) % 4, 11, 50 + k, Image.Format.Rgb8));
            _updated.Update(Noise(31, 17, 100 + k, Image.Format.Rgb8));
            _shaded.Texture = _updated;
            // Another number in it each time makes it another shader.
            _shaded.Material = new ShaderMaterial { Shader = new Shader { Code = $$"""
                shader_type canvas_item;
                uniform sampler2D behind : hint_screen_texture, filter_linear_mipmap;
                void fragment() { COLOR = vec4(mix(textureLod(behind, SCREEN_UV, 2.0).rgb, texture(TEXTURE, UV).rgb, 0.{{k + 10}}), 0.8); }
                """ } };
            _label.Text = $"{(char)('D' + k)}{(char)('Ä' + k)} new letters {k * 7919}";
            _polygon.Rotation = k * 0.01f;
            _inner.Rotation = new Vector3(k * 0.2f, k * 0.1f, 0);
            using var made = new SurfaceTool();
            made.Begin(Mesh.PrimitiveType.Triangles);
            for (int i = 0; i < 36; i++)
            {
                made.SetColor(Color.FromHsv(i / 36f, 1, 1));
                made.SetNormal(Vector3.Back);
                made.AddVertex(new Vector3(MathF.Sin(i * 2 + k), MathF.Cos(i * 3 + k), i * 0.02f) * 1.5f);
            }
            _solid.Mesh = made.Commit();
            _solid.MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            for (int i = 0; i < _many.InstanceCount; i++)
            {
                _many.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(MathF.Sin(i + k * 0.1f) * 5, MathF.Cos(i * 1.7f) * 2, MathF.Cos(i + k * 0.1f) * 5)));
                _many.SetInstanceColor(i, Color.FromHsv(i / 60f, 0.8f, 1, 0.5f));
            }
        }
    }

    // A game with two windows, each with a UI: Godot changes what its context draws to between them, and HultUI has to
    // put back what it found, not what it once saw.
    private async Task TwoWindows()
    {
        Main.Still = true;
        GetTree().Root.GuiEmbedSubwindows = false;
        var window = new Window { Size = new Vector2I(700, 560), Position = new Vector2I(300, 200), Unfocusable = true, Title = "Second" };
        window.AddChild(new ColorRect { Color = new Color(0.2f, 0.5f, 0.3f), Size = new Vector2(350, 560) });
        window.AddChild(new Label { Text = "Godot's own", Position = new Vector2(20, 500) });
        var pages = new Pages();
        var ui = new HultUIControl { RootFactory = pages.Build, Route = Main.Ui.Route };
        ui.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        window.AddChild(ui);
        AddChild(window);
        for (int i = 0; i < 60; i++)
        {
            Main.Pages.List.ScrollOffsetY += 5;
            pages.List.ScrollOffsetY += i % 2 * 9;   // both in the same frame, and one alone
            await Frames(1);
        }
        Check("the second is a window of the system's", window.GetWindowId() != GetWindow().GetWindowId(), window.GetWindowId());
        await Picture(ui, "second-");
        await Picture(Main.Ui, "first-");
        window.QueueFree();
        await Frames(10);
        Main.Pages.List.ScrollOffsetY += 40;
        await Picture(Main.Ui, "alone-");
    }

    // The change alone, with nothing painted in between.
    private async Task ContextChange()
    {
        var card = OpenGLCard.Shared ?? throw new InvalidOperationException("Not painted with OpenGL.");
        List<double> all = [];
        for (int i = 0; i < 300; i++)
        {
            await Frames(1);
            card.Begin();
            card.End();
            all.Add(OpenGLCard.LastChangeMs);
        }
        GD.Print($"RESULT to our context and back, nothing painted: {Median(all):0.000} (p95 {At(all, 0.95):0.000}, largest {all.Max():0.00}) ms");
        Check("measured", all.Count == 300);
    }

    // The shaders made on a thread of their own while the game runs, before there is any UI.
    private async Task PrepareFirst()
    {
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
        var card = OpenGLCard.Get() ?? throw new InvalidOperationException("Not painted with OpenGL.");
        await Frames(200);
        long from = Stopwatch.GetTimestamp();
        var before = await FrameTimes(() => Stopwatch.GetElapsedTime(from).TotalSeconds > 2);
        from = Stopwatch.GetTimestamp();
        var work = card.Prepare();
        var during = await FrameTimes(() => work.IsCompleted);
        double took = Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        await work;
        card.Prepared();
        GD.Print($"RESULT shaders made in {took:0} ms beside the game; its frames before: {Line(before)}; during: {Line(during)}");
        Engine.MaxFps = 60;
        Main.Ui = Main.AddUi();

        async Task<List<double>> FrameTimes(Func<bool> over)
        {
            var times = new List<double>();
            long last = Stopwatch.GetTimestamp();
            while (!over())
            {
                await Frames(1);
                long now = Stopwatch.GetTimestamp();
                times.Add(Stopwatch.GetElapsedTime(last, now).TotalMilliseconds);
                last = now;
            }
            return times;
        }

        static string Line(List<double> t) =>
            $"{Median(t):0.00} ms in the middle, p99 {At(t, 0.99):0.0}, the longest {string.Join(", ", t.OrderDescending().Take(4).Select(ms => ms.ToString("0.0")))}";
    }
}
