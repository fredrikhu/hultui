using System.Reflection;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Headless;
using Junction.Git;
using Junction.Theme;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The Blame list keeps a row until its line changes (the item-rows <c>RenderWith</c>), so a
/// build for something beside the blame — a tree key, a filter key, a resize step — makes no row,
/// and the run headings are worked out once a blame. Everything else a row shows is in a shape
/// that makes the rows on screen again: the blame and the source it came with, the code face and
/// size, the colour scheme. One test per input: each fails with that input left out.
/// </summary>
// Serial: the colour-scheme test changes process-wide state (the palette) other sessions draw with.
[Collection("JunctionDiff")]
public class BlameRowKeepTests
{
    [Fact]
    public void ARebuild_KeepsTheBlameRows()
    {
        Hosted((fx, session, app) =>
        {
            var before = BlameRows(session);
            Assert.Equal(4, before.Count);
            var runStarts = Field(app, "_blameRunStart");
            int made = app.BlameRowsMade, builds = app.Builds;

            // A folder opened and closed in the tree beside it, a plain rebuild, a narrower window.
            Keys(session, KeyCode.Home);
            Keys(session, KeyCode.Right);
            Keys(session, KeyCode.Left);
            Rebuild(app);
            session.PumpFrames(2);
            session.Window.SetClientSize(1300, 900);
            session.PumpFrames(3);

            Assert.True(app.Builds - builds >= 3, $"{app.Builds - builds} builds");
            Assert.Equal(0, app.BlameRowsMade - made);
            var after = BlameRows(session);
            Assert.True(before.Zip(after).All(p => ReferenceEquals(p.First, p.Second)), "a row was made again");
            Assert.Same(runStarts, Field(app, "_blameRunStart"));
        });
    }

    /// <summary>A half-point step keeps the row height (12 and 12.5 both round to 12), so only the
    /// shape can tell the kept rows their code is bigger.</summary>
    [Fact]
    public void ACodeSizeStep_MakesTheBlameRowsAgain()
    {
        Hosted((fx, session, app) =>
        {
            Assert.Equal(12f, CodeLabel(session, "first line").Inherited.FontSize);

            Invoke(app, "NudgeCodeFontSize", 0.5f);
            session.PumpFrames(3);

            Assert.Equal(12.5f, CodeLabel(session, "first line").Inherited.FontSize);
        });
    }

    [Fact]
    public void ACodeFaceChange_MakesTheBlameRowsAgain()
    {
        Hosted((fx, session, app) =>
        {
            // Not the default face (Consolas on Windows), or nothing changes.
            Invoke(app, "UseCodeFont", "Courier New");
            session.PumpFrames(3);

            Assert.Equal("Courier New", CodeLabel(session, "first line").Inherited.FontFamily);
        });
    }

    /// <summary>The rows bake the scheme's colours in (the gutter's divider here). The app's own
    /// palette, switched without a new framework theme object, which would make them again by itself.</summary>
    [Fact]
    public void ASchemeSwitch_MakesTheBlameRowsInTheNewColours()
    {
        Hosted((fx, session, app) =>
        {
            try
            {
                var before = Gutter(BlameRows(session)[0]).BorderColor;
                Assert.Equal(Nocturne.Divider, before);

                Nocturne.Use("solarized-light");
                Rebuild(app);
                session.PumpFrames(3);

                Assert.NotEqual(before, Nocturne.Divider);
                Assert.All(BlameRows(session), r => Assert.Equal(Nocturne.Divider, Gutter(r).BorderColor));
            }
            finally
            {
                Nocturne.Use("nocturne");
            }
        });
    }

    /// <summary>
    /// A new blame can move the heading of a line that did not change. Line 4 is the same record
    /// at both revisions (the same commit, author, date, text and number), but at HEAD the line
    /// above it is the third commit's, so line 4 heads a run; one commit back the line above is
    /// its own commit's, so it does not. Going back to a revision whose source and blame are both
    /// still loaded patches the list on screen with them, rather than showing "Blaming…" first.
    /// </summary>
    [Fact]
    public void ANewBlame_MakesTheRowsItMovesAgain()
    {
        Hosted((fx, session, app) =>
        {
            string head = fx.Head, back = fx.Git("rev-parse", "HEAD~1").Stdout.Trim();
            Browse(session, app, head);
            Assert.Equal(new string?[] { "blame:1#h", "blame:2", "blame:3#h", "blame:4#h" }, Keys(session));
            Browse(session, app, back);
            Assert.Equal(new string?[] { "blame:1#h", "blame:2", "blame:3#h", "blame:4" }, Keys(session));
            var list = BlameList(session);

            Browse(session, app, head);

            Assert.Same(list, BlameList(session));   // patched, not made again
            Assert.Equal(new string?[] { "blame:1#h", "blame:2", "blame:3#h", "blame:4#h" }, Keys(session));
        });
    }

    /// <summary>The blame and the source are compared apart: a new blame with the same source, or
    /// a new source with the same blame, each changes the shape (the screen-level test above sees
    /// both change together).</summary>
    [Fact]
    public void TheBlameAndTheSource_AreEachInTheShape()
    {
        Hosted((fx, session, app) =>
        {
            var shape = Field(app, "_blameRowShape")!;
            var lines = (IReadOnlyList<GitBlameLine>)shape.GetType().GetProperty("Lines")!.GetValue(shape)!;
            var content = shape.GetType().GetProperty("Content")!.GetValue(shape)!;
            Assert.False(ShapeChanged(app, lines, content), "nothing changed since the last build");

            Assert.True(ShapeChanged(app, lines.ToList(), content), "a new blame did not change the shape");
            Assert.True(ShapeChanged(app, lines, content), "the old blame back did not change the shape");

            // The same source read again (a new record with new lines) is another source.
            var type = content.GetType();
            var again = Activator.CreateInstance(type,
                ((string[])type.GetProperty("Lines")!.GetValue(content)!).ToArray(),
                type.GetProperty("Spans")!.GetValue(content),
                type.GetProperty("Image")!.GetValue(content),
                type.GetProperty("IsBinary")!.GetValue(content),
                type.GetProperty("Bytes")!.GetValue(content))!;
            Assert.True(ShapeChanged(app, lines, again), "a new source did not change the shape");
        });
    }

    // ── Hosting ──────────────────────────────────────────────────────────

    /// <summary>
    /// story.txt over three commits: the first writes lines 1–2, the second (another author)
    /// lines 3–4, the third rewrites line 3. A docs folder gives the tree something to open. The
    /// Files view at 1400 × 900, story.txt open in blame at HEAD.
    /// </summary>
    private static void Hosted(Action<TempRepo, HeadlessSession, JunctionApp> body)
    {
        using var repo = TempRepo.CreateEmpty();
        repo.Write("docs/notes.md", "notes\n");
        repo.Write("story.txt", "first line\nsecond line\n");
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "first pass");
        repo.Git("config", "user.name", "Second Author");
        repo.Git("config", "user.email", "second@example.invalid");
        repo.Write("story.txt", "first line\nsecond line\nthird line\nfourth line\n");
        repo.Git("commit", "-am", "second pass");
        repo.Write("story.txt", "first line\nsecond line\nthird line, again\nfourth line\n");
        repo.Git("commit", "-am", "third pass");

        using var session = HeadlessSession.Create(1400, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, new JunctionSettingsData
            {
                RepositoryPaths = [repo.Path],
                ActiveRepoPath = repo.Path,
                Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
                ActiveWorkspaceId = "w1",
            });
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);
            session.Window.PressKey(KeyCode.Digit7);   // Files
            session.PumpUntil(() => app!.View == JunctionView.Files, TimeSpan.FromSeconds(20));

            Invoke(app, "BlameTreeFile", "story.txt");
            session.PumpUntil(() => BlameRows(session).Count == 4, TimeSpan.FromSeconds(30));
            session.PumpFrames(3);
            body(repo, session, app);
        }
        finally { app?.Dispose(); }
    }

    /// <summary>Points the Files view at <paramref name="hash"/> and waits for its blame on screen.</summary>
    private static void Browse(HeadlessSession session, JunctionApp app, string hash)
    {
        typeof(JunctionApp).GetField("_selectedCommitHash", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(app, hash);
        Invoke(app, "Rerender");
        var key = $"{Field(app, "_activeRepoPath")}|{hash}|story.txt";
        var loaders = Field(app, "_blameLoaders")!;
        var loader = loaders.GetType().GetMethod("For")!.Invoke(loaders, [key])!;
        session.PumpUntil(() => BlameList(session) is { } l
            && ReferenceEquals(l.Items, loader.GetType().GetProperty("Value")!.GetValue(loader))
            && BlameRows(session).Count == 4, TimeSpan.FromSeconds(30));
        session.PumpFrames(3);
    }

    // ── Reaching the app's state ─────────────────────────────────────────

    private static object? Invoke(JunctionApp app, string method, params object[] args) =>
        typeof(JunctionApp).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, args);

    private static object? Field(JunctionApp app, string name) =>
        typeof(JunctionApp).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app);

    private static bool ShapeChanged(JunctionApp app, IReadOnlyList<GitBlameLine> lines, object content) =>
        (bool)Invoke(app, "BlameRowShapeChanged", lines, content)!;

    private static void Rebuild(JunctionApp app)
    {
        for (var t = typeof(JunctionApp); t != null; t = t.BaseType)
            if (t.GetMethod("MarkDirty", BindingFlags.NonPublic | BindingFlags.Instance) is { } m)
            { m.Invoke(app, null); return; }
        throw new Xunit.Sdk.XunitException("no MarkDirty to call");
    }

    private static void Keys(HeadlessSession session, KeyCode key)
    {
        session.Window.PressKey(key);
        session.PumpFrames(3);
    }

    // ── Reading the screen ───────────────────────────────────────────────

    private static VirtualListElement<GitBlameLine>? BlameList(HeadlessSession session) =>
        LayoutProbe.Descendants<VirtualListElement<GitBlameLine>>(Root(session),
            l => l.Layout.AbsoluteContentBox.Height > 0).SingleOrDefault();

    /// <summary>The realized rows, top to bottom (the list's first child is its spacer).</summary>
    private static List<BoxElement> BlameRows(HeadlessSession session) =>
        BlameList(session) is { } list ? list.Children.Skip(1).Cast<BoxElement>().ToList() : [];

    /// <summary>Each row's key names its line and whether it heads a run (#h).</summary>
    private static string?[] Keys(HeadlessSession session) => BlameRows(session).Select(r => r.Key).ToArray();

    private static BoxElement Gutter(BoxElement row) => (BoxElement)row.Children[0];

    private static TextElement CodeLabel(HeadlessSession session, string text) =>
        BlameRows(session).SelectMany(r => LayoutProbe.Descendants<TextElement>(r, t => t.Content == text)).Single();

    private static Element Root(HeadlessSession session) =>
        (Element)typeof(HultUI.Window)
            .GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window)!;
}
