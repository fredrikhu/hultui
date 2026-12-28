using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;

namespace HultUI;

// Custom window chrome, for a window that draws its own title bar: the resize borders, the drag regions and
// the maximize button that Windows takes for its own.
public sealed partial class Window
{
    // Custom-chrome capability of the platform window (resize borders, drag
    // regions, native-frame caption). Null when the platform has no chrome
    // (headless) — all chrome wiring is skipped in that case.
    private readonly IWindowChrome? _chrome;

    /// <summary>Thickness (in density-independent units) of the invisible resize border for borderless windows.</summary>
    public int ResizeBorderWidth
    {
        get => _resizeBorderWidth;
        set { _resizeBorderWidth = value; if (_chrome is not null) _chrome.ResizeBorderDip = value; }
    }
    private int _resizeBorderWidth = 6;

    /// <summary>
    /// Which edges a borderless window can be resized from. Corners are enabled
    /// whenever both adjacent edges are. Defaults to all four edges; set it to
    /// <see cref="ResizeEdges.SidesAndBottom"/> to drop top-edge resize when a
    /// custom title bar sits flush against the top. On Windows this drives the
    /// native frame's resize hit-testing; elsewhere the SDL hit-test path.
    /// </summary>
    public ResizeEdges ResizableEdges
    {
        get => _resizableEdges;
        set { _resizableEdges = value; if (_chrome is not null) _chrome.ResizableEdges = value; }
    }
    private ResizeEdges _resizableEdges = ResizeEdges.All;

    // ──── Window chrome hit test ────

    private int HandleWindowHitTest(int x, int y)
    {
        // x, y arrive already converted to layout units (see SDL3Window's hit
        // test callback), so compare against the layout viewport, not pixels.
        int w = (int)PlatformWindow.LayoutWidth;
        int h = (int)PlatformWindow.LayoutHeight;
        int border = ResizeBorderWidth;

        // Don't show resize handles when maximized
        if (!IsMaximized)
        {
            var edges = _resizableEdges;
            bool left = (edges & ResizeEdges.Left) != 0 && x < border;
            bool right = (edges & ResizeEdges.Right) != 0 && x >= w - border;
            bool top = (edges & ResizeEdges.Top) != 0 && y < border;
            bool bottom = (edges & ResizeEdges.Bottom) != 0 && y >= h - border;

            if (top && left) return 2;     // SDL_HITTEST_RESIZE_TOPLEFT
            if (top && right) return 4;    // SDL_HITTEST_RESIZE_TOPRIGHT
            if (bottom && left) return 8;  // SDL_HITTEST_RESIZE_BOTTOMLEFT
            if (bottom && right) return 6; // SDL_HITTEST_RESIZE_BOTTOMRIGHT
            if (top) return 3;             // SDL_HITTEST_RESIZE_TOP
            if (bottom) return 7;          // SDL_HITTEST_RESIZE_BOTTOM
            if (left) return 9;            // SDL_HITTEST_RESIZE_LEFT
            if (right) return 5;           // SDL_HITTEST_RESIZE_RIGHT
        }

        return IsWindowDragRegion(x, y) ? 1 /* DRAGGABLE */ : 0 /* NORMAL */;
    }

    /// <summary>
    /// True when the given layout-unit point falls in a window drag region and
    /// not over an interactive element. Used by both the SDL hit-test path and
    /// the Windows native frame to decide the caption/drag area. If the hit
    /// element itself has event handlers (e.g. a button in the title bar), the
    /// click belongs to it, not to window dragging.
    /// </summary>
    private bool IsWindowDragRegion(int x, int y)
    {
        if (_root is null) return false;
        var hit = HitTester.PointerTarget(_root, new Point(x, y));
        return hit is not null && !hit.HasAnyEventHandlers && HasWindowDragAncestor(hit);
    }

    /// <summary>True when the layout-unit point falls on the element flagged as the
    /// window maximize button. The native frame reports HTMAXBUTTON there so Windows
    /// shows its Snap Layouts flyout on hover.</summary>
    private bool IsWindowMaximizeRegion(int x, int y) => HitMaximizeButton(x, y) is not null;

    private Element? HitMaximizeButton(int x, int y)
    {
        if (_root is null) return null;
        var hit = HitTester.HitTest(_root, new Point(x, y));
        for (var el = hit; el is not null; el = el.Parent)
            if (el.IsWindowMaximizeButton) return el;
        return null;
    }

    // Cached result of the last full-tree search. The button is looked up every
    // frame (caption height) and from non-client callbacks, so an O(n) walk per
    // call adds up in large trees. The cache is trusted only while the element
    // still carries the flag and is still attached under the current root —
    // reconciliation can detach or repurpose it at any time.
    private Element? _maxButtonCache;

    private Element? FindMaximizeButton()
    {
        if (_root is null) return null;
        if (_maxButtonCache is { IsWindowMaximizeButton: true } cached && IsAttachedToRoot(cached))
            return cached;
        _maxButtonCache = FindMaximizeButton(_root);
        return _maxButtonCache;
    }

    private static Element? FindMaximizeButton(Element e)
    {
        if (e.IsWindowMaximizeButton) return e;
        var children = e.Children;   // by index: foreach over the interface boxes an enumerator
        for (int i = 0; i < children.Count; i++)
            if (FindMaximizeButton(children[i]) is { } found) return found;
        return null;
    }

    // The maximize button lives in the non-client area (it returns HTMAXBUTTON), so
    // Windows sends WM_NCMOUSEMOVE there instead of client moves — the normal hover
    // pipeline never sees it. Drive the button's hover highlight from the frame's NC
    // tracking by feeding the pointer state directly, so HoverBg still lights up.
    private Element? _maxButtonHovered;
    private Color? _maxButtonHoverBg;   // the hover background the app applied, re-asserted each frame

    // Drive the maximize button's hover directly (enter/leave dispatched to the
    // button), NOT through _pointerState. The button is non-client, so the shared
    // pointer-hover state belongs to the client pipeline; mixing the two made the
    // client's hover updates fire leave on the button (blanking the highlight while
    // _maxButtonHovered stayed set) and popped the app tooltip.
    private void SetMaximizeButtonHover(bool hovered)
    {
        if (hovered)
        {
            if (FindMaximizeButton() is not BoxElement btn || ReferenceEquals(btn, _maxButtonHovered)) return;
            _maxButtonHovered = btn;
            btn.SetInteractionHovered(true);
            // Both, and in this order. Declarative hover styling (.OnHover, which is what
            // HoverBg compiles to) is applied by the interaction state, not by handlers,
            // so dispatching the event alone silently stopped highlighting this button
            // when HoverBg went declarative. Apps with imperative OnPointerEnter handlers
            // still need the event.
            EventDispatcher.DispatchDirect(new PointerEnterEvent { Position = default, Modifiers = KeyModifiers.None }, btn);
            // Capture the colour the app's hover styling just applied so we can
            // re-assert it after rebuilds (see ReassertMaximizeButtonHover).
            _maxButtonHoverBg = btn.BackgroundColor;
        }
        else
        {
            if (_maxButtonHovered is not { } old) return;
            _maxButtonHovered = null;
            _maxButtonHoverBg = null;
            old.SetInteractionHovered(false);
            EventDispatcher.DispatchDirect(new PointerLeaveEvent { Position = default, Modifiers = KeyModifiers.None }, old);
        }
        _root?.MarkPaintDirty();
    }

    /// <summary>True when the element is (or is inside) the maximize button while the
    /// Windows custom frame owns it as non-client. The client pointer pipeline skips
    /// it so it doesn't double-drive the hover or pop the app tooltip over the flyout.</summary>
    private bool IsNonClientMaximizeButton(Element? el)
    {
        if (_chrome is not { UsesWindowsNativeFrame: true }) return false;
        for (var e = el; e is not null; e = e.Parent)
            if (e.IsWindowMaximizeButton) return true;
        return false;
    }

    // Keeps the Windows custom frame's caption region tall enough to contain the
    // maximize button, so Windows offers Snap Layouts when the window isn't
    // maximized. Recomputed from the button's laid-out bounds; the platform side
    // no-ops when the value is unchanged or the frame isn't the Windows one.
    private void UpdateCaptionHeight()
    {
        if (_chrome is not { UsesWindowsNativeFrame: true } chrome) return;
        if (FindMaximizeButton() is not { } btn) return;
        var bottomDip = btn.Layout.AbsoluteBorderBox.Bottom;
        if (bottomDip <= 0) return;
        int px = (int)MathF.Ceiling(bottomDip * PlatformWindow.DisplayScale) + 1;
        chrome.SetCaptionHeightPx(px);
    }

    /// <summary>Re-applies the maximize button's hover background each rendered frame
    /// while it's hovered in the non-client area. A rebuild's PatchFrom resets the
    /// button's background to its built (transparent) value, and — with the pointer
    /// held still over the button to summon Snap Layouts — no further NC mouse-move
    /// arrives to restore it, so the highlight would blink off. Called before paint.</summary>
    private void ReassertMaximizeButtonHover()
    {
        if (_maxButtonHovered is null || _maxButtonHoverBg is not Color bg) return;
        if (FindMaximizeButton() is BoxElement btn && btn.BackgroundColor != bg)
        {
            btn.BackgroundColor = bg;
            btn.MarkPaintDirty();
        }
    }

    private static bool HasWindowDragAncestor(Element element)
    {
        // Walk from the hit element up toward the root. If we find an element with
        // event handlers before finding a drag region, the click belongs to that
        // interactive element (e.g. a button inside the title bar), not the drag region.
        Element? current = element;
        while (current is not null)
        {
            if (current.IsWindowDragRegion)
                return true;
            if (current.HasAnyEventHandlers)
                return false;
            current = current.Parent;
        }
        return false;
    }
}
