using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;
using HColor = HultUI.Core.Primitives.Color;
using GColor = Godot.Color;
using Image = Godot.Image;

namespace HultUI.Godot.EngineTests;

using Text = HultUI.Core.Builders.Text;

/// <summary>What is on the screen, against what HultUI drew. These need a window (run.py --window).</summary>
public partial class PictureTests : Stage
{
    private static readonly GColor Ground = new(0.2f, 0.4f, 0.6f);

    /// <summary>Every kind of pixel: full, half and no cover, text, a shadow, and colours that tell the channels apart.</summary>
    internal static Element Scene() => Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(
        Box.New().Width(180).Height(60).Background(new HColor(220, 60, 30)),
        Box.New().Width(180).Height(60).Background(new HColor(30, 200, 90, 128)).CornerRadius(20),
        Text.New("Sharp text, WAVE 123").FontSize(18f).MaxLines(1).TextColor(HColor.White),
        Box.New().Width(150).Height(40).Background(new HColor(20, 30, 220, 200)).BoxShadow(0, 6, 18, new HColor(0, 0, 0, 160)));

    private async Task Behind(GColor? color = null)
    {
        var ground = new ColorRect { Color = color ?? Ground, MouseFilter = Control.MouseFilterEnum.Ignore };
        ground.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        Layer.AddChild(ground);
        await Frames(2);
    }

    /// <summary>Compares the screen with HultUI's own pixels put over the ground, one for one.</summary>
    private async Task<(int Worst, double Share)> Compare(HultUIControl ui, GColor ground, float fade = 1)
    {
        await Still(ui);
        using var screen = await Screen();
        bool linear = GetViewport().UseHdr2D && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";
        return Difference(ui, screen, ui.PictureAt, ground, fade, linear);
    }

    /// <summary>What HultUI drew, blue first, wherever it did.</summary>
    private static SKBitmap Drawn(HultUIControl ui)
    {
        var platform = ui.PlatformWindow!;
        var pixels = new SKBitmap(new SKImageInfo(platform.PixelWidth, platform.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
        using var image = ((ISkiaFrameCapture)platform.Surface).PresentCapturing();
        Check(image.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
        return pixels;
    }

    /// <param name="linear">Whether Godot mixed the two in linear light.</param>
    internal static unsafe (int Worst, double Share) Difference(HultUIControl ui, Image screen, Vector2I from, GColor ground, float fade, bool linear)
    {
        using var drawn = Drawn(ui);
        nint pixels = drawn.GetPixels();
        int stride = drawn.RowBytes;
        var shown = screen.GetData();
        int worst = 0;
        long off = 0, all = 0, covered = 0;
        float[] under = [ground.R, ground.G, ground.B];
        for (int y = 0; y < drawn.Height; y++)
        for (int x = 0; x < drawn.Width; x++)
        {
            int sx = from.X + x, sy = from.Y + y;
            if (sx < 0 || sy < 0 || sx >= screen.GetWidth() || sy >= screen.GetHeight()) continue;
            byte* p = (byte*)pixels + y * stride + x * 4;
            float alpha = p[3] / 255f;
            if (p[3] > 0) covered++;
            all++;
            int here = 0;
            for (int c = 0; c < 3; c++)
            {
                float over = p[2 - c] / 255f, want;       // the picture is blue, green, red
                if (!linear) want = over * fade + under[c] * (1 - alpha * fade);
                else
                {
                    float straight = alpha > 0 ? over / alpha : 0;
                    want = ToSrgb(ToLinear(straight) * alpha * fade + ToLinear(under[c]) * (1 - alpha * fade));
                }
                here = Math.Max(here, Math.Abs((int)MathF.Round(want * 255) - shown[(sy * screen.GetWidth() + sx) * 4 + c]));
            }
            worst = Math.Max(worst, here);
            if (here > 2) off++;
        }
        // Black on black would be the same picture too.
        Check(covered > all / 50, $"only {covered} of {all} pixels have something on them");
        return (worst, off / (double)all);
    }

    private static float ToLinear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);
    private static float ToSrgb(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1 / 2.4f) - 0.055f;

    [EngineTest(Window = true)]
    public async Task Every_pixel_is_the_one_HultUI_drew()
    {
        await Behind();
        var ui = await Show(Scene);
        var (worst, _) = await Compare(ui, Ground);
        Check(worst <= 2, $"a channel is off by {worst}");
    }

    [EngineTest(Window = true)]
    public async Task Also_between_two_pixels()
    {
        await Behind();
        var ui = await Show(Scene, new Rect2(33.4f, 57.6f, 400.3f, 333.7f));
        var (worst, _) = await Compare(ui, Ground);
        Check(worst <= 2, $"a channel is off by {worst}");
        // It moves without being drawn again.
        int uploads = ui.Picture!.Uploads;
        for (int i = 0; i < 7; i++)
        {
            ui.Position += new Vector2(3.3f, 1.7f);
            (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"after move {i} a channel is off by {worst}");
        }
        Equal(uploads, ui.Picture.Uploads);
    }

    // Godot draws a control on a whole unit, and says it is where it was put. Each of its parents too.
    [EngineTest(Window = true)]
    public async Task Also_in_parents_between_two_pixels()
    {
        await Behind();
        var outer = new Control { Position = new Vector2(20.4f, 30.5f), MouseFilter = Control.MouseFilterEnum.Ignore };
        var inner = new Control { Position = new Vector2(7.4f, 9.5f), MouseFilter = Control.MouseFilterEnum.Ignore };
        Layer.AddChild(outer);
        outer.AddChild(inner);
        var ui = new HultUIControl { RootFactory = Scene, Position = new Vector2(3.4f, 4.5f), Size = new Vector2(300.4f, 260.5f) };
        inner.AddChild(ui);
        foreach (float scale in new[] { 1f, 1.5f, 1.75f, 2.2f })
        {
            GetWindow().ContentScaleFactor = scale;
            await Frames(3);
            var (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"at {scale} a channel is off by {worst}");
        }
    }

    [EngineTest(Window = true)]
    public async Task Also_under_a_camera()
    {
        // A control in the world, as a name over a head is, and not on a layer of its own.
        var camera = new Camera2D { Position = new Vector2(120.3f, 80.6f), Zoom = new Vector2(1.4f, 1.4f) };
        AddChild(camera);
        camera.MakeCurrent();
        var node = new Node2D { Position = new Vector2(10.7f, 20.2f) };
        AddChild(node);
        var ui = new HultUIControl { RootFactory = Scene, Size = new Vector2(300, 260) };
        node.AddChild(ui);
        RenderingServer.SetDefaultClearColor(Ground);
        await Frames(3);
        for (int i = 0; i < 3; i++)
        {
            var (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"after {i} a channel is off by {worst}");
            camera.Position += new Vector2(2.3f, 3.6f);
            await Frames(2);
        }
        RenderingServer.SetDefaultClearColor(Colors.Black);
        node.QueueFree();
    }

    [EngineTest(Window = true)]
    public async Task Also_when_it_grows()
    {
        await Behind();
        var ui = await Show(Scene, new Rect2(10, 10, 250, 250));
        foreach (var size in new Vector2[] { new(600, 500), new(300, 260), new(701, 601) })
        {
            ui.Size = size;
            var (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"at {size} a channel is off by {worst}");
        }
    }

    [EngineTest(Window = true)]
    public async Task Also_scaled()
    {
        await Behind();
        var ui = await Show(Scene, new Rect2(20, 20, 300, 260));
        foreach (float scale in new[] { 0.75f, 1.5f, 2f })
        {
            ui.Scale = new Vector2(scale, scale);
            var (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"at {scale} a channel is off by {worst}");
        }
        GetWindow().ContentScaleFactor = 1.3f;
        ui.Scale = Vector2.One;
        await Frames(3);
        var (off, _) = await Compare(ui, Ground);
        Check(off <= 2, $"with a content scale a channel is off by {off}");
    }

    [EngineTest(Window = true)]
    public async Task It_fades_with_the_control()
    {
        await Behind();
        var ui = await Show(Scene);
        ui.Modulate = new GColor(1, 1, 1, 0.5f);
        var (worst, _) = await Compare(ui, Ground, 0.5f);
        Check(worst <= 3, $"a channel is off by {worst}");
        ui.Modulate = GColor.Color8(255, 255, 255);
        Layer.Modulate = new GColor(1, 1, 1, 0.25f);
        // The ground fades with the layer: over black then.
        Layer.GetChild<ColorRect>(0).Visible = false;
        RenderingServer.SetDefaultClearColor(Colors.Black);
        (worst, _) = await Compare(ui, Colors.Black, 0.25f);
        Layer.Modulate = Colors.White;
        Check(worst <= 3, $"by its parent, a channel is off by {worst}");
        // The control alone, without what is in it.
        ui.SelfModulate = new GColor(1, 1, 1, 0.5f);
        (worst, _) = await Compare(ui, Colors.Black, 0.5f);
        Check(worst <= 3, $"by itself, a channel is off by {worst}");
    }

    [EngineTest(Window = true)]
    public async Task It_takes_a_tint()
    {
        await Behind(Colors.Black);
        var ui = await Show(() => Box.New().Width(200).Height(200).Background(HColor.White));
        ui.Modulate = new GColor(1, 0.5f, 0);
        await Still(ui);
        using var screen = await Screen();
        var at = (Vector2I)(GetViewport().GetStretchTransform() * new Vector2(100, 100));
        var seen = screen.GetPixelv(at);
        bool linear = GetViewport().UseHdr2D && RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";
        // Godot tints in the light it mixes in, its own controls as well.
        var beside = new ColorRect { Color = Colors.White, Modulate = new GColor(1, 0.5f, 0), Position = new Vector2(300, 0), Size = new Vector2(200, 200) };
        Layer.AddChild(beside);
        using var both = await Screen();
        var own = both.GetPixelv((Vector2I)(GetViewport().GetStretchTransform() * new Vector2(400, 100)));
        Near(own.R, seen.R, 0.02f);
        Near(own.G, seen.G, 0.02f, $"green, linear {linear}");
        Near(own.B, seen.B, 0.02f);
    }

    [EngineTest(Window = true)]
    public async Task What_is_in_the_control_is_over_the_picture()
    {
        var ui = await Show(() => Box.New().Width(300).Height(300).Background(new HColor(255, 0, 0)));
        ui.AddChild(new ColorRect { Color = Colors.Blue, Position = new Vector2(50, 50), Size = new Vector2(100, 100), MouseFilter = Control.MouseFilterEnum.Ignore });
        using var screen = await Screen();
        var stretch = GetViewport().GetStretchTransform();
        Equal(Colors.Blue, screen.GetPixelv((Vector2I)(stretch * new Vector2(100, 100))));
        Equal(Colors.Red, screen.GetPixelv((Vector2I)(stretch * new Vector2(200, 200))));
    }

    [EngineTest(Window = true)]
    public async Task A_background_only_when_asked_for()
    {
        await Behind();
        var ui = await Show(() => Box.New());
        var stretch = GetViewport().GetStretchTransform();
        using (var screen = await Screen()) Near(Ground.B, screen.GetPixelv((Vector2I)(stretch * new Vector2(500, 500))).B, 0.01f);
        ui.TransparentBackground = false;
        await Still(ui);
        var wanted = HultUIApplicationHost.Theme.Background;
        using (var screen = await Screen())
        {
            var seen = screen.GetPixelv((Vector2I)(stretch * new Vector2(500, 500)));
            Equal((wanted.R, wanted.G, wanted.B), ((byte)seen.R8, (byte)seen.G8, (byte)seen.B8));
        }
        ui.TransparentBackground = true;
        await Still(ui);
        using (var screen = await Screen()) Near(Ground.B, screen.GetPixelv((Vector2I)(stretch * new Vector2(500, 500))).B, 0.01f);
    }

    [EngineTest(Window = true)]
    public async Task A_change_shows_where_Godot_draws_only_changes()
    {
        BoxElement box = null!;
        var ui = await Show(() => box = Box.New().Width(300).Height(300).Background(new HColor(255, 0, 0)));
        var at = (Vector2I)(GetViewport().GetStretchTransform() * new Vector2(100, 100));
        await Still(ui);
        OS.LowProcessorUsageMode = true;
        try
        {
            await Frames(10);
            long drawn = Engine.GetFramesDrawn();
            await Frames(10);
            Equal(drawn, Engine.GetFramesDrawn(), "frames drawn of nothing new");
            box.Background(new HColor(0, 0, 255));
            await Frames(10);
            Equal(drawn + 1, Engine.GetFramesDrawn(), "frames drawn of one change");
            using var image = GetViewport().GetTexture().GetImage();
            Equal(Colors.Blue, image.GetPixelv(at));
        }
        finally { OS.LowProcessorUsageMode = false; }
    }

    // Godot may draw on a thread of its own, and takes what it is handed when it gets there. A picture of many tiles is
    // handed over while that thread is busy: each tile has to be its own by then, and not all of them the last.
    [EngineTest(Window = true)]
    public async Task Godot_may_be_late_to_take_it()
    {
        await Behind();
        BoxElement ground = null!;
        var ui = await Show(() => ground = Box.New().Width(900).Height(600).Children(Scene()), new Rect2(0, 0, 900, 600));
        await Still(ui);
        var busy = Callable.From(() => System.Threading.Thread.Sleep(30));
        for (int i = 0; i < 3; i++)
        {
            ground.Background(new HColor((byte)(60 * i), 40, 90));
            for (int frame = 0; frame < 3; frame++)
            {
                RenderingServer.CallOnRenderThread(busy);
                await Frames(1);
            }
            var (worst, _) = await Compare(ui, Ground);
            Check(worst <= 2, $"in round {i} a channel is off by {worst}");
        }
    }

    [EngineTest(Window = true)]
    public async Task Hidden_it_is_gone()
    {
        await Behind();
        var ui = await Show(() => Box.New().Width(300).Height(300).Background(new HColor(255, 0, 0)));
        var at = (Vector2I)(GetViewport().GetStretchTransform() * new Vector2(100, 100));
        using (var screen = await Screen()) Equal(Colors.Red, screen.GetPixelv(at));
        ui.Visible = false;
        using (var screen = await Screen()) Near(Ground.B, screen.GetPixelv(at).B, 0.01f);
        ui.Visible = true;
        using (var screen = await Screen()) Equal(Colors.Red, screen.GetPixelv(at));
        ui.QueueFree();
        using (var screen = await Screen()) Near(Ground.B, screen.GetPixelv(at).B, 0.01f);
    }
}
