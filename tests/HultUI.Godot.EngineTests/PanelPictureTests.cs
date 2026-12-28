using Godot;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HColor = HultUI.Core.Primitives.Color;
using GColor = Godot.Color;

namespace HultUI.Godot.EngineTests;

/// <summary>What the player sees of a panel in the 3D world, against what HultUI drew. These need a window
/// (run.py --window).</summary>
public partial class PanelPictureTests : Stage
{
    private static readonly GColor Ground = new(0.2f, 0.4f, 0.6f);

    // The world is mixed in linear light, but for the Compatibility renderer's.
    private static bool Linear => RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility";

    // Mobile keeps the world in ten bits of linear light: a dark grey of 20 comes out as 22, of whatever it is. In
    // Compatibility Godot's two short formulas, to linear light and back, do not quite undo each other: 7 comes out as 0.
    private static int Fine => RenderingServer.GetCurrentRenderingMethod() switch { "mobile" => 6, "gl_compatibility" => 8, _ => 3 };

    /// <summary>A panel seen straight on with no perspective, so that a pixel of its picture is <paramref name="size"/> of
    /// one of the screen.</summary>
    private async Task<HultUIPanel3D> Flat(Func<Element> root, float size = 1, Action<HultUIPanel3D>? with = null)
    {
        RenderingServer.SetDefaultClearColor(Ground);
        var pixels = GetViewport().GetVisibleRect().Size * GetViewport().GetStretchTransform().Scale;
        World.AddChild(new Camera3D { Current = true, Projection = Camera3D.ProjectionType.Orthogonal, Size = pixels.Y / 100 });
        return await ShowPanel(root, new Vector3(0, 0, -1), with: p =>
        {
            p.LayoutSize = new Vector2(300, 260);
            p.Mesh = new QuadMesh { Size = p.LayoutSize * p.PixelsPerUnit / 100 * size };
            with?.Invoke(p);
        });
    }

    private async Task<(int Worst, double Share)> Compare(HultUIPanel3D panel)
    {
        await Still(panel.Control);
        using var screen = await Screen();
        var at = GetViewport().GetStretchTransform() * On(panel, Vector2.Zero);
        return PictureTests.Difference(panel.Control, screen, (Vector2I)at.Round(), Ground, 1, Linear);
    }

    [EngineTest(Window = true)]
    public async Task Every_pixel_is_the_one_HultUI_drew()
    {
        var panel = await Flat(PictureTests.Scene);
        var (worst, _) = await Compare(panel);
        Check(worst <= Fine, $"a channel is off by {worst}");
        // And as a solid thing, at once.
        panel.TransparentBackground = false;
        (worst, _) = await Compare(panel);
        Check(worst <= Fine, $"solid, a channel is off by {worst}");
        using (var screen = await Screen())
        {
            var corner = screen.GetPixelv((Vector2I)(GetViewport().GetStretchTransform() * On(panel, new Vector2(295, 255))));
            Check(Math.Abs(corner.B - Ground.B) > 0.05f, $"the ground shows: {corner}");
        }
        panel.TransparentBackground = true;
        (worst, _) = await Compare(panel);
        Check(worst <= Fine, $"see-through again, a channel is off by {worst}");
    }

    // Glass and smoke behind a panel are drawn after all that is solid, and the solid hides them. What is see-through only
    // Godot's order by distance keeps apart, and that is by each thing's middle.
    [EngineTest(Window = true)]
    public async Task A_solid_one_hides_the_glass_behind_it()
    {
        var panel = await Flat(() => Box.New().Width(300).Height(260).Background(new HColor(0, 0, 255)), with: p => p.TransparentBackground = false);
        World.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(20, 20) }, Position = new Vector3(0, 0, -3), SortingOffset = 100,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, AlbedoColor = new GColor(1, 0, 0, 0.9f),
            },
        });
        var at = (Vector2I)(GetViewport().GetStretchTransform() * On(panel, new Vector2(150, 130)));
        foreach (bool seeThrough in new[] { false, true, false })
        {
            panel.TransparentBackground = seeThrough;
            await Still(panel.Control);
            using var screen = await Screen();
            var seen = screen.GetPixelv(at);
            Check(seeThrough ? seen.R > 0.8f : seen.B > 0.97f && seen.R < 0.03f, $"see-through {seeThrough}: {seen}");
        }
    }

    [EngineTest(Window = true)]
    public async Task It_is_as_sharp_as_told()
    {
        var panel = await Flat(PictureTests.Scene, with: p =>
        {
            p.PixelsPerUnit = 1;
            ((QuadMesh)p.Mesh).Size = p.LayoutSize / 100;
        });
        Equal(new Vector2I(300, 260), panel.Control.Picture!.Size);
        var (worst, _) = await Compare(panel);
        Check(worst <= Fine, $"a channel is off by {worst}");
        panel.PixelsPerUnit = 1.5f;
        ((QuadMesh)panel.Mesh).Size = panel.LayoutSize * 1.5f / 100;
        await Frames(3);
        Equal(new Vector2I(450, 390), panel.Control.Picture.Size);
        (worst, _) = await Compare(panel);
        Check(worst <= Fine, $"at 1.5, a channel is off by {worst}");
        panel.LayoutSize = new Vector2(200, 260);
        ((QuadMesh)panel.Mesh).Size = panel.LayoutSize * 1.5f / 100;
        (worst, _) = await Compare(panel);
        Equal(new Vector2I(300, 390), panel.Control.Picture.Size);
        Check(worst <= Fine, $"narrower, a channel is off by {worst}");
    }

    // Lines a pixel wide from far away: with one sample for each pixel of the screen they are black in one place, white in
    // the next, and swim as the player walks.
    [EngineTest(Window = true)]
    public async Task From_far_it_does_not_shimmer()
    {
        var panel = await Flat(() => Flex.Row().Children([.. Enumerable.Range(0, 600).Select(i =>
            Box.New().Width(0.5f).Height(260).FlexShrink(0).Background(i % 2 == 0 ? HColor.Black : HColor.White))]), size: 0.23f);
        await Still(panel.Control);
        var middle = (Vector2I)(GetViewport().GetStretchTransform() * On(panel, new Vector2(150, 130)));
        for (int step = 0; step < 4; step++)
        {
            using var screen = await Screen();
            for (int i = -20; i <= 20; i++)
            {
                float grey = screen.GetPixelv(middle + new Vector2I(i, 0)).G;
                Check(grey is > 0.35f and < 0.65f, $"{grey} at {i}, step {step}");
            }
            panel.Position += new Vector3(0.0037f, 0, 0);
        }
    }

    [EngineTest(Window = true)]
    public async Task Out_of_view_nothing_is_drawn()
    {
        var panel = await Flat(() => Flex.Column().Children(Spinner.New().Width(60).Height(60),
            Box.New().Width(100).Height(100).Background(HColor.White)));
        var control = panel.Control;
        var camera = GetViewport().GetCamera3D();
        int before = control.Picture!.Uploads;
        await Frames(20);
        Check(control.Picture.Uploads > before + 5, $"{control.Picture.Uploads - before} pictures of a spinner in view");
        camera.RotationDegrees = new Vector3(0, 180, 0);
        await Until(() => panel.IsOutOfView);
        await Frames(2);
        before = control.Picture.Uploads;
        await Frames(20);
        Equal(before, control.Picture.Uploads, "pictures nobody sees");
        camera.RotationDegrees = Vector3.Zero;
        await Until(() => control.Picture.Uploads > before + 3);
    }

    [EngineTest(Window = true)]
    public async Task A_game_that_draws_only_changes_shows_them()
    {
        BoxElement box = null!;
        var panel = await Flat(() => box = Box.New().Width(300).Height(260).Background(new HColor(255, 0, 0)));
        var at = (Vector2I)(GetViewport().GetStretchTransform() * On(panel, new Vector2(150, 130)));
        await Still(panel.Control);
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
            if (GetViewport().UseHdr2D && Linear) image.LinearToSrgb();
            var shown = image.GetPixelv(at);
            Check(shown.B > 0.98f && shown.R < 0.02f, $"{shown} is not blue");
        }
        finally { OS.LowProcessorUsageMode = false; }
    }

    [EngineTest(Window = true)]
    public async Task Hidden_it_is_gone()
    {
        var panel = await Flat(() => Box.New().Width(300).Height(260).Background(new HColor(255, 0, 0)));
        var at = (Vector2I)(GetViewport().GetStretchTransform() * On(panel, new Vector2(150, 130)));
        async Task<bool> Red()
        {
            using var screen = await Screen();
            var seen = screen.GetPixelv(at);
            Check(seen.R > 0.98f || Math.Abs(seen.B - Ground.B) < 0.02f, $"{seen} is neither");
            return seen.R > 0.98f;
        }
        Check(await Red());
        panel.Visible = false;
        Check(!await Red());
        panel.Visible = true;
        Check(await Red());
        // With no picture there is nothing on the game's mesh, and the mesh is there.
        panel.Window!.Close();
        await Frames(2);
        Check(panel.Mesh is not null && panel.MaterialOverride is null);
        panel.QueueFree();
        Check(!await Red());
    }
}
