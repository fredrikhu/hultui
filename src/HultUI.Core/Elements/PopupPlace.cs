using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>Where a dropdown's list and a date picker's calendar go, asked again every frame they
/// are open (<see cref="IOverlayHost.ShowAnchoredOverlay"/>).</summary>
internal static class PopupPlace
{
    /// <summary>
    /// Under <paramref name="anchor"/> (window coordinates), <paramref name="gap"/> below it and
    /// aligned with its left edge, the right one where a line starts on the right
    /// (<paramref name="rtl"/>); moved in from the window's right and bottom edges as far as it
    /// has to be, and kept off the left and top ones. Where the window put an overlay opened at
    /// that point (its KeepOverlayOnScreen), so a popup opens where it opened before it followed
    /// its control, to the pixel.
    /// </summary>
    internal static Point Under(Rect anchor, Size size, Size window, float gap, bool rtl)
    {
        float x = Across(anchor, size, window, rtl);
        float y = anchor.Bottom + gap;
        if (y + size.Height > window.Height) y = window.Height - size.Height;
        // A control scrolled past the window's top or left edge leaves its popup on screen.
        return new Point(x, Math.Max(0, y));
    }

    private static float Across(Rect anchor, Size size, Size window, bool rtl)
    {
        float most = window.Width - size.Width;
        return rtl ? Math.Min(Math.Max(0, anchor.Right - size.Width), most) : Math.Max(0, Math.Min(anchor.X, most));
    }

    /// <summary>
    /// The room for a list taller than the window: from <paramref name="gap"/> below the anchor to
    /// the window's bottom, or from the window's top to <paramref name="gap"/> above it, whichever is
    /// more; never more than the window, never less than none.
    /// </summary>
    internal static float Room(Rect anchor, float windowHeight, float gap)
    {
        float below = windowHeight - (anchor.Bottom + gap);
        float above = anchor.Y - gap;
        return Math.Clamp(Math.Max(below, above), 0f, Math.Max(0f, windowHeight));
    }

    /// <summary>
    /// A list cut to <see cref="Room"/>: under the anchor when there is more room below it (or as
    /// much), else above it, its bottom <paramref name="gap"/> over the anchor's top; across, as
    /// <see cref="Under"/>. Kept in the window either way.
    /// </summary>
    internal static Point Beside(Rect anchor, Size size, Size window, float gap, bool rtl)
    {
        float below = window.Height - (anchor.Bottom + gap);
        float above = anchor.Y - gap;
        float x = Across(anchor, size, window, rtl);
        float y = below >= above ? anchor.Bottom + gap : anchor.Y - gap - size.Height;
        if (y + size.Height > window.Height) y = window.Height - size.Height;
        return new Point(x, Math.Max(0, y));
    }
}
