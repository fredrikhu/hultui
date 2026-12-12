using System.IO;
using System.IO.Compression;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// Vesper's own context menu, where there is no Windows shell to lend one: the menu key and the
/// right-hold open it, its commands are the ones their keys run, aimed at what the menu was opened
/// on, and "Open with" offers the desktop's programs for the files and starts the chosen one.
/// </summary>
public class FileMenuTests
{
    [NotWindowsFact("Vesper's own context menu")]
    public void TheMenuKeyOpensVespersMenuForTheCursorRow()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("notes.txt", "x");
        t.Open();
        t.App.DesktopAppsSource = () => null;
        t.PutCursorOn('L', "notes.txt");

        t.Press(KeyCode.Menu);

        var names = MenuItems(t).Select(n => n.Name).ToList();
        Assert.Equal(
            ["Open, Enter", "Cut, Ctrl+X", "Copy, Ctrl+C", "Copy path", "Copy to…, F5", "Move to…, F6",
             "Rename…, Shift+F6", "Delete, F8", "Pack…, Alt+F5", "Properties, Alt+Enter"],
            names);
        Assert.Null(t.Field<string?>("_notice"));
    }

    [NotWindowsFact("Vesper's own context menu")]
    public void AFolderOffersATerminal_AnArchiveExtraction_AndSeveralRowsNoOpenOrRename()
    {
        using var t = new DiffViewTests.Fixture();
        Directory.CreateDirectory(Path.Combine(t.Left, "src"));
        Zip(Path.Combine(t.Left, "bundle.zip"));
        t.WriteLeft("a.txt", "a");
        t.Open();
        t.App.DesktopAppsSource = () => null;

        Assert.Contains("Open terminal here", Labels(t, "src"));
        Assert.Contains("Extract to other pane", Labels(t, "bundle.zip"));
        Assert.DoesNotContain("Open terminal here", Labels(t, "a.txt"));

        var both = Labels(t, "a.txt", "src");
        Assert.DoesNotContain("Open", both);
        Assert.DoesNotContain("Rename…", both);
        Assert.Contains("Delete", both);
    }

    /// <summary>A right-hold names one row even when others are marked, and the menu's commands are
    /// F5's and the clipboard's: they must act on that row, not on the marks they would read.</summary>
    [NotWindowsFact("Vesper's own context menu")]
    public void AMenuOnAnUnmarkedRowActsOnThatRow_NotOnTheMarks()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", "a");
        t.WriteLeft("b.txt", "b");
        t.Open();
        t.App.DesktopAppsSource = () => null;
        t.Mark('L', "a.txt");
        t.Session.PumpFrame();
        var b = t.Rows('L').First(r => r.Name == "b.txt");

        Choose(t.App.FileMenu('L', [b]), "Copy path");
        Assert.Equal(b.FullPath, t.Clipboard);

        Choose(t.App.FileMenu('L', [b]), "Copy to…");
        t.Session.PumpFrame();
        Assert.Equal("Copy \"b.txt\"", PromptTitle(t));
        // And the marks are as they were: the menu borrowed the row, it didn't re-mark.
        Assert.Equal(["a.txt"], t.MarkNames('L'));
    }

    [LinuxFact("the freedesktop.org desktop's programs")]
    public void OpenWithOffersTheDesktopsProgramsForTheFile_AndStartsTheChosenOne()
    {
        using var xdg = new FakeDesktop();
        xdg.App("org.kde.kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\n");
        xdg.App("nvim.desktop", "Name=Neovim\nExec=nvim %F\nMimeType=text/plain;\nTerminal=true\n");
        xdg.App("gimp.desktop", "Name=GIMP\nExec=gimp %U\nMimeType=image/png;\n");
        xdg.Defaults("text/plain=nvim.desktop");

        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("notes.txt", "x");
        t.Open();
        var launched = new List<(string App, string[] Paths, string? Token)>();
        t.App.DesktopAppsSource = () => xdg.Load();
        t.App.LaunchApp = (app, paths, token) => { launched.Add((app.Id, paths.ToArray(), token)); return null; };
        t.PutCursorOn('L', "notes.txt");

        t.Press(KeyCode.Menu);
        Click(t, "Open with");

        // The default first and set apart; GIMP doesn't open text.
        Assert.Equal(["nvim.desktop", "org.kde.kate.desktop"], t.App.LastOpenWith!.Select(a => a.Id));
        Assert.Contains("Neovim", MenuItems(t).Select(n => n.Name));
        Click(t, "Kate");

        var (id, files, token) = Assert.Single(launched);
        Assert.Equal("org.kde.kate.desktop", id);
        Assert.Equal([Path.Combine(t.Left, "notes.txt")], files);
        // A token made from the click, for Kate by its app id, so its window can come forward.
        Assert.NotNull(token);
        Assert.Equal("org.kde.kate", t.Session.Window.ActivationTokenRequests.Last());
        Assert.Empty(t.Session.Window.OverlayContents);
    }

    [LinuxFact("the freedesktop.org desktop's programs")]
    public void FilesNoProgramOpensTogetherDimOpenWith_AndAFailedStartIsANotice()
    {
        using var xdg = new FakeDesktop();
        xdg.App("viewer.desktop", "Name=Viewer\nExec=viewer %F\nMimeType=image/png;\n");
        xdg.App("kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\n");

        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.png", "x");
        t.WriteLeft("b.txt", "x");
        t.Open();
        t.App.DesktopAppsSource = () => xdg.Load();
        t.App.LaunchApp = (app, _, _) => $"Couldn't start {app.Name}: no such file";
        var rows = t.Rows('L').Where(r => r.Name is "a.png" or "b.txt").ToList();

        var openWith = t.App.FileMenu('L', rows).Single(i => i.DisplayLabel == "Open with");
        Assert.True(openWith.IsDisabled);
        Assert.False(openWith.HasChildren);

        var png = rows.Where(r => r.Name == "a.png").ToList();
        var viewer = t.App.FileMenu('L', png).Single(i => i.DisplayLabel == "Open with").Children!.Single();
        viewer.Action!();
        Assert.Equal("Couldn't start Viewer: no such file", t.Field<string?>("_notice"));
    }

    /// <summary>Enter opens a file in the desktop's program for it, started by Vesper with a token
    /// made from the key, so that on Wayland its window comes to the front; a start that fails says so.</summary>
    [LinuxFact("the freedesktop.org desktop's programs")]
    public void EnterOpensTheFileWithAnActivationToken_AndAFailureIsANotice()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("notes.txt", "x");
        t.Open();
        var opened = new List<(string Path, string? Token)>();
        var before = FileOps.OpenOnDesktop;
        try
        {
            FileOps.OpenOnDesktop = (path, token) => { opened.Add((path, token)); return opened.Count > 1 ? "Couldn't start Kate: gone" : null; };
            t.PutCursorOn('L', "notes.txt");

            t.Press(KeyCode.Enter);
            Assert.Equal([(Path.Combine(t.Left, "notes.txt"), "headless-activation-1")], opened);
            Assert.Null(t.Field<string?>("_notice"));

            t.Press(KeyCode.Enter);
            Assert.Equal("headless-activation-2", opened[1].Token);
            Assert.Equal("Couldn't start Kate: gone", t.Field<string?>("_notice"));
        }
        finally { FileOps.OpenOnDesktop = before; }
    }

    [NotWindowsFact("Vesper's own context menu")]
    public void InsideAnArchive_NothingIsOfferedThatNeedsARealFile()
    {
        using var xdg = new FakeDesktop();
        xdg.App("kate.desktop", "Name=Kate\nExec=kate %U\nMimeType=text/plain;\n");
        using var t = new DiffViewTests.Fixture();
        Zip(Path.Combine(t.Left, "assets.zip"));
        t.Open();
        t.App.DesktopAppsSource = () => xdg.Load();
        t.PutCursorOn('L', "assets.zip");
        t.Press(KeyCode.Enter);
        t.Session.PumpUntil(() => t.Rows('L').Any(r => r.Name == "readme.txt"));

        var labels = Labels(t, "readme.txt");

        Assert.DoesNotContain("Open with", labels);
        Assert.DoesNotContain("Pack…", labels);
        Assert.Contains("Copy to…", labels);
    }

    // ── helpers ──────────────────────────────────────────────────────────

    private static List<string> Labels(DiffViewTests.Fixture t, params string[] names) =>
        t.App.FileMenu('L', t.Rows('L').Where(r => names.Contains(r.Name)).ToList())
            .Where(i => !i.IsSeparator).Select(i => i.DisplayLabel).ToList();

    private static void Choose(IReadOnlyList<ContextMenuItem> menu, string label) =>
        menu.Single(i => i.DisplayLabel == label).Action!();

    private static string? PromptTitle(DiffViewTests.Fixture t)
    {
        var prompt = t.Field<object?>("_namePrompt");
        return prompt?.GetType().GetProperty("Title")!.GetValue(prompt) as string;
    }

    private static List<AccessibilityNode> MenuItems(DiffViewTests.Fixture t)
    {
        t.Session.PumpFrames(2);
        return Walk(t.Session.Window.AccessibilityTree).Where(n => n.Role == AccessibilityRole.MenuItem).ToList();
    }

    private static void Click(DiffViewTests.Fixture t, string item)
    {
        var node = MenuItems(t).FirstOrDefault(n => n.Name?.Split(", ")[0] == item);
        Assert.True(node is not null, $"no menu item {item}: {string.Join(" | ", MenuItems(t).Select(n => n.Name))}");
        var r = node.BoundingRect;
        t.Session.Window.Click(r.X + r.Width / 2f, r.Y + r.Height / 2f);
        t.Session.PumpFrames(2);
    }

    private static IEnumerable<AccessibilityNode> Walk(AccessibilityNode? node)
    {
        if (node is null) yield break;
        yield return node;
        foreach (var child in node.Children)
            foreach (var d in Walk(child))
                yield return d;
    }

    private static void Zip(string path)
    {
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        using var w = new StreamWriter(z.CreateEntry("readme.txt").Open());
        w.Write("hello");
    }

    /// <summary>A desktop of its own: data and config folders with the programs a test installs.</summary>
    private sealed class FakeDesktop : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("vesper-xdg-").FullName;
        private string Data => Path.Combine(_root, "share");
        private string Config => Path.Combine(_root, "config");

        public FakeDesktop()
        {
            Directory.CreateDirectory(Path.Combine(Data, "mime"));
            File.WriteAllText(Path.Combine(Data, "mime", "globs2"), "50:text/plain:*.txt\n50:image/png:*.png\n");
            Directory.CreateDirectory(Config);
        }

        public void App(string id, string body)
        {
            Directory.CreateDirectory(Path.Combine(Data, "applications"));
            File.WriteAllText(Path.Combine(Data, "applications", id), "[Desktop Entry]\nType=Application\n" + body);
        }

        public void Defaults(string line) =>
            File.WriteAllText(Path.Combine(Config, "mimeapps.list"), "[Default Applications]\n" + line + "\n");

        public DesktopApps Load() =>
            DesktopApps.Load(new XdgEnvironment(Data, [], Config, [], ["KDE"]), null, _ => "/usr/bin/x");

        public void Dispose()
        {
            try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        }
    }
}
