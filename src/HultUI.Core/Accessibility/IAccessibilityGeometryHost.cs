namespace HultUI.Core.Accessibility;

/// <summary>
/// Supplies what a platform accessibility bridge needs to know of the live window: the
/// scale, to report element bounds in the units assistive tech expects, and, for a bridge
/// that describes the window itself, its title and whether it is the active one. Implemented
/// in the windowing layer (which owns the platform window) and read by the bridges.
/// </summary>
public interface IAccessibilityGeometryHost
{
    /// <summary>
    /// Display scale (device pixels per layout unit). Element bounds are stored
    /// in layout units, but AT-SPI / UIA report device pixels, so bounds are
    /// multiplied by this before being exposed.
    /// </summary>
    float Scale { get; }

    /// <summary>The window's title. A change is told by <see cref="IAccessibilityBridge.NotifyWindowTitleChanged"/>.</summary>
    string WindowTitle => "";

    /// <summary>Whether the window is the foreground one. A change is told by
    /// <see cref="IAccessibilityBridge.NotifyWindowActivated"/> and
    /// <see cref="IAccessibilityBridge.NotifyWindowDeactivated"/>, while the bridge is active.</summary>
    bool IsWindowActive => false;
}
