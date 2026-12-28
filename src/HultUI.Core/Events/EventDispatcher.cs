using System.Buffers;
using System.Runtime.CompilerServices;
using HultUI.Core.Elements;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;

namespace HultUI.Core.Events;

public static class EventDispatcher
{
    /// <summary>
    /// Monotonic count of user event-handler invocations, bumped by
    /// <see cref="Element.RunHandlers"/> each time a handler actually runs.
    /// The input pipeline compares it across a dispatch to know whether any
    /// handler executed (a handler may mutate visuals without marking dirty,
    /// so the window renders a frame whenever one ran). UI-thread only.
    /// </summary>
    internal static long HandlerInvocationCount;

    /// <summary>
    /// Dispatches an event through the capture → target → bubble phases.
    /// </summary>
    /// <remarks>
    /// <para>The whole dispatch runs inside one batch (when <see cref="ReactiveRuntime.AutoBatch"/>
    /// is enabled), so multiple signal writes across the handler chain coalesce
    /// into a single rebuild that flushes when the event finishes. A handler
    /// that must observe its own rebuild mid-dispatch can call
    /// <see cref="ReactiveRuntime.FlushNow"/> or wrap the writes in
    /// <see cref="ReactiveRuntime.SuspendBatching"/>.</para>
    ///
    /// <para>An event runs the handlers that were live when it was dispatched. The path is
    /// elements, and reconciliation keeps elements while changing what they <i>are</i>: a
    /// handler that marks dirty can have the tree patched underneath the rest of its own
    /// walk, and an ancestor still to be bubbled through then carries the new build's
    /// handlers. That is how one click both created a row and deleted it — the button ran
    /// "add", the rebuild patched its parent into the new row's remove button, and the same
    /// click bubbled into "remove". So each element on the path is pinned up front (see
    /// <see cref="Element.PinHandlers"/>): the walk sees the handlers as they were, and
    /// a patch mid-dispatch installs the new ones for the <i>next</i> event. This already
    /// held for the element in flight; pinning the path is the same rule applied to the
    /// ancestors, and it means a handler attached to an ancestor mid-dispatch does not run
    /// for the event that attached it.</para>
    ///
    /// <para>A handler that throws ends the event's route: the exception leaves the dispatch, or,
    /// when the application listens for it and handles it
    /// (<see cref="UnhandledExceptionSource.EventHandler"/>), the dispatch returns.</para>
    ///
    /// <para>Input to a disabled element (<see cref="Element.IsEnabled"/>) passes the handlers of the
    /// disabled part: those of the elements above it run, but for a click, which they hear only as it
    /// is captured. So a row behind a disabled button is not clicked. What tells a control that
    /// something ended or left (a cancelled press, the pointer or the focus going) always arrives,
    /// and a wheel's turn reaches what scrolls.</para>
    /// </remarks>
    public static void Dispatch(ElementEvent evt, Element target)
    {
        var path = PinPath(target, out var pinned, out int depth);
        Walk(evt, target, path, pinned, depth);
    }

    /// <summary>
    /// Dispatches a <see cref="PointerMoveEvent"/> to <paramref name="target"/> as
    /// <see cref="Dispatch"/> does, making the event only when an element on the path listens
    /// for one. Most moves reach no move handler at all — hover styles, cursors and tooltips
    /// need no event — and the event was 64 bytes a move, the bulk of what a 1,000 Hz mouse
    /// left behind. Nothing else differs: the path is pinned first, so whether anything listens
    /// is asked of the same handlers the walk would run. A handler registered with a
    /// listening condition (<see cref="Element.OnPassive{TEvent}(Action{TEvent}, Func{bool})"/>)
    /// counts only while it holds; if a move is made, every handler on the path runs as ever.
    /// </summary>
    internal static void DispatchPointerMove(Element target, Point position, Point delta, KeyModifiers modifiers)
    {
        var path = PinPath(target, out var pinned, out int depth);
        if (!target.IsEffectivelyEnabled) PassDisabled(path, pinned, depth, scrolls: false);
        if (!AnyListening(pinned, depth))
        {
            Release(path, pinned, depth);
            return;
        }
        Walk(new PointerMoveEvent { Position = position, Delta = delta, Modifiers = modifiers }, target, path, pinned, depth);
    }

    /// <summary>Whether a pinned handler wants the pointer move now: one with no listening
    /// condition, or one whose condition holds.</summary>
    private static bool AnyListening(EventHandlerEntry[]?[] pinned, int depth)
    {
        for (int i = 0; i < depth; i++)
        {
            if (pinned[i] is not { } items) continue;
            for (int j = 0; j < items.Length && items[j].Kind is { } kind; j++)
            {
                if (kind.Type == typeof(PointerMoveEvent)
                    && (items[j].Handler.Target is not IListeningHandler handler || handler.Listening))
                    return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The path from the root down to <paramref name="target"/>, each element pinned (see
    /// <see cref="Element.PinHandlers"/>) with its handlers, of every kind, in
    /// <paramref name="pinned"/>. Always handed on to <see cref="Walk"/> or <see cref="Release"/>.
    /// </summary>
    private static Element[] PinPath(Element target, out EventHandlerEntry[]?[] pinned, out int depth)
    {
        // Both arrays are pooled rather than allocated: pointer moves and drags dispatch
        // continuously, and this runs once per event. Rent can hand back longer arrays;
        // only [0, depth) is ever touched, and that span is cleared before returning them
        // so the pool holds no element or handler array alive.
        depth = 0;
        for (var e = target; e is not null; e = e.Parent) depth++;

        var path = ArrayPool<Element>.Shared.Rent(depth);
        pinned = ArrayPool<EventHandlerEntry[]?>.Shared.Rent(depth);
        // Root first, filled back to front — the walk only goes up.
        {
            int i = depth - 1;
            for (var e = target; e is not null; e = e.Parent) path[i--] = e;
        }
        for (int i = 0; i < depth; i++)
            pinned[i] = path[i].PinHandlers();
        return path;
    }

    /// <summary>Whether <paramref name="evt"/> is input, which a disabled element does not get: not
    /// what tells it that something ended or left it, nor an event of the framework's or the app's own.</summary>
    private static bool IsInput(ElementEvent evt) => evt switch
    {
        PointerEnterEvent or PointerLeaveEvent or PointerCancelEvent or PanEndEvent or DragLeaveEvent or DragEndEvent => false,
        PointerEvent or ScrollEvent or DragDropEvent or KeyDownEvent or KeyUpEvent or TextInputEvent or TextEditingEvent => true,
        _ => false,
    };

    /// <summary>Takes the handlers of the disabled elements out of a pinned path, but for those of
    /// what scrolls when the event is a wheel's (<paramref name="scrolls"/>).</summary>
    private static void PassDisabled(Element[] path, EventHandlerEntry[]?[] pinned, int depth, bool scrolls)
    {
        for (int i = depth - 1; i >= 0 && !path[i].IsEffectivelyEnabled; i--)
            if (!scrolls || path[i] is not IPanScrollable) pinned[i] = null;
    }

    /// <summary>Unpins a path from <see cref="PinPath"/> and gives its arrays back.</summary>
    private static void Release(Element[] path, EventHandlerEntry[]?[] pinned, int depth)
    {
        for (int i = 0; i < depth; i++)
            path[i].UnpinHandlers();
        Array.Clear(path, 0, depth);
        Array.Clear(pinned, 0, depth);
        ArrayPool<Element>.Shared.Return(path);
        ArrayPool<EventHandlerEntry[]?>.Shared.Return(pinned);
    }

    /// <summary>The capture, target and bubble phases over a pinned path, which it releases.</summary>
    private static void Walk(ElementEvent evt, Element target, Element[] path, EventHandlerEntry[]?[] pinned, int depth)
    {
        bool captureOnly = false;
        if (!target.IsEffectivelyEnabled && IsInput(evt))
        {
            PassDisabled(path, pinned, depth, scrolls: evt is ScrollEvent);
            captureOnly = evt is ClickEvent or DoubleClickEvent;
        }

        bool batch = ReactiveRuntime.AutoBatch;
        if (batch) ReactiveRuntime.BeginBatch();

        try
        {
            // The catch is in a method of its own, called with a listener only: a method with one is
            // never inlined, and this is, into every dispatch.
            if (UnhandledExceptions.Listener is null) RunPhases(evt, target, path, pinned, depth, captureOnly);
            else RunPhasesTold(evt, target, path, pinned, depth, captureOnly);
        }
        finally
        {
            Release(path, pinned, depth);
            if (batch) ReactiveRuntime.EndBatch();
        }
    }

    private static void RunPhasesTold(ElementEvent evt, Element target, Element[] path, EventHandlerEntry[]?[] pinned, int depth, bool captureOnly)
    {
        try
        {
            RunPhases(evt, target, path, pinned, depth, captureOnly);
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler, evt.CurrentTarget)) throw;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void RunPhases(ElementEvent evt, Element target, Element[] path, EventHandlerEntry[]?[] pinned, int depth, bool captureOnly)
    {
        evt.Target = target;

        // Phase 1: Capture (root → target, excluding target)
        evt.Phase = EventPhase.Capture;
        for (int i = 0; i < depth - 1; i++)
        {
            evt.CurrentTarget = path[i];
            path[i].InvokeHandlers(evt, EventPhase.Capture, pinned[i]);
            if (evt.StopPropagation) return;
        }

        if (captureOnly) return;

        // Phase 2: Target
        evt.Phase = EventPhase.Target;
        evt.CurrentTarget = target;
        target.InvokeHandlers(evt, EventPhase.Target, pinned[depth - 1]);
        if (evt.StopPropagation) return;

        // Phase 3: Bubble (target parent → root)
        evt.Phase = EventPhase.Bubble;
        for (int i = depth - 2; i >= 0; i--)
        {
            evt.CurrentTarget = path[i];
            path[i].InvokeHandlers(evt, EventPhase.Bubble, pinned[i]);
            if (evt.StopPropagation) return;
        }
    }

    /// <summary>
    /// Dispatches a non-bubbling event directly to the target only.
    /// Used for Focus, Blur, PointerEnter, PointerLeave. Input, such as a reader's click, does not
    /// reach a disabled target, as in <see cref="Dispatch"/>.
    /// </summary>
    public static void DispatchDirect(ElementEvent evt, Element target)
    {
        if (!target.IsEffectivelyEnabled && IsInput(evt)) return;
        bool batch = ReactiveRuntime.AutoBatch;
        if (batch) ReactiveRuntime.BeginBatch();
        try
        {
            evt.Target = target;
            evt.CurrentTarget = target;
            evt.Phase = EventPhase.Target;
            if (UnhandledExceptions.Listener is null) target.InvokeHandlers(evt, EventPhase.Target);
            else InvokeTold(evt, target);
        }
        finally
        {
            if (batch) ReactiveRuntime.EndBatch();
        }
    }

    private static void InvokeTold(ElementEvent evt, Element target)
    {
        try
        {
            target.InvokeHandlers(evt, EventPhase.Target);
        }
        catch (Exception e) when (UnhandledExceptions.Catches(e))
        {
            if (!UnhandledExceptions.Handle(e, UnhandledExceptionSource.EventHandler, target)) throw;
        }
    }
}
