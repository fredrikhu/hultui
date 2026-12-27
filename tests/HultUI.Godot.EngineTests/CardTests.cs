using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Rendering.Skia;
using SkiaSharp;
using HColor = HultUI.Core.Primitives.Color;
using GColor = Godot.Color;
using Image = Godot.Image;

namespace HultUI.Godot.EngineTests;

using Picture = HultUI.Core.Builders.Image;
using Text = HultUI.Core.Builders.Text;

/// <summary>Drawing on the graphics card, and going to it and from it. Where HultUI cannot draw there they check that it stays
/// in memory (run.py --window driver=d3d12 driver=vulkan method=gl_compatibility,driver=opengl3
/// method=gl_compatibility,driver=opengl3_angle).</summary>
public partial class CardTests : Stage
{
    private static bool OnCard => HultUIApplicationHost.Card is not null;

    private static Element Scene() => Flex.Column(gap: 12).Padding(20).AlignItems(AlignItems.FlexStart).Children(
        Box.New().Width(180).Height(60).Background(new HColor(220, 60, 30)),
        Box.New().Width(180).Height(60).Background(new HColor(30, 200, 90, 128)).CornerRadius(20),
        Text.New("Sharp text, WAVE 123").FontSize(18f).MaxLines(1).TextColor(HColor.White),
        Box.New().Width(150).Height(40).Background(new HColor(20, 30, 220, 200)).BoxShadow(0, 6, 18, new HColor(0, 0, 0, 160)));

    /// <summary>The share of pixels in which two pictures of the screen are more than a trifle apart, and how far the
    /// average one is.</summary>
    private static (double Far, double Average) Apart(Image a, Image b)
    {
        byte[] x = a.GetData(), y = b.GetData();
        Equal(x.Length, y.Length);
        long far = 0, sum = 0;
        for (int i = 0; i < x.Length; i++)
        {
            int apart = Math.Abs(x[i] - y[i]);
            sum += apart;
            if (apart > 24) far++;
        }
        return (far / (double)x.Length, sum / (double)x.Length);
    }

    [EngineTest(Window = true)]
    public Task It_draws_where_it_says()
    {
        bool here = RenderingServer.IsOnRenderThread();
        bool can = RenderingServer.GetCurrentRenderingDriverName() switch
        {
            "d3d12" => here,
            "vulkan" => here && (GodotCard.OnSharedQueues || !GodotCard.SharesItsQueue(RenderingServer.GetRenderingDevice())),
            "opengl3" or "opengl3_es" => true,
            _ => false,
        };
        Equal(can && Runner.Arg("gpu") != "no", OnCard);
        return Task.CompletedTask;
    }

    // A setting of the game, or the first seconds of one: the control stays, and what it shows.
    [EngineTest(Window = true)]
    public async Task It_goes_from_one_to_the_other_and_looks_the_same()
    {
        if (Runner.Arg("gpu") == "no") return;
        bool before = HultUIApplicationHost.UseGraphicsCard, card = OnCard;
        RenderingServer.SetDefaultClearColor(new GColor(0.2f, 0.4f, 0.6f));
        TextInputElement field = null!;
        var ui = await Show(() => Flex.Column(gap: 8).Children(field = TextInput.New("").Width(200).Height(34), Scene()));
        await Click(Middle(ui, field));
        await Type("half a na");
        ui.ReleaseFocus();
        await Still(ui);
        using var first = await Screen();
        try
        {
            for (int i = 0; i < 3; i++)
            {
                foreach (bool use in new[] { false, true })
                {
                    HultUIApplicationHost.UseGraphicsCard = use;
                    int uploads = ui.Picture!.Uploads;
                    // This was between two frames, and the first signal comes before HultUI's.
                    await Frames(2);
                    Equal(use && card, ui.PlatformWindow!.Card is not null, "on the card");
                    // Drawn once, in the very next frame.
                    if (card) Equal(uploads + 1, ui.Picture.Uploads);
                    using var now = await Screen();
                    var (far, average) = Apart(first, now);
                    Check(far < 0.002 && average < 0.5, $"round {i}, card {use}: {far:0.0000} far off, {average:0.000} on average");
                }
            }
            Equal("half a na", field.Text);
        }
        finally
        {
            HultUIApplicationHost.UseGraphicsCard = before;
            RenderingServer.SetDefaultClearColor(Colors.Black);
        }
    }

    // Each has a texture of its own size, and old ones are given back while the game runs.
    [EngineTest(Window = true)]
    public async Task Controls_of_every_size_come_go_and_grow()
    {
        var random = new Random(1);
        List<HultUIControl> all = [];
        for (int i = 0; i < 60; i++)
        {
            if (all.Count > 6)
            {
                all[0].QueueFree();
                all.RemoveAt(0);
            }
            all.Add(await Show(Scene, new Rect2(random.Next(400), random.Next(300), random.Next(1, 900), random.Next(1, 700))));
            foreach (var one in all) one.Size = new Vector2(random.Next(1, 1500), random.Next(1, 900));
        }
        await Frames(20);
        foreach (var one in all)
            Equal((one.PlatformWindow!.PixelWidth, one.PlatformWindow.PixelHeight), (one.Picture!.Size.X, one.Picture.Size.Y));
    }

    // Or it stays on the card until the garbage collector comes by, as every size a control ever had.
    [EngineTest(Window = true)]
    public async Task Nobody_else_holds_the_texture()
    {
        var ui = await Show(Scene);
        ui.Size = new Vector2(700, 600);
        await Still(ui);
        // With OpenGL Godot has no object for it that anybody could hold.
        if (OnCard && RenderingServer.GetRenderingDevice() is null) Check(ui.Picture!.Texture is null);
        else Equal(2, ui.Picture!.Texture!.GetReferenceCount(), "its own object here, and the material");
    }

    [EngineTest(Window = true)]
    public async Task A_picture_of_the_games_is_drawn()
    {
        var bitmap = new SKBitmap(new SKImageInfo(64, 64, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(new SKColor(200, 80, 40));
        using var source = new SkiaImageSource(bitmap);
        BoxElement root = null!;
        await Show(() => root = Box.New().Children(Picture.New(source).Width(128).Height(128)));
        var stretch = GetViewport().GetStretchTransform();
        foreach (float side in new[] { 128f, 16f, 300f })
        {
            root.Children(Picture.New(source).Width(side).Height(side));
            using var screen = await Screen();
            var seen = screen.GetPixelv((Vector2I)(stretch * new Vector2(side / 2, side / 2)));
            Check(Math.Abs(seen.R8 - 200) <= 2 && Math.Abs(seen.G8 - 80) <= 2 && Math.Abs(seen.B8 - 40) <= 2, $"at {side}: {seen}");
        }
    }

    // Godot draws nothing then, and what it is asked to copy it keeps for the frame that never comes.
    [EngineTest(Window = true)]
    public async Task Minimized_it_waits_with_the_copies()
    {
        if (!OnCard) return;
        TextElement text = null!;
        var ui = await Show(() => text = Text.New("0"));
        await Still(ui);
        var mode = GetWindow().Mode;
        GetWindow().Mode = global::Godot.Window.ModeEnum.Minimized;
        try
        {
            await Frames(30);
            if (OS.GetName() == "Linux" && DisplayServer.WindowGetMode() != DisplayServer.WindowMode.Minimized)
            {
                GD.Print("TESTS no window manager here minimizes a window");
                return;
            }
            await Until(() => !GetWindow().CanDraw());
            int uploads = ui.Picture!.Uploads;
            for (int i = 0; i < 10; i++)
            {
                text.Content = $"{i}";
                await Frames(2);
            }
            Equal(uploads, ui.Picture.Uploads);
            GetWindow().Mode = mode;
            await Until(() => GetWindow().CanDraw());
            await Frames(3);
            Check(ui.Picture.Uploads > uploads);
        }
        finally { GetWindow().Mode = mode; }
    }
}
