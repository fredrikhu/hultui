using Godot;

namespace GodotHello;

// Does the picture in the game match what HultUI drew? Godot's frame is read back with and without the UI, and
// HultUI's own pixels are laid over the second one by hand.
public partial class Probe
{
    private async Task Picture(HultUIControl? of = null, string name = "")
    {
        Main.Still = true;
        var ui = of ?? Main.Ui;
        var viewport = ui.GetViewport();
        if (Main.Arg("resizes") is { } times)
        {
            // A window dragged by its edge: another texture in every frame, with frames still on their way.
            await Frames(30);
            double before = Direct3DSurface.MemoryInUse(), most = 0;
            var size = ui.Size;
            ui.SetAnchorsPreset(Control.LayoutPreset.TopLeft);
            for (int i = 0; i < int.Parse(times); i++)
            {
                ui.Size = new Vector2(400 + i * 37 % 880, 300 + i * 23 % 420);
                await Frames(1);
                most = Math.Max(most, Direct3DSurface.MemoryInUse());
            }
            ui.Size = size;
            await ToSignal(GetTree().CreateTimer(3), SceneTreeTimer.SignalName.Timeout);
            double after = Direct3DSurface.MemoryInUse();
            string kept = "";
            if (ui.Platform.Painter is { } painter)
            {
                // Skia keeps textures for later on purpose; what counts is what is left when it has let go of them.
                kept = "; " + painter.Kept();
                painter.Kept(letGo: true);
                await Frames(30);
            }
            double left = Direct3DSurface.MemoryInUse();
            Check($"{times} resizes leave no memory behind", left - before < 10, $"{before:0} MB before, {most:0} at most, {after:0} after, {left:0} when let go{kept}");
        }
        await Frames(30);
        var with = await Grab(viewport);
        ui.Visible = false;
        var without = await Grab(viewport);
        var again = await Grab(viewport);
        ui.Visible = true;
        await Frames(3);

        int w = with.Width, h = with.Height;
        Check("two pictures of the still scene are the same", Differ(without, again, 0) == 0, Differ(without, again, 0));
        var p = ui.Platform;
        Check("one HultUI pixel for each pixel of the screen", p.PixelWidth == w && p.PixelHeight == h, $"{p.PixelWidth}x{p.PixelHeight} on {w}x{h}");
        if (p.PixelWidth != w || p.PixelHeight != h) { Save(with, name + "game"); return; }

        byte[] own = Pixels(ui);   // premultiplied BGRA
        bool linear = HultUIControl.BlendsInLinearLight(viewport);
        var expected = new Shot(w, h, new byte[w * h * 3]);
        int overWhite = 0, opaque = 0, opaqueOff = 0, opaqueMax = 0, blended = 0, blendedOff = 0, blendedMax = 0, asOwnWindowMax = 0;
        long asOwnWindowSum = 0;
        for (int i = 0; i < w * h; i++)
        {
            int a = own[i * 4 + 3];
            int off = 0, plain = 0;
            // The scene can be brighter than white where the picture holds linear light, and the 8 bits read back cannot say by how much.
            bool clipped = viewport.UseHdr2D && Math.Max(without.Rgb[i * 3], Math.Max(without.Rgb[i * 3 + 1], without.Rgb[i * 3 + 2])) == 255;
            for (int c = 0; c < 3; c++)
            {
                int src = own[i * 4 + 2 - c];
                int below = without.Rgb[i * 3 + c];
                int srgb = Math.Min(255, src + (int)Math.Round(below * (255 - a) / 255.0));
                int want = srgb;
                if (linear && a is > 0 and < 255)
                {
                    double s = ToLinear(Math.Min(1.0, src / (double)a)) * a / 255 + ToLinear(below / 255.0) * (255 - a) / 255;
                    want = (int)Math.Round(ToSrgb(s) * 255);
                }
                expected.Rgb[i * 3 + c] = (byte)srgb;
                off = Math.Max(off, Math.Abs(want - with.Rgb[i * 3 + c]));
                plain = Math.Max(plain, Math.Abs(srgb - with.Rgb[i * 3 + c]));
            }
            if (a == 255) { opaque++; if (off > 1) opaqueOff++; opaqueMax = Math.Max(opaqueMax, off); }
            else if (a > 0)
            {
                blended++;
                if (clipped) overWhite++;
                else { if (off > 2) blendedOff++; blendedMax = Math.Max(blendedMax, off); }
                asOwnWindowMax = Math.Max(asOwnWindowMax, plain);
                asOwnWindowSum += plain;
            }
        }
        Check("solid pixels are HultUI's own, within 1", opaqueOff == 0, $"{opaque} pixels, {opaqueOff} off, largest {opaqueMax}");
        Check($"see-through pixels blend as {(linear ? "linear light" : "sRGB")} says, within 2", blendedOff == 0,
            $"{blended} pixels, {blendedOff} off, largest {blendedMax}; {overWhite} over a scene brighter than white, not judged");
        GD.Print($"     against blending as HultUI's own window does: largest {asOwnWindowMax}, mean {asOwnWindowSum / (double)Math.Max(1, blended):0.0}");
        Save(with, name + "game");
        Save(expected, name + "expected");
    }

    private readonly record struct Shot(int Width, int Height, byte[] Rgb);

    private async Task<Shot> Grab(Viewport viewport)
    {
        await Frames(4);
        await ToSignal(RenderingServer.Singleton, RenderingServerInstance.SignalName.FramePostDraw);
        using var image = viewport.GetTexture().GetImage();
        int w = image.GetWidth(), h = image.GetHeight();
        var rgb = new byte[w * h * 3];
        if (image.GetFormat() is Image.Format.Rgbah or Image.Format.Rgbh)
        {
            byte[] data = image.GetData();
            int size = image.GetFormat() == Image.Format.Rgbah ? 8 : 6;
            for (int i = 0; i < w * h; i++)
                for (int c = 0; c < 3; c++)
                    rgb[i * 3 + c] = (byte)Math.Round(ToSrgb(Math.Clamp((double)BitConverter.ToHalf(data, i * size + c * 2), 0, 1)) * 255);
        }
        else
        {
            if (image.GetFormat() != Image.Format.Rgb8) image.Convert(Image.Format.Rgb8);
            image.GetData().CopyTo(rgb, 0);
        }
        return new Shot(w, h, rgb);
    }

    private static byte[] Pixels(HultUIControl ui) => ui.Platform.ReadPicture();

    private static int Differ(Shot a, Shot b, int by)
    {
        int n = 0;
        for (int i = 0; i < a.Rgb.Length; i++) if (Math.Abs(a.Rgb[i] - b.Rgb[i]) > by) n++;
        return n;
    }

    private static void Save(Shot shot, string name)
    {
        if (Main.Arg("out") is not { } to) return;
        using var image = Image.CreateFromData(shot.Width, shot.Height, false, Image.Format.Rgb8, shot.Rgb);
        image.SavePng($"{to}-{name}.png");
    }

    private static double ToLinear(double s) => s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    private static double ToSrgb(double l) => l <= 0.0031308 ? l * 12.92 : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
}
