using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>Where a dropdown's list and a date picker's calendar go, asked again every frame they
/// are open (<see cref="IOverlayHost.ShowAnchoredOverlay"/>).</summary>
internal static class PopupPlace
{
    /// <summary>
    /// Under <paramref name="anchor"/> (window coordinates), <paramref name="gap"/> below it and
    /// aligned with its left edge; moved in from the window's right and bottom edges as far as it
    /// has to be, and kept off the left and top ones. Where the window put an overlay opened at
    /// that point (its KeepOverlayOnScreen), so a popup opens where it opened before it followed
    /// its control, to the pixel.
    /// </summary>
    internal static Point Under(Rect anchor, Size size, Size window, float gap)
    {
        float x = anchor.X;
        float y = anchor.Bottom + gap;
        if (x + size.Width > window.Width) x = window.Width - size.Width;
        if (y + size.Height > window.Height) y = window.Height - size.Height;
        // A control scrolled past the window's top or left edge leaves its popup on screen.
        return new Point(Math.Max(0, x), Math.Max(0, y));
    }
}
