using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;

namespace HultUI;

// Drag and drop: a drag between elements of the window, one that leaves it for another program
// (DragFilesOut), and one the system brings in.
public sealed partial class Window
{
    // ──── Drag & Drop state ────
    private const float DragThreshold = 5f;
    private Element? _potentialDragSource;
    private Element? _dragSource;
    private Point _dragStartPos;
    private bool _isDragging;
    private DragData? _dragData;
    private Element? _dragHoveredElement;
    private Element? _dragVisual;
    private bool _dragVisualLayoutDone;
    private Point _lastDragPos;
    private bool _dragAccepted;
    private bool _isExternalDrag;
    // Modifiers as of the last drag input. Sampled per event rather than captured at
    // the start, because Shift/Ctrl are routinely pressed *during* a drag to change
    // what dropping means — and an OS drag delivers no key events at all, so its
    // modifiers only ever arrive attached to the drop-position updates.
    private KeyModifiers _dragModifiers;
    // Set while DragFilesOut is running its modal loop. The internal drag that was starting
    // when the handler called it is abandoned on the way back out: the OS owned the mouse for
    // the whole gesture, so there is no release left for EndInternalDrag to see.
    private bool _nativeDragRan;

    // ──── Drag ghost rendering ────

    private void RenderDragGhost(IRenderContext ctx)
    {
        if (_dragVisual is not null)
        {
            // Custom visual: resolve styles + layout once, then render at cursor
            if (!_dragVisualLayoutDone)
            {
                StyleResolver.Resolve(_dragVisual, Application.Theme,
                    _dragSource?.ResolvedInherited.LayoutDirection ?? Application.LayoutDirection);
                _layoutEngine.PerformLayout(_dragVisual, PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight, forceRootFill: false);
                _dragVisualLayoutDone = true;
                // No frame clears its marks, and one left out of it for failing to draw waits for a new one.
                ClearAllFlags(_dragVisual);
            }

            float offsetX = _lastDragPos.X - _dragVisual.Layout.Width / 2;
            float offsetY = _lastDragPos.Y - _dragVisual.Layout.Height / 2;
            ctx.PushTranslate(offsetX, offsetY);
            PushGhostOpacity(ctx, 0.8f, _dragVisual);
            ElementRenderer.RenderTree(_dragVisual, ctx);
            ctx.Pop();
            ctx.Pop();
        }
        else if (_dragSource is not null)
        {
            // Default: re-render the source element at cursor position
            float offsetX = _lastDragPos.X - _dragSource.Layout.AbsoluteX - _dragSource.Layout.Width / 2;
            float offsetY = _lastDragPos.Y - _dragSource.Layout.AbsoluteY - _dragSource.Layout.Height / 2;
            ctx.PushTranslate(offsetX, offsetY);
            PushGhostOpacity(ctx, 0.7f, _dragSource);
            ElementRenderer.RenderTree(_dragSource, ctx);
            ctx.Pop();
            ctx.Pop();
        }
    }

    // The ghost fades as one group the size of what it paints. Unbounded, the group was the
    // window's size on every frame of a drag, and Skia kept that texture for the window's life on
    // GL and Vulkan: Junction's first repository drag held 14 MB more video memory at 1440×900 on
    // GL, 18 MB at 2160×1350 (plan 17, round 18). An element in the ghost that cannot bound its
    // paint still makes the group window-sized.
    private static void PushGhostOpacity(IRenderContext ctx, float opacity, Element ghost)
    {
        if (ElementRenderer.TreePaintBounds(ghost, ctx) is Rect bounds)
            ctx.PushOpacity(opacity, bounds);
        else
            ctx.PushOpacity(opacity);
    }

    // ──── Drag & Drop helpers ────

    private static Element? FindDraggableAncestor(Element? target)
    {
        var current = target?.NearestEnabled;
        while (current is not null)
        {
            if (current.Draggable)
                return current;
            current = current.Parent;
        }
        return null;
    }

    private void StartInternalDrag(Point pos, KeyModifiers modifiers)
    {
        // The press is a drag now: no click comes of it to wait for, and a drag out of the window
        // takes its release (the modal loop below).
        EndA11yPressHold();
        _dragSource = _potentialDragSource!;
        _potentialDragSource = null;
        _isDragging = true;
        _isExternalDrag = false;
        _dragData = new DragData();
        _dragHoveredElement = null;
        _dragAccepted = false;
        _dragModifiers = modifiers;

        var startEvt = new DragStartEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
        EventDispatcher.DispatchDirect(startEvt, _dragSource);

        // A DragStart handler is allowed to escalate the gesture to an OS-wide drag (see
        // DragFilesOut). That runs modally and consumes the rest of it, so there is nothing
        // left here to ghost, hover or end.
        if (_nativeDragRan)
        {
            _nativeDragRan = false;
            ResetDragState();
            // The modal loop swallowed the button release, so the press is still armed and
            // its :active styling still on — drop it rather than leave the row lit.
            _pointerState.CancelPress();
            _buttonsDown = 0;
            PlatformWindow.SetCursor(CursorType.Default);
            return;
        }

        // Capture drag visual (custom or source element as default)
        _dragVisual = startEvt.DragVisual;
        _dragVisualLayoutDone = false;

        PlatformWindow.SetCursor(CursorType.Move);
        UpdateDragHover(pos, modifiers);
    }

    /// <summary>
    /// Hand <paramref name="files"/> to the rest of the desktop as a drag other applications
    /// can accept, and block until the drop resolves. Returns what the target did — or
    /// <see cref="DragEffect.None"/> when the drag was cancelled, or when the platform cannot
    /// start one (see <see cref="CanDragFilesOut"/>).
    /// </summary>
    /// <remarks>
    /// <para>Call it from a <c>DragStart</c> handler. That is the moment the framework has
    /// decided a drag is under way and the mouse button is still down, which is what the OS
    /// requires; calling it from anywhere else starts a drag with nothing holding it. Doing so
    /// replaces the in-window drag rather than running alongside it — no ghost is drawn, and no
    /// DragOver/Drop/DragEnd fires — because the OS owns the pointer for the whole gesture.</para>
    /// <para>Passing <see cref="DragEffect.Move"/> in <paramref name="allowed"/> promises to
    /// delete the source files if Move comes back: the target will not have done it. An app
    /// that does not want to make that promise should offer Copy (and Link) only.</para>
    /// </remarks>
    public DragEffect DragFilesOut(IReadOnlyList<string> files,
        DragEffect allowed = DragEffect.Copy | DragEffect.Link)
    {
        if (PlatformWindow is not INativeDragSource source || !source.CanDragFiles) return DragEffect.None;
        if (files.Count == 0) return DragEffect.None;

        _nativeDragRan = true;
        try { return source.DragFiles(files, allowed); }
        finally
        {
            // A drag started from anywhere but DragStart has no internal drag to hand back to,
            // so it tidies up here; StartInternalDrag clears the flag itself when it does.
            if (!_isDragging) _nativeDragRan = false;
        }
    }

    /// <summary>True when this platform can start a drag other applications can accept
    /// (Windows, and Wayland on Linux — not X11). An app can hide the affordance where it reports false.
    /// On Wayland the first answer also starts recording press serials, which a drag needs, so ask
    /// before the press that may start one: while building the first frame, say.</summary>
    public bool CanDragFilesOut => PlatformWindow is INativeDragSource { CanDragFiles: true };

    /// <summary>
    /// The element a drag is over at <paramref name="pos"/>: the topmost overlay's (a dialog
    /// takes drops on its own elements, and a modal one shields the tree beneath it), else
    /// the main tree's.
    /// </summary>
    private Element? DragTargetAt(Point pos)
    {
        var (overlayTarget, _) = HitTestOverlays(pos);
        return overlayTarget ?? (_root is null ? null : HitTester.HitTest(_root, pos));
    }

    private void UpdateDragHover(Point pos, KeyModifiers modifiers)
    {
        if (_root is null || _dragData is null) return;
        _lastDragPos = pos;
        _dragModifiers = modifiers;

        var target = DragTargetAt(pos);

        // Fire DragLeave / DragEnter when the hovered element changes
        if (target != _dragHoveredElement)
        {
            if (_dragHoveredElement is not null)
                EventDispatcher.Dispatch(new DragLeaveEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);

            _dragHoveredElement = target;
            _dragAccepted = false;

            if (target is not null)
                EventDispatcher.Dispatch(new DragEnterEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, target);
        }

        // Fire DragOver (bubbles) so ancestors can accept
        if (target is not null)
        {
            var overEvt = new DragOverEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
            EventDispatcher.Dispatch(overEvt, target);
            _dragAccepted = overEvt.Accepted;
        }
        else
        {
            _dragAccepted = false;
        }

        // A handler is allowed to rebuild — highlighting the row under the cursor is the
        // obvious thing to do with a DragEnter — and a rebuild detaches the element we just
        // hit. Re-resolve so the remembered hover stays a live node: everything that fires
        // later against it (the DragLeave pairing this enter, above all) reaches the tree
        // rather than an orphan whose parent chain leads nowhere.
        if (_dragHoveredElement is { Parent: null } && !ReferenceEquals(_dragHoveredElement, _root))
            _dragHoveredElement = DragTargetAt(pos);

        PlatformWindow.SetCursor(_dragAccepted ? CursorType.Move : CursorType.NotAllowed);
    }

    private void EndInternalDrag(Point pos, KeyModifiers modifiers)
    {
        if (_root is null || _dragData is null) { ResetDragState(); return; }
        _dragModifiers = modifiers;

        var target = DragTargetAt(pos);

        // Fire final DragOver to confirm acceptance
        bool accepted = false;
        if (target is not null)
        {
            var overEvt = new DragOverEvent { Position = pos, DragData = _dragData, Modifiers = modifiers };
            EventDispatcher.Dispatch(overEvt, target);
            accepted = overEvt.Accepted;

            if (accepted)
                EventDispatcher.Dispatch(new DropEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, target);
        }

        // Fire DragLeave on previously hovered element
        if (_dragHoveredElement is not null)
            EventDispatcher.Dispatch(new DragLeaveEvent { Position = pos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);

        // Fire DragEnd on the source
        if (_dragSource is not null)
            EventDispatcher.DispatchDirect(new DragEndEvent { Position = pos, DragData = _dragData, Modifiers = modifiers, WasAccepted = accepted }, _dragSource);

        // Restore cursor
        SetCursorOf(DragTargetAt(pos));

        ResetDragState();
    }

    /// <summary>
    /// Finish an OS drag. Deliberately the same shape as <see cref="EndInternalDrag"/>: the
    /// drop target is hit-tested afresh at the last position and re-asked whether it accepts,
    /// rather than trusting the element remembered from the last hover.
    ///
    /// <para>That element is not reliably still in the tree. A DragEnter/DragOver handler is
    /// allowed to rebuild — highlighting the folder under the cursor is the obvious thing to
    /// do with one — and a rebuild replaces the element the hover recorded. Dispatching the
    /// drop at that detached node used to deliver it to an orphan, where it bubbled through a
    /// parentless chain and reached none of the live ancestors that had accepted it: the drag
    /// visibly highlighted its target and then dropped into nothing.</para>
    /// </summary>
    /// <summary>The drag left the window, or was called off: the hovered element is told it
    /// left, and nobody gets a drop.</summary>
    private void CancelExternalDrag()
    {
        if (_dragHoveredElement is not null && _dragData is not null)
            EventDispatcher.Dispatch(new DragLeaveEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = _dragModifiers }, _dragHoveredElement);
        PlatformWindow.SetCursor(CursorType.Default);
        ResetDragState();
    }

    /// <summary>Delivers an OS drop; true when an element took it.</summary>
    private bool EndExternalDrag(KeyModifiers modifiers)
    {
        bool dropped = false;
        // The last drop-position update is what carried a modifier sample; a platform
        // that reports none on the release itself keeps whatever the drag was holding.
        if (modifiers == KeyModifiers.None) modifiers = _dragModifiers;

        if (_root is not null && _dragData is not null)
        {
            var target = DragTargetAt(_lastDragPos);
            if (target is not null)
            {
                var overEvt = new DragOverEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers };
                EventDispatcher.Dispatch(overEvt, target);
                if (overEvt.Accepted)
                {
                    EventDispatcher.Dispatch(new DropEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers }, target);
                    dropped = true;
                }
            }

            // Leave goes to whatever the hover last recorded — that is the element whose
            // enter it paired with, even if a rebuild has since detached it.
            if (_dragHoveredElement is not null)
                EventDispatcher.Dispatch(new DragLeaveEvent { Position = _lastDragPos, DragData = _dragData, Modifiers = modifiers }, _dragHoveredElement);
        }

        PlatformWindow.SetCursor(CursorType.Default);
        ResetDragState();
        return dropped;
    }

    private void ResetDragState()
    {
        _potentialDragSource = null;
        _dragSource = null;
        _isDragging = false;
        _isExternalDrag = false;
        _dragData = null;
        _dragHoveredElement = null;
        _dragVisual = null;
        _dragVisualLayoutDone = false;
        _dragAccepted = false;
        _dragModifiers = KeyModifiers.None;
    }
}
