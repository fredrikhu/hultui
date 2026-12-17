using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using HultUI.Core.Platform;
using static HultUI.Platform.SDL3.WaylandClient;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Dragging files out of the window on Wayland: a <c>wl_data_source</c> offering the files as
/// <c>text/uri-list</c>, started with <c>wl_data_device.start_drag</c> on
/// SDL's own connection. The outbound half of drag and drop, which SDL does not offer; the inbound
/// half is SDL's. One per process, opened by the first <c>CanDragFiles</c> question.
/// </summary>
/// <remarks>
/// <para><b>The serial.</b> A compositor starts a drag only for the pointer press that is still
/// held (KWin and Mutter both check the implicit grab), and SDL keeps that serial to itself. So
/// this binds a seat and pointer of its own on a private queue and records the serial of each
/// button press. That has to begin before the press: <see cref="Open"/> runs when the app first
/// asks whether it can drag out — Vesper asks while building its first rows — and from then on
/// the pump dispatches the queue each pass (<see cref="DispatchPending"/>).</para>
///
/// <para><b>Serving the data off the UI thread.</b> While a drag runs, its source lives on a queue
/// of its own that a short-lived thread reads (libwayland's prepare/read protocol, beside SDL's own
/// reader). A drop onto this same window is why: SDL handles it on the UI thread by asking for the
/// data and reading the pipe there, with a short timeout. Were the request to send that data
/// waiting for the UI thread too, the two would wait on each other and the drop would arrive empty.</para>
///
/// <para><b>Modal until the drop, alive until the finish.</b> <see cref="Drag"/> blocks, pumping
/// SDL, until the drop is performed or the drag is cancelled — what the OS drag on Windows does too.
/// The target may read the data later (Dolphin asks Copy / Link first), so the source and its thread
/// outlive the call until the target says it is finished, the drag is cancelled, or a minute passes.</para>
///
/// <para><b>Never a hang.</b> A compositor may refuse <c>start_drag</c> without a word (Mutter returns
/// when the serial holds no grab). The sign is the button's release reaching this pointer: while a drag
/// holds the press, the compositor gives the release to the drag and no client sees it. So a release
/// seen here, with nothing yet heard from the drag, means it never began, and it is abandoned rather
/// than waited on. (SDL's own button state cannot say this: SDL lets go of every button when the
/// pointer leaves the window, which is the first thing a drag does.)</para>
///
/// <para><b>Tracing.</b> <c>HULTUI_TRACE_DND=1</c> writes every step of a drag to stderr — what the
/// target asked for and how much was written, and this pointer's enter, leave and buttons.</para>
///
/// <para><b>Only the file list.</b> No plain-text form is offered beside it, as file managers offer
/// none. Offering one broke drops into SDL windows, this one included: SDL accepts the file list, then
/// the first text type it finds as well, and at the drop asks for that text but parses it as a file
/// list — the paths are not <c>file:</c> URIs, so the drop arrived with no files.</para>
///
/// <para>X11 (and XWayland) is not covered: its drag protocol, XDND, is a different and larger one.</para>
/// </remarks>
internal sealed unsafe partial class WaylandFileDrag
{
    // Opcodes, from wayland.xml.
    private const uint DisplayGetRegistry = 1;
    private const uint RegistryBind = 0;
    private const uint SeatGetPointer = 0;
    private const uint ManagerCreateSource = 0;
    private const uint ManagerGetDevice = 1;
    private const uint SourceOffer = 0;
    private const uint SourceDestroy = 1;
    private const uint SourceSetActions = 2;
    private const uint DeviceStartDrag = 0;
    private const uint OfferDestroy = 2;

    private const uint PointerCapability = 1;
    private const uint ButtonPressed = 1;
    private const uint ActionCopy = 1, ActionMove = 2;

    /// <summary>The data device manager version with drag actions (copy / move) and the
    /// drop-performed / finished events.</summary>
    private const uint ManagerVersion = 3;

    private static bool s_failed;
    private static nint* s_registryListener;
    private static nint* s_seatListener;
    private static nint* s_pointerListener;
    private static nint* s_deviceListener;
    private static nint* s_sourceListener;

    // Written by the UI thread's dispatch of the private queue.
    private static uint s_pressSerial;
    private static bool s_released;     // the latest press has been let go of, as this pointer saw it
    private static bool s_sawEnter;
    private static nint s_enterOffer;
    private static nint s_selectionOffer;

    private static readonly List<Session> s_sessions = [];

    private readonly nint _display;
    private nint _queue;
    private nint _wrapper;
    private nint _registry;
    private nint _seat;
    private nint _pointer;
    private nint _manager;
    private nint _device;
    private uint? _seatName;
    private uint? _managerName;

    private WaylandFileDrag(nint display) => _display = display;

    internal static WaylandFileDrag? Current { get; private set; }

    /// <summary>The binding on <paramref name="display"/>, made on the first call. Null, and not
    /// tried again until <see cref="Close"/>, when libwayland cannot be reached or the compositor
    /// offers no seat or no data device manager of version 3.</summary>
    internal static WaylandFileDrag? Open(nint display)
    {
        if (Current is not null) return Current;
        if (s_failed || display == 0 || !IsAvailable)
        {
            s_failed = true;
            return null;
        }

        var drag = new WaylandFileDrag(display);
        Current = drag;
        if (drag.Connect()) return drag;
        drag.Destroy();
        Current = null;
        s_failed = true;
        return null;
    }

    private bool Connect()
    {
        if (s_registryListener == null) BuildListeners();

        _queue = wl_display_create_queue(_display);
        if (_queue == 0) return false;
        _wrapper = wl_proxy_create_wrapper(_display);
        if (_wrapper == 0) return false;
        wl_proxy_set_queue(_wrapper, _queue);

        var args = stackalloc WlArgument[2];
        args[0].O = 0;
        _registry = wl_proxy_marshal_array_flags(_wrapper, DisplayGetRegistry, CoreInterface("wl_registry_interface"),
            wl_proxy_get_version(_wrapper), 0, args);
        if (_registry == 0) return false;
        wl_proxy_add_listener(_registry, s_registryListener, 0);
        if (wl_display_roundtrip_queue(_display, _queue) < 0) return false;
        if (_seatName is not { } seatName || _managerName is not { } managerName) return false;

        _seat = Bind(seatName, "wl_seat"u8, CoreInterface("wl_seat_interface"), 1);
        _manager = Bind(managerName, "wl_data_device_manager"u8, CoreInterface("wl_data_device_manager_interface"), ManagerVersion);
        if (_seat == 0 || _manager == 0) return false;
        wl_proxy_add_listener(_seat, s_seatListener, 0);

        args[0].O = 0;
        args[1].O = _seat;
        _device = wl_proxy_marshal_array_flags(_manager, ManagerGetDevice, CoreInterface("wl_data_device_interface"),
            wl_proxy_get_version(_manager), 0, args);
        if (_device == 0) return false;
        wl_proxy_add_listener(_device, s_deviceListener, 0);

        // The seat's capabilities, and so the pointer, come back with this round trip.
        return wl_display_roundtrip_queue(_display, _queue) >= 0 && _pointer != 0;
    }

    /// <summary>Dispatches what waits in the private queue: press serials, and the offers the data
    /// device is handed (destroyed at once — SDL's own device is the one that reads them).</summary>
    internal void DispatchPending() => wl_display_dispatch_queue_pending(_display, _queue);

    /// <summary>Drag <paramref name="paths"/> out from <paramref name="surface"/>, blocking until the
    /// drop is performed or the drag cancelled. What the target chose, or None.</summary>
    internal DragEffect Drag(nint surface, IReadOnlyList<string> paths, DragEffect allowed)
    {
        uint actions = (allowed.HasFlag(DragEffect.Copy) ? ActionCopy : 0) | (allowed.HasFlag(DragEffect.Move) ? ActionMove : 0);
        if (surface == 0 || paths.Count == 0 || actions == 0) return DragEffect.None;

        DispatchPending();
        uint serial = s_pressSerial;
        Trace($"drag {paths.Count} path(s), press serial {serial}, released already: {s_released}");
        // No press, or it is over: start_drag would hold nothing.
        if (serial == 0 || s_released) return DragEffect.None;

        var uris = string.Concat(paths.Select(p => new Uri(p).AbsoluteUri + "\r\n"));
        var session = new Session(_display, Encoding.UTF8.GetBytes(uris));
        if (!session.Create(_manager, actions))
        {
            session.Dispose();
            return DragEffect.None;
        }

        s_sawEnter = false;
        var args = stackalloc WlArgument[4];
        args[0].O = session.Source;
        args[1].O = surface;
        args[2].O = 0;                  // no drag icon: the compositor shows its drag cursor
        args[3].U = serial;
        wl_proxy_marshal_array_flags(_device, DeviceStartDrag, 0, wl_proxy_get_version(_device), 0, args);
        wl_display_flush(_display);
        lock (s_sessions) s_sessions.Add(session);
        session.Start();

        while (session.Phase == Phase.Dragging)
        {
            SDL_PumpEvents();
            DispatchPending();
            if (wl_display_get_error(_display) != 0) { Trace("connection error: abandoned"); session.Abandon(); break; }
            if (s_released && !session.Alive && !s_sawEnter)
            {
                // The release reached us, so no drag holds the press: it never began.
                Trace("button released with no drag under way: abandoned");
                session.Abandon();
                break;
            }
            session.Changed.Wait(10);
            session.Changed.Reset();
        }

        Trace($"modal loop over: {session.Phase}, action {session.Action}");
        if (session.Phase is not (Phase.Dropped or Phase.Finished)) return DragEffect.None;
        return session.Action switch
        {
            ActionMove => DragEffect.Move & allowed,
            // A target older than drag actions negotiates none; what it does with a uri-list is copy.
            _ => DragEffect.Copy & allowed,
        };
    }

    /// <summary>Ends every drag still serving data and destroys the binding, before <c>SDL_Quit</c>
    /// closes the connection.</summary>
    internal static void Close()
    {
        Session[] live;
        lock (s_sessions) live = [.. s_sessions];
        foreach (var session in live) session.Abandon(join: true);
        Current?.Destroy();
        Current = null;
        s_failed = false;
        s_pressSerial = 0;
    }

    private void Destroy()
    {
        DestroyOffer(ref s_enterOffer);
        DestroyOffer(ref s_selectionOffer);
        DestroyProxy(ref _device);
        DestroyProxy(ref _manager);
        DestroyProxy(ref _pointer);
        DestroyProxy(ref _seat);
        DestroyProxy(ref _registry);
        if (_wrapper != 0) wl_proxy_wrapper_destroy(_wrapper);
        _wrapper = 0;
        if (_queue != 0) wl_event_queue_destroy(_queue);
        _queue = 0;
    }

    private static void DestroyProxy(ref nint proxy)
    {
        if (proxy != 0) wl_proxy_destroy(proxy);
        proxy = 0;
    }

    private static void DestroyOffer(ref nint offer)
    {
        if (offer != 0)
            wl_proxy_marshal_array_flags(offer, OfferDestroy, 0, wl_proxy_get_version(offer), MarshalFlagDestroy, null);
        offer = 0;
    }

    // wl_registry.bind passes the version both as the marshal version and as the argument.
    private nint Bind(uint name, ReadOnlySpan<byte> interfaceName, nint iface, uint version)
    {
        var args = stackalloc WlArgument[4];
        fixed (byte* text = interfaceName)
        {
            args[0].U = name;
            args[1].S = text;
            args[2].U = version;
            args[3].O = 0;
            return wl_proxy_marshal_array_flags(_registry, RegistryBind, iface, version, 0, args);
        }
    }

    private enum Phase { Dragging, Dropped, Finished, Cancelled }

    /// <summary>One drag: its source, its queue and the thread that reads that queue. Its listener
    /// runs on that thread; the UI thread only reads <see cref="Phase"/>, <see cref="Action"/> and
    /// the two flags.</summary>
    private sealed class Session : IDisposable
    {
        private readonly nint _display;
        private readonly byte[] _uriList;
        private GCHandle _self;
        private nint _queue;
        private Thread? _reader;
        private volatile bool _stop;

        public nint Source;
        public volatile Phase Phase = Phase.Dragging;
        public volatile uint Action;
        public volatile bool Alive;     // the compositor said something about this drag
        public readonly ManualResetEventSlim Changed = new();

        public Session(nint display, byte[] uriList)
        {
            _display = display;
            _uriList = uriList;
        }

        /// <summary>The source, on a queue of its own, offering the file list.</summary>
        public bool Create(nint manager, uint actions)
        {
            _queue = wl_display_create_queue(_display);
            if (_queue == 0) return false;
            nint wrapper = wl_proxy_create_wrapper(manager);
            if (wrapper == 0) return false;
            wl_proxy_set_queue(wrapper, _queue);
            var args = stackalloc WlArgument[1];
            args[0].O = 0;
            Source = wl_proxy_marshal_array_flags(wrapper, ManagerCreateSource, CoreInterface("wl_data_source_interface"),
                wl_proxy_get_version(manager), 0, args);
            wl_proxy_wrapper_destroy(wrapper);
            if (Source == 0) return false;

            _self = GCHandle.Alloc(this);
            wl_proxy_add_listener(Source, s_sourceListener, GCHandle.ToIntPtr(_self));
            uint version = wl_proxy_get_version(Source);
            fixed (byte* mime = Utf8Z(ClipboardFormats.Uris))
            {
                args[0].S = mime;
                wl_proxy_marshal_array_flags(Source, SourceOffer, 0, version, 0, args);
            }
            args[0].U = actions;
            wl_proxy_marshal_array_flags(Source, SourceSetActions, 0, version, 0, args);
            return true;
        }

        public void Start()
        {
            _reader = new Thread(Read) { IsBackground = true, Name = "HultUI Wayland drag" };
            _reader.Start();
        }

        /// <summary>Stops serving: the thread destroys the source, which ends the drag if it is still on.</summary>
        public void Abandon(bool join = false)
        {
            _stop = true;
            if (Phase == Phase.Dragging) Phase = Phase.Cancelled;
            Changed.Set();
            if (join) _reader?.Join(TimeSpan.FromSeconds(1));
        }

        private void Read()
        {
            int fd = wl_display_get_fd(_display);
            long? deadline = null;
            try
            {
                while (!_stop)
                {
                    while (wl_display_prepare_read_queue(_display, _queue) != 0)
                        wl_display_dispatch_queue_pending(_display, _queue);
                    wl_display_flush(_display);
                    var poll = new PollFd { Fd = fd, Events = PollIn };
                    if (WaylandFileDrag.poll(&poll, 1, 50) > 0 && (poll.Revents & PollIn) != 0)
                    {
                        if (wl_display_read_events(_display) < 0) break;
                    }
                    else wl_display_cancel_read(_display);
                    wl_display_dispatch_queue_pending(_display, _queue);

                    if (Phase is Phase.Finished or Phase.Cancelled) break;
                    // Dropped: the target reads the data when it likes, but not for ever.
                    if (Phase == Phase.Dropped) deadline ??= Environment.TickCount64 + 60_000;
                    if (Environment.TickCount64 > deadline) break;
                }
            }
            finally
            {
                if (Phase == Phase.Dragging) Phase = Phase.Cancelled;
                Trace($"reader thread ends: {Phase}");
                Changed.Set();
                Dispose();
                lock (s_sessions) s_sessions.Remove(this);
            }
        }

        public void Dispose()
        {
            if (Source != 0)
                wl_proxy_marshal_array_flags(Source, SourceDestroy, 0, wl_proxy_get_version(Source), MarshalFlagDestroy, null);
            Source = 0;
            if (_queue != 0) wl_event_queue_destroy(_queue);
            _queue = 0;
            if (_self.IsAllocated) _self.Free();
        }

        // ── Called on the reader thread, from the source's listener ──

        public void Send(string? mime, int fd)
        {
            nint done = 0;
            // Only the file list is offered; anything else asked for gets nothing.
            byte[] bytes = mime == ClipboardFormats.Uris ? _uriList : [];
            try
            {
                fixed (byte* data = bytes)
                {
                    while (done < bytes.Length)
                    {
                        nint wrote = write(fd, data + done, (nuint)(bytes.Length - done));
                        if (wrote > 0) { done += wrote; continue; }
                        if (wrote < 0 && Marshal.GetLastPInvokeError() == 4) continue;   // EINTR
                        break;                                                           // EPIPE: the reader went
                    }
                }
            }
            finally
            {
                close(fd);
                Trace($"send {mime}: wrote {done} of {bytes.Length} bytes");
            }
        }

        public void Note(string what, Phase? phase = null, uint? action = null)
        {
            Trace("source " + what);
            Alive = true;
            if (action is { } a) Action = a;
            if (phase is { } p && Phase != Phase.Cancelled) Phase = p;
            Changed.Set();
        }

    }

    private static byte[] Utf8Z(string text)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    private static Session? SessionOf(nint data) =>
        data == 0 ? null : GCHandle.FromIntPtr(data).Target as Session;

    // ──── Listeners: every slot has a function, since libwayland calls a null one ────

    private static void BuildListeners()
    {
        s_registryListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, uint, void>)&RegistryGlobal,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&RegistryGlobalRemove);
        s_seatListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&SeatCapabilities,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&SeatName);
        s_pointerListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, int, void>)&PointerEnter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void>)&PointerLeave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, void>)&PointerMotion,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&PointerButton,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, int, void>)&PointerAxis);
        s_deviceListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&DeviceDataOffer,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, int, nint, void>)&DeviceEnter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&DeviceLeave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, void>)&DeviceMotion,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&DeviceDrop,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, nint, void>)&DeviceSelection);
        s_sourceListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&SourceTarget,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, int, void>)&SourceSend,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&SourceCancelled,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&SourceDropPerformed,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, void>)&SourceFinished,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&SourceAction);
    }

    private static nint* Table(params ReadOnlySpan<nint> functions)
    {
        var table = (nint*)NativeMemory.Alloc((nuint)functions.Length, (nuint)sizeof(nint));
        functions.CopyTo(new Span<nint>(table, functions.Length));
        return table;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RegistryGlobal(nint data, nint registry, uint name, byte* iface, uint version)
    {
        if (Current is not { } self) return;
        var interfaceName = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(iface);
        if (self._seatName is null && interfaceName.SequenceEqual("wl_seat"u8))
            self._seatName = name;
        else if (self._managerName is null && version >= ManagerVersion && interfaceName.SequenceEqual("wl_data_device_manager"u8))
            self._managerName = name;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RegistryGlobalRemove(nint data, nint registry, uint name)
    {
        // The seat went (a session switch, say): no more drags until a new connection.
        if (Current is not { } self || self._seatName != name) return;
        DestroyProxy(ref self._pointer);
        s_pressSerial = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatCapabilities(nint data, nint seat, uint capabilities)
    {
        if (Current is not { } self || seat != self._seat) return;
        bool present = (capabilities & PointerCapability) != 0;
        if (present && self._pointer == 0)
        {
            var args = stackalloc WlArgument[1];
            args[0].O = 0;
            self._pointer = wl_proxy_marshal_array_flags(seat, SeatGetPointer, CoreInterface("wl_pointer_interface"),
                wl_proxy_get_version(seat), 0, args);
            if (self._pointer != 0) wl_proxy_add_listener(self._pointer, s_pointerListener, 0);
        }
        else if (!present) DestroyProxy(ref self._pointer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatName(nint data, nint seat, byte* name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerEnter(nint data, nint pointer, uint serial, nint surface, int x, int y) => Trace($"pointer enter, serial {serial}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerLeave(nint data, nint pointer, uint serial, nint surface) => Trace($"pointer leave, serial {serial}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerMotion(nint data, nint pointer, uint time, int x, int y) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerButton(nint data, nint pointer, uint serial, uint time, uint button, uint state)
    {
        if (state == ButtonPressed) s_pressSerial = serial;
        s_released = state != ButtonPressed;
        Trace($"pointer button {button} {(state == ButtonPressed ? "pressed" : "released")}, serial {serial}");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerAxis(nint data, nint pointer, uint time, uint axis, int value) { }

    // The device is handed an offer for every selection and every drag over the window. SDL's own
    // device reads them; this one only lets them go.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceDataOffer(nint data, nint device, nint offer) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceEnter(nint data, nint device, uint serial, nint surface, int x, int y, nint offer)
    {
        s_sawEnter = true;
        Trace($"device enter, serial {serial}");
        DestroyOffer(ref s_enterOffer);
        s_enterOffer = offer;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceLeave(nint data, nint device)
    {
        Trace("device leave");
        DestroyOffer(ref s_enterOffer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceMotion(nint data, nint device, uint time, int x, int y) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceDrop(nint data, nint device)
    {
        Trace("device drop (onto this window)");
        DestroyOffer(ref s_enterOffer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeviceSelection(nint data, nint device, nint offer)
    {
        DestroyOffer(ref s_selectionOffer);
        s_selectionOffer = offer;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceTarget(nint data, nint source, byte* mime) =>
        SessionOf(data)?.Note("target " + (mime == null ? "(none)" : Marshal.PtrToStringUTF8((nint)mime)));

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceSend(nint data, nint source, byte* mime, int fd)
    {
        Trace("source send requested: " + Marshal.PtrToStringUTF8((nint)mime));
        if (SessionOf(data) is { } session) session.Send(Marshal.PtrToStringUTF8((nint)mime), fd);
        else close(fd);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceCancelled(nint data, nint source) => SessionOf(data)?.Note("cancelled", Phase.Cancelled);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceDropPerformed(nint data, nint source) => SessionOf(data)?.Note("drop performed", Phase.Dropped);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceFinished(nint data, nint source) => SessionOf(data)?.Note("finished", Phase.Finished);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SourceAction(nint data, nint source, uint action) => SessionOf(data)?.Note($"action {action}", action: action);

    // ──── Tracing (HULTUI_TRACE_DND=1) ────

    private static readonly bool s_trace = Environment.GetEnvironmentVariable("HULTUI_TRACE_DND") == "1";
    private static readonly System.Diagnostics.Stopwatch s_clock = System.Diagnostics.Stopwatch.StartNew();

    internal static void Trace(string message)
    {
        if (s_trace)
            Console.Error.WriteLine($"[HultUI dnd {s_clock.Elapsed.TotalMilliseconds,10:F1} ms, thread {Environment.CurrentManagedThreadId}] {message}");
    }

    // ──── libc ────

    private const short PollIn = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    [LibraryImport("libc", SetLastError = true)]
    private static partial int poll(PollFd* fds, nuint count, int timeout);

    [LibraryImport("libc", SetLastError = true)]
    private static partial nint write(int fd, byte* buffer, nuint count);

    [LibraryImport("libc")]
    private static partial int close(int fd);
}
