using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HultUI.Core.Elements;
using HultUI.Core.Platform;
using SDL;
using static SDL.SDL3;

namespace HultUI.Platform.SDL3;

/// <summary>
/// One icon in the tray, over SDL's (docs/design/DESKTOP-INTEGRATION.md §4). SDL's is made in the pump
/// after it was asked for, so that a Linux panel, which reads an icon as it registers, finds it whole.
/// </summary>
internal sealed unsafe class SdlTray : ITrayIcon
{
    private readonly SdlWindowingPlatform _platform;
    private readonly ITrayIconSource _source;
    private GCHandle _self;
    private SDL_Tray* _tray;
    private SDL_TrayMenu* _menu;
    private List<Row> _rows = [];
    private int _pictureSize;
    private volatile bool _due = true;   // SDL's icon is to be made. A worker sets it too (TryAgain)
    private int _failed;   // how often SDL made none for this panel

    // Each comes after the panel has answered us, so a busy one uses up few. What still fails then is something else.
    private const int MostTries = 6;

    /// <summary>An entry of SDL's menu, and the item it shows now.</summary>
    private sealed class Row
    {
        public SDL_TrayEntry* Entry;
        public byte* Label;   // SDL's D-Bus menu keeps the pointer, not the text
        public required ContextMenuItem Item;
        public List<Row> Children = [];
    }

    public SdlTray(SdlWindowingPlatform platform, ITrayIconSource source)
    {
        _platform = platform;
        _source = source;
        _self = GCHandle.Alloc(this);
    }

    /// <summary>Makes SDL's icon when it is due. From the pump, while something would show it.</summary>
    public void Update()
    {
        if (!_due) return;
        _due = false;
        if (_tray != null) return;   // the panel changed, and got its icon, before it answered TryAgain
        SDL3Window.EnsureSDLInitialized();
        var props = SDL_CreateProperties();
        var icon = Picture();
        Set(props, SDL_PROP_TRAY_CREATE_ICON_POINTER, (nint)icon);
        Set(props, SDL_PROP_TRAY_CREATE_USERDATA_POINTER, GCHandle.ToIntPtr(_self));
        Set(props, SDL_PROP_TRAY_CREATE_LEFTCLICK_CALLBACK_POINTER, (nint)(delegate* unmanaged[Cdecl]<nint, SDL_Tray*, SDLBool>)&Clicked);
        Set(props, SDL_PROP_TRAY_CREATE_RIGHTCLICK_CALLBACK_POINTER, (nint)(delegate* unmanaged[Cdecl]<nint, SDL_Tray*, SDLBool>)&MenuOpens);
        // Never without: SDL's D-Bus tray ends the process when the panel asks for one it does not have.
        fixed (byte* name = SDL_PROP_TRAY_CREATE_TOOLTIP_STRING)
        fixed (byte* text = SDL3Window.MarshalUtf8(_source.Tooltip))
            SDL_SetStringProperty(props, name, text);
        _tray = SDL_CreateTrayWithProperties(props);
        SDL_DestroyProperties(props);
        SDL_DestroySurface(icon);
        if (_tray == null) TryAgain();
        // A Linux panel shows the menu it was told of. Windows asks for it as it opens.
        if (_tray != null && OperatingSystem.IsLinux() && _source.HasMenu) Fill();
    }

    /// <summary>SDL made no icon. On Linux it asks the panel for itself, and one that takes longer than 300 ms, as while
    /// the desktop starts, is no panel to it. Without this the icon never came.</summary>
    private void TryAgain()
    {
        if (!OperatingSystem.IsLinux() || _failed == MostTries) return;
        _platform.WhenTrayPanelAnswers(TimeSpan.FromMilliseconds(250 << _failed++), () => _due = true);
    }

    /// <summary>The Linux panel came, went or was replaced. SDL tells only the one that was there.</summary>
    public void PanelChanged()
    {
        _failed = 0;
        Destroy();
        _due = true;
    }

    /// <summary>The displays changed, and the tray's icons may have another size.</summary>
    public void DisplaysChanged()
    {
        if (_tray != null && PictureSize() != _pictureSize) PictureChanged();
    }

    public void TooltipChanged()
    {
        if (_tray == null) return;
        fixed (byte* text = SDL3Window.MarshalUtf8(_source.Tooltip)) SDL_SetTrayTooltip(_tray, text);
    }

    public void PictureChanged()
    {
        if (_tray == null) return;
        var icon = Picture();
        SDL_SetTrayIcon(_tray, icon);
        SDL_DestroySurface(icon);
    }

    public void MenuChanged()
    {
        if (_tray != null && OperatingSystem.IsLinux()) Fill();
    }

    public void Dispose()
    {
        _platform.Remove(this);
        Destroy();
        _self.Free();
    }

    private void Destroy()
    {
        if (_tray != null) SDL_DestroyTray(_tray);
        _tray = null;
        _menu = null;
        Free(_rows);
        _rows = [];
    }

    private static void Set(SDL_PropertiesID props, ReadOnlySpan<byte> name, nint value)
    {
        fixed (byte* n = name) SDL_SetPointerProperty(props, n, value);
    }

    // ──── The picture ────

    private static int PictureSize() => OperatingSystem.IsWindows() ? WindowsPlacement.TrayIconSize() : 64;

    /// <summary>Null on Windows for no picture: SDL shows the program's own icon. Its Linux tray has to have one.</summary>
    private SDL_Surface* Picture()
    {
        int size = _pictureSize = PictureSize();
        if (_source.Picture(size) is not { } picture)
        {
            if (OperatingSystem.IsWindows()) return null;
            var plain = new byte[size * size * 4];
            for (int y = size / 8; y < size - size / 8; y++)
                for (int x = size / 8; x < size - size / 8; x++)
                    plain.AsSpan((y * size + x) * 4, 4).Fill(0x80);
            for (int i = 3; i < plain.Length; i += 4) if (plain[i] != 0) plain[i] = 0xFF;
            picture = new TrayPicture(size, size, plain);
        }
        var format = BitConverter.IsLittleEndian ? SDL_PixelFormat.SDL_PIXELFORMAT_ABGR8888 : SDL_PixelFormat.SDL_PIXELFORMAT_RGBA8888;
        fixed (byte* pixels = picture.Pixels)
        {
            var borrowed = SDL_CreateSurfaceFrom(picture.Width, picture.Height, format, (nint)pixels, picture.Width * 4);
            var own = SDL_DuplicateSurface(borrowed);
            SDL_DestroySurface(borrowed);
            return own;
        }
    }

    // ──── The menu ────

    /// <summary>Gives SDL's menu the app's items as they are now, and says whether there are any.</summary>
    private bool Fill()
    {
        var items = _source.OpenMenu();
        if (SameShape(_rows, items)) Refresh(_rows, items);
        else
        {
            if (_menu == null) _menu = SDL_CreateTrayMenu(_tray);
            // The new ones first: emptied in between, a Linux panel takes the menu for gone.
            var old = _rows;
            _rows = Append(_menu, items);
            foreach (var row in old) SDL_RemoveTrayEntry(row.Entry);
            Free(old);
        }
        return _rows.Count > 0;
    }

    private static bool SameShape(List<Row> rows, IReadOnlyList<ContextMenuItem> items)
    {
        if (rows.Count != items.Count) return false;
        for (int i = 0; i < rows.Count; i++)
        {
            var (was, now) = (rows[i].Item, items[i]);
            if (was.IsSeparator != now.IsSeparator || was.HasChildren != now.HasChildren
                || was.IsChecked.HasValue != now.IsChecked.HasValue) return false;
            if (now.HasChildren && !SameShape(rows[i].Children, now.Children!)) return false;
        }
        return true;
    }

    /// <summary>Only what differs: each change is a signal to a Linux panel, which may answer it by asking
    /// for the menu again.</summary>
    private static void Refresh(List<Row> rows, IReadOnlyList<ContextMenuItem> items)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var (row, item) = (rows[i], items[i]);
            if (!item.IsSeparator)
            {
                if (Text(item) != Text(row.Item))
                {
                    var before = row.Label;
                    row.Label = (byte*)Marshal.StringToCoTaskMemUTF8(Text(item));
                    SDL_SetTrayEntryLabel(row.Entry, row.Label);
                    Marshal.FreeCoTaskMem((nint)before);
                }
                if (item.IsDisabled != row.Item.IsDisabled) SDL_SetTrayEntryEnabled(row.Entry, !item.IsDisabled);
                // SDL turned a box it was pressed on over by itself.
                if (item.IsChecked is { } on && on != (bool)SDL_GetTrayEntryChecked(row.Entry)) SDL_SetTrayEntryChecked(row.Entry, on);
                if (item.HasChildren) Refresh(row.Children, item.Children!);
            }
            row.Item = item;
        }
    }

    private List<Row> Append(SDL_TrayMenu* menu, IReadOnlyList<ContextMenuItem> items)
    {
        var rows = new List<Row>(items.Count);
        foreach (var item in items)
        {
            var row = new Row { Item = item };
            if (item.IsSeparator)
            {
                row.Entry = SDL_InsertTrayEntryAt(menu, -1, (byte*)null, 0);
                rows.Add(row);
                continue;
            }
            row.Label = (byte*)Marshal.StringToCoTaskMemUTF8(Text(item));
            row.Entry = SDL_InsertTrayEntryAt(menu, -1, row.Label,
                item.HasChildren ? SDL_TrayEntryFlags.SDL_TRAYENTRY_SUBMENU
                : item.IsChecked.HasValue ? SDL_TrayEntryFlags.SDL_TRAYENTRY_CHECKBOX
                : SDL_TrayEntryFlags.SDL_TRAYENTRY_BUTTON);
            // Set after: SDL's D-Bus menu leaves them out of the flags an entry is made with.
            if (item.IsDisabled) SDL_SetTrayEntryEnabled(row.Entry, false);
            if (item.IsChecked == true) SDL_SetTrayEntryChecked(row.Entry, true);
            if (item.HasChildren) row.Children = Append(SDL_CreateTraySubmenu(row.Entry), item.Children!);
            else SDL_SetTrayEntryCallback(row.Entry, &Pressed, GCHandle.ToIntPtr(_self));
            rows.Add(row);
        }
        return rows;
    }

    /// <summary>SDL writes an ampersand as Windows wants it, and leaves a D-Bus menu's underscore, which
    /// marks a letter there, to the app.</summary>
    private static string Text(ContextMenuItem item) =>
        OperatingSystem.IsLinux() ? item.DisplayLabel.Replace("_", "__", StringComparison.Ordinal) : item.DisplayLabel;

    private static void Free(List<Row> rows)
    {
        foreach (var row in rows)
        {
            Marshal.FreeCoTaskMem((nint)row.Label);
            Free(row.Children);
        }
    }

    private static Row? Find(List<Row> rows, SDL_TrayEntry* entry)
    {
        foreach (var row in rows)
            if (row.Entry == entry) return row;
            else if (Find(row.Children, entry) is { } found) return found;
        return null;
    }

    // ──── What SDL tells, on the UI thread, from inside its pump. The source's members do not throw. ────

    private static SdlTray From(nint data) => (SdlTray)GCHandle.FromIntPtr(data).Target!;

    /// <returns>Whether SDL is to open the menu.</returns>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool Clicked(nint data, SDL_Tray* tray)
    {
        var me = From(data);
        if (!me._source.HasActivated) return me.Fill();
        me._source.Activate();
        return false;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool MenuOpens(nint data, SDL_Tray* tray) => From(data).Fill();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Pressed(nint data, SDL_TrayEntry* entry)
    {
        var me = From(data);
        if (Find(me._rows, entry) is { } row) me._source.Press(row.Item);
    }
}
