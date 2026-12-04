using System.Runtime.InteropServices;

namespace HultUI.Platform.SDL3;

/// <summary>
/// The few Xlib calls HultUI makes on SDL's X11 display. 64-bit processes only: a C <c>long</c>,
/// an <c>Atom</c> and a <c>Window</c> are 64 bits there, which the signatures assume.
/// </summary>
internal static unsafe partial class Xlib
{
    private const string Library = "libX11.so.6";

    internal const nuint XA_CARDINAL = 6;
    internal const int Success = 0;

    [LibraryImport(Library)]
    internal static partial nuint XInternAtom(nint display, byte* name, int onlyIfExists);

    [LibraryImport(Library)]
    internal static partial int XGetWindowProperty(nint display, nuint window, nuint property, nint offset, nint length,
        int delete, nuint type, out nuint actualType, out int actualFormat, out nuint items, out nuint bytesAfter, out nint data);

    [LibraryImport(Library)]
    internal static partial int XFree(nint data);

    [LibraryImport(Library)]
    internal static partial int XFlush(nint display);
}
