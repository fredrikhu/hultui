using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI;

// What the headless accessibility audit (HeadlessWindow.AuditAccessibility) asks of a window.
public sealed partial class Window
{
    /// <summary>
    /// Draws the content and what is open over it as the last frame did, into a surface of the
    /// caller's: no layout, no focus ring, and nothing of the window's own surface touched.
    /// <paramref name="tracer"/> hears each element before it draws, and <paramref name="layerDrawn"/>
    /// is called after the content and after each thing open over it (<see cref="LayerOf"/>).
    /// </summary>
    internal void PaintInto(IRenderContext ctx, FrameTracer tracer, Action? layerDrawn = null)
    {
        ctx.BeginFrame(PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight, PlatformWindow.DisplayScale,
            Application.Theme.Background);
        if (_root is not null) ElementRenderer.RenderTree(_root, ctx, tracer);
        layerDrawn?.Invoke();
        foreach (var overlay in _overlays)
        {
            ctx.PushTranslate(overlay.X, overlay.Y);
            ElementRenderer.RenderTree(overlay.Content, ctx, tracer);
            ctx.Pop();
            layerDrawn?.Invoke();
        }
        ctx.EndFrame();
    }

    /// <summary>0 for the content, 1 for what was opened first over it, and so on.</summary>
    internal int LayerOf(Element element) => OverlayIndexOf(element) + 1;

    /// <summary>Whether <paramref name="element"/> is under a modal overlay, where neither the pointer
    /// nor the keyboard reaches it.</summary>
    internal bool IsUnderModal(Element element) => OverlayIndexOf(element) < TopmostModalIndex();

    /// <summary>The element a press at <paramref name="pos"/> goes to, a small control's larger area included.</summary>
    internal Element? ElementAt(Point pos) =>
        HitTestOverlays(pos, pointer: true).element ?? (_root is null ? null : HitTester.PointerTarget(_root, pos));
}
