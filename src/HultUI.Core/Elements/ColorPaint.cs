using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI.Core.Elements;

/// <summary>What the parts of a colour picker draw alike.</summary>
internal static class ColorPaint
{
    internal const float ThumbRadius = 8f;

    /// <summary>How far a thumb reaches from its centre, with the ring of the keyboard's focus round it.</summary>
    internal const float ThumbReach = ThumbRadius + 4f;

    private const float CheckerCell = 6f;
    private static readonly Color CheckerDark = new(204, 204, 204);
    private static readonly Color Rim = new(0, 0, 0, 153);

    /// <summary>A white ring between two dark rims, so it is seen on every colour, with
    /// <paramref name="color"/> in it.</summary>
    internal static void Thumb(IRenderContext ctx, Point centre, Color color)
    {
        Ring(ctx, centre, ThumbRadius, 1f, Rim);
        Ring(ctx, centre, ThumbRadius - 1f, 2f, Color.White);
        Ring(ctx, centre, ThumbRadius - 3f, 1f, Rim, color);
    }

    internal static void Ring(IRenderContext ctx, Point centre, float radius, float width, Color color, Color fill = default) =>
        ctx.DrawRoundedRect(new Rect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2),
            new CornerRadius(radius), fill, color, new Thickness(width));

    /// <summary>The colour in a box with an outline, over a checkerboard where it is see-through.</summary>
    internal static void Swatch(IRenderContext ctx, Rect box, CornerRadius corners, Color color, Color outline)
    {
        if (color.A < 255) Checkerboard(ctx, box, corners);
        ctx.DrawRoundedRect(box, corners, color, outline, new Thickness(1f));
    }

    internal static void Checkerboard(IRenderContext ctx, Rect box, CornerRadius corners)
    {
        ctx.PushRoundedClip(box, corners);
        ctx.DrawRect(box, Color.White);
        for (int row = 0; row * CheckerCell < box.Height; row++)
            for (int column = row % 2; column * CheckerCell < box.Width; column += 2)
                ctx.DrawRect(new Rect(box.X + column * CheckerCell, box.Y + row * CheckerCell, CheckerCell, CheckerCell), CheckerDark);
        ctx.Pop();
    }
}
