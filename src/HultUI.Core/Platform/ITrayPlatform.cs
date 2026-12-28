using HultUI.Core.Elements;

namespace HultUI.Core.Platform;

/// <summary>
/// A windowing platform that can put icons in the system's tray (docs/design/DESKTOP-INTEGRATION.md §4).
/// HultUI's <c>TrayIcon</c> is the app's side of it.
/// </summary>
internal interface ITrayPlatform
{
    /// <summary>Whether an icon would show now. On Linux it can change while the app runs.</summary>
    bool IsTraySupported { get; }

    /// <summary>Puts the icon up, or, where nothing would show it, waits for a desktop that does. On the UI
    /// thread, as every member of what it returns.</summary>
    ITrayIcon CreateTrayIcon(ITrayIconSource source);
}

/// <summary>An icon in the tray, until it is disposed.</summary>
internal interface ITrayIcon : IDisposable
{
    void TooltipChanged();
    void PictureChanged();
    void MenuChanged();
}

/// <summary>What the app gives a tray icon, and what a platform tells it. Called on the UI thread; none of
/// it throws, since the platform calls it from inside the system's own calls.</summary>
internal interface ITrayIconSource
{
    /// <summary>Never empty.</summary>
    string Tooltip { get; }

    /// <summary>The picture, fitted in a square of <paramref name="size"/> pixels; null when the app gave
    /// none that can be read, for the platform's own.</summary>
    TrayPicture? Picture(int size);

    /// <summary>Whether a click does something of its own; otherwise it opens the menu where the
    /// platform can.</summary>
    bool HasActivated { get; }
    bool HasMenu { get; }

    /// <summary>The menu's items now, asked for as it opens.</summary>
    IReadOnlyList<ContextMenuItem> OpenMenu();

    void Activate();
    void Press(ContextMenuItem item);
}

/// <summary>A picture as byte-order RGBA, not premultiplied.</summary>
internal sealed record TrayPicture(int Width, int Height, byte[] Pixels);
