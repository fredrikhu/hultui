using HultUI.Core.Elements;
using HultUI.Core.Events;

namespace HultUI;

public sealed partial class Window
{
    // An element was enabled or disabled since the last input or frame (Element.IsEnabled).
    private bool _enabledChanged;

    /// <summary>
    /// Ends what was going on in elements that are disabled now: a press or a pointer capture (told
    /// with a <see cref="PointerCancelEvent"/>), a drag about to start, the handles on a field's text,
    /// what an element had open under it (a dropdown's list), and typing. Before the next input or
    /// frame rather than as it changes: a control disabled by its own handler finishes that first, and
    /// a rebuild can switch one off and on again.
    /// </summary>
    private void SettleEnabled()
    {
        _enabledChanged = false;

        var held = _pointerCaptureTarget ?? (_pointerState.PressedEnabled ? _pointerState.PressedElement : null);
        // A border that a click picked up holds the pointer past the release, and goes back.
        if (held is { IsEffectivelyEnabled: false } && !CancelPointerHold())
        {
            _pointerCaptureTarget = null;
            EventDispatcher.Dispatch(_pointerState.TakeCancelledPress(), held);
        }
        if (_potentialDragSource is { IsEffectivelyEnabled: false }) _potentialDragSource = null;
        if (_touchText is { IsEffectivelyEnabled: false }) HideTouchText();

        for (int i = _overlays.Count - 1; i >= 0; i--)
        {
            // A dismissal callback can close other overlays.
            if (i >= _overlays.Count || _overlays[i] is not { Anchor.IsEffectivelyEnabled: false } entry) continue;
            RemoveOverlayAt(i);
            _root?.MarkPaintDirty();
            UnhandledExceptions.Call(entry.OnDismissed);
        }

        ResolveTextInput();
        ReapplyHoverCursor();
    }
}
