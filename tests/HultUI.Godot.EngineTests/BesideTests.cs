using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Rendering.Skia;
using SkiaSharp;
using GColor = Godot.Color;
using HColor = HultUI.Core.Primitives.Color;
using Image = Godot.Image;
using Rect = HultUI.Core.Primitives.Rect;

namespace HultUI.Godot.EngineTests;

using Picture = HultUI.Core.Builders.Image;
using Text = HultUI.Core.Builders.Text;

/// <summary>HultUI and Godot on one card, and in OpenGL on one thread: neither notices the other. Most of it is for OpenGL,
/// which is full of settings that both change (run.py --window method=gl_compatibility,driver=opengl3
/// method=gl_compatibility,driver=opengl3,thread=separate).</summary>
public partial class BesideTests : Stage
{
    // Twenty-four frames of a scene with something of everything, all of them known beforehand: with HultUI at rest, with
    // HultUI painting in every one, and at rest again. HultUI's picture is out of sight, so Godot's has to be the same to the
    // last bit. Forward+ and Mobile are left out: they make a better shader while the first one draws, and it rounds in
    // another way. With ANGLE, where HultUI draws in memory, Godot's frames differ by themselves.
    [EngineTest(Window = true)]
    public async Task Godot_draws_the_same_while_HultUI_paints()
    {
        if (RenderingServer.GetCurrentRenderingDriverName() is not ("opengl3" or "opengl3_es")) return;
        BoxElement box = null!;
        TextElement text = null!;
        using var picture = Orange();
        var ui = await Show(() => box = Box.New().Children(text = Text.New("0").FontSize(30f), Picture.New(picture).Width(90).Height(90)),
            new Rect2(0, 4000, 700, 500));
        var antialias = GetViewport().Msaa3D;
        GetViewport().Msaa3D = Viewport.Msaa.Msaa4X;
        try
        {
            var scene = new Everything(Layer, World);
            await Frames(30);
            var first = await Play(false);
            var painted = await Play(true);
            var again = await Play(false);
            Check(!first[0].AsSpan().SequenceEqual(first[^1]), "the scene moves");
            Equal("", string.Join(' ', Enumerable.Range(0, 24).Where(i => !first[i].AsSpan().SequenceEqual(again[i]))), "frames that differ by themselves");
            Equal("", string.Join(' ', Enumerable.Range(0, 24).Where(i => !first[i].AsSpan().SequenceEqual(painted[i]))), "frames that differ while HultUI paints");

            async Task<List<byte[]>> Play(bool painting)
            {
                var shots = new List<byte[]>();
                int from = ui.Picture!.Uploads;
                // Some of it shows a frame later, so the first three are not judged. Each is read as the next one begins,
                // with Godot's thread idle: where it draws on one of its own, its word that a frame is drawn comes late.
                for (int k = -3; k <= 24; k++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    if (k > 0)
                    {
                        RenderingServer.ForceSync();
                        using var image = GetViewport().GetTexture().GetImage();
                        shots.Add(image.GetData());
                    }
                    if (k == 24) break;
                    scene.Pose(k);
                    if (!painting) continue;
                    text.Content = $"{k} painted {k * 7919}";
                    box.Background(new HColor((byte)(100 + k * 6), 80, 120, 200)).CornerRadius(k + 5);
                    if (k % 8 == 3) ui.Size = new Vector2(700 + k * 19, 500 + k * 11);   // and a new texture
                }
                Equal(painting ? 27 : 0, ui.Picture.Uploads - from, "HultUI's frames");
                return shots;
            }
        }
        finally { GetViewport().Msaa3D = antialias; }
    }

    private static SkiaImageSource Orange()
    {
        var bitmap = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(new SKColor(230, 120, 20));
        return new SkiaImageSource(bitmap);
    }

    // A canvas of the game's draws a map, and its code runs in the middle of HultUI's drawing: it may load a picture there, make
    // a viewport, or read a picture back. Not the last with OpenGL ES, where Godot draws it for that, with things only its own context has. With
    // words beside it, and with a single picture: what Skia used last it does not choose anew.
    [EngineTest(Window = true)]
    public async Task The_game_may_use_Godot_while_HultUI_draws()
    {
        foreach (bool words in new[] { true, false }) await UsesGodot(words);
    }

    private async Task UsesGodot(bool words)
    {
        using var orange = Orange();
        var shown = new TextureRect { Position = new Vector2(500, 0) };
        var updated = ImageTexture.CreateFromImage(Plain(Colors.Black));
        var other = new TextureRect { Position = new Vector2(500, 100), Texture = updated };
        Layer.AddChild(shown);
        Layer.AddChild(other);
        bool uses = false, same = true, mayRead = HultUIApplicationHost.Card is null || !RenderingServer.IsOnRenderThread()
            || RenderingServer.GetCurrentRenderingDriverName() != "opengl3_es";
        int drawn = 0;
        BoxElement page = null!;
        var ground = new HColor(30, 60, 90);
        SubViewport? view = null;
        var viewed = new TextureRect { Position = new Vector2(500, 200) };
        Layer.AddChild(viewed);
        var ui = await Show(() => page = Flex.Column(gap: 6).Padding(10).AlignItems(AlignItems.FlexStart).Background(ground).Children(
            Text.New(words ? "Before it" : "").FontSize(22f), Picture.New(orange).Width(64).Height(64),
            Canvas.New(c =>
            {
                c.DrawImage(orange, new Rect(0, 0, 64, 64), new Rect(0, 0, 64, 64));
                if (uses)
                {
                    drawn++;
                    // Three bytes to a pixel and a width of 63: rows that are no whole number of four.
                    shown.Texture = ImageTexture.CreateFromImage(Plain(Colors.Lime));
                    updated.Update(Plain(Colors.Magenta));
                    if (view is null)
                    {
                        view = new SubViewport { Size = new Vector2I(64, 64), RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
                        view.AddChild(new ColorRect { Color = Colors.Cyan, Size = new Vector2(64, 64) });
                        Layer.AddChild(view);
                        viewed.Texture = view.GetTexture();
                    }
                    if (mayRead)
                    {
                        using var read = updated.GetImage();
                        using var seen = GetViewport().GetTexture().GetImage();
                        same &= read.GetPixel(5, 5) == Colors.Magenta && seen.GetWidth() > 0;
                    }
                }
                c.DrawImage(orange, new Rect(70, 0, 64, 64), new Rect(0, 0, 64, 64));
                if (words) c.DrawText("on the map", new HultUI.Core.Primitives.Point(140, 20), HColor.White, 20f);
            }).Width(300).Height(70),
            Text.New(words ? "And after" : "").FontSize(22f)), new Rect2(0, 0, 400, 400));
        await Still(ui);
        using var before = await Screen();
        uses = true;
        for (int i = 1; i <= 6; i++)
        {
            // A frame that is lost leaves the one before it on the screen.
            page.Background(i == 6 ? ground : new HColor(200, (byte)(i * 30), 0));
            await Frames(1);
        }
        uses = false;
        await Frames(2);
        Check(drawn >= 4, $"{drawn} frames");
        Check(same, "the game reads what it wrote");
        using var after = await Screen();
        var scale = GetViewport().GetStretchTransform();
        var place = new Rect2I(Vector2I.Zero, (Vector2I)(scale * new Vector2(400, 400)));
        using Image one = before.GetRegion(place), two = after.GetRegion(place);
        Check(one.GetData().AsSpan().SequenceEqual(two.GetData()), $"HultUI's picture is as it was, words {words}");
        Equal(Colors.Lime, after.GetPixelv((Vector2I)(scale * new Vector2(530, 30))));
        Equal(Colors.Magenta, after.GetPixelv((Vector2I)(scale * new Vector2(530, 130))));
        Equal(Colors.Cyan, after.GetPixelv((Vector2I)(scale * new Vector2(530, 230))));
        foreach (Node node in new Node[] { ui, shown, other, viewed, view! }) node.QueueFree();
        await Frames(2);
    }

    // Its frame ends in the middle of the drawing, and Godot's own begins.
    [EngineTest(Window = true)]
    public async Task A_drawing_that_throws_leaves_Godot_as_it_was()
    {
        var beside = new TextureRect { Position = new Vector2(500, 0) };
        Layer.AddChild(beside);
        bool throws = false;
        int thrown = 0;
        BoxElement box = null!;
        await Show(() => box = Box.New().Background(new HColor(0, 0, 255)).Children(Canvas.New(_ =>
        {
            if (!throws) return;
            thrown++;
            throw new InvalidOperationException("the test's own");
        }).Width(100).Height(100)), new Rect2(0, 0, 200, 200));
        var scale = GetViewport().GetStretchTransform();
        foreach (var color in new[] { Colors.Lime, Colors.Magenta, Colors.Orange })
        {
            throws = true;
            box.Background(new HColor(255, 0, 0));
            await Frames(2);
            throws = false;
            beside.Texture = ImageTexture.CreateFromImage(Plain(color));
            box.Background(new HColor((byte)(color.G * 200), 0, 255));
            using var screen = await Screen();
            Equal((new GColor((byte)(color.G * 200) / 255f, 0, 1), color),
                (screen.GetPixelv((Vector2I)(scale * new Vector2(150, 150))), screen.GetPixelv((Vector2I)(scale * new Vector2(530, 30)))));
        }
        Check(thrown > 0);
    }

    private static Image Plain(GColor color)
    {
        var image = Image.CreateEmpty(63, 63, false, Image.Format.Rgb8);
        image.Fill(color);
        return image;
    }

    // Godot changes what its OpenGL draws to between its windows, and closes one: HultUI puts back what it found, not what it
    // once saw.
    [EngineTest(Window = true)]
    public async Task Two_windows_each_show_their_own()
    {
        var root = GetTree().Root;
        bool embed = root.GuiEmbedSubwindows;
        root.GuiEmbedSubwindows = false;
        var window = new global::Godot.Window { Size = new Vector2I(300, 200), Position = GetWindow().Position + new Vector2I(40, 40), Unfocusable = true };
        try
        {
            BoxElement here = null!, there = null!;
            var first = await Show(() => here = Box.New().Background(HColor.Red), new Rect2(0, 0, 200, 200));
            var ui = new HultUIControl { RootFactory = () => there = Box.New().Background(HColor.Red), Size = new Vector2(150, 200) };
            window.AddChild(new ColorRect { Color = Colors.White, Size = new Vector2(300, 200) });
            window.AddChild(ui);
            AddChild(window);
            await Frames(3);
            Check(window.GetWindowId() != GetWindow().GetWindowId(), "a window of the system's");
            for (int i = 0; i < 20; i++)
            {
                // Both in one frame, and each alone.
                if (i % 3 != 1) here.Background(new HColor((byte)(i * 10), 0, 200));
                if (i % 3 != 2) there.Background(new HColor(0, (byte)(i * 10), 200));
                await Frames(1);
            }
            here.Background(new HColor(0, 255, 0));
            there.Background(new HColor(0, 0, 255));
            using var main = await Screen();
            using var second = window.GetTexture().GetImage();
            Equal(Colors.Lime, main.GetPixelv((Vector2I)(GetViewport().GetStretchTransform() * new Vector2(100, 100))));
            Equal((Colors.Blue, Colors.White), (second.GetPixel(75, 100), second.GetPixel(250, 100)));

            window.QueueFree();
            await Frames(3);
            here.Background(new HColor(255, 0, 255));
            using var alone = await Screen();
            Equal(Colors.Magenta, alone.GetPixelv((Vector2I)(GetViewport().GetStretchTransform() * new Vector2(100, 100))));
        }
        finally { root.GuiEmbedSubwindows = embed; }
    }

    /// <summary>Whatever may lean on the state of OpenGL: textures, meshes, letters and shaders made in the middle of it all,
    /// blending of every kind, lights, clipping, a picture within the picture and the glow over it.</summary>
    private sealed class Everything
    {
        private readonly Sprite2D _sprite, _shaded;
        private readonly Label _label;
        private readonly MeshInstance3D _solid;
        private readonly MultiMesh _many;
        private readonly Node3D _inner = new();
        private readonly Polygon2D _polygon;
        private readonly ImageTexture _updated;

        public Everything(Control layer, Node3D world)
        {
            var flat = new Node2D();
            layer.AddChild(flat);
            layer.MoveChild(flat, 0);
            world.AddChild(new WorldEnvironment
            {
                Environment = new global::Godot.Environment
                {
                    BackgroundMode = global::Godot.Environment.BGMode.Color, BackgroundColor = new GColor(0.2f, 0.3f, 0.5f), GlowEnabled = true,
                    FogEnabled = true, FogDensity = 0.01f,
                },
            });
            world.AddChild(new Camera3D { Position = new Vector3(0, 4, 12), Current = true });
            world.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, 30, 0), ShadowEnabled = true });
            world.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(16, 0.2f, 16) } });

            _updated = ImageTexture.CreateFromImage(Noise(31, 17, 1));
            _sprite = new Sprite2D { Position = new Vector2(100, 90), Scale = Vector2.One * 6 };
            _shaded = new Sprite2D { Position = new Vector2(270, 90), Scale = Vector2.One * 6 };
            flat.AddChild(_sprite);
            flat.AddChild(_shaded);
            int at = 0;
            foreach (var mode in Enum.GetValues<CanvasItemMaterial.BlendModeEnum>())
                flat.AddChild(new Sprite2D
                {
                    Texture = _updated, Position = new Vector2(420 + at++ * 110, 90), Scale = Vector2.One * 3, Modulate = new GColor(1, 1, 1, 0.7f),
                    Material = new CanvasItemMaterial { BlendMode = mode },
                    TextureFilter = at % 2 == 0 ? CanvasItem.TextureFilterEnum.Nearest : CanvasItem.TextureFilterEnum.Linear,
                });
            _polygon = new Polygon2D
            {
                Polygon = [new(100, 230), new(300, 190), new(280, 350), new(120, 380)], UV = [new(0, 0), new(31, 0), new(31, 17), new(0, 17)], Texture = _updated,
            };
            flat.AddChild(_polygon);
            flat.AddChild(new Line2D { Points = [new(350, 230), new(500, 350), new(620, 210)], Width = 9, Antialiased = true, DefaultColor = Colors.Orange });
            flat.AddChild(new PointLight2D
            {
                Texture = new GradientTexture2D { Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new(0.5f, 0.5f), Width = 256, Height = 256 },
                Position = new(200, 280), Color = Colors.Red,
            });
            _label = new Label { Position = new Vector2(80, 420) };
            _label.AddThemeFontSizeOverride("font_size", 34);
            flat.AddChild(_label);
            var clip = new Control { ClipContents = true, Position = new Vector2(640, 230), Size = new Vector2(140, 90) };
            clip.AddChild(new ColorRect { Color = new GColor(0, 0.6f, 0.4f, 0.6f), Size = new Vector2(400, 60), Rotation = 0.3f });
            flat.AddChild(clip);

            var inner = new SubViewport { Size = new Vector2I(220, 160), OwnWorld3D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
            inner.AddChild(new Camera3D { Position = new Vector3(0, 0, 3), Current = true });
            inner.AddChild(new OmniLight3D { Position = new Vector3(2, 2, 2), ShadowEnabled = true });
            _inner.AddChild(new MeshInstance3D { Mesh = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 1f } });
            inner.AddChild(_inner);
            world.AddChild(inner);
            flat.AddChild(new Sprite2D { Texture = inner.GetTexture(), Position = new Vector2(860, 350) });

            _solid = new MeshInstance3D { Position = new Vector3(-4, 3, 4) };
            world.AddChild(_solid);
            _many = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = 60,
                Mesh = new SphereMesh { Radius = 0.3f, Height = 0.6f, RadialSegments = 12, Rings = 6 },   // a processor may have to draw them
            };
            world.AddChild(new MultiMeshInstance3D
            {
                Multimesh = _many, Position = new Vector3(0, 4, 0),
                MaterialOverride = new StandardMaterial3D
                {
                    VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
                    AlbedoColor = new GColor(1, 1, 1, 0.6f),
                },
            });
        }

        private static Image Noise(int w, int h, int seed)
        {
            var bytes = new byte[w * h * 3];
            new Random(seed).NextBytes(bytes);
            return Image.CreateFromData(w, h, false, Image.Format.Rgb8, bytes);
        }

        public void Pose(int k)
        {
            // Sizes whose rows are no whole number of four bytes: what is left of a row length or an alignment shows here.
            _sprite.Texture = ImageTexture.CreateFromImage(Noise(13 + (k + 4) % 4, 11, 50 + k));
            _updated.Update(Noise(31, 17, 100 + k));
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
                made.SetColor(GColor.FromHsv(i / 36f, 1, 1));
                made.SetNormal(Vector3.Back);
                made.AddVertex(new Vector3(MathF.Sin(i * 2 + k), MathF.Cos(i * 3 + k), i * 0.02f) * 1.5f);
            }
            _solid.Mesh = made.Commit();
            _solid.MaterialOverride = new StandardMaterial3D { VertexColorUseAsAlbedo = true, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
            for (int i = 0; i < _many.InstanceCount; i++)
            {
                _many.SetInstanceTransform(i, new Transform3D(Basis.Identity, new Vector3(MathF.Sin(i + k * 0.1f) * 5, MathF.Cos(i * 1.7f) * 2, MathF.Cos(i + k * 0.1f) * 5)));
                _many.SetInstanceColor(i, GColor.FromHsv(i / 60f, 0.8f, 1, 0.5f));
            }
        }
    }
}
