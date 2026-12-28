using System.Runtime.InteropServices;
using Xunit;

namespace HultUI.UiTests;

/// <summary>
/// The scale of the first display, changed as the Settings app does and put back when disposed. Every
/// window on that display changes with it, so a test that uses this is a <see cref="UiDisplayScaleTheoryAttribute"/>.
/// </summary>
internal sealed class DisplayScale : IDisposable
{
    private static readonly int[] Steps = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500];

    private readonly Get _display;

    public DisplayScale()
    {
        Assert.Equal(0, GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out uint pathCount, out uint modeCount));
        var paths = new PathInfo[pathCount];
        Assert.Equal(0, QueryDisplayConfig(2, ref pathCount, paths, ref modeCount, new byte[modeCount * 64], 0));
        // Not documented: the types the Settings app asks and sets a display's scale with, in steps from the
        // one Windows recommends.
        _display = new Get { Type = -3, Size = 32, Adapter = paths[0].SourceAdapter, Id = paths[0].SourceId };
        Assert.Equal(0, DisplayConfigGetDeviceInfo(ref _display));
        Percent = Steps[_display.Current - _display.Least];
    }

    public int Percent { get; private set; }

    /// <summary>The largest scale Windows offers for the display.</summary>
    public int Most => Steps[_display.Most - _display.Least];

    public void Set(int percent)
    {
        var set = new Set_ { Type = -4, Size = 24, Adapter = _display.Adapter, Id = _display.Id, Step = Array.IndexOf(Steps, percent) + _display.Least };
        Assert.Equal(0, DisplayConfigSetDeviceInfo(ref set));
        Percent = percent;
    }

    public void Dispose() => Set(Steps[_display.Current - _display.Least]);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PathInfo
    {
        public long SourceAdapter;
        public uint SourceId;
        private unsafe fixed uint _rest[15];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Get { public int Type, Size; public long Adapter; public uint Id; public int Least, Current, Most; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Set_ { public int Type, Size; public long Adapter; public uint Id; public int Step; }

    [DllImport("user32")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths, ref uint modeCount, byte[] modes, nint topology);
    [DllImport("user32")] private static extern int DisplayConfigGetDeviceInfo(ref Get info);
    [DllImport("user32")] private static extern int DisplayConfigSetDeviceInfo(ref Set_ info);
}
