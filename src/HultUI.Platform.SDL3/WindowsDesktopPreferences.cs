using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace HultUI.Platform.SDL3;

/// <summary>
/// Windows' "Animation effects", contrast theme and "Text size" (Settings, Accessibility).
///
/// <para><b>Changes</b> are broadcast to every top-level window (<c>WM_SETTINGCHANGE</c>,
/// <c>WM_SYSCOLORCHANGE</c>, <c>WM_THEMECHANGED</c>). SDL's windows get them too, but SDL passes on only
/// a change of light or dark, so this has a window of its own: never shown, and not a message-only one,
/// which broadcasts do not reach. A theme sends dozens of messages; each only marks the values as old,
/// and they are read again once, by the pump that follows.</para>
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed unsafe class WindowsDesktopPreferences(Action changed) : IDesktopPreferences
{
    private bool? _reducedMotion;
    private ContrastPreference? _contrast;
    // Read only once asked for: the first UISettings of a process takes about 2 ms.
    private float? _textScale;
    private bool _stale;
    private nint _window;
    private GCHandle _self;

    public bool ReducedMotion => _reducedMotion ??= ReadReducedMotion();
    public ContrastPreference Contrast => _contrast ??= ReadContrast();
    public float TextScale => _textScale ??= ReadTextScale();

    public bool Update()
    {
        if (!_stale) return false;
        _stale = false;
        return Again(ref _reducedMotion, &ReadReducedMotion)
            | Again(ref _contrast, &ReadContrast)
            | Again(ref _textScale, &ReadTextScale);
    }

    /// <summary>Reads a value again that was read before; one nobody asked for can wait until someone
    /// does.</summary>
    private static bool Again<T>(ref T? value, delegate*<T> read) where T : struct
    {
        if (value is not { } before) return false;
        var now = read();
        value = now;
        return !EqualityComparer<T>.Default.Equals(now, before);
    }

    // ──── Reading ────

    private static bool ReadReducedMotion()
    {
        int animations;
        return SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &animations, 0) && animations == 0;
    }

    private static ContrastPreference ReadContrast()
    {
        var hc = new HIGHCONTRASTW { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        if (!SystemParametersInfoW(SPI_GETHIGHCONTRAST, hc.cbSize, &hc, 0) || (hc.dwFlags & HCF_HIGHCONTRASTON) == 0)
            return default;
        return new(true, new ContrastColors
        {
            Background = SystemColor(COLOR_WINDOW),
            Text = SystemColor(COLOR_WINDOWTEXT),
            Hyperlink = SystemColor(COLOR_HOTLIGHT),
            InactiveText = SystemColor(COLOR_GRAYTEXT),
            SelectedText = SystemColor(COLOR_HIGHLIGHTTEXT),
            SelectedBackground = SystemColor(COLOR_HIGHLIGHT),
            ButtonText = SystemColor(COLOR_BTNTEXT),
            ButtonBackground = SystemColor(COLOR_BTNFACE),
        });
    }

    private static Color SystemColor(int index)
    {
        uint bgr = GetSysColor(index);
        return new((byte)bgr, (byte)(bgr >> 8), (byte)(bgr >> 16));
    }

    /// <summary><c>UISettings.TextScaleFactor</c>, 1 to 2.25, through hand-rolled COM as
    /// <see cref="WindowsDisplayInformation"/> is, and for its reasons. The IID and the slot are from
    /// <c>Windows.UI.winmd</c>. 1 where anything fails.</summary>
    private static float ReadTextScale()
    {
        const string name = "Windows.UI.ViewManagement.UISettings";
        nint className = 0, settings = 0, settings2 = 0;
        try
        {
            if (WindowsCreateString(name, name.Length, out className) < 0
                || RoActivateInstance(className, out settings) < 0) return 1f;
            var iid = IID_IUISettings2;
            if (((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(settings, 0))(settings, &iid, &settings2) < 0) return 1f;
            double scale;
            return ((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(settings2, SlotGetTextScaleFactor))(settings2, &scale) >= 0
                && scale > 0 ? (float)scale : 1f;
        }
        finally
        {
            if (settings2 != 0) Marshal.Release(settings2);
            if (settings != 0) Marshal.Release(settings);
            if (className != 0) WindowsDeleteString(className);
        }
    }

    private static nint Slot(nint com, int slot) => (*(nint**)com)[slot];

    // ──── Following ────

    /// <summary>The window the broadcasts reach; 0 before <see cref="Start"/>. For tests.</summary>
    internal nint Window => _window;

    public void Start()
    {
        if (_window != 0) return;
        _window = CreateWindowExW(0, "STATIC", null, WS_POPUP, 0, 0, 0, 0, 0, 0, 0, 0);
        if (_window == 0) return;
        _self = GCHandle.Alloc(this);
        if (!SetWindowSubclass(_window, &Proc, SubclassId, (nuint)GCHandle.ToIntPtr(_self))) Dispose();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint Proc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message is WM_SETTINGCHANGE or WM_SYSCOLORCHANGE or WM_THEMECHANGED
            && GCHandle.FromIntPtr((nint)data).Target is WindowsDesktopPreferences me)
            me.MarkStale();
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    internal void MarkStale()
    {
        _stale = true;
        changed();
    }

    public void Dispose()
    {
        if (_window == 0) return;
        RemoveWindowSubclass(_window, &Proc, SubclassId);
        DestroyWindow(_window);
        _window = 0;
        _self.Free();
    }

    // ──── Win32 ────

    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042, SPI_GETHIGHCONTRAST = 0x0042;
    private const uint HCF_HIGHCONTRASTON = 1;
    private const int COLOR_WINDOW = 5, COLOR_WINDOWTEXT = 8, COLOR_HIGHLIGHT = 13, COLOR_HIGHLIGHTTEXT = 14,
        COLOR_BTNFACE = 15, COLOR_GRAYTEXT = 17, COLOR_BTNTEXT = 18, COLOR_HOTLIGHT = 26;
    private const uint WM_SYSCOLORCHANGE = 0x0015, WM_SETTINGCHANGE = 0x001A, WM_THEMECHANGED = 0x031A;
    private const uint WS_POPUP = 0x80000000;
    private const nuint SubclassId = 0x48554C50; // "HULP"

    private static readonly Guid IID_IUISettings2 = new("BAD82401-2721-44F9-BB91-2BB228BE442F");
    private const int SlotGetTextScaleFactor = 6;

    [StructLayout(LayoutKind.Sequential)]
    private struct HIGHCONTRASTW
    {
        public uint cbSize;
        public uint dwFlags;
        public nint lpszDefaultScheme;
    }

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint action, uint param, void* value, uint update);

    [DllImport("user32", ExactSpelling = true)]
    private static extern uint GetSysColor(int index);

    [DllImport("user32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("comctl32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id, nuint data);

    [DllImport("comctl32", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(nint hwnd,
        delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> proc, nuint id);

    [DllImport("comctl32", ExactSpelling = true)]
    private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);

    [DllImport("combase", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string text, int length, out nint hstring);

    [DllImport("combase", ExactSpelling = true)]
    private static extern int WindowsDeleteString(nint hstring);

    [DllImport("combase", ExactSpelling = true)]
    private static extern int RoActivateInstance(nint className, out nint instance);
}
