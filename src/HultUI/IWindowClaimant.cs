namespace HultUI;

/// <summary>
/// An element that asked its window for something it keeps until the element takes it back: a film's
/// frame rate (<see cref="Window.SetContentFrameRate"/>), the display kept awake
/// (<see cref="Window.SetKeepsDisplayAwake"/>). Two exits unmount nothing, <see cref="Window.SetRoot"/>
/// and an overlay's close, so the window tells such an element when one of them took it off the
/// window, and then lets go of whatever the element did not take back.
/// </summary>
internal interface IWindowClaimant
{
    /// <summary>The window no longer shows this element, and no unmount said so. UI thread.</summary>
    void LeftWindow();
}
