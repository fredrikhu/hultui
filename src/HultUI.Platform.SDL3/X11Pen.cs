using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Puts a pen where it is on X11 (docs/design/PEN.md). The X server tells each of its moves twice: as the
/// tablet's own, which has the place of the move before and the pressure of this one, and then as the
/// pointer's, which has both right. SDL listens to the first. So the first is dropped, and the second given the
/// tablet's number, before SDL sees them.
/// </summary>
internal static unsafe partial class X11Pen
{
    /// <summary>What SDL's tilt is multiplied with for degrees. On X11 it is a fraction of the axis, and the
    /// wacom driver, the libinput driver and Xwayland all have 64 degrees at its end.</summary>
    internal const float TiltRange = 64f;

    internal const int XI_DeviceChanged = 1, XI_Motion = 6, XI_HierarchyChanged = 11;

    private static nint s_display;
    private static int s_xinput;
    private static nuint s_pressure;

    /// <summary>The devices asked about: whether each is a pen that moves the pointer. Until the devices change.</summary>
    private static readonly Dictionary<int, bool> s_pens = [];

    /// <summary>Starts it, once, on SDL's display. A server or a system without XInput 2 has no pens.</summary>
    public static void Install(nint display)
    {
        if (display == 0 || display == s_display || !Environment.Is64BitProcess) return;
        try
        {
            int opcode, firstEvent, firstError;
            fixed (byte* name = "XInputExtension"u8)
                if (XQueryExtension(display, name, &opcode, &firstEvent, &firstError) == 0) return;
            fixed (byte* name = "Abs Pressure"u8)
                s_pressure = Xlib.XInternAtom(display, name, 0);
            (s_display, s_xinput) = (display, opcode);
            s_pens.Clear();
            SDL_SetX11EventHook(&Hook, 0);
        }
        catch (DllNotFoundException) { }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool Hook(nint userData, nint xevent)
    {
        try
        {
            const int GenericEvent = 35;
            var cookie = (Cookie*)xevent;
            if (cookie->Type != GenericEvent || cookie->Extension != s_xinput || cookie->Data == null) return true;
            if (cookie->EventType is XI_HierarchyChanged or XI_DeviceChanged) s_pens.Clear();
            return cookie->EventType != XI_Motion || Hear(ref *cookie->Data, s_isPen);
        }
        catch (Exception ex)
        {
            // Nothing may escape into SDL.
            Console.Error.WriteLine($"[HultUI] X11Pen failed: {ex}");
            return true;
        }
    }

    /// <summary>Makes the pointer's move the pen's. False for one SDL is not to hear.</summary>
    internal static bool Hear(ref Motion motion, Func<int, bool> isPen)
    {
        if (!isPen(motion.Source)) return true;
        if (motion.Device == motion.Source) return false;
        motion.Device = motion.Source;
        return true;
    }

    private static readonly Func<int, bool> s_isPen = IsPen;

    private static bool IsPen(int device)
    {
        if (!s_pens.TryGetValue(device, out bool isPen)) s_pens[device] = isPen = Ask(device);
        return isPen;
    }

    // As SDL finds pens: a device that measures pressure. One that floats, moving no pointer, has
    // only its own events, and its place in them is right.
    private static bool Ask(int device)
    {
        const int XISlavePointer = 3, XIValuatorClass = 2;
        int count;
        var info = XIQueryDevice(s_display, device, &count);
        if (info == null) return false;
        try
        {
            if (count != 1 || info->Use != XISlavePointer) return false;
            for (int i = 0; i < info->ClassCount; i++)
                if (info->Classes[i]->Type == XIValuatorClass && info->Classes[i]->Label == s_pressure) return true;
            return false;
        }
        finally { XIFreeDeviceInfo(info); }
    }

    /// <summary><c>XGenericEventCookie</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Cookie
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public int Extension, EventType;
        public uint Number;
        public Motion* Data;
    }

    /// <summary>The start of an <c>XIDeviceEvent</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct Motion
    {
        public int Type;
        public nuint Serial;
        public int SendEvent;
        public nint Display;
        public int Extension, EventType;
        public nuint Time;
        public int Device, Source;
    }

    /// <summary><c>XIDeviceInfo</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfo
    {
        public int Id;
        public byte* Name;
        public int Use, Attachment, Enabled, ClassCount;
        public ValuatorClass** Classes;
    }

    /// <summary>The start of an <c>XIValuatorClassInfo</c>. Of the other classes, only the type is there.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ValuatorClass
    {
        public int Type, Source, Number;
        public nuint Label;
    }

    [LibraryImport("libX11.so.6")]
    private static partial int XQueryExtension(nint display, byte* name, int* opcode, int* firstEvent, int* firstError);

    [LibraryImport("libXi.so.6")]
    private static partial DeviceInfo* XIQueryDevice(nint display, int device, int* count);

    [LibraryImport("libXi.so.6")]
    private static partial void XIFreeDeviceInfo(DeviceInfo* info);
}
