using HultUI.Core.Localization;

namespace HultUI.WebView;

/// <summary>
/// The text a web view shows by itself: the dialogs a page opens, and why there is no page. English
/// here; a translation derives from this, overrides what it translates and is handed to
/// <see cref="Strings.Use"/> beside the one for <see cref="HultUIStrings"/>, whose "OK" and "Cancel" the
/// dialogs have. See docs/LOCALIZATION.md.
/// </summary>
/// <remarks>
/// The page's own text, the items of its menu and the engine's error pages are the engine's, in the
/// language it runs in.
/// </remarks>
public class WebViewStrings : StringTable
{
    private static WebViewStrings s_current = new();

    /// <summary>The table in use. Read it each time the text is shown, not once: the app may change it
    /// while it runs.</summary>
    public static WebViewStrings Current => Volatile.Read(ref s_current);

    /// <inheritdoc/>
    protected internal sealed override void Install() => Volatile.Write(ref s_current, this);

    // ── The dialogs a page opens ──

    /// <summary>Title of a page's message: the site it is from ("example.com").</summary>
    public virtual string SiteSays(string site) => $"{site} says";
    /// <summary>The same for a page without an address, such as one the app made.</summary>
    public virtual string PageSays => "This page says";
    /// <summary>Title of the question a page asks before it goes.</summary>
    public virtual string LeavePage => "Leave this page?";
    /// <summary>Its text, when the page gives none.</summary>
    public virtual string ChangesMayBeLost => "Changes you made may not be saved.";
    /// <summary>The button that leaves the page.</summary>
    public virtual string Leave => "Leave";
    /// <summary>The button that does not.</summary>
    public virtual string Stay => "Stay";

    // ── WebViewController.Error: why there is no page, for the app to show ──

    /// <summary>The engine cannot run here and gave no reason.</summary>
    public virtual string EngineNotAvailable(string engine) => $"{engine} is not available.";
    /// <summary>Windows, without the runtime pages need.</summary>
    public virtual string WebView2NotInstalled => "The Microsoft Edge WebView2 Runtime is not installed.";
    /// <summary>Windows, with a runtime from before what HultUI needs.</summary>
    public virtual string WebView2TooOld => "The installed WebView2 Runtime is too old for visual hosting.";
    /// <summary>Windows itself is too old.</summary>
    public virtual string WindowsTooOld => "WebView2 pages need Windows 10 version 1903 or later.";
    /// <summary>Linux, without the engine.</summary>
    public virtual string CefNotInstalled => "CEF (the Chromium Embedded Framework) is not installed. On Fedora: sudo dnf install cef";
    /// <summary>The browser behind every page ended.</summary>
    public virtual string BrowserExited => "The WebView2 browser process exited.";
    /// <summary>The page ended; it can be loaded again.</summary>
    public virtual string PageExited => "The page's process exited.";
    /// <summary>The page no longer answers; it can be loaded again.</summary>
    public virtual string PageNotResponding => "The page stopped responding.";
    /// <summary>Something ended the page; it can be loaded again.</summary>
    public virtual string PageKilled => "The page's process was killed.";
    /// <summary>The page crashed; it can be loaded again.</summary>
    public virtual string PageCrashed => "The page's process crashed.";
    /// <summary>The page used more memory than there is; it can be loaded again.</summary>
    public virtual string PageOutOfMemory => "The page's process ran out of memory.";
    /// <summary>The page could not start; it can be loaded again.</summary>
    public virtual string PageNotStarted => "The page's process could not be started.";
}
