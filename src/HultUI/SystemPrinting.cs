using HultUI.Core.Platform;
using HultUI.Core.Printing;
using HultUI.Platform.SDL3;

namespace HultUI;

/// <summary>Picks the system's print dialog for a window.</summary>
internal static class SystemPrinting
{
    /// <summary>Android's, whose package targets net11.0-android and sets this as it starts. Null everywhere else.</summary>
    internal static Func<IPlatformWindow, IPrinting?>? Platform;

    public static IPrinting? For(IPlatformWindow window)
    {
        if (window is IPrintingWindow own) return own.Printing;
        if (Platform?.Invoke(window) is { } platform) return platform;
        if (OperatingSystem.IsWindows() && window is IWin32WindowHandle native) return new WindowsPrinting(native);
        if (OperatingSystem.IsLinux() && window is SDL3Window desktop) return new LinuxPrinting(desktop.PortalHandle);
        return null;
    }
}
