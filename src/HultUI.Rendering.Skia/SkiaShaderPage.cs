using System.Numerics;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// A page nobody sees, with every kind of drawing HultUI does in every surrounding it does it in. Skia makes a shader
/// when it first meets a kind, 5 to 60 ms each, so a page drawn before the first real one leaves that one little to
/// wait for.
/// </summary>
/// <remarks>What belongs here is what makes a pipeline of its own: a shape, whether its colour is opaque (then nothing
/// is blended), whether something cuts it off, a round clip being part of the shader. And whether the canvas is moved or scaled at all. A new size, place, colour or text is not. The list comes from drawing the pages of the headless tests after
/// this one and looking at what those still had made.</remarks>
internal static class SkiaShaderPage
{
    public const int Side = 600;

    /// <param name="c">A render context whose canvas is clipped to <see cref="Side"/> pixels square of a larger one, as
    /// a surface's is.</param>
    /// <param name="flush">Hands what was drawn to Skia's backend. After every drawing: two together can end up in one
    /// pipeline that neither has alone.</param>
    public static void Paint(SkiaRenderContext c, Action flush)
    {
        using var opaque = new SkiaImageSource(Picture(255));
        using var clear = new SkiaImageSource(Picture(200));
        // Every one of them cuts the drawings, which start at 30, 30: a clip that cuts nothing off is left out.
        var cut = new Rect(50, 40, 120, 40);
        var round = new CornerRadius(12);
        var layer = new Rect(0, 0, 400, 400);

        // As it is, and moved and scaled: with the first alone, all in a scrolled list would be new.
        foreach (float scale in new[] { 1f, 1.25f })
        {
            c.BeginFrame(Side / scale, Side / scale, scale, Color.White);
            flush();
            In(() => { }, 0, everything: true);
            In(() => c.PushClip(cut), 1, everything: true);
            In(() => c.PushRoundedClip(cut, round), 1, everything: true);
            In(() => c.PushRoundedClip(cut, new CornerRadius(12, 12, 0, 0)), 1, everything: false);
            In(() => c.PushOpacity(0.5f, layer), 1, everything: true);
            In(() => { c.PushOpacity(0.5f, layer); c.PushClip(cut); }, 2, everything: false);
            In(() => { c.PushOpacity(0.5f, layer); c.PushRoundedClip(cut, round); }, 2, everything: false);
            In(() => c.PushTransform(Matrix3x2.CreateRotation(0.2f)), 1, everything: false);
            // How a frame on a small surface begins: Skia clears less than 256 pixels square by drawing over it.
            foreach (var background in new[] { SKColors.White, SKColors.Transparent })
            {
                c.PushClip(cut);
                c.Canvas.Clear(background);
                c.Pop();
                flush();
            }
            c.EndFrame();
            flush();
        }

        void In(Action push, int pushes, bool everything)
        {
            foreach (var color in new[] { new Color(90, 120, 160), new Color(90, 120, 160, 128) })
            {
                var picture = color.A == 255 ? opaque : clear;
                Common(c, color, picture, Draw);
                if (everything) Rare(c, color, picture, Draw);
            }

            void Draw(Action draw)
            {
                push();
                draw();
                for (int i = 0; i < pushes; i++) c.Pop();
                flush();
            }
        }
    }

    /// <summary>What a list, a dialog or a form is made of.</summary>
    private static void Common(SkiaRenderContext c, Color color, SkiaImageSource picture, Action<Action> draw)
    {
        var box = new Rect(30, 30, 200, 60);
        var round = new CornerRadius(6);
        var style = StyleResolver.DefaultStyle with { TextColor = color };

        draw(() => c.DrawRect(box, color));
        draw(() => c.DrawRoundedRect(box, round, color, Color.Transparent, default));
        draw(() => c.DrawRoundedRect(box, default, color, color, new Thickness(1)));
        draw(() => c.DrawRoundedRect(box, round, color, color, new Thickness(1)));
        draw(() => c.DrawRoundedRect(box, default, Color.Transparent, color, new Thickness(1.5f)));
        draw(() => c.DrawRoundedRect(box, round, Color.Transparent, color, new Thickness(1.5f)));
        draw(() => c.DrawText("Settings", box, style, TextOverflow.Clip, 1));
        draw(() => c.DrawText("Settings", box, style with { Decoration = TextDecoration.Underline }, TextOverflow.Clip, 1));
        draw(() => c.DrawLine(new Point(30, 40), new Point(200, 40), color, 1f));
        draw(() => c.DrawPolyline([new Point(30, 40), new Point(36, 46), new Point(50, 32)], color, 2f));
        draw(() => c.DrawImage(picture, box, ImageFit.Fill));
        draw(() => c.DrawImage(picture, new Rect(30, 30, 12, 12), ImageFit.Fill));
    }

    /// <summary>What comes up now and then.</summary>
    private static void Rare(SkiaRenderContext c, Color color, SkiaImageSource picture, Action<Action> draw)
    {
        var box = new Rect(30, 30, 200, 90);
        var round = new CornerRadius(12);
        var uneven = new CornerRadius(12, 12, 0, 0);
        var style = StyleResolver.DefaultStyle with { TextColor = color };
        var other = new Color(200, 80, 40, color.A);

        draw(() => c.DrawRoundedRect(box, uneven, color, Color.Transparent, default));
        draw(() => c.DrawRoundedRect(box, uneven, color, color, new Thickness(1)));
        draw(() => c.DrawBorder(box, default, color, new Thickness(0, 0, 1, 0), BorderStyle.Solid));
        draw(() => c.DrawBorder(box, round, color, new Thickness(0, 0, 1, 0), BorderStyle.Solid));
        draw(() => c.DrawBorder(box, round, color, new Thickness(2, 0, 0, 0), BorderStyle.Solid));
        draw(() => c.DrawBorder(box, uneven, color, new Thickness(0, 1, 1, 1), BorderStyle.Solid));
        draw(() => c.DrawBorder(box, default, color, new Thickness(2), BorderStyle.Dashed));
        draw(() => c.DrawBorder(box, round, color, new Thickness(2), BorderStyle.Dashed));
        draw(() => c.DrawBorder(box, round, color, new Thickness(2), BorderStyle.Dotted));

        // A shadow is one of four: a circle's, a small box's, that of one with room for its corners, and any other.
        foreach (var (at, corners) in new[]
                 {
                     (box, round), (box, default), (box, uneven), (new Rect(30, 30, 300, 200), new CornerRadius(8)),
                     (new Rect(30, 30, 126, 54), new CornerRadius(8)),
                     (new Rect(30, 30, 146, 71), new CornerRadius(8)), (new Rect(30, 30, 40, 40), new CornerRadius(20)),
                 })
        {
            foreach (float blur in new[] { 8f, 24f, 48f })
                draw(() => c.DrawBoxShadow(at, corners, new BoxShadow(0, 8, blur, color)));
        }

        foreach (var gradient in new[] { Gradient.Linear(30, color, other), Gradient.Radial(color, other) })
        {
            draw(() => c.DrawGradientRect(box, default, gradient));
            draw(() => c.DrawGradientRect(box, round, gradient));
            draw(() => c.CreateCanvasContext(box).FillPath(Blob(), gradient));
        }

        // Large letters are drawn as shapes, and those of an emoji carry their own colours.
        draw(() => c.DrawText("S", new Rect(30, 30, 400, 400), style with { FontSize = 400f }, TextOverflow.Clip, 1));
        draw(() => c.DrawText("Settings", new Rect(30, 30, 400, 400), style with { FontSize = 90f }, TextOverflow.Clip, 1));
        draw(() => c.DrawText("\U0001F600", box, style, TextOverflow.Clip, 1));
        draw(() => c.DrawText("Settings", box, style with { Decoration = TextDecoration.DottedUnderline }, TextOverflow.Clip, 1));

        draw(() => c.DrawLine(new Point(30, 40), new Point(200, 80), color, 2f));
        draw(() => c.FillPolygon([new Point(30, 40), new Point(120, 60), new Point(180, 30)], color));
        draw(() => c.CreateCanvasContext(box).DrawCircle(new Point(40, 40), 5, color));
        draw(() => c.CreateCanvasContext(box).DrawCircleStroke(new Point(40, 40), 20, color, 2));
        draw(() => c.CreateCanvasContext(box).FillPath(Blob(), color));
        draw(() => c.CreateCanvasContext(box).FillPath(Star(), color));
        draw(() => c.CreateCanvasContext(box).StrokePath(Blob(), color, new StrokeStyle(2)));
        draw(() => c.CreateCanvasContext(box).DrawLine(new Point(5, 5), new Point(150, 5), color, StrokeStyle.Dashed(3, 12, 6)));
        draw(() => c.CreateCanvasContext(box).DrawLine(new Point(5, 5), new Point(150, 5), color,
            new StrokeStyle(4) { Cap = LineCap.Round, Dashes = [0, 8] }));

        foreach (var part in new[] { new Rect(0, 0, 32, 32), new Rect(4, 4, 16, 16) })
            foreach (var sampling in new[] { ImageSampling.Default, ImageSampling.Nearest, ImageSampling.Linear, ImageSampling.Cubic })
                draw(() => c.DrawImage(picture, box, part, sampling));
        draw(() => c.DrawImage(picture, new Rect(30, 30, 12, 12), new Rect(4, 4, 16, 16)));
        draw(() => c.DrawImage(picture, box, ImageFit.Cover));
        draw(() => ((IFadingImageContext)c).TryDrawImage(picture, box, ImageFit.Fill, 0.5f));
    }

    private static CanvasPath Blob() => new CanvasPath().AddRoundedRect(new Rect(5, 5, 120, 60), new CornerRadius(4, 12, 4, 12));

    /// <summary>Crosses itself, so its inside has to be counted out.</summary>
    private static CanvasPath Star() => new CanvasPath()
        .AddPolyline([new Point(40, 0), new Point(65, 76), new Point(0, 29), new Point(80, 29), new Point(15, 76)], close: true);

    private static SKBitmap Picture(byte alpha)
    {
        var picture = new SKBitmap(new SKImageInfo(32, 32, SKColorType.Rgba8888, alpha == 255 ? SKAlphaType.Opaque : SKAlphaType.Premul));
        picture.Erase(new SKColor(90, 120, 160, alpha));
        return picture;
    }
}
