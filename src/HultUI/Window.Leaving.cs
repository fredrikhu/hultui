using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;

namespace HultUI;

// What has left the window with an Exit and is still to be seen (docs/design/ENTER-EXIT.md): the
// pictures of overlays, which the window draws, and the count of those the elements in it hold.
public sealed partial class Window : ILeavingHost
{
    /// <summary>In the order they are drawn in: those in the tree first (their overlay id is 0), then the
    /// overlays' in the order the overlays opened in.</summary>
    private readonly List<LeavingPicture> _leaving = [];

    /// <summary>How many pictures the window holds or draws, for the tests.</summary>
    internal int LeavingPictures => _leaving.Count;

    void ILeavingHost.PictureKept(LeavingPicture picture)
    {
        int at = _leaving.Count;
        while (at > 0 && _leaving[at - 1].OverlayId > picture.OverlayId) at--;
        _leaving.Insert(at, picture);
    }

    void ILeavingHost.PictureGone(LeavingPicture picture)
    {
        if (_leaving.Remove(picture) && picture.Parent is null) _root?.MarkPaintDirty();
    }

    /// <summary>An overlay has closed: its picture stays when it was seen and has an Exit.</summary>
    private void KeepOverlayPicture(OverlayEntry entry, Element? hadFocus)
    {
        if (!entry.Drawn) return;
        LeavingPicture.OfOverlay(entry.Content, this, entry.Id, new Point(entry.X, entry.Y), hadFocus)
            ?.Start(() => _root?.MarkPaintDirty());
    }

    /// <summary><paramref name="content"/> opens as an overlay: it takes its own picture's place, and a menu
    /// that of the menus that are leaving, so there are never two to be seen.</summary>
    private void OpensOverPictures(Element content)
    {
        if (_leaving.Count == 0) return;
        content.Picture?.End();
        if (content is ContextMenuElement) EndPictures(static (_, p) => p.Content is ContextMenuElement);
    }

    /// <summary>The pictures of overlays go: laid out for another size of the window, or not to be seen any more.</summary>
    private void EndOverlayPictures() => EndPictures(static (_, p) => p.Parent is null);

    /// <summary>Those of elements whose parent left the window by an exit that unmounts nothing.</summary>
    private void EndPicturesNotShown() => EndPictures(static (w, p) => p.Parent is { } parent && !w.IsShownInWindow(parent));

    private void EndPictures(Func<Window, LeavingPicture, bool> which)
    {
        // From the end, and asked again each time: what waited for one to go may take others.
        for (int i = _leaving.Count - 1; i >= 0; i--)
            if (i < _leaving.Count && which(this, _leaving[i])) _leaving[i].End();
    }

    /// <summary>Draws the overlays that have closed and opened before number <paramref name="below"/>, from
    /// <paramref name="next"/> on.</summary>
    private void RenderOverlayPictures(IRenderContext ctx, ref int next, int below)
    {
        for (; next < _leaving.Count && _leaving[next].OverlayId < below; next++)
            if (_leaving[next].Parent is null) ElementRenderer.RenderOverlayPicture(_leaving[next], ctx);
    }
}
