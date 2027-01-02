using HultUI.Core.Accessibility;
using HultUI.Core.Components;
using HultUI.Core.DevTools;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Core.Threading;

namespace HultUI;

// A frame: what asks for one, what it runs before style and layout, the drawing of it, and what it does for a
// window that is not drawn.
public sealed partial class Window : IFrameWindow
{
    // ──── Post-frame callbacks ────
    // One-shot actions run immediately after the next frame is presented. Used to
    // measure end-to-end update latency (mutation → painted) and to react once a
    // frame is on screen. Registering one guarantees a frame renders.
    private readonly List<Action> _postFrameCallbacks = [];
    // Work run at the start of the next frame, before style and layout (IPreFrameHost): the
    // drags and hovers that follow the pointer once a frame. Two lists, swapped for the run, so
    // a frame allocates nothing for them and one asked for during the run waits for the next.
    private List<Action> _preFrameCallbacks = [], _preFrameRunning = [];

    /// <summary>
    /// Registers an action to run exactly once, immediately after the next frame
    /// is presented (after present + buffer swap). Runs on the UI thread. This
    /// forces a frame to render even if nothing else is dirty, so the callback is
    /// guaranteed to fire on the following loop iteration — or, for a minimized window,
    /// which is not drawn, on the first frame after it is restored. Useful for measuring
    /// how long a state change takes to reach the screen, or for reacting once
    /// content is actually painted.
    /// </summary>
    public void RequestPostFrameCallback(Action callback)
    {
        _postFrameCallbacks.Add(callback ?? throw new ArgumentNullException(nameof(callback)));
        // From a callback the loop's wait dispatched, nothing else would end the wait for it.
        UIThread.WakeIfParked();
    }

    /// <summary>
    /// Runs <paramref name="callback"/> at the start of the next frame, before style and layout,
    /// and asks for that frame. A callback already waiting is not added twice: a drag asks on every
    /// pointer move and is applied once per frame (<see cref="PointerFollow"/>).
    /// </summary>
    void IPreFrameHost.RunBeforeNextFrame(Action callback)
    {
        foreach (var waiting in _preFrameCallbacks)
            if (ReferenceEquals(waiting, callback)) return;
        _preFrameCallbacks.Add(callback);
        // From a callback the loop's wait dispatched, nothing else would end the wait for it.
        UIThread.WakeIfParked();
    }

    /// <summary>The <see cref="IPreFrameHost.RunBeforeNextFrame"/> work, in one batch, as an
    /// event's handlers run: what it writes rebuilds once when it is done.</summary>
    private void RunPreFrameCallbacks()
    {
        if (_preFrameCallbacks.Count == 0) return;
        (_preFrameCallbacks, _preFrameRunning) = (_preFrameRunning, _preFrameCallbacks);
        bool batch = ReactiveRuntime.AutoBatch;
        if (batch) ReactiveRuntime.BeginBatch();
        try
        {
            for (int i = 0; i < _preFrameRunning.Count; i++)
                UnhandledExceptions.Call(_preFrameRunning[i]);
        }
        finally
        {
            _preFrameRunning.Clear();
            if (batch) ReactiveRuntime.EndBatch();
        }
    }

    /// <summary>DevTools' continuous-redraw mode (F12 twice): render every iteration, unpaced.</summary>
    internal bool ContinuousRedraw => _devTools.ContinuousRedraw;

    internal bool NeedsRender => NeedsDraw || NeedsAccessibilityFrame;

    /// <summary>
    /// Whether the window has something to draw: what <see cref="NeedsRender"/> asks a frame for,
    /// less what only accessibility asks one for (<see cref="NeedsAccessibilityFrame"/>), which
    /// needs the frame's accessibility phase and nothing it draws.
    /// </summary>
    internal bool NeedsDraw => (_root is not null && _root.DirtyFlags != DirtyFlags.None)
        // Found lost by the platform (an event asked it to look): a frame makes new graphics.
        || (PlatformWindow.GraphicsLost && _root is not null)
        // DevTools continuous-redraw mode (F12 second press): render every
        // iteration so the HUD shows raw render throughput.
        || _devTools.ContinuousRedraw
        // Overlay trees are separate roots, so their dirty flags don't propagate
        // to _root. Show/close/move already mark _root dirty; this catches
        // mutations inside an open overlay (hover highlights in a context menu).
        // A static overlay (a tooltip) costs nothing once painted.
        || AnyOverlayContentDirty()
        || _postFrameCallbacks.Count > 0
        // Boxes a frame's layout-changed handlers left untold after their last round. Only those:
        // a pass later in a frame (a drag image's) would otherwise ask for every frame after it.
        || _layoutChangesLeft
        // A drag or a hover that follows the pointer once a frame has a position to apply.
        || _preFrameCallbacks.Count > 0
        // An autoscroll moves the view with no input arriving at all, so it has to ask for
        // the frames itself — otherwise holding the pointer still would stop the scroll.
        || _autoScrollTarget is not null
        // So does a finger's fling (Window.Gestures.cs).
        || _fling is not null
        // So does a selection held past the edge of its view.
        || SelectionEdgeScrolling
        // An accessibility action (invoke/toggle/set-value/focus) queued from an
        // AT thread must run even when the app is idle; draining happens in the
        // render pass, so a pending action forces a frame. Platform-neutral: the
        // router is set on any platform with an active bridge. What it changes is drawn.
        || (_actionRouter?.HasPendingActions ?? false);

    /// <summary>
    /// A frame that only accessibility asks for: a tree to build when a client attaches, a change
    /// a reader must hear that draws nothing, a coalesced refresh coming due. Such a frame runs
    /// the accessibility phase and draws nothing (<see cref="RenderFrame"/>).
    /// </summary>
    private bool NeedsAccessibilityFrame => (
        // Build once when an assistive tech attaches, so the accessibility tree
        // gets built even if the app is otherwise idle (the build runs in the
        // frame). After that frame _a11yWasActive is set and this clears.
        !_a11yWasActive
        // An a11y-visible property changed (e.g. a label's text) with no visual
        // change of its own; the tree refresh happens in the frame.
        || _a11yPropertyDirty
        // A list's selection moved, or a text's caret: the frame tells it (the element has paint
        // dirt of its own anyway).
        || _a11ySelectionMoved.Count > 0
        || _a11yTextChanged.Count > 0
        || _a11yLeafChanged.Count > 0
        || _a11yOwnSelection.Count > 0
        || _a11yCurrentRows.Count > 0
        // A focus move opened or closed a row of a list whose items stand for its rows: the frame patches it.
        || _a11yRowLists.Count > 0
        // A focus move told the bridge: the phase that tells assistive technology of it.
        || _a11yFocusTold
        // A new window's activation, held until the client stopped asking for it.
        || (_a11yActivationHeld && A11yClockMs >= A11yAskSettledMs)
        // A press held a move longer than a click (A11yPressHoldMaxMs): the phase that tells it.
        || (_a11yHeldTell && A11yClockMs >= _a11yPressHoldUntilMs)
        || _a11yWalkDue
        // An announcement, told from the element's node in the applied tree.
        || _announcements.Count > 0
        // An overlay a reader sees opened or closed: its part comes or goes.
        || _a11yOverlaysCameOrWent
        // A coalesced layout-driven a11y refresh is due — force the trailing frame
        // so the last resize/scroll position reaches the tree once the drag stops
        // (during the drag, layout dirty already keeps frames coming).
        || (_a11yLayoutRefreshPending && A11yLayoutRested(A11yClockMs, _lastA11yRebuildMs))
        || (_a11yOverlayRefreshPending && A11yLayoutRested(A11yClockMs, _lastA11yOverlayRebuildMs))
        // The same for a range value's trailing edge: the value it came to rest at.
        || (_a11yRangeRefreshPending && A11yClockMs - _lastA11yRangeMs >= A11yRangeCoalesceMs))
        // Asked last: on Windows it asks UI Automation whether a client listens.
        && _accessibilityBridge.IsActive;

    /// <summary>
    /// Folds into <paramref name="at"/> the earliest moment, on the platform's clock, this window
    /// owes a frame while it needs none now: the trailing edge of a coalesced accessibility
    /// refresh (layout bounds, a range's value), and a resize the throttle held back. The frame
    /// loop waits until then (<c>Application.RunUntil</c>), so each must be named here; it no
    /// longer comes round every 16 ms to find them due.
    /// </summary>
    internal void NextDeadline(ref long at, ref IdleDeadline deadline)
    {
        var clock = Application.Platform.TimeProvider;
        long frequency = clock.TimestampFrequency;
        // Only while a client listens: otherwise the frame that clears them never comes, and
        // the loop would wake for nothing.
        if ((_a11yLayoutRefreshPending || _a11yOverlayRefreshPending || _a11yRangeRefreshPending || _a11yHeldTell
             || _a11yActivationHeld)
            && _accessibilityBridge.IsActive)
        {
            if (_a11yActivationHeld)
                Application.Earliest(ref at, ref deadline, A11yAskSettledMs * frequency / 1000, IdleDeadline.A11yLayout);
            // A move a press holds is told when the hold runs out, if the release has not come by then.
            if (_a11yHeldTell)
                Application.Earliest(ref at, ref deadline, _a11yPressHoldUntilMs * frequency / 1000, IdleDeadline.A11yLayout);
            if (_a11yLayoutRefreshPending)
                Application.Earliest(ref at, ref deadline, A11yLayoutDueMs(_lastA11yRebuildMs) * frequency / 1000,
                    IdleDeadline.A11yLayout);
            if (_a11yOverlayRefreshPending)
                Application.Earliest(ref at, ref deadline, A11yLayoutDueMs(_lastA11yOverlayRebuildMs) * frequency / 1000,
                    IdleDeadline.A11yLayout);
            if (_a11yRangeRefreshPending)
                Application.Earliest(ref at, ref deadline, (_lastA11yRangeMs + A11yRangeCoalesceMs) * frequency / 1000,
                    IdleDeadline.A11yRange);
        }
        // Throttled on Environment.TickCount64 (ProcessPendingResizes): how long is left, from now.
        // Only reaches here for a minimized window; a shown one is dirty until the resize runs.
        if (PlatformWindow.ResizePending)
        {
            long leftMs = Math.Max(0, PlatformWindow.LastResizeRenderTick + ResizeThrottleMs - Environment.TickCount64);
            Application.Earliest(ref at, ref deadline, clock.GetTimestamp() + leftMs * frequency / 1000,
                IdleDeadline.Resize);
        }
        // The next try at new graphics, which a minimized window leaves to its restore.
        if (_graphicsRetryAt != 0 && WaitsForGraphics && !IsOutOfSight)
            Application.Earliest(ref at, ref deadline, _graphicsRetryAt, IdleDeadline.Graphics);
    }

    private bool AnyOverlayContentDirty()
    {
        for (int i = 0; i < _overlays.Count; i++)
            if (_overlays[i].Content.DirtyFlags != DirtyFlags.None) return true;
        return false;
    }

    /// <summary>Frames a settle still owes, the one being drawn included (SettleRedraw).</summary>
    private int _settleFrames;

    /// <summary>
    /// Whether the platform's surface loses the first frame drawn after it changes, so a resize
    /// settles (<see cref="SettleRedraw"/>). Android does: after a rotation the first frame showed
    /// at the old size and the next was right (spikes/AndroidHello). iOS is assumed to until
    /// measured. Settable for tests.
    /// </summary>
    internal static bool SurfaceLosesFirstFrame { get; set; } = OperatingSystem.IsAndroid() || OperatingSystem.IsIOS();

    /// <summary>
    /// Draws the whole window in the next frame and once more in the frame interval after it.
    /// After the app returns from the background, or a surface change on a platform that loses
    /// the first frame drawn into a new surface (Android: measured on the emulator, the first
    /// frame after a return never showed, on GL and on the software renderer alike, and one drawn
    /// 16 ms later did). Costs one frame per return or rotation; never runs on the desktop.
    /// </summary>
    internal void SettleRedraw()
    {
        _settleFrames = 2;
        _root?.MarkPaintDirty();
        for (int i = 0; i < _overlays.Count; i++)
            _overlays[i].Content.MarkPaintDirty();
    }

    private readonly List<IGpuImageSource> _undrawnSources = [];

    /// <summary>How many times this window has looked through its tree for GPU sources to serve
    /// while it was not drawn. Tests read it: the walk is what a window with none is spared.</summary>
    internal int UndrawnSourceWalks { get; private set; }

    /// <summary>
    /// Serves the GPU image sources of a window that is not being drawn (minimized), through
    /// <see cref="IGpuImageSource.ServiceUndrawn"/>. Such a source can be a producer that
    /// stops without its draws: mpv's render thread is this one, and its decoder waits up to
    /// 200 ms for every frame to be taken. Measured in Reel minimized: every frame dropped after
    /// that wait, and the next file in the folder never started (no render context until a
    /// draw), so the sound stopped at the end of the file until the window was restored.
    /// </summary>
    private void ServiceUndrawnSources()
    {
        // The walk visits every element, on every pass a minimized window is dirty, and most
        // windows have no GPU source for it to find: a looping tween over 2,015 elements was
        // 123,000 visits a second. Only a live sink, or an image holding a source of another
        // kind, can be found.
        if (!GpuFrameSink.MayNeedUndrawnService) return;
        UndrawnSourceWalks++;
        CollectGpuSources(_root!, _undrawnSources);
        for (int i = 0; i < _overlays.Count; i++)
            CollectGpuSources(_overlays[i].Content, _undrawnSources);
        if (_undrawnSources.Count == 0) return;

        // Lost graphics serve nobody, and a source told that there is no surface would settle on its
        // pixel path for good. New ones are made for it here: no draw is coming that would.
        if (Application.InBackground ? PlatformWindow.GraphicsLost : !GraphicsReady())
        {
            _undrawnSources.Clear();
            return;
        }

        // Where foreign GL cannot run, the source settles on its other path, as a draw would.
        var surface = PlatformWindow.Surface as IExternalGLSurface;
        if (surface is not null && !surface.SupportsExternalGL) surface = null;
        if (surface is not null) PlatformWindow.MakeCurrent();
        try
        {
            foreach (var source in _undrawnSources) source.ServiceUndrawn(surface);
        }
        finally
        {
            _undrawnSources.Clear();
        }
    }

    /// <summary>What a drawn frame does for a GPU source that left the screen
    /// (<see cref="GpuFrameSink.ReleaseWhileHidden"/>), for a window that is not drawn: its context
    /// is made current for it, as <see cref="ServiceUndrawnSources"/> does.</summary>
    private void ReleaseHiddenSourcesUndrawn()
    {
        // Lost graphics take everything from a source soon (ReleaseLostGraphics).
        if (!GpuFrameSink.AnyToRelease || PlatformWindow.GraphicsLost) return;
        if (PlatformWindow.Surface is not IExternalGLSurface surface || !surface.SupportsExternalGL) return;
        PlatformWindow.MakeCurrent();
        GpuFrameSink.ReleaseHidden(surface);
    }

    private static void CollectGpuSources(Element element, List<IGpuImageSource> into)
    {
        if (element is ImageElement { Source: IGpuImageSource source } && !into.Contains(source))
            into.Add(source);
        var children = element.Children;
        for (int i = 0; i < children.Count; i++) CollectGpuSources(children[i], into);
    }

    /// <summary>Whether <see cref="RenderFrame"/> is running for this window (UI thread).</summary>
    internal bool IsDrawingFrame { get; private set; }

    /// <summary>Sets <see cref="IsDrawingFrame"/> for a frame, cleared however the frame ends.</summary>
    private readonly struct DrawingFrame : IDisposable
    {
        private readonly Window _window;
        private readonly bool _outer = UnhandledExceptions.InFrame;
        public DrawingFrame(Window window) { _window = window; Set(window, true); }

        public void Dispose()
        {
            UnhandledExceptions.InFrame = _outer;
            Set(_window, false);
        }

        // The SDL window too: its event watcher must not resize the surface under the frame.
        private static void Set(Window window, bool drawing)
        {
            window.IsDrawingFrame = drawing;
            if (window.PlatformWindow is HultUI.Platform.SDL3.SDL3Window sdl) sdl.DrawingFrame = drawing;
        }
    }

    /// <param name="evenIfMinimized">Draw a minimized window too, as a forced frame does.</param>
    /// <param name="drawClean">Draw even with nothing dirty: a live resize holds the loop, and a
    /// video's next frame, posted and not yet run, is taken from its decoder by the draw.</param>
    /// <returns>Whether a frame was drawn and presented.</returns>
    internal bool RenderFrame(bool evenIfMinimized = false, bool drawClean = false)
    {
        if (_root is null) return false;
        // Not inside a frame of this window: a wait in a draw (Parallel.For, Task.Wait, a
        // contended lock) on the UI thread can pump messages, and on Windows a live-resize
        // event then asked for a whole frame inside this one, drawing the same elements again
        // mid-draw. The asker keeps what it wants (ResizePending, the dirt) for the next one.
        if (IsDrawingFrame) return false;
        using var _drawing = new DrawingFrame(this);

        // Drain queued UI-thread actions from the accessibility action router.
        // AT callbacks (UIA worker threads, the AT-SPI D-Bus receive thread) run
        // off-thread and enqueue here; this is where they run against the tree.
        _actionRouter?.DrainPendingActions();

        _tracer.MarkFrame();
        using var _frameTrace = _tracer.Begin("Frame", "Frame");

        // Before style and layout, so this frame paints where the autoscroll has reached
        // rather than a frame behind it.
        TickAutoScroll();
        TickSelectionEdgeScroll();
        TickFling();
        CheckTouchText();

        // The same for a splitter, a pan or a slider following the pointer: the moves since the
        // last frame recorded where it is, and this applies the latest, once (PointerFollow).
        RunPreFrameCallbacks();

        // Safety net: run any rebuild that was deferred because it was requested during
        // a reconcile (e.g. MarkDirty from a BlurEvent when a focused element was
        // removed). A rebuild triggered via ForceRebuild drains itself, but one whose
        // outer reconcile was signal-driven has no such caller — this catches it before
        // style/layout so its effect is visible this frame.
        TreeDiffer.DrainDeferred();
        if (_enabledChanged) SettleEnabled();

        // A tooltip whose owner has left the window since the last frame (removed by posted work,
        // a key handler, a rebuild drained above, or its overlay closing) is not drawn over what
        // replaced it: showing, or coming due this pass. SettleHover would close it only after
        // this frame's present, and a lock screen that replaced the content would show the name.
        if (_tooltipOwner is { } tipOwner && !IsShownInWindow(tipOwner)) HideTooltip();

        // Whether this frame has anything to draw. A frame only accessibility asked for (a
        // coalesced refresh coming due between keys of a walk, a client attaching) runs the
        // accessibility phase and stops there, as a minimized window's does: drawing it painted
        // the whole window again for nothing.
        bool draws = evenIfMinimized || drawClean || NeedsDraw;

        var theme = Application.Theme;

        // From here on what is marked is laid out and drawn, and its mark cleared, by this frame: an
        // exception from inside it is told when it is over (Application.UnhandledException).
        UnhandledExceptions.InFrame = true;
        ElementRenderer.RetryChanged();

        // Capture the layout-dirty state now: the layout pass below clears
        // DirtyFlags.Layout per element, so by the accessibility phase it's gone.
        // A layout change (window/pane resize) moves elements without adding or
        // removing any, and their bounding rects must be re-snapshotted for UIA.
        // The flag tests in this method are written out rather than HasFlag: optimized code
        // treats HasFlag as an intrinsic, but unoptimized code (tier 0, which the first frames
        // of a window run) boxes both operands, 192 bytes a frame here.
        bool layoutWasDirty = (_root.DirtyFlags & DirtyFlags.Layout) != 0;
        bool styleWasDirty = (_root.DirtyFlags & DirtyFlags.Style) != 0;

        // Style resolution (only if any element has style changes)
        _perf.BeginStyle();
        using (_tracer.Begin("Phase", "Style"))
        {
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme, Application.LayoutDirection);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
            }
        }
        _perf.EndStyle();

        // Layout (only if any element has layout changes)
        _perf.BeginLayout();
        using (_tracer.Begin("Phase", "Layout"))
        {
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
                LayOutRoot();
        }
        _perf.EndLayout();

        // The maximize button's laid-out position is now known; keep the Windows
        // caption region tall enough to contain it (for Snap Layouts when restored).
        UpdateCaptionHeight();

        // The overlays next, before the accessibility phase, which reads what changed in them.
        // Outside the style and layout timers, as when the overlays were done with their drawing.
        var overlayChanges = _overlays.Count > 0 ? PrepareOverlays(theme) : OverlayChanges.None;

        // A D-pad window keeps the focus somewhere (docs/design/DPAD-FOCUS.md §3), now that the boxes
        // are this frame's and the builds' own focus choices have been made.
        if (_arrowKeysMoveFocus) KeepFocus();

        // The focus a key moved, or on a D-pad any focus that moved, scrolled into view, now that the
        // root and the overlays have their boxes: no frame shows it hidden. Then the caret an edit moved, in
        // a field that may have grown with it. Then the focused field
        // above a keyboard that just came up, or after a focus move under it, last, so its viewport
        // less the keyboard's cover is the one that holds. Scrolls, which the hover step follows.
        RevealMovedFocus();
        RevealCaret();
        if (_revealAboveKeyboard)
        {
            _revealAboveKeyboard = false;
            RevealFocusAboveKeyboard();
        }

        // Content that scrolled under a resting pointer takes the hover in this frame, before the
        // accessibility phase and the drawing: one hit test a frame that some scroll view moved in.
        if (draws && _contentMovesFollowed != ScrollViewElement.ContentMoves && FollowScrollWithHover())
        {
            // An enter or leave handler ran for it and may have marked style or layout: both are done
            // again for what it marked (nothing else is marked by now), so this frame draws it.
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme, Application.LayoutDirection);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
                styleWasDirty = true;
            }
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutRoot();
                layoutWasDirty = true;
            }
            if (_overlays.Count > 0) overlayChanges |= PrepareOverlays(theme);
        }

        // What was laid out at a new box hears of it, and what its handlers change is laid out in
        // this frame, before the accessibility phase reads the boxes and before anything is drawn.
        if (_layoutEngine.HasLayoutChanges)
            DeliverLayoutChanges(theme, ref styleWasDirty, ref layoutWasDirty, ref overlayChanges);

        // The candidate window follows the element whose request armed text input, now laid out.
        PushTextInputArea();

        // Accessibility: rebuild + diff when the tree changed and something is
        // actually listening. The Null bridge's IsActive is false, so this is a
        // single boolean read for apps with no AT attached. The first frame after
        // an assistive tech attaches also forces a full build (nothing is dirty
        // by then, but the client has nothing yet). A layout change is included
        // as well as a structural (Children) one: resizing the window or a pane
        // moves elements without adding/removing any, and their bounding rects
        // must be re-snapshotted so UIA reports current positions (the differ
        // already emits BoundingRect changes). This rebuild only runs while an AT
        // is attached, so idle apps pay nothing.
        bool a11yActive = _accessibilityBridge.IsActive;
        // Structural (Children), property/focus, and first-attach changes refresh
        // immediately. Layout-only changes are coalesced (see A11yCoalesceMs): a
        // continuous resize/scroll otherwise rebuilds the whole tree every frame.
        bool a11yChildren = (_root.DirtyFlags & DirtyFlags.Children) != 0;
        // The elements' children changed, or a node with children its own name: walked in place below.
        bool a11yWalk = a11yChildren || _a11yWalkDue;
        bool a11yImmediate = a11yActive && (!_a11yWasActive || _a11yPropertyDirty || a11yWalk);
        if (a11yActive && layoutWasDirty)
            _a11yLayoutRefreshPending = true;
        // An open overlay's part of the tree, a child of the root node, is built again on its own:
        // at once for a change of its children, on the coalesced schedule for its layout or place.
        if (a11yActive && (overlayChanges & OverlayChanges.Bounds) != 0)
            _a11yOverlayRefreshPending = true;
        long nowMs = A11yClockMs;
        if (_a11yActivationHeld && nowMs >= A11yAskSettledMs)
        {
            _a11yActivationHeld = false;
            // An element focused meanwhile was told as it took the focus.
            if (a11yActive && NoA11yFocus) TellA11yActivation();
        }
        bool a11yLayoutDue = a11yActive && _a11yLayoutRefreshPending && A11yLayoutRested(nowMs, _lastA11yRebuildMs);
        bool a11yRangeDue = a11yActive && _a11yRangeRefreshPending
            && nowMs - _lastA11yRangeMs >= A11yRangeCoalesceMs;
        bool a11yRebuild = a11yImmediate;
        // A layout refresh came due and nothing else asks for a tree, or the elements' children changed
        // (rows made again, a row scrolled in) or a node with children was renamed, and nothing but that
        // asks for one: the applied tree is brought up to date in place, with nodes built only for what
        // is new, where the walk finds what a build would make, and built where it does not. Either tells
        // what the patches below would, so they do not run then. A row a key made again in a composite
        // list built the whole window's tree, and so did a pane renamed after the folder it went into.
        bool a11yRefreshed = false, a11yPatched = false;
        // An overlay a reader sees opened or closed: its part is put in or taken out on its own, by the
        // walk when the frame walks the elements (TryRefreshA11yInPlace), else with the open overlays'
        // parts below (TryRebuildOverlays), unless the frame builds the tree anyway.
        bool a11yCameOrWent = a11yActive && _a11yOverlaysCameOrWent;
        bool a11yStructure = a11yImmediate && a11yWalk && _a11yWasActive && !_a11yPropertyDirty;
        if ((a11yLayoutDue && !a11yImmediate) || a11yStructure)
        {
            using (_tracer.Begin("Phase", "A11y"))
                a11yRefreshed = TryRefreshA11yInPlace();
            if (a11yRefreshed)
            {
                A11yRefreshed(nowMs);
                // Moves it held while the size moves: told by the layout refresh once the size rests.
                if (_a11yMovesHeld) _a11yLayoutRefreshPending = true;
                a11yRebuild = false;
            }
            else a11yRebuild = true;
            _a11yMovesHeld = false;
        }
        bool a11yOverlays = a11yActive && !a11yRebuild && !a11yRefreshed && (a11yCameOrWent
            || (overlayChanges & OverlayChanges.Structure) != 0
            || (_a11yOverlayRefreshPending && A11yLayoutRested(nowMs, _lastA11yOverlayRebuildMs)));
        // What changed in an overlay whose part is built again is told by that part's diff.
        if (a11yOverlays) DropPatchTargetsInStaleOverlays();
        // With an overlay come or gone, the patches below are told in the parts' diff, as a build's diff
        // tells them (a dropdown's expanded state before its list), so nothing they mark may be left for a
        // build to find already marked: whatever would have the parts built whole is asked first.
        if (a11yOverlays && a11yCameOrWent && (_previousA11yTree is not { } applied || !CanRebuildOverlays(applied)))
            a11yRebuild = true;
        // A focus move went into a row of a list whose items stand for its rows, or out of one, and the
        // frame neither walks nor builds the tree: the rows it opened and closed are patched in, first, so
        // the patches below find the nodes of the row that holds the focus. With an overlay come or gone,
        // whose part's diff tells the frame's changes first, the tree is built, as it always was.
        bool a11yRowsPatched = false;
        if (a11yActive && !a11yRebuild && !a11yRefreshed && _a11yRowLists.Count > 0)
        {
            if ((a11yOverlays && a11yCameOrWent) || _previousA11yTree is not { } rowsTree) a11yRebuild = true;
            else
            {
                using (_tracer.Begin("Phase", "A11y"))
                    a11yRebuild = !TryPatchA11yOpenRows(rowsTree);
                a11yRowsPatched = !a11yRebuild;
            }
        }
        // A list's selection moved, a text's caret, a leaf's own property, or a range's refresh came
        // due, and nothing else asks for a rebuild: the changes are marked on the applied tree and told
        // from it. A leaf's patch tells the ranges waiting for their refresh too, as the rebuild it
        // stands for would have. A rebuild in this frame tells all of them in its diff.
        if (a11yActive && !a11yRebuild && !a11yRefreshed && (_a11ySelectionMoved.Count > 0 || _a11yTextChanged.Count > 0
            || _a11yLeafChanged.Count > 0 || _a11yOwnSelection.Count > 0 || a11yRangeDue))
        {
            bool withRanges = _a11yRangeRefreshPending && (a11yRangeDue || _a11yLeafChanged.Count > 0);
            using (_tracer.Begin("Phase", "A11y"))
                a11yRebuild = !TryPatchA11y(withRanges, deferred: a11yOverlays && a11yCameOrWent);
            a11yPatched = !a11yRebuild;
            if (!a11yRebuild && withRanges)
            {
                _a11yRangeRefreshPending = false;
                _lastA11yRangeMs = nowMs;
                _a11yRangeChanged.Clear();
            }
        }

        if (a11yOverlays && !a11yRebuild)
        {
            using (_tracer.Begin("Phase", "A11y"))
                a11yRebuild = !TryRebuildOverlays();
            if (!a11yRebuild)
            {
                _a11yOverlayRefreshPending = false;
                _lastA11yOverlayRebuildMs = nowMs;
            }
        }

        if (a11yRebuild)
        {
            // Whatever the rebuild was for, it tells a range's value as it is now.
            A11yRefreshed(nowMs);
            using (_tracer.Begin("Phase", "A11y"))
            {
                var newTree = BuildAccessibilityTreeWithOverlays(_root);
                AccessibilityTreesBuilt++;
                var diff = AccessibilityTreeDiffer.Diff(_previousA11yTree, newTree);
                if (!diff.IsEmpty)
                    _accessibilityBridge.ApplyChanges(diff, newTree);
                _previousA11yTree = newTree;
                _a11yFocusElement = _focusManager.FocusedElement; // what the builder marked
                NotifyPendingA11yFocus(newTree);
            }
        }
        else if (!a11yActive && _a11yWasActive)
        {
            // Client detached — drop the snapshot so the next attach rebuilds fresh.
            ForgetAccessibilityTree();
        }
        if (a11yActive && _previousA11yTree is { } told)
        {
            // A cursor moved in a list of composite rows: its row on the list's node, now that the frame's
            // rows are in the tree (a build or a walk this frame found it already, and this finds it there).
            if (_a11yCurrentRows.Count > 0) PatchA11yCurrentRows(told);
            // A press held the reader's focus move longer than a click: told without its release.
            if (_a11yPressHold >= 0 && nowMs >= _a11yPressHoldUntilMs) EndA11yPressHold();
            // Where the reader's focus is, once the frame's changes are told: an open menu's, or the
            // focused element's again when it closed (a reference compare a frame otherwise); then the
            // bridge reads the current items again, which no diff carries, once, after all of it.
            UpdateA11yMenuFocus(told);
            if (_a11yCurrentMoved || _a11yFocusTold || a11yRebuild || a11yRefreshed || a11yOverlays || a11yPatched
                || a11yRowsPatched)
                _accessibilityBridge.NotifyChangesApplied(told);
        }
        _a11yCurrentMoved = false;
        _a11yFocusTold = false;
        if (_announcements.Count > 0)
        {
            // After the walk or the rebuild, so an element that announces as it appears has its node.
            if (a11yActive)
                foreach (var (source, text, politeness) in _announcements)
                    _accessibilityBridge.Announce(FindA11yNode(_previousA11yTree, source), text, politeness);
            _announcements.Clear();
        }
        _a11yPropertyDirty = false;
        _a11yWalkDue = false;
        _a11yOverlaysCameOrWent = false;
        _a11yOverlaysClosed.Clear();
        _a11yPatchedFirst.Clear();
        _a11ySelectionMoved.Clear();
        _a11yTextChanged.Clear();
        _a11yLeafChanged.Clear();
        _a11yOwnSelection.Clear();
        _a11yCurrentRows.Clear();
        _a11yRowLists.Clear();
        _a11yWasActive = a11yActive;
        // Note: the Children flag is cleared with everything else by ClearAllFlags at the end
        // of the frame, below, or where a minimized window stops.

        // The pages of PDF asked for, now that the boxes are this frame's; before a window out of sight stops.
        if (_pdfSaves.Count > 0) WritePdfs(theme);

        // Nothing to draw: the tree is built and told, and the window shows what it showed.
        // Junction's History walked a key every 60 ms: a refresh came due between keys on every
        // other key, and each drew the window again, 0.5 frames a key on top of the keys' own.
        if (!draws) return false;

        // Keep the maximize button's non-client hover highlight alive across rebuilds.
        ReassertMaximizeButtonHover();

        // Damage instrumentation: measured here, after layout (bounds are current)
        // and before the paint flags are consumed. One null-check when nothing is
        // attached and no trace is recording.
        CollectDamage(layoutWasDirty, styleWasDirty);

        // Render (user content only — DevTools excluded from timing). The Render
        // span includes BeginFrame's full-surface clear: that clear is part of
        // producing this frame's pixels, not a separate phase, so folding it in
        // keeps the ledger honest without inventing a row for it.
        // A backend that has to acquire a target before it can be drawn on says so here.
        // Skipping is normal — a resize in flight, or a window with no area — and the next
        // frame will find one.
        //
        // A minimized window stops here too. Nothing would show its frame; on Windows a Vulkan
        // surface has no area to draw into anyway; and GL drew every frame of an animation or
        // a video nobody could see. Everything above has run — assistive technology's actions,
        // style, layout, the accessibility tree — and the paint dirt is kept, so the first frame
        // after the restore draws it. A video still has to be served (ServiceUndrawnSources).
        // An app in the background stops here too, forced or not (docs/design/APP-LIFECYCLE.md):
        // on Android the surface is gone, and iOS ends an app that does GPU work off screen.
        // So does a hidden one (Window.Hide), which draws again when it is shown. And one whose
        // graphics are lost while there are no new ones to draw with (Window.Graphics.cs).
        if ((!evenIfMinimized && IsOutOfSight) || Application.InBackground || !GraphicsReady())
        {
            // A change that was only structure, style or layout has no paint dirt of its own,
            // and none of it is on screen: the root takes some for the restore. The structural
            // flag goes, as at the end of a drawn frame. Its one reader, the accessibility check
            // above, has had its answer; left set, it rebuilt the whole tree on every pass of the
            // loop until the restore — one element added to 2,016 while minimized, a UIA client
            // listening: a rebuild on each of 61 passes a second, 10.8 MB/s.
            if (layoutWasDirty || styleWasDirty || (_root.DirtyFlags & DirtyFlags.Children) != 0
                || (overlayChanges & OverlayChanges.Work) != 0)
                _root.MarkPaintDirty();
            NoteStructureChange();
            ClearFlags(_root, DirtyFlags.Children);
            // The overlays' too: they are styled and laid out in such a frame now, and left set,
            // an overlay's structural flag would rebuild the tree on every pass.
            for (int i = 0; i < _overlays.Count; i++)
                ClearFlags(_overlays[i].Content, DirtyFlags.Children);
            ServiceUndrawnSources();
            ReleaseHiddenSourcesUndrawn();
            if (_hoverMayBeStale) SettleHover();
            return false;
        }
        if (!PlatformWindow.Surface.BeginFrame()) return false;

        var ctx = PlatformWindow.Surface.RenderContext;
        ElementRenderer.RetryChanged();
        for (bool drawn = false; !drawn;)
        {
            try
            {
                DrawContent(_root, ctx, theme);
                drawn = true;
            }
            catch (Exception e) when (ElementRenderer.DropFailedPicture(e))
            {
                // What has left, and cannot be drawn any more: from the start without it, as below.
            }
            catch (Exception e) when (ElementRenderer.IsDrawFailure(e)
                && UnhandledExceptions.Catches(e, ElementRenderer.Failed, UnhandledExceptionSource.Draw))
            {
                // From the start, without the element that threw: half of it is on the surface, with
                // its clips and transforms still pushed.
                if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.Draw, ElementRenderer.LeaveOutFailed()))
                    throw;
            }
        }

        // Flush the recorded draw commands to the GPU. Under GPU contention
        // (another 3D app, compositor pressure) this call can stall for tens of
        // milliseconds — time it as its own phase so frame-time analysis can
        // attribute (and exclude) GPU-bound waits instead of leaving them as
        // unaccounted time inside the Frame scope. This is where the display list
        // recorded during Render actually rasterizes, so it is usually the bulk
        // of the gap between Render and the total frame time.
        _perf.BeginFlush();
        using (_tracer.Begin("Phase", "Flush"))
            ctx.EndFrame();
        _perf.EndFlush();

        // Clear remaining dirty flags after full render. Read first whether some tree's children
        // changed in this frame: a build before it, or a list that realized rows as it was drawn.
        NoteStructureChange();
        ClearAllFlags(_root);
        foreach (var overlay in _overlays)
            ClearAllFlags(overlay.Content);

        // Present + swap
        _perf.BeginPresent();
        using (_tracer.Begin("Phase", "Present"))
        {
            // A frame SaveFrame asked for is read back as it is presented; otherwise a count.
            if (_frameSaves.Count > 0) PresentSavingFrame();
            else PlatformWindow.Surface.Present();
            PlatformWindow.SwapBuffers();
        }
        _perf.EndPresent();

        // The graphics were gone before or during this frame, and it never reached the screen: the
        // next makes new ones and draws it again.
        if (PlatformWindow.GraphicsLost) _root.MarkPaintDirty();

        // A Vulkan surface whose swapchain is rebuilt for what this frame showed (an HDR video came
        // on screen or left it) draws the next frame on the new one, though nothing else changed.
        if (PlatformWindow.Surface is IPictureRangeSurface pictures && pictures.TakeOwedFrame())
            _root.MarkPaintDirty();

        // A settle (SettleRedraw) draws everything once more, in the next frame interval.
        if (_settleFrames > 0 && --_settleFrames > 0)
            _root.MarkPaintDirty();

        // After the present, against the tree this frame drew: what it marks shows in the next.
        if (_hoverMayBeStale) SettleHover();

        // Fire one-shot post-frame callbacks now that this frame is on screen.
        // Swap to a local list first so a callback that registers another one
        // schedules it for the *next* frame rather than reentering this loop.
        if (_postFrameCallbacks.Count > 0)
        {
            var due = _postFrameCallbacks.ToArray();
            _postFrameCallbacks.Clear();
            foreach (var cb in due)
                UnhandledExceptions.Call(cb, UnhandledExceptionSource.PostedWork);
        }

        UnhandledExceptions.Call(FrameRendered);
        return true;
    }

    private RepaintHandle? _repaintHandle;

    /// <summary>Made when a picture that changes by itself is first drawn here.</summary>
    RepaintHandle IFrameWindow.RepaintHandle => _repaintHandle ??= new RepaintHandle(() => _root);

    /// <summary>Records everything the window shows, <paramref name="root"/> and what lies over it,
    /// into <paramref name="ctx"/>.</summary>
    private void DrawContent(Element root, IRenderContext ctx, Theme theme)
    {
        IFrameWindow.Drawing = this;
        try { DrawLayers(root, ctx, theme); }
        finally { IFrameWindow.Drawing = null; }
    }

    private void DrawLayers(Element root, IRenderContext ctx, Theme theme)
    {
        // Set again by each label with a mnemonic this frame draws, the overlays' too (SetMnemonicCues).
        _focusManager.MnemonicsDrawn = false;
        _perf.BeginRender();
        using (_tracer.Begin("Phase", "Render"))
        {
            ctx.BeginFrame(PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight, PlatformWindow.DisplayScale,
                IsSeeThrough ? Color.Transparent : theme.Background);
            ElementRenderer.RenderTree(root, ctx, _tracer);
        }
        _perf.EndRender();

        // Over the tree that has the focus and under what is open above it: a list's ring ran across the
        // menu opened from it.
        _focusRingDrawn = false;
        var focused = _focusManager.FocusedElement;
        int focusLayer = focused is null ? -2 : OverlayIndexOf(focused);
        if (focusLayer == -1) RenderFocusVisual(ctx, focused!);

        if (_autoScrollTarget is not null)
            RenderAutoScrollAnchor(ctx);

        // Overlay layer (tooltips, context menus, popups)
        RenderOverlays(ctx, focused, focusLayer);

        // A field's touch selection handles, above everything they could fall under.
        RenderTouchHandles(ctx);

        // The drag ghost follows the pointer above everything, a dialog's own drag included.
        if (_isDragging && !_isExternalDrag)
            RenderDragGhost(ctx);

        // A GPU source that left the screen gives its GL objects back here, inside a frame of the
        // window it was drawn in, with that window's context current; one drawn in this frame has
        // kept them (GpuFrameSink.ReleaseWhileHidden). One read when none waits.
        if (GpuFrameSink.AnyToRelease && PlatformWindow.Surface is IExternalGLSurface external)
            GpuFrameSink.ReleaseHidden(external);

        // DevTools overlay (second pass). This is pure observer tax — the element
        // count is a full tree walk and the HUD records its own draw commands —
        // so time it as "Overlay" to quantify how much the measurement perturbs
        // the frame. Non-zero only while the HUD is up (see PerformanceCounters).
        _perf.BeginOverlay();
        if (_devTools.IsEnabled)
            _perf.ElementCount = PerformanceCounters.CountElements(root);
        _devTools.Render(ctx, root, PlatformWindow.LayoutWidth, PlatformWindow.LayoutHeight);
        _perf.EndOverlay();
    }

    /// <summary>How many times a frame tells changed boxes and lays out what their handlers changed
    /// before it leaves the rest to the next frame. A handler that grows what it measures would
    /// otherwise never let the frame finish; this way it costs a frame each time instead.</summary>
    internal const int LayoutChangeRounds = 4;

    private readonly List<Element> _layoutChanged = [];
    private bool _layoutChangesLeft, _layoutChangeLoopTold;

    /// <summary>
    /// Raises <see cref="LayoutChangedEvent"/> on each element a pass laid out at a box it was not
    /// told yet, then styles and lays out again what the handlers marked, so the frame drawn has
    /// it, and tells what that moved, up to <see cref="LayoutChangeRounds"/> times.
    /// </summary>
    private void DeliverLayoutChanges(Theme theme, ref bool styleWasDirty, ref bool layoutWasDirty,
        ref OverlayChanges overlayChanges)
    {
        _layoutChangesLeft = false;
        for (int round = 0; round < LayoutChangeRounds && _layoutEngine.HasLayoutChanges; round++)
        {
            _layoutChanged.Clear();
            _layoutEngine.TakeLayoutChanges(_layoutChanged);
            bool told = false;
            // By index: a handler can lay out nothing, but it can add to the engine's list only
            // through a pass, which runs after this loop.
            for (int i = 0; i < _layoutChanged.Count; i++)
            {
                var element = _layoutChanged[i];
                // One a build removed or whose overlay closed since the pass is not told; back in a
                // tree, it hears its box as new (Unmount forgets the one it was told).
                if (!IsShownInWindow(element) || !element.HasEventHandler<LayoutChangedEvent>()) continue;
                if (LayoutWatch.Tell(element) is not { } evt) continue;
                EventDispatcher.DispatchDirect(evt, element);
                told = true;
            }
            _layoutChanged.Clear();
            if (!told || _root is null) return;

            // A reconcile a handler's signal write deferred, then what the handlers marked.
            TreeDiffer.DrainDeferred();
            if ((_root.DirtyFlags & DirtyFlags.Style) != 0)
            {
                StyleResolver.Resolve(_root, theme, Application.LayoutDirection);
                ClearFlags(_root, DirtyFlags.Style | DirtyFlags.StyleSubtree);
                ReapplyHoverCursor();
                styleWasDirty = true;
            }
            if ((_root.DirtyFlags & DirtyFlags.Layout) != 0)
            {
                LayOutRoot();
                layoutWasDirty = true;
                UpdateCaptionHeight();
            }
            if (_overlays.Count > 0) overlayChanges |= PrepareOverlays(theme);
        }
        // The last round's layout may have moved something again: told in the next frame, which
        // NeedsDraw asks for. Only a box that is new is kept; one laid out where it was told is not.
        _layoutChanged.Clear();
        _layoutEngine.TakeLayoutChanges(_layoutChanged);
        for (int i = 0; i < _layoutChanged.Count; i++)
            if (IsShownInWindow(_layoutChanged[i]) && LayoutWatch.IsUntold(_layoutChanged[i]))
                _layoutEngine.NoteLayoutChange(_layoutChanged[i]);
        _layoutChanged.Clear();
        _layoutChangesLeft = _layoutEngine.HasLayoutChanges;
        if (_layoutChangesLeft && !_layoutChangeLoopTold)
        {
            _layoutChangeLoopTold = true;
            Console.Error.WriteLine($"[HultUI] Layout-changed handlers were still changing the layout after {LayoutChangeRounds} rounds in one frame; the rest waits for the next frame. A handler that grows what it measures never settles.");
        }
    }

    // Dirty flags always propagate upward (Mark*Dirty walks to the root, and
    // MarkStyleDirtyDown flags the node it starts from too), so a clean element
    // can never have a dirty descendant. Both clears prune on that invariant,
    // making the per-frame cost O(dirty subtree) instead of O(whole tree).
    private static void ClearFlags(Element element, DirtyFlags flags)
    {
        if ((element.DirtyFlags & flags) == 0) return;
        element.DirtyFlags &= ~flags;
        // By index: Children is an interface, and foreach over it boxes an enumerator,
        // 40 bytes per dirty container per frame (plan 17, runtime-frame-floor).
        var children = element.Children;
        for (int i = 0; i < children.Count; i++)
            ClearFlags(children[i], flags);
    }

    /// <summary>
    /// Best-case damage for this frame: the union of the deepest paint-dirty elements
    /// (flags propagate to the root, so the deepest carriers are the ones actually
    /// marked — see <see cref="DamageProbe"/> for why this overstates what damage
    /// rects could save, never understates it). Runs only when a probe is attached
    /// or a trace is recording.
    /// </summary>
    private void CollectDamage(bool layoutWasDirty, bool styleWasDirty)
    {
        var probe = DamageProbe.OnFrame;
        if ((probe is null && !_tracer.IsRecording) || _root is null) return;

        float ux0 = float.MaxValue, uy0 = float.MaxValue, ux1 = float.MinValue, uy1 = float.MinValue;
        float rectArea = 0f;
        int count = 0;

        void Add(Rect r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            ux0 = Math.Min(ux0, r.X); uy0 = Math.Min(uy0, r.Y);
            ux1 = Math.Max(ux1, r.Right); uy1 = Math.Max(uy1, r.Bottom);
            rectArea += r.Width * r.Height;
            count++;
        }

        void Visit(Element e, float dx, float dy)
        {
            if ((e.DirtyFlags & DirtyFlags.Paint) == 0) return;
            bool descended = false;
            foreach (var child in e.Children)
                if ((child.DirtyFlags & DirtyFlags.Paint) != 0)
                {
                    Visit(child, dx, dy);
                    descended = true;
                }
            if (!descended)
            {
                var b = e.Layout.AbsoluteBorderBox;
                Add(new Rect(b.X + dx, b.Y + dy, b.Width, b.Height));
            }
        }

        Visit(_root, 0, 0);
        foreach (var overlay in _overlays)
            Visit(overlay.Content, overlay.X, overlay.Y);

        float unionArea = count == 0 ? 0 : (ux1 - ux0) * (uy1 - uy0);
        var frame = new DamageProbe.DamageFrame(
            PlatformWindow.LayoutWidth * PlatformWindow.LayoutHeight,
            unionArea, rectArea, count, layoutWasDirty, styleWasDirty);

        probe?.Invoke(frame);
        if (_tracer.IsRecording)
            _tracer.Annotate("Damage",
                $"union={frame.UnionFraction:P1} rects={count} rectArea={frame.RectFraction:P1}"
                + (layoutWasDirty ? " layout" : "") + (styleWasDirty ? " style" : ""));
    }

    private static void ClearAllFlags(Element element)
    {
        if (element.DirtyFlags == DirtyFlags.None) return;
        element.DirtyFlags = DirtyFlags.None;
        var children = element.Children;   // by index, as in ClearFlags
        for (int i = 0; i < children.Count; i++)
            ClearAllFlags(children[i]);
    }
}
