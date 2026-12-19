using HultUI.Core.Primitives;

namespace HultUI.Core.Elements;

/// <summary>
/// An element that brings what is under it into view its own way, as a zoomable diagram pans its
/// camera. The walks that reveal an element — a keyboard focus move (Tab, Shift+Tab, a D-pad's
/// arrows) and a screen reader's ScrollIntoView — ask the nearest host above the element before the
/// scroll views above the host. docs/design/ELEMENT-TRANSFORM.md §3.4.
/// </summary>
public interface IRevealHost
{
    /// <summary>
    /// Brings <paramref name="box"/> into view: <paramref name="target"/>'s border box where it is
    /// drawn, in this element's own layout space (the space of its
    /// <see cref="Layout.LayoutResult.AbsoluteBorderBox"/>), with the transforms, scrolls and sticky
    /// shifts between them applied and this element's own not. True when handled: the scroll views
    /// above then bring this element into view. False passes the walk on, as if this element were no
    /// host.
    /// </summary>
    bool Reveal(Element target, Rect box);
}
