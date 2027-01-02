using HultUI.Core.Elements;

namespace HultUI.Core.Rendering;

/// <summary>
/// The window whose frame is being drawn, to a picture that changes by itself: it repaints whatever
/// window drew it, and nobody has to say which element shows it — an image, a canvas, a picture in a
/// document or a menu's icon. Set only while a window draws its own frame, not for a page of PDF or an
/// audit's picture, which are drawn once.
/// </summary>
internal interface IFrameWindow
{
    /// <summary>The one drawing now; null outside a window's frame.</summary>
    internal static IFrameWindow? Drawing;

    /// <summary>What a picture keeps of the window: one and the same for as long as it is open.</summary>
    RepaintHandle RepaintHandle { get; }
}

/// <summary>Has a window draw again. Empty once the window has closed, so a picture that outlives it
/// keeps nothing of it.</summary>
internal sealed class RepaintHandle(Func<Element?> root)
{
    private Func<Element?>? _root = root;

    /// <summary>Has the window draw its next frame, if it is still open.</summary>
    public void Repaint() => _root?.Invoke()?.MarkPaintDirty();

    /// <summary>Whether the window has closed.</summary>
    public bool IsClosed => _root is null;

    /// <summary>The window has closed.</summary>
    public void Close() => _root = null;
}
