using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

/// <summary>
/// The sign beside a toast's message: a tick in a disc, an exclamation mark in a triangle, a cross
/// in a disc. The shape says what the bar's colour says, to someone who does not see the colour
/// (WCAG 1.4.1).
/// </summary>
internal sealed class ToastMarkElement : Element
{
    private ToastSeverity _severity;
    private float _size;
    private Color _fill, _glyph;

    /// <summary>What it looks like; lays out again only when its size changed.</summary>
    public void Set(ToastSeverity severity, float size, Color fill, Color glyph)
    {
        if (_size != size) { _size = size; MarkLayoutDirty(); }
        if ((_severity, _fill, _glyph) == (severity, fill, glyph)) return;
        (_severity, _fill, _glyph) = (severity, fill, glyph);
        MarkPaintDirty();
    }

    internal override Size MeasureContent(float availableWidth, float availableHeight, IMeasureContext ctx) => new(_size, _size);

    public override void Render(IRenderContext ctx)
    {
        var box = Layout.AbsoluteContentBox;
        float s = _size, x = box.X + (box.Width - s) / 2, y = box.Y + (box.Height - s) / 2;
        Point At(float across, float down) => new(x + s * across, y + s * down);
        float stroke = s / 8;

        if (_severity == ToastSeverity.Warning)
        {
            ctx.FillPolygon([At(0.5f, 0.02f), At(1.02f, 0.95f), At(-0.02f, 0.95f)], _fill);
            ctx.DrawPolyline([At(0.5f, 0.34f), At(0.5f, 0.64f)], _glyph, stroke);
            ctx.DrawPolyline([At(0.5f, 0.72f), At(0.5f, 0.84f)], _glyph, stroke);
            return;
        }

        ctx.DrawRoundedRect(new Rect(x, y, s, s), new CornerRadius(s / 2), _fill, Color.Transparent, default);
        if (_severity == ToastSeverity.Success)
        {
            ctx.DrawPolyline([At(0.27f, 0.52f), At(0.44f, 0.69f), At(0.74f, 0.33f)], _glyph, stroke);
            return;
        }
        ctx.DrawPolyline([At(0.31f, 0.31f), At(0.69f, 0.69f)], _glyph, stroke);
        ctx.DrawPolyline([At(0.69f, 0.31f), At(0.31f, 0.69f)], _glyph, stroke);
    }
}
