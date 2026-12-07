using System.Reflection;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Headless;
using Junction.Theme;
using Xunit;

namespace Junction.Tests;

/// <summary>
/// The diff's rows are flattened once and kept: a build that changes nothing they were made
/// from — a view-only build beside the diff, a toast frame — flattens nothing and makes no row,
/// and each thing the rows do depend on makes them again.
///
/// <para>Every build used to flatten the diff anew (a record per line, a word diff per changed
/// pair, merged spans) and the list made every row on screen again from the new records:
/// Changes, typing beside a 184-row diff, 744 KB of Build and 441 KB of rows a keystroke. The
/// flattened rows now live until the diff, the layout or the scheme is another object, their
/// colours are the highlight's when they are drawn (<see cref="DiffRowListTests"/>), and the list
/// is on item rows (<c>.RenderWith((row, selected) => …)</c>), told by
/// <c>InvalidateRows</c> when anything else a row shows moves.</para>
/// </summary>
[Collection("JunctionDiff")]
public class DiffRowKeepTests
{
    [Fact]
    public void AViewOnlyBuildBesideTheDiff_FlattensNothing_AndMakesNoRow()
    {
        Hosted((session, app) =>
        {
            var rows = Rows(app);
            int flattens = app.DiffFlattens, made = app.DiffRowsMade, builds = app.Builds;

            for (int i = 0; i < 6; i++)
            {
                Invoke(app, "RerenderView");
                session.PumpFrame();
            }

            Assert.True(app.Builds - builds >= 6, $"{app.Builds - builds} builds for six rebuilds");
            Assert.Equal(flattens, app.DiffFlattens);
            Assert.Equal(made, app.DiffRowsMade);
            Assert.Equal(rows, Rows(app));   // the same row elements, in the same places
        });
    }

    [Fact]
    public void SwitchingToSplit_FlattensAgain()
    {
        Hosted((session, app) =>
        {
            int flattens = app.DiffFlattens, made = app.DiffRowsMade;

            Invoke(app, "SetDiffSplit", true);
            session.PumpFrames(2);

            Assert.Equal(flattens + 1, app.DiffFlattens);
            Assert.True(app.DiffRowsMade - made >= Rows(app).Count, "the rows were not made again");
            // A changed pair is one row now: the old line on the left, the new on the right.
            var pair = Rows(app).First(r => Texts(r).Any(t => t.StartsWith("    int value4 = 4;", StringComparison.Ordinal)));
            Assert.Contains(Texts(pair), t => t.StartsWith("    int value4 = 40;", StringComparison.Ordinal));
        });
    }

    /// <summary>The first build asks for the colours and draws plain; when they land, the rows on
    /// screen are kept and their code labels take the colours: no row is made, no text is measured
    /// (colours are paint), nothing is flattened, and the frame is the one the rows made afresh
    /// draw. Changes and Commit, unified and split, wrapped or not (plan 17 round 17: the landing
    /// made every row on screen again, 34 rows and 264 text measures of a Commit view stop).
    ///
    /// <para>The colours are held until the plain rows are on screen. Left to land when they
    /// would, they came within the harness's frames wherever git starts in a few milliseconds
    /// (Fedora: 17–30 ms after the plain rows) or the frames are slow (Windows, the test alone in
    /// its process), and the rows the test then counted were already the coloured ones.</para></summary>
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void TheHighlightLanding_RecoloursTheRowsOnScreen_AndMakesNone(bool commitView, bool split, bool wrap)
    {
        // Asynchronously: the tokenize goes on on the pool, not inside SetResult on this thread.
        var colours = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Hosted((session, app) =>
        {
            if (split) Invoke(app, "SetDiffSplit", true);
            if (wrap) Invoke(app, "ToggleDiffWrap");
            DiffScrollTests.Quiet(session, app);
            Assert.False(Coloured(app), "the rows were coloured before the colours were let land");
            Assert.True(app.DiffRowsMade > 0, "no row was drawn plain");
            var rows = Rows(app);
            int flattens = app.DiffFlattens, made = app.DiffRowsMade, passes = app.DiffHeightPasses;
            var cells = NumberAndSignCells(app);
            Assert.True(cells.Count > rows.Count, $"{cells.Count} number and sign labels on {rows.Count} rows");
            var measures = MeasureCounter.Install(session);

            colours.SetResult();
            session.PumpUntil(() => Coloured(app), TimeSpan.FromSeconds(20));
            session.PumpFrames(2);

            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made of {rows.Count} by the colours");
            Assert.True(measures.Calls == 0, $"{measures.Calls} text measures by the colours");
            Assert.Equal(passes, app.DiffHeightPasses);
            Assert.Equal(flattens, app.DiffFlattens);
            Assert.Equal(rows, Rows(app));   // the same row elements, in the same places
            // The numbers and signs (labels of the rows themselves) are kept with them, in their colours.
            Assert.Equal(cells, NumberAndSignCells(app));

            // What the rows made afresh in colour draw.
            var recoloured = Pixels(session);
            ListOrNull(app)!.GetType().GetMethod("InvalidateRows")!.Invoke(ListOrNull(app), null);
            Rebuild(app);
            session.PumpFrames(3);
            Assert.True(app.DiffRowsMade > made, "the rows were not made afresh");
            Assert.True(recoloured.AsSpan().SequenceEqual(Pixels(session)), "the rows recoloured in place draw other pixels than rows made in colour");
        }, holdColours: colours.Task, commitView: commitView);
    }

    /// <summary>A change to what a row is made from, in the build the colours land in (here the tab
    /// width), still makes the rows again: only a build in which the colours alone moved keeps them.</summary>
    [Fact]
    public void TheHighlightLandingWithATabWidthChange_MakesTheRowsAgain()
    {
        var colours = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Hosted((session, app) =>
        {
            var settings = Get<JunctionSettingsData>(app, "_settings");
            int width = settings.Appearance.TabWidth;
            Assert.Contains(new string(' ', width) + "int tabbed = 2;", AllTexts(app));
            int made = app.DiffRowsMade, posted = app.HighlightsPosted;

            // The colours on their way to the UI thread, then the tab width: one build sees both.
            colours.SetResult();
            Assert.True(SpinWait.SpinUntil(() => app.HighlightsPosted > posted, TimeSpan.FromSeconds(20)), "the colours never came");
            settings.Appearance.TabWidth = width + 3;
            Invoke(app, "InvalidateCodeMetrics");
            session.PumpFrames(3);

            Assert.True(Coloured(app), "the colours did not land");
            Assert.True(app.DiffRowsMade - made >= Rows(app).Count, $"{app.DiffRowsMade - made} rows made of {Rows(app).Count}");
            Assert.Contains(new string(' ', width + 3) + "int tabbed = 2;", AllTexts(app));
        }, holdColours: colours.Task);
    }

    /// <summary>The word diff's tint is the scheme's, baked into the flattened spans.</summary>
    [Fact]
    public void ASchemeSwitch_FlattensAgainWithItsWordTint()
    {
        Hosted((session, app) =>
        {
            try
            {
                var before = Nocturne.DiffAddHl;
                Assert.Contains(before, Backgrounds(app));

                Nocturne.Use("gruvbox-dark");
                Rebuild(app);
                session.PumpFrames(3);

                Assert.NotEqual(before, Nocturne.DiffAddHl);
                Assert.Contains(Nocturne.DiffAddHl, Backgrounds(app));
                Assert.DoesNotContain(before, Backgrounds(app));
            }
            finally
            {
                Nocturne.Use("nocturne");
            }
        });
    }

    [Fact]
    public void ANewDiff_FlattensAgain()
    {
        Hosted((session, app) =>
        {
            File.AppendAllText(Path.Combine(Get<string>(app, "_activeRepoPath"), "src", "Notes.cs"), "// appended after the class\n");
            Invoke(app, "RefreshAll");
            session.PumpUntil(() => Rows(app).Any(r => Texts(r).Contains("// appended after the class")),
                TimeSpan.FromSeconds(20));
        });
    }

    /// <summary>A commit's colours are keyed by its content, so reloading its diff (here with
    /// whitespace ignored) keeps the same highlight: only the diff is a new object, and that
    /// alone has to flatten again.</summary>
    [Fact]
    public void AReloadedCommitDiff_FlattensAgain_WithTheSameHighlight()
    {
        Hosted((session, app) =>
        {
            int Value20Rows() => Rows(app).Count(r => Texts(r).Any(t => t.TrimStart().StartsWith("int value20 = 20;", StringComparison.Ordinal)));
            Assert.Equal(2, Value20Rows());   // the re-indented line: removed and added
            int flattens = app.DiffFlattens;

            Invoke(app, "ToggleIgnoreWhitespace");
            session.PumpUntil(() => Value20Rows() == 0, TimeSpan.FromSeconds(20));   // no change left: no hunk
            Assert.True(app.DiffFlattens > flattens);
        }, commitView: true);
    }

    /// <summary>A line picked for staging draws ticked and tinted: state the list does not see.</summary>
    [Fact]
    public void PickingALineToStage_MakesTheRowsAgain()
    {
        Hosted((session, app) =>
        {
            var row = RowWith(app, "    int value4 = 40;");
            int flattens = app.DiffFlattens;

            session.Window.Click(row);
            session.PumpFrames(2);

            Assert.Equal(flattens, app.DiffFlattens);
            Assert.Equal(Nocturne.Alpha(Nocturne.Accent, 0.22), ((BoxElement)RowWith(app, "    int value4 = 40;")).BackgroundColor);
        });
    }

    [Fact]
    public void FindTintsTheKeptRows()
    {
        Hosted((session, app) =>
        {
            int flattens = app.DiffFlattens;
            var search = Get<HultUI.Core.Builders.FindBar>(app, "_diffFind").Search;

            search.SetQuery("gamma");
            session.PumpFrames(2);

            Assert.Equal(flattens, app.DiffFlattens);
            Assert.True(search.HasHits);
            Assert.Contains(Nocturne.FindCurrentBg, Backgrounds(app));
            Assert.Contains(Nocturne.FindHitBg, Backgrounds(app));
        });
    }

    /// <summary>The code face, size and tab width are settings the rows draw with.</summary>
    [Fact]
    public void ATabWidthOrCodeFaceChange_MakesTheRowsAgain()
    {
        Hosted((session, app) =>
        {
            var settings = Get<JunctionSettingsData>(app, "_settings");
            int width = settings.Appearance.TabWidth;
            Assert.Contains(new string(' ', width) + "int tabbed = 2;", AllTexts(app));

            settings.Appearance.TabWidth = width + 3;
            Invoke(app, "InvalidateCodeMetrics");
            Rebuild(app);
            session.PumpFrames(2);
            Assert.Contains(new string(' ', width + 3) + "int tabbed = 2;", AllTexts(app));

            // Not the default face (Consolas on Windows), or nothing changes.
            Invoke(app, "UseCodeFont", "Courier New");
            session.PumpFrames(2);
            var label = Rows(app).SelectMany(r => Descendants(r)).OfType<TextElement>()
                .First(t => t.Content.StartsWith("    int value4 = 40;", StringComparison.Ordinal));
            Assert.Equal("Courier New", label.Inherited.FontFamily);
        });
    }

    /// <summary>The staging checkboxes are glyphs cut at the display scale; a move to a screen
    /// of another scale retires them (and the next change frees them): the rows are made again.</summary>
    [Fact]
    public void ADisplayScaleChange_MakesTheRowsAgain()
    {
        Hosted((session, app) =>
        {
            try
            {
                int onScreen = Rows(app).Count;
                int made = app.DiffRowsMade;

                session.Window.SetScale(1.5f);
                session.PumpFrames(3);

                Assert.True(app.DiffRowsMade - made >= onScreen, $"{app.DiffRowsMade - made} rows made of {onScreen}");
            }
            finally
            {
                session.Window.SetScale(1f);
                session.PumpFrames(2);
            }
        });
    }

    /// <summary>Unwrapped and with no review every row is one line high at any width, so a width
    /// change keeps the rows on screen: a window resize, and the split between the file list and
    /// the diff dragged (plan 17 round 10: a drag move made every row on screen again, 159.7 KB).
    /// Wrapped, the rows are measured at the width and kept too.</summary>
    [Fact]
    public void AWidthChange_KeepsTheRows_WrappedOrNot()
    {
        Hosted((session, app) =>
        {
            var rows = Rows(app);
            int made = app.DiffRowsMade;
            foreach (var w in new[] { 1396, 1392, 1300, 1180, 1396, 1400 })
                Resize(session, app, w);
            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made over six widths");
            Assert.Equal(rows, Rows(app));

            var handle = Descendants(RootOf(session)).OfType<SplitterHandleElement>().First(h => h.Layout.AbsoluteBorderBox.Height > 0);
            var box = handle.ScreenBorderBox;
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            int builds = app.Builds;
            session.Window.MouseDown(x, y);
            session.PumpFrames(2);
            foreach (var d in new[] { -4f, -40f, 60f, 4f })
            {
                x += d;
                session.Window.MoveMouse(x, y);
                session.PumpFrames(2);
            }
            session.Window.MouseUp(x, y);
            session.PumpFrames(2);
            // The press and the release build; the moves size the list on screen (round 10 step 13).
            Assert.True(app.Builds - builds == 2, $"{app.Builds - builds} builds over a press, four drag moves and a release");
            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made over a split drag");
            Assert.Equal(rows, Rows(app));

            // Wrapped: measured at the width, and kept too: a wrapped row reads no width but its
            // column's, and takes its new height from the list (plan 17 round 15; it was made again).
            var body = Get<Ref<Element>>(app, "_diffBodyRef").Current!;
            body.Focus();
            session.Window.PressKey(KeyCode.W);
            session.PumpFrames(3);
            Assert.True(Get<bool>(app, "_diffWrap"));
            int wrapped = app.DiffRowsMade;
            var wrappedRows = Rows(app);
            Resize(session, app, 1200);
            Assert.True(app.DiffRowsMade == wrapped, $"{app.DiffRowsMade - wrapped} rows made of {Rows(app).Count} after a wrapped width change");
            Assert.Equal(wrappedRows, Rows(app));
        });
    }

    /// <summary>The sideways offset is not part of what the rows are made from: a width change keeps
    /// the rows whether it keeps the offset or clamps it (the column widened past what is left to
    /// scroll to), and a clamp moves the code cells on screen to the offset the pan now has. Until
    /// plan 17 round 21 the offset was baked into the cells and a clamp made every row again.</summary>
    [Fact]
    public void APannedDiff_KeepsItsRowsOverAWidthChange_AndAClampMovesTheCells()
    {
        DiffScrollTests.Hosted((session, app) =>
        {
            var pan = Get<HultUI.Core.Builders.HorizontalPan>(app, "_diffPan");
            Assert.True(pan.CanPan, "the fixture's long lines left nothing to scroll");
            // Twice: the first is clamped to what the pan knew before the build it sets off
            // measured the column, the second to the column as laid out.
            pan.PanTo(float.MaxValue);
            session.PumpFrames(3);
            pan.PanTo(float.MaxValue);
            session.PumpFrames(3);
            float panned = pan.Offset;
            Assert.True(panned > 0);

            // Narrower: more to scroll to, the offset stays, and so do the rows.
            int made = app.DiffRowsMade;
            var rows = Rows(app);
            Resize(session, app, 1360);
            Assert.Equal(panned, pan.Offset);
            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made at a kept offset");
            Assert.Equal(rows, Rows(app));

            // Wider than when it was panned: the offset clamps, the rows stay, and their code cells
            // show the clamped offset.
            Resize(session, app, 1440);
            Assert.True(pan.Offset < panned, $"the offset {pan.Offset} did not clamp below {panned}");
            Assert.Equal(pan.MaxOffset, pan.Offset);
            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made of {Rows(app).Count} after the offset clamped");
            Assert.Equal(rows, Rows(app));
            var code = Rows(app).SelectMany(Descendants).OfType<TextElement>().Where(t => t.Selectable).ToList();
            Assert.NotEmpty(code);
            Assert.All(code, t => Assert.Equal(-pan.Offset, t.Box.Margin.Left));
        });
    }

    // ── Harness ──────────────────────────────────────────────────────────

    /// <summary>A window resize, then a view build at the width it laid out to: a build that runs
    /// before the new layout reads the old one, so the next one is what sees the change.</summary>
    private static void Resize(HeadlessSession session, JunctionApp app, int width)
    {
        session.Window.SetClientSize(width, 900);
        session.PumpFrames(2);
        Invoke(app, "RerenderView");
        session.PumpFrames(2);
    }

    private static Element RootOf(HeadlessSession session) =>
        (Element)typeof(HultUI.Window).GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(session.Window.Window)!;

    private static T Get<T>(JunctionApp app, string field) =>
        (T)typeof(JunctionApp).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!;

    private static void Invoke(JunctionApp app, string name, params object?[] args) =>
        typeof(JunctionApp).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(app, args);

    private static void Rebuild(JunctionApp app)
    {
        for (var t = typeof(JunctionApp); t != null; t = t.BaseType)
            if (t.GetMethod("MarkDirty", BindingFlags.NonPublic | BindingFlags.Instance) is { } m)
            { m.Invoke(app, null); return; }
        throw new Xunit.Sdk.XunitException("no MarkDirty to call");
    }

    private static ScrollViewElement? ListOrNull(JunctionApp app) =>
        Get<Ref<Element>>(app, "_diffBodyRef").Current as ScrollViewElement;

    /// <summary>The realized diff rows, top to bottom (the list's first child is its spacer).</summary>
    private static List<Element> Rows(JunctionApp app) =>
        (ListOrNull(app) ?? throw new Xunit.Sdk.XunitException("the diff list is not on screen")).Children.Skip(1).ToList();

    private static List<string> Texts(Element row) =>
        Descendants(row).OfType<TextElement>().Select(t => t.Content).ToList();

    private static List<string> AllTexts(JunctionApp app) => Rows(app).SelectMany(Texts).ToList();

    private static Element RowWith(JunctionApp app, string code) =>
        Rows(app).First(r => Texts(r).Any(t => t.StartsWith(code, StringComparison.Ordinal)));

    /// <summary>The rows' line numbers and signs: each label, what it says, its colour and where it is.</summary>
    private static List<(TextElement Label, string Text, Color Color, Rect Box)> NumberAndSignCells(JunctionApp app) =>
        Rows(app).SelectMany(Descendants).OfType<TextElement>()
            .Where(t => !t.Selectable && t.Content is not "" && (t.Content.All(char.IsAsciiDigit) || t.Content is "+" or "−" or " "))
            .Select(t => (t, t.Content, t.ResolvedInherited.TextColor, t.Layout.AbsoluteBorderBox)).ToList();

    /// <summary>Every span background the rows on screen draw.</summary>
    private static List<Color> Backgrounds(JunctionApp app) =>
        Rows(app).SelectMany(Descendants).OfType<TextElement>()
            .SelectMany(t => t.Spans ?? []).Select(s => s.Background).Where(c => c.A > 0).ToList();

    private static bool Coloured(JunctionApp app) =>
        ListOrNull(app) is { } list && list.Children.Skip(1).SelectMany(Descendants).OfType<TextElement>()
            .Any(t => t.Content.StartsWith("class Notes", StringComparison.Ordinal) && t.Spans is { Count: > 0 } s && s.Any(x => x.Color.A > 0));

    private static IEnumerable<Element> Descendants(Element element)
    {
        yield return element;
        foreach (var child in element.Children)
            foreach (var d in Descendants(child))
                yield return d;
    }

    private static byte[] Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelSpan().ToArray();
    }

    /// <summary>Counts the text the window's layout engine measures, by wrapping its measure context.</summary>
    private sealed class MeasureCounter(IMeasureContext inner) : IMeasureContext
    {
        public int Calls;

        public static MeasureCounter Install(HeadlessSession session)
        {
            var engine = typeof(HultUI.Window).GetField("_layoutEngine", BindingFlags.NonPublic | BindingFlags.Instance)!
                .GetValue(session.Window.Window)!;
            var field = engine.GetType().GetField("_measureContext", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var counter = new MeasureCounter((IMeasureContext)field.GetValue(engine)!);
            field.SetValue(engine, counter);
            return counter;
        }

        public Size MeasureText(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow = TextOverflow.Clip)
        { Calls++; return inner.MeasureText(text, style, maxWidth, maxLines, overflow); }

        public Size MeasureText(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow, IReadOnlyList<TextSpan>? spans)
        { Calls++; return inner.MeasureText(text, style, maxWidth, maxLines, overflow, spans); }

        public Size MeasureText(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow, IReadOnlyList<TextSpan>? spans, out float sameFromWidth)
        { Calls++; return inner.MeasureText(text, style, maxWidth, maxLines, overflow, spans, out sameFromWidth); }

        public float MinContentTextWidth(string text, ResolvedInheritedStyle style, IReadOnlyList<TextSpan>? spans = null)
        { Calls++; return inner.MinContentTextWidth(text, style, spans); }

        public FontMetrics MeasureFont(ResolvedInheritedStyle style) => inner.MeasureFont(style);

        public bool HasGlyph(ResolvedInheritedStyle style, int codePoint) => inner.HasGlyph(style, codePoint);

        public float MeasureFirstBaseline(string text, ResolvedInheritedStyle style, float maxWidth, int? maxLines,
            TextOverflow overflow = TextOverflow.Clip, IReadOnlyList<TextSpan>? spans = null) =>
            inner.MeasureFirstBaseline(text, style, maxWidth, maxLines, overflow, spans);
    }

    private static string Notes(Func<int, string> line, string tabbed) =>
        "class Notes\n{\n" + tabbed + "\n" + string.Concat(Enumerable.Range(4, 30).Select(i => line(i) + "\n")) + "}\n";

    /// <summary>Changes (or, with <paramref name="commitView"/>, the Commit tab on the commit
    /// that makes the change), on a C# file with a line holding a tab and seven more changed
    /// word-wise, and one re-indented further down; its diff on screen and coloured, or, with
    /// <paramref name="holdColours"/>, drawn plain, its colours waiting for that task.</summary>
    private static void Hosted(Action<HeadlessSession, JunctionApp> body, Task? holdColours = null, bool commitView = false)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Write("src/Notes.cs", Notes(i => $"    int value{i} = {i}; // alpha beta gamma {i}", "\tint tabbed = 1;"));
        repo.Git("add", "-A");
        repo.Git("commit", "-m", "add notes");
        repo.Write("src/Notes.cs", Notes(i => i switch
        {
            <= 10 => $"    int value{i} = {i * 10}; // alpha BETA gamma {i}",
            20 => $"        int value{i} = {i}; // alpha beta gamma {i}",
            _ => $"    int value{i} = {i}; // alpha beta gamma {i}",
        }, "\tint tabbed = 2;"));
        if (commitView) repo.Git("commit", "-am", "change notes");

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
            app.HighlightHold = holdColours;
            session.Application.SetRoot(app.Mount());
            session.PumpFrames(3);

            if (commitView)
            {
                session.Window.PressKey(KeyCode.Digit2);   // History selects the newest commit
                session.PumpUntil(() => Get<string?>(app!, "_selectedCommitHash") != null, TimeSpan.FromSeconds(30));
                session.Window.PressKey(KeyCode.Digit3);   // Commit
            }
            else
                session.Window.PressKey(KeyCode.Digit4);   // Changes
            session.PumpUntil(() => ListOrNull(app!) is { } l && l.Children.Count > 1, TimeSpan.FromSeconds(30));
            if (holdColours is null) session.PumpUntil(() => Coloured(app!), TimeSpan.FromSeconds(20));
            session.PumpFrames(3);

            body(session, app);
        }
        finally { app?.Dispose(); }
    }
}
