using HultUI.Core.Elements;
using HultUI.Core.Platform;
using HultUI.Core.Primitives;

namespace VesperCommander;

/// <summary>
/// Vesper's own context menu, where there is no Windows shell to lend one: the menu key, or a
/// right-hold on a row. It offers what a file manager's menu does — open, open with any program
/// installed for the file's type, the clipboard, copy, move, rename, delete, pack and
/// Properties — each the same command its key runs, aimed at what the menu was opened on.
/// </summary>
public partial class CommanderApp
{
    /// <summary>Whether the menu is Vesper's (everywhere but Windows, where it is the shell's).</summary>
    private static bool OwnContextMenu => !ShellContextMenu.IsSupported;

    /// <summary>What a command run from the menu acts on, while it runs: the rows the menu was
    /// opened for. <see cref="OperationTargets"/> answers with them, so F5's code copies the one
    /// row a right-hold named even when other rows are marked.</summary>
    private (char Side, IReadOnlyList<FileEntry> Items)? _menuTargets;

    /// <summary>The programs the last menu offered, for tests: the menu builds them once per open.</summary>
    internal IReadOnlyList<DesktopEntry>? LastOpenWith { get; private set; }

    /// <summary>Starts a program that opens files; replaced by tests, which start nothing.
    /// Answers null when it started, else why not.</summary>
    internal Func<DesktopEntry, IReadOnlyList<string>, string?, string?> LaunchApp { get; set; } =
        (app, paths, token) => app.Launch(paths, token);

    /// <summary>The desktop's programs, or null where there are none to offer; tests set their own.</summary>
    internal Func<DesktopApps?> DesktopAppsSource { get; set; } = () => DesktopApps.Current;

    private void ShowOwnContextMenu(char side, float x, float y, FileEntry? anchor, bool fromKeyboard)
    {
        var items = anchor is null ? OperationTargets(side) : ContextTargets(side, anchor);
        if (items.Count == 0) return;      // an empty folder, or the cursor on ".."
        _active = side;
        _window.OpenMenu(FileMenu(side, items), new Point(x, y),
            new MenuRequest { HighlightFirst = fromKeyboard });
        MarkDirty();
    }

    /// <summary>The menu for <paramref name="items"/> in <paramref name="side"/>'s pane.</summary>
    internal IReadOnlyList<ContextMenuItem> FileMenu(char side, IReadOnlyList<FileEntry> items)
    {
        var single = items.Count == 1 ? items[0] : null;
        bool archived = InArchive(side);     // members, which have no file of their own to hand a program
        var menu = new List<ContextMenuItem>();

        void Run(Action act) => OnMenuTargets(side, items, act);
        // Rename and Extract act on the cursor row, so the cursor goes to the row first.
        void RunOnRow(FileEntry e, Action act) => OnMenuTargets(side, items, () => { CursorTo(side, e); act(); });

        if (single is not null)
            menu.Add(new() { Label = "&Open", UseMnemonic = true, ShortcutHint = "Enter", Action = () => Run(() => OpenEntry(side, single)) });
        if (!archived && OpenWithItem(items) is { } openWith) menu.Add(openWith);
        if (single is { IsDir: true } && !archived)
            menu.Add(new() { Label = "Open t&erminal here", UseMnemonic = true, Action = () => OpenTerminalIn(single.FullPath) });

        menu.Add(ContextMenuItem.Separator());
        menu.Add(new() { Label = "Cu&t", UseMnemonic = true, ShortcutHint = "Ctrl+X", Action = () => Run(() => CopyToClipboard(cut: true)) });
        menu.Add(new() { Label = "&Copy", UseMnemonic = true, ShortcutHint = "Ctrl+C", Icon = MenuIcon(Glyphs.Copy), Action = () => Run(() => CopyToClipboard(cut: false)) });
        menu.Add(new() { Label = "Copy p&ath", UseMnemonic = true, Action = () => CopyPaths(items) });

        menu.Add(ContextMenuItem.Separator());
        menu.Add(new() { Label = "Cop&y to…", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Copy), Action = () => Run(StartCopy) });
        menu.Add(new() { Label = "&Move to…", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Move), Action = () => Run(StartMove) });
        if (single is not null)
            menu.Add(new() { Label = "&Rename…", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Rename), Icon = MenuIcon(Glyphs.Rename), Action = () => RunOnRow(single, () => OpenRenamePrompt(side)) });
        menu.Add(new() { Label = "&Delete", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Delete), IsDanger = true, Action = () => Run(StartDelete) });

        menu.Add(ContextMenuItem.Separator());
        if (!archived)
            menu.Add(new() { Label = "&Pack…", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Pack), Icon = MenuIcon(Glyphs.Pack), Action = () => Run(OpenPack) });
        if (single is { IsDir: false } && !archived && ArchiveVfs.IsArchiveFile(single.FullPath))
            menu.Add(new() { Label = "E&xtract to other pane", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Extract), Action = () => RunOnRow(single, ExtractCursorArchive) });
        menu.Add(new() { Label = "Propert&ies", UseMnemonic = true, ShortcutHint = KeyHint(Cmd.Properties), Action = () => Run(() => ShowProperties(side)) });
        return menu;
    }

    /// <summary>"Open with" and the programs for these files, the one that opens them when nothing
    /// else is said first and set apart. Null where the desktop has no programs to offer; a dimmed
    /// item when it has none for these files, so the menu says so rather than leaving a gap.</summary>
    private ContextMenuItem? OpenWithItem(IReadOnlyList<FileEntry> items)
    {
        LastOpenWith = null;
        if (DesktopAppsSource() is not { } desktop) return null;
        var paths = items.Select(e => e.FullPath).ToList();
        var apps = desktop.ForFiles(paths);
        LastOpenWith = apps;
        if (apps.Count == 0)
            return new() { Label = "Open with", IsDisabled = true };

        var children = new List<ContextMenuItem>();
        for (int i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            children.Add(new() { Label = app.Name, Action = () => OpenWith(app, paths) });
            if (i == 0 && apps.Count > 1) children.Add(ContextMenuItem.Separator());
        }
        return new() { Label = "Open &with", UseMnemonic = true, Children = children };
    }

    private void OpenWith(DesktopEntry app, IReadOnlyList<string> paths)
    {
        // Asked in the handler of the click or key that chose the program, as a token must be.
        var token = _window.RequestActivationToken(app.AppId);
        if (LaunchApp(app, paths, token) is { } failed) Notice(failed);
    }

    private void OpenTerminalIn(string dir)
    {
        if (FileOps.OpenTerminal(_settings.Terminal, dir) is { } failed) Notice(failed);
    }

    /// <summary>The items' full paths on the clipboard as text, one a line.</summary>
    private void CopyPaths(IReadOnlyList<FileEntry> items)
    {
        try { _window.Clipboard.SetText(string.Join("\n", items.Select(e => e.FullPath))); }
        catch { /* clipboard busy — ignore */ }
    }

    private void OnMenuTargets(char side, IReadOnlyList<FileEntry> items, Action act)
    {
        _active = side;
        _menuTargets = (side, items);
        try { act(); }
        finally { _menuTargets = null; }
        MarkDirty();
    }

    private void CursorTo(char side, FileEntry e)
    {
        int idx = IndexOfPath(Rows(side), e.FullPath);
        if (idx >= 0) SetCursor(side, idx);
    }
}
