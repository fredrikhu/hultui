using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI;

// The window's size in layout units, the scale between those and the screen's pixels, and what a change of
// either does.
public sealed partial class Window
{
    public long ResizeThrottleMs { get; set; } = 16;

    /// <summary>Current viewport width in density-independent (layout) units.</summary>
    public float LayoutWidth => PlatformWindow.LayoutWidth;

    /// <summary>Current viewport height in density-independent (layout) units.</summary>
    public float LayoutHeight => PlatformWindow.LayoutHeight;

    /// <summary>
    /// Device pixels per layout unit (1.0 at 100%, 1.5 at 150%). Apps that rasterize
    /// their own artwork need this: a bitmap produced at layout size is resampled on the
    /// way to the screen, and the visible result is a soft or aliased icon.
    /// </summary>
    public float DisplayScale => PlatformWindow.DisplayScale;

    /// <summary>
    /// The user's zoom on top of the OS scaling: 1.0 is "as the system says", 1.25 draws
    /// everything a quarter larger and fits correspondingly less in the window. This is the
    /// honest form of "bigger text" for an app laid out in fixed units — growing only the
    /// font leaves every row height, gutter and icon behind, and the result is cramped text
    /// in the same-sized furniture. Clamped by the platform to a usable range; the window
    /// relayouts on the next frame, on the same path a resize takes. The desktop's text size
    /// (<see cref="Application.FollowsDesktopTextScale"/>) is multiplied onto it and does not
    /// change this value; the two together stay within the same range.
    /// </summary>
    public float UserScale
    {
        get => PlatformWindow.UserScale;
        set => PlatformWindow.UserScale = value;
    }

    /// <summary>
    /// Raised after the window's size changes (during and after an interactive
    /// resize). Fires on the UI thread; handlers see the updated
    /// <see cref="LayoutWidth"/>/<see cref="LayoutHeight"/>. Used by apps whose
    /// layout depends on the viewport size (e.g. responsive chrome) — the reactive
    /// build doesn't re-run on resize on its own.
    /// </summary>
    public event Action? Resized;

    internal void OnWindowResized()
    {
        if (SurfaceLosesFirstFrame) SettleRedraw();
        // A move to a monitor at another scale arrives as a resize. Told before Resized, so what
        // an app's handler builds is made at the new scale either way.
        float scale = PlatformWindow.DisplayScale;
        bool scaleChanged = scale != _displayScale;
        _displayScale = scale;
        // The bounds a reader is told wait until the size rests (A11yLayoutRested).
        _lastA11ySizeMs = A11yClockMs;
        if (_root is null) return;
        if (scaleChanged)
        {
            TellDisplayScaleChanged(_root);
            for (int i = 0; i < _overlays.Count; i++) TellDisplayScaleChanged(_overlays[i].Content);
        }
        _root.MarkLayoutDirty();
        _root.MarkPaintDirty();
        EndOverlayPictures();
        // An overlay is a root of its own, laid out against the window's size, and no flag of the
        // root's reaches it: a dialog's scrim stayed the old window's size, its panel centred in
        // that, and a command palette took the new size at its next key. Every resize comes through
        // here, the frame drawn from inside the platform's modal size loop too.
        for (int i = 0; i < _overlays.Count; i++)
        {
            _overlays[i].Content.MarkLayoutDirty();
            _overlays[i].WindowResized = true;
            _overlays[i].RevealFocus = true;
        }
        UnhandledExceptions.Call(Resized);
    }

    /// <summary>The display scale the tree was last told of (<see cref="Element.OnDisplayScaleChanged"/>).</summary>
    private float _displayScale;

    private static void TellDisplayScaleChanged(Element element)
    {
        element.OnDisplayScaleChanged();
        var children = element.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++) TellDisplayScaleChanged(children[i]);
    }
}
