using System.Collections;
using System.Reflection;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The file on screen, while git reads it again: its text and its colours stay until the new ones
/// are here. A branch made or fetched drew the Changes view's rows plain until git had answered; an
/// amend or a rebase of the commit on screen blanked Commit and Files to "Loading…" and closed their
/// folders. On a slow repository each was half a second or more, as if the file were opened again.
/// Every frame is looked at while git is held, so what is asserted does not hang on its speed.
/// </summary>
[Collection("JunctionDiff")]
public class StaysOnScreenTests
{
    private const string Line = "    int Shown = 2;";
    private const string CodeFile = "src/deep/A.cs";

    [Fact]
    public void ABranchMadeKeepsTheColoursInChanges()
    {
        Hosted(JunctionView.Changes, (session, app, repo) =>
        {
            using var git = new HeldGit(repo, args => args.Any(a => a.Contains("deep/A.cs")) || args.Contains("diff"));
            repo.Git("branch", "another");
            Invoke(app, "OnExternalChange", repo.Path);
            Assert.Equal("coloured", Watch(session, app, () => git.Waiting > 0));
            Assert.Equal("coloured", Watch(session, app, () => false, frames: 5));
            git.Release();
            Assert.Equal("coloured", Watch(session, app, () => Settled(app)));
        });
    }

    [Theory]
    [InlineData(JunctionView.Commit)]
    [InlineData(JunctionView.Files)]
    public void AnAmendOfTheCommitOnScreenKeepsItsFileAndItsOpenFolders(JunctionView view)
    {
        Hosted(view, (session, app, repo) =>
        {
            var tree = Field(app, view == JunctionView.Files ? "_filesTree" : "_commitFilesTree")!;
            var folder = Nodes(app, view).First(n => n.IsFolder);
            bool wasOpen = Expanded(tree, folder);
            tree.GetType().GetMethod("Toggle")!.Invoke(tree, [folder.Node]);
            session.PumpFrames(3);
            string was = Selected(app)!;
            var area = Area(session);

            string? now = null;
            using var git = new HeldGit(repo, args => now is not null && args.Any(a => a.Contains(now)));
            repo.Write("src/Other.cs", "class Other { int B; }\n");
            repo.Git("add", "src/Other.cs");
            repo.Git("commit", "-q", "--amend", "-m", "second\n\nWith a body.");
            now = repo.Git("rev-parse", "HEAD").Stdout.Trim();
            Assert.NotEqual(was, now);
            Invoke(app, "OnExternalChange", repo.Path);

            Assert.Equal("coloured", Watch(session, app, () => Selected(app) == now && git.Waiting > 0));
            Assert.Equal("coloured", Watch(session, app, () => false, frames: 5));
            git.Release();
            Assert.Equal("coloured", Watch(session, app, () => Settled(app) && Shown(app, view, now)));

            Assert.Equal(!wasOpen, Expanded(tree, Nodes(app, view).First(n => n.Path == folder.Path)));
            // The same text box: its scroll place and its selection with it.
            if (view == JunctionView.Files) Assert.Same(area, Area(session));
        });
    }

    /// <summary>Files browses HEAD until the log has said which commit to select, and that is mostly the
    /// same commit: the file was drawn, blanked and drawn again on every switch to a repository.</summary>
    [Fact]
    public void ASwitchToAnotherRepositoryDrawsItsFileOnce()
    {
        Hosted(JunctionView.Files, (session, app, repo) =>
        {
            string head = repo.Git("rev-parse", "HEAD").Stdout.Trim();
            bool log = true;
            using var git = new HeldGit(repo, args => (Volatile.Read(ref log) && args.Contains("log")) || args.Any(a => a.Contains(head)));
            Invoke(app, "SelectRepo", repo.Path);
            session.PumpUntil(() => State(session) == "coloured", Wait);
            Assert.Null(Selected(app));

            Volatile.Write(ref log, false);
            Assert.Equal("coloured", Watch(session, app, () => Selected(app) == head && git.Waiting > 0));
            Assert.Equal("coloured", Watch(session, app, () => false, frames: 5));
            git.Release();
            Assert.Equal("coloured", Watch(session, app, () => Shown(app, JunctionView.Files, head)));
        }, openOther: true);
    }

    /// <summary>What is kept is the commit's own: a move to another commit still shows none of the last one's.</summary>
    [Theory]
    [InlineData(JunctionView.Commit)]
    [InlineData(JunctionView.Files)]
    public void AMoveToAnotherCommitKeepsNothing(JunctionView view)
    {
        Hosted(view, (session, app, repo) =>
        {
            string first = repo.Git("rev-parse", "HEAD~1").Stdout.Trim();
            using var git = new HeldGit(repo, args => args.Any(a => a.Contains(first)));
            Invoke(app, "SetCommitSelection", first);
            Invoke(app, "Rerender");
            session.PumpUntil(() => git.Waiting > 0, Wait);
            session.PumpFrames(3);
            Assert.Equal("missing", State(session));
        });
    }

    // ── Harness ──────────────────────────────────────────────────────────

    private const BindingFlags All = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>Frames until <paramref name="done"/>, or as many as asked for: "coloured" when every one
    /// drew the line with its colours, else what the first other one drew.</summary>
    private static string Watch(HeadlessSession session, JunctionApp app, Func<bool> done, int frames = int.MaxValue)
    {
        var until = DateTime.UtcNow + Wait;
        for (int i = 0; i < frames && !done(); i++)
        {
            Assert.True(DateTime.UtcNow < until, "what the frames wait for never came");
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            if (State(session) is var state && state != "coloured") return state;
            Thread.Sleep(2);
        }
        return State(session);
    }

    private static string State(HeadlessSession session)
    {
        if (Area(session) is { } area) return area.Spans is { Count: > 0 } ? "coloured" : "plain";
        var text = Descendants(Root(session)).OfType<TextElement>()
            .FirstOrDefault(t => t.Content.StartsWith(Line, StringComparison.Ordinal));
        return text is null ? "missing" : text.Spans is { Count: > 0 } spans && spans.Any(s => s.Color.A > 0) ? "coloured" : "plain";
    }

    private static TextAreaElement? Area(HeadlessSession session) =>
        Descendants(Root(session)).OfType<TextAreaElement>().FirstOrDefault(a => a.Text.Contains(Line));

    /// <summary>No load of the repository's is running, and no colours are on their way.</summary>
    private static bool Settled(JunctionApp app) =>
        app.HighlightsPending == 0
        && !(bool)typeof(JunctionApp).GetMethod("ReloadRunning", All)!.Invoke(app, [Field(app, "_activeRepoPath"), Enum.ToObject(HeldKind, 2)])!;

    private static readonly Type HeldKind = typeof(JunctionApp).GetNestedType("HeldReload", All)!;

    /// <summary>The view draws <paramref name="hash"/>'s own text, and no longer what stood for it.</summary>
    private static bool Shown(JunctionApp app, JunctionView view, string hash)
    {
        if (view == JunctionView.Commit)
        {
            var detail = Field(app, "_commitDetail")!;
            var value = detail.GetType().GetProperty("Value")!.GetValue(detail)!;
            return value.GetType().GetProperty("Commit")!.GetValue(value) is Git.GitCommit commit && commit.Hash == hash;
        }
        var loaders = Field(app, "_fileContentLoaders")!;
        var loader = loaders.GetType().GetMethod("For")!.Invoke(loaders, [$"{Field(app, "_activeRepoPath")}|{hash}|{CodeFile}"])!;
        return loader.GetType().GetField("_loadedKey", All)!.GetValue(loader) is not null;
    }

    private static IEnumerable<(string Path, bool IsFolder, object Node)> Nodes(JunctionApp app, JunctionView view) =>
        from object node in (IEnumerable)Field(app, view == JunctionView.Files ? "_filesFlat" : "_commitFileRows")!
        select ((string)node.GetType().GetProperty("Path")!.GetValue(node)!,
            (bool)node.GetType().GetProperty("IsFolder")!.GetValue(node)!, node);

    private static bool Expanded(object tree, (string Path, bool IsFolder, object Node) row) =>
        (bool)tree.GetType().GetMethod("IsExpanded")!.Invoke(tree, [row.Node])!;

    private static string? Selected(JunctionApp app) => (string?)Field(app, "_selectedCommitHash");

    private static object? Field(JunctionApp app, string name) => typeof(JunctionApp).GetField(name, All)!.GetValue(app);

    private static void Invoke(JunctionApp app, string method, params object?[] args) =>
        typeof(JunctionApp).GetMethod(method, All)!.Invoke(app, args);

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", All)!.GetValue(session.Window.Window)!;

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    /// <summary>A file of two commits and, in Changes, an edit of it, open in <paramref name="view"/> with its
    /// colours; the watchers disposed: the test's own calls are the events. With <paramref name="openOther"/> it
    /// is another repository with such a file that is open.</summary>
    private static void Hosted(JunctionView view, Action<HeadlessSession, JunctionApp, TempRepo> body, bool openOther = false)
    {
        static TempRepo Make() => TempRepo.CreateFrom("stays-on-screen", () =>
        {
            var repo = TempRepo.CreateWithInitialCommit();
            foreach (var (shown, message) in new[] { ("    int Shown = 1;", "first"), (Line, "second") })
            {
                repo.Write(CodeFile, "class A\n{\n    int Kept = 0;\n" + shown + "\n}\n");
                repo.Write("src/Other.cs", $"class Other {{ /* {message} */ }}\n");
                repo.Git("add", "-A");
                repo.Git("commit", "-q", "-m", message);
            }
            return repo;
        });
        using var repo = Make();
        using var other = Make();
        if (view == JunctionView.Changes)
            repo.Write(CodeFile, "class A\n{\n    int Kept = 9;\n" + Line + "\n}\n");
        other.Git("commit", "-q", "--allow-empty", "-m", "third");
        string open = openOther ? other.Path : repo.Path;

        using var session = HeadlessSession.Create(1440, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [repo.Path, other.Path],
                ActiveRepoPath = open,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path, other.Path] }],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrame();
            foreach (var w in ((IDictionary)Field(app, "_watchers")!).Values) ((IDisposable)w!).Dispose();
            session.PumpUntil(() => Selected(app) is not null, Wait);
            session.Window.PressKey(view switch
            {
                JunctionView.Commit => KeyCode.Digit3, JunctionView.Changes => KeyCode.Digit4, _ => KeyCode.Digit7,
            });
            session.PumpFrames(3);
            Assert.Equal(view, app.View);
            if (view == JunctionView.Changes) Invoke(app, "SelectChange", CodeFile, false);
            else if (view == JunctionView.Files) Invoke(app, "SelectTreeFile", CodeFile);
            else { typeof(JunctionApp).GetField("_selectedFilePath", All)!.SetValue(app, CodeFile); Invoke(app, "Rerender"); }
            session.PumpUntil(() => State(session) == "coloured" && Settled(app), Wait);
            session.PumpFrames(3);
            body(session, app, repo);
        }
        finally { app?.Dispose(); }
    }
}
