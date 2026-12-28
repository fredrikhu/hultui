using System.Runtime.InteropServices;
using HultUI.Core.DevTools;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;

namespace HultUI.Headless;

/// <summary>A window drawn three times for the audit's contrast rules (<see cref="TextPass"/>), and the
/// contrasts read from it.</summary>
internal sealed class AuditPixels
{
    private readonly int _width, _height;
    private readonly float _scale;
    private readonly uint[] _ground, _solid, _marked;   // RGBA in memory order
    private readonly int[] _layer;   // the last to change each pixel (Window.LayerOf), by its fill or its shadow
    private readonly Dictionary<uint, double> _luminance = [];

    public IReadOnlyList<DrawnText> Texts { get; }

    public AuditPixels(Window window, HeadlessPlatformWindow platform)
    {
        (_width, _height, _scale) = (platform.PixelWidth, platform.PixelHeight, platform.DisplayScale);
        using var surface = platform.PinnedText ? PinnedFonts.CreateSurface(platform.Text) : new SkiaRasterRenderSurface(platform.Text);
        surface.Resize(_width, _height, _scale);
        var ctx = new AuditRenderContext((SkiaRenderContext)surface.RenderContext, _scale);
        var tracer = new FrameTracer { ElementBegan = e => ctx.Element = e };
        tracer.StartRecording();
        _layer = new int[_width * _height];
        uint[]? under = null;
        int layer = 0;
        _ground = Draw(TextPass.Without, () =>
        {
            var now = Read();
            for (int p = 0; under is not null && p < now.Length; p++)
                if (now[p] != under[p]) _layer[p] = layer;
            under = now;
            layer++;
        });
        _solid = Draw(TextPass.Solid);
        _marked = Draw(TextPass.Marked);
        Texts = ctx.Texts;

        uint[] Read() => MemoryMarshal.Cast<byte, uint>(surface.ReadPixels(out _, out _, out _)).ToArray();

        uint[] Draw(TextPass pass, Action? layerDrawn = null)
        {
            ctx.Pass = pass;
            ctx.Log.Clear();
            window.PaintInto(ctx, tracer, layerDrawn);
            surface.Present();
            return Read();
        }
    }

    /// <summary>A contrast that was measured: the ratio, and the two colours it is between.</summary>
    public readonly record struct Contrast(double Ratio, Color Color, Color Ground)
    {
        /// <summary>Cut, not rounded: 4.496 does not reach 4.5, and must not read as if it did.</summary>
        public override string ToString() => FormattableString.Invariant(
            $"{Math.Floor(Ratio * 100) / 100:0.00} to 1 (#{Color.R:X2}{Color.G:X2}{Color.B:X2} on #{Ground.R:X2}{Ground.G:X2}{Ground.B:X2})");
    }

    /// <summary>Whether something open over layer <paramref name="layer"/> covers or shades any of <paramref name="box"/>.</summary>
    public bool IsCovered(Rect box, int layer)
    {
        var pixels = Device(box);
        for (int y = pixels.Top; y < pixels.Bottom; y++)
            for (int x = pixels.Left; x < pixels.Right; x++)
                if (_layer[y * _width + x] > layer) return true;
        return false;
    }

    /// <summary>
    /// The lowest contrast each of <see cref="Texts"/> has with what is behind it, null where nothing of
    /// it shows (scrolled away). Not counted is what something open over it covers or shades: the mark
    /// there is another colour. The colours that count are the pairs a letter's worth
    /// of the text is drawn in; over a picture there are no such pairs, and it is what nine tenths of
    /// the text reach. For an icon it is what a quarter of it reaches: an emoji has pale parts too.
    /// </summary>
    public Contrast?[] TextContrasts()
    {
        var pairs = new Dictionary<(uint Text, uint Ground), int>?[Texts.Count];
        for (int i = 0; i < Texts.Count; i++)
        {
            var box = Texts[i].Box;
            uint mark = Memory(AuditRenderContext.Mark(i));
            for (int y = box.Top; y < box.Bottom; y++)
                for (int p = y * _width + box.Left; p < y * _width + box.Right; p++)
                    if (_marked[p] == mark)
                        CollectionsMarshal.GetValueRefOrAddDefault(pairs[i] ??= [], (_solid[p], _ground[p]), out _)++;
        }

        double letter = 16 * _scale * _scale;
        return [.. pairs.Select((counts, i) =>
        {
            if (counts is null) return (Contrast?)null;
            var all = counts.Select(c => (Contrast: Of(c.Key.Text, c.Key.Ground), Count: c.Value)).OrderBy(c => c.Contrast.Ratio).ToList();
            double total = all.Sum(c => c.Count), seen = 0;
            foreach (var (contrast, count) in all)
                if (Texts[i].IsIcon ? (seen += count) >= total * 0.75 : count >= Math.Min(letter, total / 2) || (seen += count) >= total / 10) return contrast;
            return null;
        })];
    }

    /// <summary>
    /// How far what is drawn in <paramref name="box"/> stands out from what is round it, text left out:
    /// the contrast that <paramref name="columns"/> px of its width reach, or of its height too unless
    /// <paramref name="acrossOnly"/>. The width it covers and not its best pixel: a caret or a small
    /// arrow in a field does not show where the field is. Null when nothing is round it.
    /// </summary>
    public Contrast? StandsOut(Rect box, float columns, bool acrossOnly) =>
        GroundRound(box) is { } ground ? Reached(Device(box), ground, columns, acrossOnly) : null;

    /// <summary>The contrast <paramref name="color"/> has with what is round <paramref name="box"/>.</summary>
    public Contrast? OnGround(Rect box, Color color) =>
        GroundRound(box) is { } ground ? Of(Memory(ColorContrast.Over(color, Rgb(ground))), ground) : null;

    /// <summary>The same for a mark on a fill, a control's icon or the tick in a box: against the
    /// commonest colour inside <paramref name="box"/>.</summary>
    public Contrast? MarkInside(Rect box, float columns)
    {
        var inner = Device(box);
        return Commonest(inner, default) is { } ground ? Reached(inner, ground, columns, acrossOnly: false) : null;
    }

    /// <summary>The box round what stands out in <paramref name="box"/> from what is round it by
    /// 3 to 1: the square of a checkbox, without its label.</summary>
    public Rect? Extent(Rect box)
    {
        var inner = Device(box);
        if (GroundRound(box) is not { } ground) return null;
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = inner.Top; y < inner.Bottom; y++)
            for (int x = inner.Left; x < inner.Right; x++)
                if (Of(_ground[y * _width + x], ground).Ratio >= ColorContrast.Graphic)
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
        return right < 0 ? null : new Rect(left / _scale, top / _scale, (right + 1 - left) / _scale, (bottom + 1 - top) / _scale);
    }

    private Contrast Reached(SKRectI box, uint ground, float columns, bool acrossOnly)
    {
        var across = new Contrast[Math.Max(0, box.Width)];
        var down = new Contrast[Math.Max(0, box.Height)];
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
            {
                var c = Of(_ground[y * _width + x], ground);
                if (c.Ratio > across[x - box.Left].Ratio) across[x - box.Left] = c;
                if (c.Ratio > down[y - box.Top].Ratio) down[y - box.Top] = c;
            }
        var best = Nth(across);
        return !acrossOnly && Nth(down) is var other && other.Ratio > best.Ratio ? other : best;

        Contrast Nth(Contrast[] lines)
        {
            if (lines.Length == 0) return Of(ground, ground);
            Array.Sort(lines, (a, b) => b.Ratio.CompareTo(a.Ratio));
            return lines[Math.Clamp((int)(columns * _scale) - 1, 0, lines.Length - 1)];
        }
    }

    /// <summary>The commonest colour in the 8 px round <paramref name="box"/>.</summary>
    private uint? GroundRound(Rect box) =>
        Commonest(Device(new Rect(box.X - 8, box.Y - 8, box.Width + 16, box.Height + 16)), Device(box));

    /// <summary>The colour most of <paramref name="box"/> has outside <paramref name="except"/>.</summary>
    private uint? Commonest(SKRectI box, SKRectI except)
    {
        var counts = new Dictionary<uint, int>();
        for (int y = box.Top; y < box.Bottom; y++)
            for (int x = box.Left; x < box.Right; x++)
                if (!except.Contains(x, y))
                    CollectionsMarshal.GetValueRefOrAddDefault(counts, _ground[y * _width + x], out _)++;
        return counts.Count == 0 ? null : counts.MaxBy(c => c.Value).Key;
    }

    /// <summary>The whole pixels of a box in layout units, inside the window.</summary>
    private SKRectI Device(Rect box)
    {
        int left = Math.Max(0, (int)MathF.Round(box.X * _scale)), top = Math.Max(0, (int)MathF.Round(box.Y * _scale));
        return new SKRectI(left, top,
            Math.Max(left, Math.Min(_width, (int)MathF.Round(box.Right * _scale))),
            Math.Max(top, Math.Min(_height, (int)MathF.Round(box.Bottom * _scale))));
    }

    private static uint Memory(Color c) => (uint)(c.R | c.G << 8 | c.B << 16 | 255 << 24);

    private Contrast Of(uint color, uint ground)
    {
        double a = Luminance(color), b = Luminance(ground);
        return new Contrast((Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05), Rgb(color), Rgb(ground));
    }

    private double Luminance(uint c)
    {
        if (!_luminance.TryGetValue(c, out double l)) _luminance[c] = l = ColorContrast.Luminance(Rgb(c));
        return l;
    }

    private static Color Rgb(uint c) => new((byte)c, (byte)(c >> 8), (byte)(c >> 16));
}
