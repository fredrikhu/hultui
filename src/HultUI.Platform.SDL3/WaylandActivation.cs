using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static HultUI.Platform.SDL3.WaylandClient;

namespace HultUI.Platform.SDL3;

/// <summary>
/// xdg-activation-v1 on SDL's Wayland connection: tokens for the programs an app starts
/// (<c>Window.RequestActivationToken</c>). SDL makes tokens only for its own windows and keeps the
/// serial of the person's latest input to itself, so HultUI binds the protocol on a private event
/// queue and, while <c>Application.ActivationTokensEnabled</c> is on, listens to the seat for that
/// serial. One per process, used on the UI thread only (SDL's video thread).
/// </summary>
/// <remarks>
/// <para>Events for these objects are read from the socket by whoever reads it (SDL's pump, or
/// SDL's event thread through <c>wl_display_prepare_read_queue</c>) and wait in the private queue
/// until <see cref="DispatchPending"/>, which the pump calls once a pass.</para>
/// <para>The seat, keyboard and pointer are bound at version 1, which has no <c>release</c>
/// request: <see cref="StopTracking"/> forgets them on the client, and the compositor keeps them
/// until the connection closes. An app turns tracking on once, at start-up.</para>
/// </remarks>
internal sealed unsafe partial class WaylandActivation
{
    // Opcodes, from wayland.xml and xdg-activation-v1.xml.
    private const uint DisplayGetRegistry = 1;
    private const uint RegistryBind = 0;
    private const uint SeatGetPointer = 0;
    private const uint SeatGetKeyboard = 1;
    private const uint ActivationDestroy = 0;
    private const uint ActivationGetToken = 1;
    private const uint ActivationActivate = 2;
    private const uint TokenSetSerial = 0;
    private const uint TokenSetAppId = 1;
    private const uint TokenSetSurface = 2;
    private const uint TokenCommit = 3;
    private const uint TokenDestroy = 4;

    // wl_seat.capability bits.
    private const uint Pointer = 1;
    private const uint Keyboard = 2;

    private const uint ButtonPressed = 1;

    private static bool s_failed;
    private static bool s_warned;
    private static uint s_serial;
    private static string? s_token;
    private static bool s_done;

    private static (nint Activation, nint Token) s_interfaces;
    private static nint* s_registryListener;
    private static nint* s_seatListener;
    private static nint* s_keyboardListener;
    private static nint* s_pointerListener;
    private static nint* s_tokenListener;

    private readonly nint _display;
    private nint _queue;
    private nint _wrapper;
    private nint _registry;
    private nint _activation;
    private uint? _seatName;
    private bool _tracking;
    private nint _seat;
    private nint _keyboard;
    private nint _pointer;

    private WaylandActivation(nint display) => _display = display;

    /// <summary>The binding, once <see cref="Open"/> made one; the static callbacks reach it here.</summary>
    internal static WaylandActivation? Current { get; private set; }

    /// <summary>
    /// The binding on <paramref name="display"/>, made on the first call. Null, and not tried
    /// again until <see cref="Close"/>, when libwayland cannot be reached, there is no display, a
    /// round trip fails or the compositor offers no xdg-activation-v1.
    /// </summary>
    internal static WaylandActivation? Open(nint display)
    {
        if (Current is not null) return Current;
        if (s_failed || display == 0 || !IsAvailable)
        {
            s_failed = true;
            return null;
        }

        var activation = new WaylandActivation(display);
        Current = activation;
        if (activation.Connect()) return activation;
        activation.Destroy();
        Current = null;
        s_failed = true;
        return null;
    }

    private bool Connect()
    {
        if (s_interfaces.Activation == 0)
        {
            s_interfaces = BuildActivationInterfaces(CoreInterface("wl_seat_interface"), CoreInterface("wl_surface_interface"));
            BuildListeners();
        }

        _queue = wl_display_create_queue(_display);
        if (_queue == 0) return false;
        _wrapper = wl_proxy_create_wrapper(_display);
        if (_wrapper == 0) return false;
        wl_proxy_set_queue(_wrapper, _queue);

        var args = stackalloc WlArgument[1];
        args[0].O = 0;
        _registry = wl_proxy_marshal_array_flags(_wrapper, DisplayGetRegistry, CoreInterface("wl_registry_interface"),
            wl_proxy_get_version(_wrapper), 0, args);
        if (_registry == 0) return false;
        wl_proxy_add_listener(_registry, s_registryListener, 0);
        return wl_display_roundtrip_queue(_display, _queue) >= 0 && _activation != 0;
    }

    /// <summary>Starts listening to the seat for the serial of each key and button press.</summary>
    internal void StartTracking()
    {
        _tracking = true;
        if (BindSeat()) wl_display_roundtrip_queue(_display, _queue);
    }

    // Binds the remembered seat when there is one and it is not bound yet. Its capabilities, and
    // so the keyboard and pointer, follow on the next dispatch.
    private bool BindSeat()
    {
        if (_seat != 0 || _seatName is not { } name) return false;
        _seat = Bind(name, "wl_seat"u8, CoreInterface("wl_seat_interface"));
        if (_seat == 0) return false;
        wl_proxy_add_listener(_seat, s_seatListener, 0);
        return true;
    }

    /// <summary>Stops listening, and forgets the serial.</summary>
    internal void StopTracking()
    {
        _tracking = false;
        ForgetSeat();
    }

    private void ForgetSeat()
    {
        DestroyProxy(ref _keyboard);
        DestroyProxy(ref _pointer);
        DestroyProxy(ref _seat);
        s_serial = 0;
    }

    /// <summary>Dispatches what waits in the private queue, so pointer motion never piles up in it.</summary>
    internal void DispatchPending() => wl_display_dispatch_queue_pending(_display, _queue);

    /// <summary>A token from the person's latest key or click on <paramref name="surface"/>, or
    /// null without one.</summary>
    internal string? RequestToken(nint surface, string? appId)
    {
        // Tracking is on but the compositor offers no seat (yet): no serial, so no token.
        if (_seat == 0 && _tracking) return null;
        if (_seat == 0)
        {
            if (!s_warned)
            {
                s_warned = true;
                Console.Error.WriteLine("[HultUI] RequestActivationToken on Wayland needs Application.ActivationTokensEnabled, set before the key or click; no token was made.");
            }
            return null;
        }
        DispatchPending();
        // Tracking is on but nothing has been pressed since: a token without a serial is refused by
        // KWin (activation.cpp:602, xdgactivationv1.cpp:69-80) and by Mutter (meta-wayland-activation.c:288-311).
        if (s_serial == 0 || surface == 0) return null;

        var args = stackalloc WlArgument[2];
        args[0].O = 0;
        nint token = wl_proxy_marshal_array_flags(_activation, ActivationGetToken, s_interfaces.Token,
            wl_proxy_get_version(_activation), 0, args);
        if (token == 0) return null;
        s_token = null;
        s_done = false;
        wl_proxy_add_listener(token, s_tokenListener, 0);
        uint version = wl_proxy_get_version(token);

        args[0].U = s_serial;
        args[1].O = _seat;
        wl_proxy_marshal_array_flags(token, TokenSetSerial, 0, version, 0, args);
        if (appId is not null)
        {
            fixed (byte* id = Utf8Z(appId))
            {
                args[0].S = id;
                wl_proxy_marshal_array_flags(token, TokenSetAppId, 0, version, 0, args);
            }
        }
        args[0].O = surface;
        wl_proxy_marshal_array_flags(token, TokenSetSurface, 0, version, 0, args);
        wl_proxy_marshal_array_flags(token, TokenCommit, 0, version, 0, null);
        for (int i = 0; i < 3 && !s_done; i++)
        {
            if (wl_display_roundtrip_queue(_display, _queue) < 0) break;
        }
        wl_proxy_marshal_array_flags(token, TokenDestroy, 0, version, MarshalFlagDestroy, null);
        return s_done ? s_token : null;
    }

    /// <summary>Asks the compositor to activate <paramref name="surface"/> with <paramref name="token"/>,
    /// one another program's launcher made. Whether it does is the compositor's call; there is no answer.</summary>
    internal bool Activate(string token, nint surface)
    {
        if (surface == 0 || string.IsNullOrEmpty(token)) return false;
        var args = stackalloc WlArgument[2];
        fixed (byte* text = Utf8Z(token))
        {
            args[0].S = text;
            args[1].O = surface;
            wl_proxy_marshal_array_flags(_activation, ActivationActivate, 0, wl_proxy_get_version(_activation), 0, args);
        }
        wl_display_flush(_display);
        return true;
    }

    /// <summary>
    /// Destroys the binding, before <c>SDL_Quit</c> closes the connection, and forgets that
    /// <see cref="Open"/> failed: an application made after this one, on a new connection, tries again.
    /// </summary>
    internal static void Close()
    {
        Current?.Destroy();
        Current = null;
        s_failed = false;
        s_serial = 0;
    }

    private void Destroy()
    {
        ForgetSeat();
        if (_activation != 0)
        {
            wl_proxy_marshal_array_flags(_activation, ActivationDestroy, 0, wl_proxy_get_version(_activation), MarshalFlagDestroy, null);
            _activation = 0;
        }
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

    // wl_registry.bind: wayland-scanner passes the bound version both as the marshal version and as
    // the request's argument. The registry's own version is 0 (the display's), which would make a
    // version-0 proxy.
    private nint Bind(uint name, ReadOnlySpan<byte> interfaceName, nint iface)
    {
        var args = stackalloc WlArgument[4];
        fixed (byte* text = interfaceName)
        {
            args[0].U = name;
            args[1].S = text;
            args[2].U = 1;
            args[3].O = 0;
            return wl_proxy_marshal_array_flags(_registry, RegistryBind, iface, 1, 0, args);
        }
    }

    private static byte[] Utf8Z(string text)
    {
        var bytes = new byte[System.Text.Encoding.UTF8.GetByteCount(text) + 1];
        System.Text.Encoding.UTF8.GetBytes(text, bytes);
        return bytes;
    }

    // ──── Listeners: every slot has a function, since libwayland calls a null one ────

    private static void BuildListeners()
    {
        s_registryListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, byte*, uint, void>)&RegistryGlobal,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&RegistryGlobalRemove);
        s_seatListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, void>)&SeatCapabilities,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&SeatName);
        s_keyboardListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, uint, void>)&KeyboardKeymap,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, nint, void>)&KeyboardEnter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void>)&KeyboardLeave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&KeyboardKey,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, uint, void>)&KeyboardModifiers);
        s_pointerListener = Table(
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, int, int, void>)&PointerEnter,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, nint, void>)&PointerLeave,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, int, int, void>)&PointerMotion,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, uint, uint, void>)&PointerButton,
            (nint)(delegate* unmanaged[Cdecl]<nint, nint, uint, uint, int, void>)&PointerAxis);
        s_tokenListener = Table((nint)(delegate* unmanaged[Cdecl]<nint, nint, byte*, void>)&TokenDone);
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
        if (self._activation == 0 && interfaceName.SequenceEqual("xdg_activation_v1"u8))
            self._activation = self.Bind(name, interfaceName, s_interfaces.Activation);
        else if (self._seatName is null && interfaceName.SequenceEqual("wl_seat"u8))
        {
            self._seatName = name;
            // A seat that comes (back) while tracking is on is tracked: the switch is set only once.
            // No round trip from inside a dispatch.
            if (self._tracking) self.BindSeat();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void RegistryGlobalRemove(nint data, nint registry, uint name)
    {
        if (Current is not { } self || self._seatName != name) return;
        self.ForgetSeat();
        self._seatName = null;
    }

    // Runs again whenever the seat's devices change: makes a keyboard or pointer only where there
    // is none, and drops ours only when the device went.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatCapabilities(nint data, nint seat, uint capabilities)
    {
        if (Current is not { } self || seat != self._seat) return;
        Device(seat, (capabilities & Keyboard) != 0, ref self._keyboard, SeatGetKeyboard, "wl_keyboard_interface", s_keyboardListener);
        Device(seat, (capabilities & Pointer) != 0, ref self._pointer, SeatGetPointer, "wl_pointer_interface", s_pointerListener);
    }

    private static void Device(nint seat, bool present, ref nint device, uint opcode, string iface, nint* listener)
    {
        if (present && device == 0)
        {
            var args = stackalloc WlArgument[1];
            args[0].O = 0;
            device = wl_proxy_marshal_array_flags(seat, opcode, CoreInterface(iface), wl_proxy_get_version(seat), 0, args);
            if (device != 0) wl_proxy_add_listener(device, listener, 0);
        }
        else if (!present) DestroyProxy(ref device);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SeatName(nint data, nint seat, byte* name) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyboardKeymap(nint data, nint keyboard, uint format, int fd, uint size) => close(fd);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyboardEnter(nint data, nint keyboard, uint serial, nint surface, nint keys) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyboardLeave(nint data, nint keyboard, uint serial, nint surface) { }

    // Every key event, press and release, as SDL records its own (SDL_waylandevents.c, keyboard_handle_key).
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyboardKey(nint data, nint keyboard, uint serial, uint time, uint key, uint state) => s_serial = serial;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void KeyboardModifiers(nint data, nint keyboard, uint serial, uint depressed, uint latched, uint locked, uint group) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerEnter(nint data, nint pointer, uint serial, nint surface, int x, int y) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerLeave(nint data, nint pointer, uint serial, nint surface) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerMotion(nint data, nint pointer, uint time, int x, int y) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerButton(nint data, nint pointer, uint serial, uint time, uint button, uint state)
    {
        if (state == ButtonPressed) s_serial = serial;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void PointerAxis(nint data, nint pointer, uint time, uint axis, int value) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void TokenDone(nint data, nint token, byte* text)
    {
        s_token = Marshal.PtrToStringUTF8((nint)text);
        s_done = true;
    }

    [LibraryImport("libc")]
    private static partial int close(int fd);
}
