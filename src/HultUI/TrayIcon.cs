using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Core.Threading;
using SkiaSharp;

namespace HultUI;

/// <summary>
/// The application's icon in the system's tray: the notification area of Windows' task bar, the status
/// icons of a Linux panel. It has a tooltip, a click and a menu, and stays until it is disposed or the
/// application ends.
/// </summary>
/// <remarks>
/// <para><b>Ask <see cref="IsSupported"/> before hiding the last window.</b> Where the desktop shows no
/// icons (GNOME without an extension, Android), an icon can be made and nothing appears, so nobody could
/// bring the window back.</para>
/// <para>The desktop draws the menu, and reads it to a screen reader as it does its own. The icon's name
/// there is <see cref="Tooltip"/>.</para>
/// </remarks>
/// <example>
/// <code>
/// using var app = new Application("Junction");
/// var window = app.PrimaryWindow;
/// using var tray = new TrayIcon(iconPath, "Junction")
/// {
///     Activated = window.Show,
///     Menu = () =>
///     [
///         new() { Label = "Open Junction", Action = window.Show },
///         ContextMenuItem.Separator(),
///         new() { Label = "Quit", Action = app.Quit },
///     ],
/// };
/// app.Run();
/// </code>
/// </example>
public sealed class TrayIcon : IDisposable
{
    private readonly Application _app;
    private readonly Source _source;
    private readonly ITrayIcon? _icon;
    private SKBitmap? _picture;
    private bool _disposed;
    private bool _asking;   // the app's menu function is running, inside the system's call

    /// <summary>
    /// Whether the desktop shows tray icons now. Always on Windows; on Linux while a panel takes them, which
    /// can change as the app runs: an icon made earlier appears when one starts to. False on Android, and
    /// before there is an <see cref="Application"/>.
    /// </summary>
    public static bool IsSupported => Application.ForCallingCode?.Platform is ITrayPlatform { IsTraySupported: true };

    /// <summary>Puts an icon in the tray.</summary>
    /// <param name="iconPath">The picture, as <see cref="Window.SetIcon"/> takes it (PNG and the like), square and
    /// at least 32 pixels: it is scaled to what the desktop shows. A file that is missing or cannot be read
    /// gives a plain icon.</param>
    /// <param name="tooltip">See <see cref="Tooltip"/>.</param>
    /// <exception cref="ArgumentException">The tooltip is empty.</exception>
    /// <exception cref="InvalidOperationException">There is no <see cref="Application"/> yet.</exception>
    public TrayIcon(string iconPath, string tooltip)
    {
        ArgumentNullException.ThrowIfNull(iconPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(tooltip);
        UIThread.VerifyAccess("TrayIcon");
        _app = Application.ForCallingCode ?? throw new InvalidOperationException("A TrayIcon needs an Application: make that first.");
        _tooltip = tooltip;
        _picture = Read(iconPath);
        _source = new Source(this);
        _icon = (_app.Platform as ITrayPlatform)?.CreateTrayIcon(_source);
        _app.TrayIcons.Add(this);
    }

    /// <summary>
    /// The text the desktop shows for the icon, and its name to a screen reader: the app's name, and what it
    /// has to say ("Junction, 3 changes"). Never empty. Windows shows the first 127 characters.
    /// </summary>
    /// <exception cref="ArgumentException">The value is empty.</exception>
    public string Tooltip
    {
        get => _tooltip;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            UIThread.VerifyAccess("TrayIcon.Tooltip");
            if (_tooltip == value) return;
            _tooltip = value;
            if (!_disposed) _icon?.TooltipChanged();
        }
    }
    private string _tooltip;

    /// <summary>
    /// The menu, asked for each time it opens, so it can say what is true now; null for none. Labels,
    /// separators, submenus, <see cref="ContextMenuItem.IsChecked"/> and <see cref="ContextMenuItem.IsDisabled"/>
    /// show; icons, glyphs, shortcut hints and the danger colour do not, as the desktop draws it. An item's
    /// action runs on the UI thread in the loop's next pass, and what it throws goes to
    /// <see cref="Application.UnhandledException"/>.
    /// </summary>
    /// <remarks>Put what <see cref="Activated"/> does in the menu too: some Linux desktops open the menu on any
    /// click. There it is also asked for once as the icon is made. Windows draws no frames of the app's
    /// windows, and runs nothing it posted, while the menu is open.</remarks>
    public Func<IReadOnlyList<ContextMenuItem>>? Menu
    {
        get => _menu;
        set
        {
            UIThread.VerifyAccess("TrayIcon.Menu");
            _menu = value;
            if (!_disposed) _icon?.MenuChanged();
        }
    }
    private Func<IReadOnlyList<ContextMenuItem>>? _menu;

    /// <summary>What a click on the icon does, or Enter with the keyboard on it: usually
    /// <see cref="Window.Show()"/>. Null: a click opens the menu. Runs as an item's action does.</summary>
    public Action? Activated { get; set; }

    /// <summary>Replaces the picture, as the constructor takes it.</summary>
    public void SetIcon(string iconPath)
    {
        ArgumentNullException.ThrowIfNull(iconPath);
        UIThread.VerifyAccess("TrayIcon.SetIcon");
        if (_disposed) return;
        _picture?.Dispose();
        _picture = Read(iconPath);
        _icon?.PictureChanged();
    }

    /// <summary>Takes the icon away. The application does it as it ends.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        UIThread.VerifyAccess("TrayIcon.Dispose");
        if (_asking)
        {
            _app.Post(Dispose);   // the system goes on with the icon when the function returns
            return;
        }
        _disposed = true;
        _app.TrayIcons.Remove(this);
        _icon?.Dispose();
        _picture?.Dispose();
    }

    private static SKBitmap? Read(string path) => File.Exists(path) ? SKBitmap.Decode(path) : null;

    /// <summary>What the platform asks and tells.</summary>
    private sealed class Source(TrayIcon tray) : ITrayIconSource
    {
        private IReadOnlyList<ContextMenuItem> _last = [];

        public string Tooltip => tray._tooltip;
        public bool HasActivated => tray.Activated is not null;
        public bool HasMenu => tray._menu is not null;

        public TrayPicture? Picture(int size)
        {
            if (tray._picture is not { Width: > 0, Height: > 0 } picture) return null;
            float scale = Math.Min((float)size / picture.Width, (float)size / picture.Height);
            int width = Math.Max(1, (int)MathF.Round(picture.Width * scale)), height = Math.Max(1, (int)MathF.Round(picture.Height * scale));
            using var fitted = picture.Resize(new SKImageInfo(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            if (fitted is null) return null;
            // In the middle of a square: Windows stretches an icon that is not one.
            var pixels = new byte[size * size * 4];
            int left = (size - width) / 2, top = (size - height) / 2;
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    var c = fitted.GetPixel(x, y);
                    int at = ((y + top) * size + x + left) * 4;
                    (pixels[at], pixels[at + 1], pixels[at + 2], pixels[at + 3]) = (c.Red, c.Green, c.Blue, c.Alpha);
                }
            return new TrayPicture(size, size, pixels);
        }

        public IReadOnlyList<ContextMenuItem> OpenMenu()
        {
            if (tray._menu is not { } menu) return _last = [];
            tray._asking = true;
            try
            {
                return _last = menu() ?? [];
            }
            catch (Exception e)
            {
                // Inside the system's call: told now, and the menu shows what it showed last.
                UnhandledExceptions.ReportOnly(e, UnhandledExceptionSource.EventHandler, "TrayIcon.Menu");
                return _last;
            }
            finally
            {
                tray._asking = false;
            }
        }

        public void Activate() => Run(tray.Activated);

        public void Press(ContextMenuItem item)
        {
            if (!item.IsDisabled && !item.IsSeparator && !item.HasChildren) Run(item.Action);
        }

        // Posted, not called: the platform is in the middle of its own event, and posted work is what the
        // loop batches, wakes for, and hands to Application.UnhandledException.
        private void Run(Action? action)
        {
            if (action is not null && !tray._disposed) tray._app.Post(action);
        }
    }
}
