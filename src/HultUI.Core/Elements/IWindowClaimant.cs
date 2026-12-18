namespace HultUI.Core.Elements;

/// <summary>
/// An element that asked its window for something it keeps until the element takes it back: a film's
/// frame rate and the display kept awake (the window's <c>SetContentFrameRate</c> and
/// <c>SetKeepsDisplayAwake</c>), or word of its own going (<see cref="IWindowClaimHost.TellWhenGone"/>: a
/// combo box's pending completion, a spinner's loop). Some exits unmount nothing: the window's <c>SetRoot</c> and an
/// overlay's close, and for word of going the window's own close too. So the window tells such an
/// element when one of them took it off the window, and then lets go of whatever the element did not
/// take back.
/// </summary>
internal interface IWindowClaimant
{
    /// <summary>The window no longer shows this element, and no unmount said so. UI thread.</summary>
    void LeftWindow();
}

/// <summary>
/// A host that tells an element when it stops showing it by an exit that unmounts nothing: the window.
/// For work an element keeps going only while it is shown, such as a request it waits on or a looping
/// tween, which no other notice ends: a root <c>SetRoot</c> replaced is not unmounted, a closed overlay keeps its host,
/// and so does a closed window's tree, so <see cref="Element.IsHosted"/> goes on saying yes for those two.
/// </summary>
internal interface IWindowClaimHost
{
    /// <summary>With <paramref name="tell"/>, <paramref name="owner"/> (an <see cref="IWindowClaimant"/>)
    /// is told once, when <c>SetRoot</c>, an overlay's close or the window's close takes it off the
    /// window, and then forgotten; without, it is forgotten now. UI thread.</summary>
    void TellWhenGone(Element owner, bool tell);
}
