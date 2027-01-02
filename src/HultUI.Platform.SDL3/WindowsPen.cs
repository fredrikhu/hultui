using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Events;

namespace HultUI.Platform.SDL3;

/// <summary>What Windows says of a pen at one moment, in pixels of the window's client area: a
/// <c>POINTER_PEN_INFO</c> with the place worked out.</summary>
internal readonly record struct WindowsPenReport(float X, float Y, uint PointerFlags, uint PenFlags, uint PenMask,
    uint Pressure = 0, uint Rotation = 0, int TiltX = 0, int TiltY = 0)
{
    public const uint InContact = 0x0004, SecondButton = 0x0020, Canceled = 0x8000;
    public const uint Barrel = 0x0001, Inverted = 0x0002, Eraser = 0x0004;
    public const uint HasPressure = 0x0001, HasRotation = 0x0002, HasTiltX = 0x0004, HasTiltY = 0x0008;
}

/// <summary>
/// Turns Windows' reports of a pen into what it did: came down, moved, lifted. Kept apart from the
/// messages so it can be tested without a window. For the SDL window and the WinForms control
/// (docs/design/PEN.md).
/// </summary>
internal sealed class WindowsPenTracker(WindowsPenTracker.Sink send)
{
    /// <summary>Gets each thing the pen did, its place in client pixels.</summary>
    internal delegate void Sink(PenPhase phase, float x, float y, PenState state, int button);

    /// <summary>The button the contact pressed as it came. Null with none.</summary>
    private int? _pressed;
    private float _x, _y;

    public void Report(in WindowsPenReport r)
    {
        (_x, _y) = (r.X, r.Y);
        bool touches = (r.PointerFlags & WindowsPenReport.InContact) != 0;
        var state = new PenState
        {
            IsInContact = touches,
            Pressure = !touches ? 0f : (r.PenMask & WindowsPenReport.HasPressure) != 0 ? Math.Min(r.Pressure / 1024f, 1f) : 0.5f,
            TiltX = (r.PenMask & WindowsPenReport.HasTiltX) != 0 ? r.TiltX : 0,
            TiltY = (r.PenMask & WindowsPenReport.HasTiltY) != 0 ? r.TiltY : 0,
            Twist = (r.PenMask & WindowsPenReport.HasRotation) != 0 ? r.Rotation : 0,
            // The other end of the pen, or a button on the barrel that stands for it.
            IsEraser = (r.PenFlags & (WindowsPenReport.Inverted | WindowsPenReport.Eraser)) != 0,
            Buttons = (r.PenFlags & WindowsPenReport.Barrel) != 0 ? PenButtons.Barrel : PenButtons.None,
        };

        if (touches == _pressed.HasValue)
        {
            send(PenPhase.Move, _x, _y, state, PointerEvent.LeftButton);
            return;
        }
        if (touches)
        {
            // The barrel's button held as the tip comes down makes it a right press, and stays one when
            // it is let go before the tip lifts. A tablet's driver that lets the button click in the air
            // tells Windows of a contact with it held, so that is this too.
            _pressed = ((r.PointerFlags & WindowsPenReport.SecondButton) | (r.PenFlags & WindowsPenReport.Barrel)) != 0
                ? PointerEvent.RightButton : PointerEvent.LeftButton;
            send(PenPhase.Down, _x, _y, state, _pressed.Value);
            return;
        }
        int button = _pressed!.Value;
        _pressed = null;
        send((r.PointerFlags & WindowsPenReport.Canceled) != 0 ? PenPhase.Cancel : PenPhase.Up, _x, _y, state, button);
    }

    /// <summary><c>WM_POINTERLEAVE</c>: out of the tablet's reach, or over another window.</summary>
    public void Left(uint pointerFlags)
    {
        // A stroke that runs out of the window is still the window's.
        if ((pointerFlags & WindowsPenReport.InContact) != 0) return;
        End();
    }

    /// <summary><c>WM_POINTERCAPTURECHANGED</c>: another window took the stroke.</summary>
    public void CaptureLost()
    {
        if (_pressed.HasValue) End();
    }

    private void End()
    {
        int button = _pressed ?? PointerEvent.LeftButton;
        var phase = _pressed.HasValue ? PenPhase.Cancel : PenPhase.Leave;
        _pressed = null;
        send(phase, _x, _y, PenState.Hovering, button);
    }

    /// <summary>
    /// Where the pen is, in screen pixels: the tablet's own place, which is finer than a pixel, put on the
    /// display it covers. <paramref name="pixel"/> is Windows' answer in whole pixels, kept where the two
    /// disagree (a turned display, a window Windows scales).
    /// </summary>
    internal static (float X, float Y) Place((int X, int Y) pixel, (int X, int Y) device,
        (int Left, int Top, int Right, int Bottom) deviceBounds, (int Left, int Top, int Right, int Bottom) display)
    {
        float width = deviceBounds.Right - deviceBounds.Left, height = deviceBounds.Bottom - deviceBounds.Top;
        if (width <= 0 || height <= 0) return pixel;
        float x = display.Left + (device.X - deviceBounds.Left) / width * (display.Right - display.Left);
        float y = display.Top + (device.Y - deviceBounds.Top) / height * (display.Bottom - display.Top);
        return Math.Abs(x - pixel.X) <= 2 && Math.Abs(y - pixel.Y) <= 2 ? (x, y) : pixel;
    }
}

/// <summary>
/// Reads a pen from Windows' own pointer messages. SDL reads them too, but leaves out what a drawing app
/// needs most: the points Windows gathered into one message while the app drew its last frame, without
/// which a fast stroke has corners, and a contact with the barrel's button held, which it does not tell
/// from that button in the air.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe class WindowsPen
{
    private const uint WM_POINTERUPDATE = 0x0245, WM_POINTERDOWN = 0x0246, WM_POINTERUP = 0x0247,
        WM_POINTERENTER = 0x0249, WM_POINTERLEAVE = 0x024A, WM_POINTERCAPTURECHANGED = 0x024C, WM_NCDESTROY = 0x0082;
    private const uint PT_PEN = 3;
    private const nuint SubclassId = 0x48554C50; // "HULP"

    /// <summary>Tells <paramref name="tracker"/> of a window message that is a pen's. False for any other.
    /// Only while the window procedure handles the message: Windows keeps the points behind it until the
    /// next.</summary>
    public static bool Handle(nint hwnd, uint message, nint wParam, WindowsPenTracker tracker)
    {
        if (message is not (WM_POINTERUPDATE or WM_POINTERDOWN or WM_POINTERUP or WM_POINTERENTER
            or WM_POINTERLEAVE or WM_POINTERCAPTURECHANGED)) return false;
        uint pointer = (uint)wParam & 0xFFFF;
        uint type;
        if (!GetPointerType(pointer, &type) || type != PT_PEN) return false;

        switch (message)
        {
            case WM_POINTERENTER:
                return true; // the pen's first report follows
            case WM_POINTERLEAVE:
                tracker.Left((uint)wParam >> 16);
                return true;
            case WM_POINTERCAPTURECHANGED:
                tracker.CaptureLost();
                return true;
        }

        PenInfo now;
        if (!GetPointerPenInfo(pointer, &now)) return false;
        NativePoint origin = default;
        ClientToScreen(hwnd, &origin);
        if (message == WM_POINTERUPDATE && now.Pointer.HistoryCount > 1)
        {
            uint count = now.Pointer.HistoryCount;
            var past = count <= 32 ? stackalloc PenInfo[(int)count] : new PenInfo[count];
            fixed (PenInfo* infos = past)
            {
                if (GetPointerPenInfoHistory(pointer, &count, infos))
                {
                    // The newest first, which is the one the message is about.
                    for (int i = Math.Min((int)count, past.Length) - 1; i >= 0; i--) tracker.Report(Read(past[i], origin));
                    return true;
                }
            }
        }
        tracker.Report(Read(now, origin));
        return true;
    }

    private static WindowsPenReport Read(in PenInfo pen, NativePoint origin)
    {
        ref readonly var at = ref pen.Pointer;
        var place = ((float)at.PixelRaw.X, (float)at.PixelRaw.Y);
        NativeRect device, display;
        if (GetPointerDeviceRects(at.SourceDevice, &device, &display))
            place = WindowsPenTracker.Place((at.PixelRaw.X, at.PixelRaw.Y), (at.HimetricRaw.X, at.HimetricRaw.Y),
                (device.Left, device.Top, device.Right, device.Bottom), (display.Left, display.Top, display.Right, display.Bottom));
        return new WindowsPenReport(place.Item1 - origin.X, place.Item2 - origin.Y, at.Flags, pen.PenFlags, pen.PenMask,
            pen.Pressure, pen.Rotation, pen.TiltX, pen.TiltY);
    }

    // ──── A window whose procedure is not ours ────

    private sealed class Watch(nint hwnd, WindowsPenTracker tracker) : IDisposable
    {
        public readonly WindowsPenTracker Tracker = tracker;
        private GCHandle _self;

        public bool Hook()
        {
            _self = GCHandle.Alloc(this);
            if (SetWindowSubclass(hwnd, &Proc, SubclassId, (nuint)GCHandle.ToIntPtr(_self))) return true;
            _self.Free();
            return false;
        }

        /// <summary>Unhooks, once; from the window's thread (its disposal, or WM_NCDESTROY).</summary>
        public void Dispose()
        {
            if (!_self.IsAllocated) return;
            RemoveWindowSubclass(hwnd, &Proc, SubclassId);
            _self.Free();
        }
    }

    /// <summary>Has <paramref name="tracker"/> told of every pen message the window gets, from inside its
    /// procedure. The window's own handling of them goes on. Null when it could not be subclassed.</summary>
    public static IDisposable? Install(nint hwnd, WindowsPenTracker tracker)
    {
        if (hwnd == 0) return null;
        var watch = new Watch(hwnd, tracker);
        return watch.Hook() ? watch : null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message is WM_NCDESTROY or (>= WM_POINTERUPDATE and <= WM_POINTERCAPTURECHANGED)
            && GCHandle.FromIntPtr((nint)data).Target is Watch watch)
        {
            try
            {
                if (message == WM_NCDESTROY) watch.Dispose();
                else Handle(hwnd, message, wParam, watch.Tracker);
            }
            catch (Exception ex)
            {
                // Nothing may escape into the window procedure.
                Console.Error.WriteLine($"[HultUI] WindowsPen failed: {ex}");
            }
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    /// <summary><c>POINTER_INFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PointerInfo
    {
        public uint Type, Id, FrameId, Flags;
        public nint SourceDevice, Target;
        public NativePoint Pixel, Himetric, PixelRaw, HimetricRaw;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public int ButtonChange;
    }

    /// <summary><c>POINTER_PEN_INFO</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PenInfo
    {
        public PointerInfo Pointer;
        public uint PenFlags, PenMask, Pressure, Rotation;
        public int TiltX, TiltY;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerType(uint pointer, uint* type);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerPenInfo(uint pointer, PenInfo* info);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerPenInfoHistory(uint pointer, uint* count, PenInfo* infos);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPointerDeviceRects(nint device, NativeRect* deviceBounds, NativeRect* display);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hwnd, NativePoint* point);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
