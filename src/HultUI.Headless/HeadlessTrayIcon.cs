using HultUI.Core.Elements;
using HultUI.Core.Platform;

namespace HultUI.Headless;

/// <summary>
/// An icon the app put in the simulated tray (<see cref="HeadlessSession.TrayIcons"/>): what it shows, and
/// the person's clicks and presses. What those run is posted, as on a real desktop, so it has happened
/// after the next <see cref="HeadlessSession.PumpFrame()"/>.
/// </summary>
public sealed class HeadlessTrayIcon : ITrayIcon
{
    private readonly ITrayIconSource _source;
    private readonly HeadlessWindowingPlatform _platform;

    internal HeadlessTrayIcon(HeadlessWindowingPlatform platform, ITrayIconSource source) => (_platform, _source) = (platform, source);

    /// <summary>The text the icon shows, and its name to a screen reader.</summary>
    public string Tooltip => _source.Tooltip;

    /// <summary>The app's picture at a size, as a platform asks for it; null when it could not be read.</summary>
    internal TrayPicture? Picture(int size) => _source.Picture(size);

    /// <summary>How many times the app changed the picture.</summary>
    internal int PictureChanges { get; private set; }

    /// <summary>Opens the menu, which asks the app for it, and gives its items; empty for no menu.</summary>
    public IReadOnlyList<ContextMenuItem> OpenMenu() => _source.OpenMenu();

    /// <summary>The person clicks the icon: runs <see cref="TrayIcon.Activated"/>. Without one a click
    /// opens the menu, which is for <see cref="OpenMenu"/> and <see cref="Press"/>.</summary>
    /// <exception cref="InvalidOperationException">The icon has no <see cref="TrayIcon.Activated"/>.</exception>
    public void Click()
    {
        if (!_source.HasActivated) throw new InvalidOperationException($"A click on \"{Tooltip}\" does nothing of its own: it has no Activated.");
        _source.Activate();
    }

    /// <summary>The person opens the menu and presses an item: <c>Press("Quit")</c>, or for one in a submenu
    /// <c>Press("Pause", "One hour")</c>. Labels are as shown, without a mnemonic's marker.</summary>
    /// <exception cref="InvalidOperationException">There is no such item, or it is disabled or a submenu.</exception>
    public void Press(params ReadOnlySpan<string> path)
    {
        if (path.IsEmpty) throw new ArgumentException("Which item?", nameof(path));
        var items = OpenMenu();
        ContextMenuItem? item = null;
        foreach (var label in path)
        {
            item = items.FirstOrDefault(i => !i.IsSeparator && i.DisplayLabel == label)
                ?? throw new InvalidOperationException($"\"{Tooltip}\" has no item \"{label}\"; it has: {string.Join(", ", items.Where(i => !i.IsSeparator).Select(i => i.DisplayLabel))}.");
            if (item.IsDisabled) throw new InvalidOperationException($"\"{label}\" is disabled.");
            items = item.Children ?? [];
        }
        if (item!.HasChildren) throw new InvalidOperationException($"\"{item.DisplayLabel}\" is a submenu.");
        _source.Press(item);
    }

    void ITrayIcon.TooltipChanged() { }
    void ITrayIcon.PictureChanged() => PictureChanges++;
    void ITrayIcon.MenuChanged() { }
    void IDisposable.Dispose() => _platform.Remove(this);
}
