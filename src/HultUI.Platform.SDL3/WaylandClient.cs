using System.Runtime.InteropServices;
using System.Text;

namespace HultUI.Platform.SDL3;

/// <summary>
/// The few calls of libwayland-client that HultUI makes on SDL's own Wayland connection, and the
/// C layouts of a protocol description. Linux only at run time; compiled everywhere, and never
/// called where <see cref="IsAvailable"/> is false.
/// </summary>
/// <remarks>The library is loaded by its soname, so these calls reach the instance SDL already
/// loaded (SDL opens it with <c>dlopen</c> by the same name), the one that owns SDL's
/// <c>wl_display</c>.</remarks>
internal static unsafe partial class WaylandClient
{
    private const string Library = "libwayland-client.so.0";

    /// <summary><c>WL_MARSHAL_FLAG_DESTROY</c>: the request destroys the proxy it is sent on.</summary>
    internal const uint MarshalFlagDestroy = 1;

    [LibraryImport(Library)] internal static partial nint wl_display_create_queue(nint display);
    [LibraryImport(Library)] internal static partial void wl_event_queue_destroy(nint queue);
    [LibraryImport(Library)] internal static partial nint wl_proxy_create_wrapper(nint proxy);
    [LibraryImport(Library)] internal static partial void wl_proxy_wrapper_destroy(nint wrapper);
    [LibraryImport(Library)] internal static partial void wl_proxy_set_queue(nint proxy, nint queue);
    [LibraryImport(Library)] internal static partial nint wl_proxy_marshal_array_flags(nint proxy, uint opcode, nint iface, uint version, uint flags, WlArgument* args);
    [LibraryImport(Library)] internal static partial int wl_proxy_add_listener(nint proxy, nint* implementation, nint data);
    [LibraryImport(Library)] internal static partial uint wl_proxy_get_version(nint proxy);
    [LibraryImport(Library)] internal static partial void wl_proxy_destroy(nint proxy);
    [LibraryImport(Library)] internal static partial int wl_display_roundtrip_queue(nint display, nint queue);
    [LibraryImport(Library)] internal static partial int wl_display_dispatch_queue_pending(nint display, nint queue);
    [LibraryImport(Library)] internal static partial int wl_display_flush(nint display);

    // A thread of HultUI's own reading the socket for one queue, beside SDL's reader
    // (libwayland's prepare/read protocol: every thread that prepared reads or cancels).
    [LibraryImport(Library)] internal static partial int wl_display_get_fd(nint display);
    [LibraryImport(Library)] internal static partial int wl_display_get_error(nint display);
    [LibraryImport(Library)] internal static partial int wl_display_prepare_read_queue(nint display, nint queue);
    [LibraryImport(Library)] internal static partial int wl_display_read_events(nint display);
    [LibraryImport(Library)] internal static partial void wl_display_cancel_read(nint display);

    private static bool? s_available;
    private static nint s_library;

    /// <summary>Whether libwayland-client 1.20 or later (the first with
    /// <c>wl_proxy_marshal_array_flags</c>) can be reached, in a 64-bit Linux process. Computed once.</summary>
    internal static bool IsAvailable => s_available ??=
        Environment.Is64BitProcess && OperatingSystem.IsLinux()
        && NativeLibrary.TryLoad(Library, out s_library)
        && NativeLibrary.TryGetExport(s_library, "wl_proxy_marshal_array_flags", out _);

    /// <summary>One of libwayland's own interface descriptions (<c>wl_registry_interface</c>,
    /// <c>wl_seat_interface</c>, …), by its exported name. Only once <see cref="IsAvailable"/>.</summary>
    internal static nint CoreInterface(string name) => NativeLibrary.GetExport(s_library, name);

    /// <summary>
    /// Builds the two interfaces of the xdg-activation-v1 protocol, as wayland-scanner's tables
    /// would describe them, in native memory that is never freed (the scanner's tables are static
    /// too). The token interface is built first: the activation interface's
    /// <c>get_activation_token</c> points to it.
    /// </summary>
    internal static (nint Activation, nint Token) BuildActivationInterfaces(nint seatInterface, nint surfaceInterface)
    {
        var token = Interface("xdg_activation_token_v1", 1,
            [
                Message("set_serial", "uo", [0, seatInterface]),
                Message("set_app_id", "s", [0]),
                Message("set_surface", "o", [surfaceInterface]),
                Message("commit", "", [0]),
                Message("destroy", "", [0]),
            ],
            [Message("done", "s", [0])]);
        var activation = Interface("xdg_activation_v1", 1,
            [
                Message("destroy", "", [0]),
                Message("get_activation_token", "n", [(nint)token]),
                Message("activate", "so", [0, surfaceInterface]),
            ],
            []);
        return ((nint)activation, (nint)token);
    }

    private static WlInterface* Interface(string name, int version, WlMessage[] methods, WlMessage[] events)
    {
        var iface = Alloc<WlInterface>(1);
        iface->Name = Utf8(name);
        iface->Version = version;
        iface->MethodCount = methods.Length;
        iface->Methods = Copy(methods);
        iface->EventCount = events.Length;
        iface->Events = Copy(events);
        return iface;
    }

    // A message with no arguments still gets a one-element types array holding 0, as the scanner's do.
    private static WlMessage Message(string name, string signature, nint[] types) =>
        new() { Name = Utf8(name), Signature = Utf8(signature), Types = Copy(types) };

    private static T* Copy<T>(T[] items) where T : unmanaged
    {
        if (items.Length == 0) return null;
        var copy = Alloc<T>(items.Length);
        items.CopyTo(new Span<T>(copy, items.Length));
        return copy;
    }

    private static byte* Utf8(string text)
    {
        int length = Encoding.UTF8.GetByteCount(text);
        var bytes = Alloc<byte>(length + 1);
        Encoding.UTF8.GetBytes(text, new Span<byte>(bytes, length));
        bytes[length] = 0;
        return bytes;
    }

    private static T* Alloc<T>(int count) where T : unmanaged =>
        (T*)NativeMemory.AllocZeroed((nuint)count, (nuint)sizeof(T));
}

/// <summary><c>struct wl_message</c>: a request or event of an interface.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlMessage
{
    public byte* Name;
    public byte* Signature;
    public nint* Types;
}

/// <summary><c>struct wl_interface</c>.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct WlInterface
{
    public byte* Name;
    public int Version;
    public int MethodCount;
    public WlMessage* Methods;
    public int EventCount;
    public WlMessage* Events;
}

/// <summary><c>union wl_argument</c>: one argument of a request.</summary>
[StructLayout(LayoutKind.Explicit, Size = 8)]
internal unsafe struct WlArgument
{
    [FieldOffset(0)] public uint U;
    [FieldOffset(0)] public int I;
    [FieldOffset(0)] public nint O;
    [FieldOffset(0)] public byte* S;
}
