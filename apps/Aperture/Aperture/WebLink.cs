using System.Diagnostics;
using HultUI.Core.Platform;

namespace Aperture;

/// <summary>Opens a web page in the user's browser: an item's page on IMDb or TMDB.</summary>
internal static class WebLink
{
    /// <summary>What opens it: the desktop's browser, or what Android's activity puts here. Null when it
    /// was handed over, else why not. Tests put their own here, and nothing starts.</summary>
    internal static Func<Uri, string?, string?> Opener { get; set; } = OnDesktop;

    /// <summary>Opens <paramref name="url"/>; null when a browser was asked, else why not in words.</summary>
    /// <param name="activationToken">The window's (<c>Window.RequestActivationToken</c>), so the browser
    /// comes to the front on Wayland.</param>
    public static string? Open(Uri url, string? activationToken) =>
        // Only ever a web address: the shell would start a program as gladly as it opens a page.
        url is { IsAbsoluteUri: true, Scheme: "http" or "https" } ? Opener(url, activationToken) : "Not a web address";

    private static string? OnDesktop(Uri url, string? activationToken)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            else if (OperatingSystem.IsMacOS())
                Process.Start("open", [url.AbsoluteUri])?.Dispose();
            else
                return DesktopOpen.Open(url.AbsoluteUri, activationToken);
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException
                                       or PlatformNotSupportedException)
        {
            return ex.Message;
        }
    }
}
