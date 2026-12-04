using System.Globalization;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Activation tokens on X11: startup ids (the startup-notification specification) that carry the
/// X server time of the person's latest key or click in the window. SDL writes that time to the
/// window's <c>_NET_WM_USER_TIME</c> at each key and button press; a started program puts the id
/// on its first window, and focus-stealing prevention compares its time with the latest input.
/// No <c>new:</c> message is sent, so no busy cursor starts that a failed launch would leave running.
/// </summary>
internal static unsafe class X11Activation
{
    private static int s_sequence;
    private static nint s_atomDisplay;
    private static nuint s_userTime;

    /// <summary>A startup id that carries the X server time of the person's latest input, in the form the
    /// startup-notification specification suggests (<c>…_TIME&lt;time&gt;</c>).</summary>
    internal static string MakeStartupId(int pid, int sequence, uint time) =>
        string.Create(CultureInfo.InvariantCulture, $"HultUI-{pid}-{sequence}_TIME{time}");

    /// <summary>The time at the end of a startup id, or null when it has none.</summary>
    internal static uint? TimeOf(string startupId)
    {
        int at = startupId.LastIndexOf("_TIME", StringComparison.Ordinal);
        return at >= 0 && uint.TryParse(startupId.AsSpan(at + 5), NumberStyles.None, CultureInfo.InvariantCulture, out uint time) ? time : null;
    }

    /// <summary>A startup id from <paramref name="window"/>'s <c>_NET_WM_USER_TIME</c>, or null
    /// when the window has had no key or click yet.</summary>
    internal static string? RequestToken(nint display, nuint window)
    {
        if (display == 0 || window == 0) return null;
        if (s_atomDisplay != display)
        {
            fixed (byte* name = "_NET_WM_USER_TIME"u8)
                s_userTime = Xlib.XInternAtom(display, name, 0);
            s_atomDisplay = display;
        }

        int result = Xlib.XGetWindowProperty(display, window, s_userTime, 0, 1, 0, Xlib.XA_CARDINAL,
            out _, out int format, out nuint items, out _, out nint data);
        try
        {
            // Format 32 comes back as C longs.
            if (result != Xlib.Success || format != 32 || items != 1 || data == 0) return null;
            nuint time = *(nuint*)data;
            return time == 0 ? null : MakeStartupId(Environment.ProcessId, Interlocked.Increment(ref s_sequence), (uint)time);
        }
        finally
        {
            if (data != 0) Xlib.XFree(data);
        }
    }
}
