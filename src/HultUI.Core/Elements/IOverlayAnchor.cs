using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// An anchor of an overlay (<see cref="IOverlayHost.ShowAnchoredOverlay"/>) that has a say in what
/// a press on it does while the overlay is open. The host closes the overlay on such a press and
/// takes the press, so the control that opened it does not open it again; an anchor that is also
/// something else under the pointer lets the press go on there.
/// </summary>
internal interface IOverlayAnchor
{
    /// <summary>Whether a press at <paramref name="windowPosition"/> (window coordinates, on the
    /// anchor) only closes the overlay; false lets it go on to the anchor, after the close.</summary>
    bool TakesPressWhileOpen(Point windowPosition);
}
