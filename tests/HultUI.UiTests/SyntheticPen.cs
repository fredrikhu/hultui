using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HultUI.UiTests;

/// <summary>
/// A pen Windows makes up (<c>CreateSyntheticPointerDevice</c>): what it does goes the way a real
/// tablet's reports go, to the window on the screen under it. So it moves the machine's pointer, and a
/// test that uses one runs only on a desktop nobody is using (<see cref="UiForegroundFactAttribute"/>).
/// </summary>
internal sealed unsafe class SyntheticPen : IDisposable
{
    public const uint Barrel = 1, Inverted = 2, Eraser = 4;

    private const uint PT_PEN = 3, FeedbackNone = 3;
    private const uint InRange = 0x2, InContact = 0x4, DownFlag = 0x10000, UpdateFlag = 0x20000, UpFlag = 0x40000;
    private const uint HasPressure = 1, HasRotation = 2, HasTiltX = 4, HasTiltY = 8;

    private readonly nint _device = CreateSyntheticPointerDevice(PT_PEN, 1, FeedbackNone) is var made and not 0
        ? made : throw new Win32Exception(Marshal.GetLastPInvokeError(), "no synthetic pen");

    /// <summary>Between two reports, as between a tablet's: 200 a second. Sent with no pause, Windows refused one
    /// in the middle of a stroke, not the same one each time.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(5);
    private long _sent = Stopwatch.GetTimestamp();

    /// <summary>Over the screen, not touching it.</summary>
    public void Hover(int x, int y, uint flags = 0) => Send(x, y, InRange | UpdateFlag, flags, 0, 0);

    /// <summary>The tip comes down. <paramref name="pressure"/> is out of 1024.</summary>
    public void Down(int x, int y, uint pressure, uint flags = 0, int tilt = 0) => Send(x, y, InRange | InContact | DownFlag, flags, pressure, tilt);

    public void Move(int x, int y, uint pressure, uint flags = 0, int tilt = 0) => Send(x, y, InRange | InContact | UpdateFlag, flags, pressure, tilt);

    /// <summary>The tip lifts, still over the screen.</summary>
    public void Up(int x, int y, uint flags = 0) => Send(x, y, InRange | UpFlag, flags, 0, 0);

    /// <summary>Out of the tablet's reach.</summary>
    public void Leave(int x, int y) => Send(x, y, UpdateFlag, 0, 0, 0);

    private void Send(int x, int y, uint pointerFlags, uint penFlags, uint pressure, int tilt)
    {
        PointerTypeInfo info = default;
        info.Type = PT_PEN;
        info.Pen.Type = PT_PEN;
        info.Pen.Flags = pointerFlags;
        (info.Pen.PixelX, info.Pen.PixelY) = (x, y);
        info.Pen.PenFlags = penFlags;
        info.Pen.PenMask = HasPressure | HasRotation | HasTiltX | HasTiltY;
        info.Pen.Pressure = pressure;
        info.Pen.TiltX = tilt;
        while (Stopwatch.GetElapsedTime(_sent) < Pause) Thread.Sleep(1);
        _sent = Stopwatch.GetTimestamp();
        if (!InjectSyntheticPointerInput(_device, &info, 1))
            throw new Win32Exception(Marshal.GetLastPInvokeError(), $"the pen was refused: flags {pointerFlags:x} at {x}, {y}");
    }

    public void Dispose() => DestroySyntheticPointerDevice(_device);

    /// <summary><c>POINTER_PEN_INFO</c>, its <c>POINTER_INFO</c> written out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PenInfo
    {
        public uint Type, Id, FrameId, Flags;
        public nint SourceDevice, Target;
        public int PixelX, PixelY, HimetricX, HimetricY, PixelRawX, PixelRawY, HimetricRawX, HimetricRawY;
        public uint Time, HistoryCount;
        public int InputData;
        public uint KeyStates;
        public ulong PerformanceCount;
        public int ButtonChange;
        private readonly int _pad;
        public uint PenFlags, PenMask, Pressure, Rotation;
        public int TiltX, TiltY;
    }

    /// <summary><c>POINTER_TYPE_INFO</c>, as long as its longest member, the touch one.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    private struct PointerTypeInfo
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public PenInfo Pen;
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern nint CreateSyntheticPointerDevice(uint type, uint maxCount, uint feedback);

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InjectSyntheticPointerInput(nint device, PointerTypeInfo* info, uint count);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern void DestroySyntheticPointerDevice(nint device);
}
