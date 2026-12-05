using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using VesperCommander;
using Xunit;

namespace VesperCommander.Tests;

public class ViewModesTests
{
    // ── Brief grid math ──────────────────────────────────────────────────
    [Fact]
    public void BriefGrid_FixedColumnsThatFitDoNotScroll()
    {
        // 41 items, 28 rows fit the height → 2 columns; both fit 600px (3 fit) → no scroll.
        var (rows, cols, colW, overflow) = CommanderApp.BriefGrid(41, availW: 600, availH: 680, rowH: 24);
        Assert.Equal(28, rows);
        Assert.Equal(2, cols);
        Assert.False(overflow);
        Assert.Equal(186f, colW);   // fixed width, left-packed
    }

    [Fact]
    public void BriefGrid_ScrollsWhenColumnsOverflow()
    {
        // 100 items, 10 rows per column → 10 columns; only ~2 fit 400px → overflow, fixed 186.
        var (rows, cols, colW, overflow) = CommanderApp.BriefGrid(100, availW: 400, availH: 240, rowH: 24);
        Assert.Equal(10, rows);
        Assert.Equal(10, cols);
        Assert.True(overflow);
        Assert.Equal(186f, colW);
    }

    [Fact]
    public void BriefGrid_AlwaysAtLeastOneRowAndColumn()
    {
        var (rows, cols, _, _) = CommanderApp.BriefGrid(0, availW: 10, availH: 5, rowH: 24);
        Assert.Equal(1, rows);
        Assert.Equal(1, cols);
    }

    // ── Thumbnail per-row math (design: 5/row comfortable, 6/row compact) ──
    [Theory]
    [InlineData(610, 100, 8, 5)]
    [InlineData(610, 84, 7, 6)]
    [InlineData(50, 100, 8, 1)]   // never zero
    public void ThumbPerRow_MatchesDesign(float availW, float tileW, float gap, int expected) =>
        Assert.Equal(expected, CommanderApp.ThumbPerRow(availW, tileW, gap));

    // ── Resizing the window re-lays the grids ────────────────────────────
    // Both grids are sized in the build from the window, and a resize alone did not rebuild,
    // so the tiles kept the old window's width until a key press happened to rebuild.

    [Fact]
    public void ThumbnailGridFollowsTheWindowWidth()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 40; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails
        t.Session.PumpFrames(2);

        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");
        float before = list.Current!.Layout.AbsoluteBorderBox.Width;
        int perRowBefore = t.Field<int[]>("_thumbCols")[0];

        t.Session.Window.SetClientSize(1800, 820);
        t.Session.PumpFrames(2);

        float after = list.Current!.Layout.AbsoluteBorderBox.Width;
        Assert.True(after > before + 200, $"grid {before:0} → {after:0} px after widening by 560 px");
        Assert.True(t.Field<int[]>("_thumbCols")[0] > perRowBefore, "no more tiles per row");
    }

    [Fact]
    public void BriefColumnsFollowTheWindowHeight()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 80; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F2, KeyModifiers.Ctrl);   // view: Brief
        t.Session.PumpFrames(2);
        int rowsBefore = t.Field<int[]>("_briefRows")[0];

        t.Session.Window.SetClientSize(1240, 500);
        t.Session.PumpFrames(2);

        Assert.True(t.Field<int[]>("_briefRows")[0] < rowsBefore, "rows per column kept the taller window's count");
    }

    // ── …and only a resize that changes the grid builds ──────────────────
    // A build of the whole window on every resize step made every cell of a grid again (Brief
    // 750 KB a step). Most steps change only the grid's size, which the live grid takes; a
    // build comes when the tiles per row, the rows per column or the columns realized change.

    [Fact]
    public void AResizeThatKeepsTheTilesPerRow_DoesNotRebuild_AndTheGridStillFollowsTheWindow()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 40; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails
        t.Session.PumpFrames(2);
        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");
        int perRow = t.Field<int[]>("_thumbCols")[0];
        float width = list.Current!.Layout.AbsoluteBorderBox.Width;
        var rows = list.Current!.Children.ToList();
        int builds = t.Field<int>("_builds");

        t.Session.Window.SetClientSize(1248, 830);   // each pane 4 px wider: the same tiles per row
        t.Session.PumpFrames(2);

        Assert.Equal(builds, t.Field<int>("_builds"));
        Assert.Equal(perRow, t.Field<int[]>("_thumbCols")[0]);
        Assert.Equal(width + 4, list.Current!.Layout.AbsoluteBorderBox.Width, 0.01f);
        Assert.Equal(rows, list.Current!.Children);

        t.Session.Window.SetClientSize(1800, 830);   // more tiles per row: a build
        t.Session.PumpFrames(2);

        Assert.True(t.Field<int>("_builds") > builds, "a resize that changes the tiles per row did not build");
        Assert.True(t.Field<int[]>("_thumbCols")[0] > perRow, "no more tiles per row");
    }

    [Fact]
    public void AResizeThatKeepsBriefsColumns_DoesNotRebuild_AndTheGridStillFollowsTheWindow()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 80; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F2, KeyModifiers.Ctrl);   // view: Brief
        t.Session.PumpFrames(2);
        var scroll = t.Field<Ref<ScrollViewElement>>("_briefScrollL");
        int rowsPerColumn = t.Field<int[]>("_briefRows")[0];
        var box = scroll.Current!.Layout.AbsoluteBorderBox;
        int builds = t.Field<int>("_builds");

        t.Session.Window.SetClientSize(1248, 830);   // 4 px wider panes, 10 px taller: the same rows
        t.Session.PumpFrames(2);

        Assert.Equal(builds, t.Field<int>("_builds"));
        Assert.Equal(rowsPerColumn, t.Field<int[]>("_briefRows")[0]);
        var after = scroll.Current!.Layout.AbsoluteBorderBox;
        Assert.Equal(box.Width + 4, after.Width, 0.01f);
        Assert.Equal(box.Height + 10, after.Height, 0.01f);

        t.Session.Window.SetClientSize(1248, 500);   // fewer rows per column: a build
        t.Session.PumpFrames(2);

        Assert.True(t.Field<int>("_builds") > builds, "a resize that changes the rows per column did not build");
        Assert.True(t.Field<int[]>("_briefRows")[0] < rowsPerColumn);
    }

    /// <summary>A resize step that does not build must leave the window as a build would have
    /// made it: the path trails (which a grid view has always followed) and the grid, cell by
    /// cell. Each step is compared with a forced build at the same size; the folder is deep
    /// enough that the trail drops a segment somewhere in the sweep, on any platform.</summary>
    [Theory]
    [InlineData(KeyCode.F2)]   // Brief
    [InlineData(KeyCode.F3)]   // Thumbnails
    public void EveryResizeStep_ShowsWhatABuildWould(KeyCode view)
    {
        using var t = new DiffViewTests.Fixture();
        var deep = Path.Combine(t.Left, "first-long-name", "second-long-name", "third-long-name",
            "fourth-long-name", "fifth-long-name", "sixth-long-name");
        Directory.CreateDirectory(deep);
        for (int i = 0; i < 80; i++) File.WriteAllText(Path.Combine(deep, $"f{i:00}.txt"), "x");
        t.Open();
        t.Invoke("NavigateTo", 'L', deep);
        t.Session.PumpUntil(() => t.Rows('L').Count > 80);
        t.Press(view, KeyModifiers.Ctrl);
        t.Session.PumpFrames(2);

        int builds = t.Field<int>("_builds"), trailChanges = 0;
        string? trail = null;
        for (int width = 1240; width <= 1560; width += 6)
        {
            t.Session.Window.SetClientSize(width, 820);
            t.Session.PumpFrames(2);
            string shown = Snapshot(t, view);

            t.MarkDirty();
            t.Session.PumpFrames(2);
            Assert.Equal(Snapshot(t, view), shown);

            string now = Trail(t.Root, "crumb-strip-L");
            if (trail is not null && now != trail) trailChanges++;
            trail = now;
        }
        Assert.True(trailChanges > 0, "no step of the sweep changed the path trail");
        // The forced builds are 54; the steps themselves built only where something changed.
        Assert.True(t.Field<int>("_builds") - builds < 54 + 20, "most resize steps still built");
    }

    /// <summary>Detail sizes nothing from the window but the path trail, so a resize builds a
    /// trail when its crumbs would change and nothing else — no build of the window, no other
    /// part: each step shows what a forced build at that size shows, the sweep drops and brings
    /// back segments, and the steps that leave the trails alone build nothing. Before, a Detail
    /// resize never built, and the trail kept the old window's truncation until a key press; then
    /// each change of a trail built the window and every part.</summary>
    [Fact]
    public void ADetailResizeStep_ShowsTheTrailABuildWould_AndBuildsOnlyTheTrailsThatChange()
    {
        using var t = new DiffViewTests.Fixture();
        var deep = Path.Combine(t.Left, "first-long-name", "second-long-name", "third-long-name",
            "fourth-long-name", "fifth-long-name", "sixth-long-name");
        Directory.CreateDirectory(deep);
        for (int i = 0; i < 20; i++) File.WriteAllText(Path.Combine(deep, $"f{i:00}.txt"), "x");
        t.Open();
        t.Invoke("NavigateTo", 'L', deep);
        t.Session.PumpUntil(() => t.Rows('L').Count > 20);
        t.Press(KeyCode.F1, KeyModifiers.Ctrl);   // view: Detail
        t.Session.PumpFrames(2);

        // Each trail that changes builds once, alone: the part builds of the sweep are the trail
        // changes, both sides counted.
        int trailChanges = 0, stepParts = 0;
        string left = Trail(t.Root, "crumb-strip-L"), right = Trail(t.Root, "crumb-strip-R");
        for (int width = 1240; width >= 640; width -= 12)
        {
            int builds = t.Field<int>("_builds"), parts = t.App.PartBuilds;
            t.Session.Window.SetClientSize(width, 820);
            t.Session.PumpFrames(2);
            Assert.True(builds == t.Field<int>("_builds"), $"the resize to {width} built the window");
            stepParts += t.App.PartBuilds - parts;
            string shown = Snapshot(t, KeyCode.F1);

            t.MarkDirty();
            t.Session.PumpFrames(2);
            Assert.Equal(Snapshot(t, KeyCode.F1), shown);

            string l = Trail(t.Root, "crumb-strip-L"), r = Trail(t.Root, "crumb-strip-R");
            trailChanges += (l != left ? 1 : 0) + (r != right ? 1 : 0);
            (left, right) = (l, r);
        }
        Assert.True(trailChanges > 0, "no step of the sweep changed the path trail");
        Assert.Equal(trailChanges, stepParts);
    }

    /// <summary>The texts and boxes of both path trails and of the left pane's grid (none in
    /// Detail).</summary>
    private static string Snapshot(DiffViewTests.Fixture t, KeyCode view)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var id in new[] { "crumb-strip-L", "crumb-strip-R" })
            Dump(FindById(t.Root, id) ?? throw new Xunit.Sdk.XunitException($"no {id}"), sb);
        if (view == KeyCode.F1) return sb.ToString();
        Element grid = view == KeyCode.F2
            ? t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current!
            : t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL").Current!;
        Dump(grid, sb);
        return sb.ToString();

        static void Dump(Element e, System.Text.StringBuilder sb)
        {
            var b = e.Layout.AbsoluteBorderBox;
            sb.Append(e.GetType().Name).Append(' ').Append((e as TextElement)?.Content)
              .Append($" {b.X} {b.Y} {b.Width} {b.Height}\n");
            foreach (var c in e.Children) Dump(c, sb);
        }
    }

    private static string Trail(Element root, string id)
    {
        var sb = new System.Text.StringBuilder();
        Walk(FindById(root, id)!);
        return sb.ToString();

        void Walk(Element e)
        {
            if (e is TextElement text) sb.Append(text.Content).Append('|');
            foreach (var c in e.Children) Walk(c);
        }
    }

    private static Element? FindById(Element e, string id)
    {
        if (e.AutomationId == id) return e;
        foreach (var c in e.Children)
            if (FindById(c, id) is { } found) return found;
        return null;
    }

    /// <summary>The grid keeps its rows of tiles across builds, and a tile is made with a
    /// placeholder while its picture decodes: the decode landing has to reach it all the same.</summary>
    [Fact]
    public void ADecodeThatLands_ReachesItsTileInAKeptRow()
    {
        using var t = new DiffViewTests.Fixture();
        WritePng(Path.Combine(t.Left, "a-picture.png"), 200, 150);
        for (int i = 0; i < 20; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails
        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");

        t.Session.PumpUntil(() => list.Current is { } l && HasThumbnail(l), System.TimeSpan.FromSeconds(10));

        Assert.True(HasThumbnail(list.Current!), "the decoded picture never reached its tile");

        // The thumbnail fills its image area; the kind icons and the placeholder are drawn at a size.
        static bool HasThumbnail(Element e) =>
            (e is ImageElement && e.Box.Width == Dimension.Percent(100)) || e.Children.Any(HasThumbnail);
    }

    /// <summary>A row made again hands back the tiles that did not change, a tile showing its
    /// picture among them: a cursor move along the row leaves that tile as it was.</summary>
    [Fact]
    public void ATileShowingItsPicture_IsHandedBackWhenItsRowIsMadeAgain()
    {
        using var t = new DiffViewTests.Fixture();
        WritePng(Path.Combine(t.Left, "a-picture.png"), 200, 150);
        for (int i = 0; i < 20; i++) t.WriteLeft($"f{i:00}.txt", "x");
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails
        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");
        t.Session.PumpUntil(() => list.Current is { } l && Thumbnail(l) is not null, System.TimeSpan.FromSeconds(10));

        // "..", the picture, f00, f01, …: the cursor moves along the picture's row.
        t.PutCursorOn('L', "f00.txt");
        var image = Thumbnail(list.Current!)!;
        var tile = image.Parent!.Parent!;
        tile.AutomationId = "untouched";
        t.Press(KeyCode.Right);
        t.Session.PumpFrames(1);

        Assert.Equal("f01.txt", t.Rows('L')[t.Cursor('L')].Name);
        Assert.Same(image, Thumbnail(list.Current!));
        Assert.Equal("untouched", tile.AutomationId);

        static ImageElement? Thumbnail(Element e) =>
            e is ImageElement im && e.Box.Width == Dimension.Percent(100) ? im
                : e.Children.Select(Thumbnail).FirstOrDefault(x => x is not null);
    }

    /// <summary>Thumbnails that decode together build the view once: the cache calls back once
    /// per decode, and the app posts one build at a time, which shows every thumbnail decoded
    /// before it ran. A build posted per decode made a screenful of tiles a screenful of builds
    /// in one frame (45 builds for 44 thumbnails, up to 44 in a frame).</summary>
    [Fact]
    public void ThumbnailsThatLandTogether_BuildTheViewOnce()
    {
        const int Pictures = 8;
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < Pictures; i++) WritePng(Path.Combine(t.Left, $"picture{i}.png"), 200, 150);
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails; its frame starts the decodes
        var cache = t.Field<ThumbnailCache?>("_thumbsCache");
        Assert.NotNull(cache);

        // Every decode lands while the UI thread is not pumping, so their callbacks wait for the
        // same drain. The pause after the last one leaves its callback time to post.
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while ((cache.PendingCount > 0 || cache.Landed < Pictures) && sw.Elapsed < System.TimeSpan.FromSeconds(10))
            System.Threading.Thread.Sleep(5);
        Assert.Equal(Pictures, cache.Landed);
        System.Threading.Thread.Sleep(200);

        int builds = t.Field<int>("_builds");
        t.Session.PumpFrame();

        Assert.Equal(1, t.Field<int>("_builds") - builds);
        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");
        Assert.Equal(Pictures, Thumbnails(list.Current!).Count());

        static IEnumerable<ImageElement> Thumbnails(Element e) =>
            e is ImageElement im && e.Box.Width == Dimension.Percent(100) ? [im] : e.Children.SelectMany(Thumbnails);
    }

    // ── ThumbnailCache ───────────────────────────────────────────────────
    [Fact]
    public void ThumbnailCache_MissIsPendingThenClassifies()
    {
        using var mre = new System.Threading.ManualResetEventSlim();
        int decodes = 0;
        using var cache = new ThumbnailCache(() =>
        {
            System.Threading.Interlocked.Increment(ref decodes);
            mre.Set();
        });

        // A non-existent file: first Get enqueues a decode and reports Pending.
        var (img, status) = cache.Get(@"C:\does\not\exist.png", size: 123, mtime: default, targetPx: 128);
        Assert.Null(img);
        Assert.Equal(ThumbnailCache.Status.Pending, status);

        // That a decode was enqueued is counted, not sampled. PendingCount is in-flight work,
        // and a file that does not exist fails as fast as the decode can be dequeued — so
        // reading 1 there is a race the test thread only usually wins. It lost on the build
        // runner (expected 1, actual 0) and turned main red on an unrelated commit.
        Assert.True(mre.Wait(System.TimeSpan.FromSeconds(5)), "decode did not complete");
        Assert.Equal(1, System.Threading.Volatile.Read(ref decodes));
        // Deterministic in the other direction: the count is dropped before the callback runs.
        Assert.Equal(0, cache.PendingCount);

        // Now cached as Failed (undecodable), and repeat Gets don't re-enqueue.
        var (img2, status2) = cache.Get(@"C:\does\not\exist.png", size: 123, mtime: default, targetPx: 128);
        Assert.Null(img2);
        Assert.Equal(ThumbnailCache.Status.Failed, status2);
        Assert.Equal(0, cache.PendingCount);
        Assert.Equal(1, System.Threading.Volatile.Read(ref decodes));   // the hit decoded nothing
    }

    [Fact]
    public void ThumbnailCache_DecodesAndDownscalesARealImage()
    {
        var tmp = Path.Combine(Path.GetTempPath(), $"vesper-thumb-{Guid.NewGuid():N}.png");
        WritePng(tmp, 400, 300);
        try
        {
            using var mre = new System.Threading.ManualResetEventSlim();
            using var cache = new ThumbnailCache(mre.Set);
            var info = new FileInfo(tmp);

            var (_, status) = cache.Get(tmp, info.Length, info.LastWriteTime, targetPx: 64);
            Assert.Equal(ThumbnailCache.Status.Pending, status);
            Assert.True(mre.Wait(System.TimeSpan.FromSeconds(5)), "decode did not complete");

            var (img, ready) = cache.Get(tmp, info.Length, info.LastWriteTime, targetPx: 64);
            Assert.Equal(ThumbnailCache.Status.Ready, ready);
            Assert.NotNull(img);
            // Downscaled to fit the 64px box (longest side), aspect preserved (400x300 → 64x48).
            Assert.True(img!.IntrinsicSize.Width <= 64 && img.IntrinsicSize.Height <= 64);
        }
        finally { File.Delete(tmp); }
    }

    /// <summary>Detail lets Brief go (plan 17 round 10). The cursor's ref and Brief's scroll view's held
    /// the cell and the scroll view they last pointed at, and through their parents all of Brief behind
    /// Detail (its cells are held weakly, KeptElements). A build now lets go of a ref whose element left
    /// the window. Back in Brief, the build makes a new scroll view, opened where Brief was left, and
    /// makes the columns for that (round 10 step 15b; before it, step 15 made the columns for the start,
    /// where the new view opened, and earlier the columns left at the end were made in a view at the
    /// start, every column in view blank). Only the offset is kept, not the elements: the cells back are
    /// new ones.</summary>
    [Fact]
    public void Detail_LetsBriefGo_AndBriefComesBackWhereItWasLeft()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 400; i++) t.WriteLeft($"f{i:000}.txt", "x");
        t.Open();
        t.Press(KeyCode.F2, KeyModifiers.Ctrl);   // view: Brief
        t.Session.PumpFrames(2);
        t.Press(KeyCode.End);
        t.Session.PumpFrames(3);
        var made = BriefCellNames(t);
        Assert.Contains("f399.txt", made);
        Assert.DoesNotContain("f000.txt", made);
        var (cell, scrolled) = WeakBriefCell(t);
        Assert.True(scrolled > 0);

        t.Press(KeyCode.F1, KeyModifiers.Ctrl);   // view: Detail
        t.Session.PumpFrames(3);
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        System.GC.Collect();

        Assert.False(cell.IsAlive, "Brief outlived its view behind Detail");
        Assert.Null(t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current);
        Assert.Null(t.Field<Ref<BoxElement>>("_cursorRowL").Current);

        t.Press(KeyCode.F2, KeyModifiers.Ctrl);   // back to Brief
        t.Session.PumpFrames(3);
        var back = BriefCellNames(t);
        Assert.Equal(scrolled, t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current!.ScrollOffsetX);
        Assert.Contains("f399.txt", back);
        Assert.DoesNotContain("f000.txt", back);
        Assert.True(GridCursorNoBuildTests.BlankColumns(t) is [], "a column in view is not made");
        Assert.True(t.Field<Ref<BoxElement>>("_cursorRowL").Current is { IsHosted: true });

        t.Press(KeyCode.Home);   // the cursor to the start, out of view: Brief scrolls to it
        t.Session.PumpFrames(2);
        Assert.Contains("f000.txt", BriefCellNames(t));
        Assert.True(t.Field<Ref<BoxElement>>("_cursorRowL").Current is { IsHosted: true });
        Assert.True(GridCursorNoBuildTests.BlankColumns(t) is [], "a column in view is not made");
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (System.WeakReference Cell, float Scrolled) WeakBriefCell(DiffViewTests.Fixture t)
    {
        var scroll = t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current!;
        var cell = scroll.Children[0].Children.Last(c => c.Children.Count > 0).Children[0];
        return (new System.WeakReference(cell), scroll.ScrollOffsetX);
    }

    /// <summary>Detail lets Thumbnails go (plan 17 round 11). The thumbnail list's ref held the list it last
    /// pointed at, and through its parents the whole grid behind Detail. A build now lets go of it once it
    /// left the window, and keeps its height, which the next Thumbnails build sizes its page from as it did
    /// from the old list. Back in Thumbnails the page and the list's height are what they were. Over a
    /// full-shell view (the diff) the list is let go too, and the pane comes back scrolled where it was.</summary>
    [Fact]
    public void Detail_LetsThumbnailsGo_AndThumbnailsComeBackAsTheyWere()
    {
        using var t = new DiffViewTests.Fixture();
        for (int i = 0; i < 400; i++) t.WriteLeft($"f{i:000}.txt", "x");
        t.WriteRight("f399.txt", "y");
        t.Open();
        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // view: Thumbnails
        t.Session.PumpFrames(2);
        int page = t.Field<int[]>("_viewPage")[0];
        var (grid, height) = WeakThumbList(t);
        var thumbs = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL");

        t.Press(KeyCode.F1, KeyModifiers.Ctrl);   // view: Detail
        t.Session.PumpFrames(3);
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        System.GC.Collect();

        Assert.False(grid.IsAlive, "the thumbnail grid outlived its view behind Detail");
        Assert.Null(thumbs.Current);
        Assert.Equal(height, t.Field<float?[]>("_thumbListHeight")[0]);

        t.Press(KeyCode.F3, KeyModifiers.Ctrl);   // back to Thumbnails
        Assert.Equal(page, t.Field<int[]>("_viewPage")[0]);
        t.Session.PumpFrames(2);
        Assert.Equal(height, thumbs.Current!.Layout.AbsoluteContentBox.Height);
        Assert.Equal(page, t.Field<int[]>("_viewPage")[0]);

        t.Press(KeyCode.End);
        t.Session.PumpFrames(3);
        float scrolled = thumbs.Current!.ScrollOffsetY;
        Assert.True(scrolled > 0, "End did not scroll the grid");
        t.OpenDiffOn("f399.txt");
        Assert.True(t.DiffOpen);
        Assert.Null(thumbs.Current);
        t.Press(KeyCode.Escape);
        t.Session.PumpFrames(6);
        Assert.False(t.DiffOpen);
        Assert.Equal(scrolled, thumbs.Current!.ScrollOffsetY);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static (System.WeakReference Grid, float Height) WeakThumbList(DiffViewTests.Fixture t)
    {
        var list = t.Field<Ref<VirtualListElement<CommanderApp.ThumbRowItem>>>("_thumbVListL").Current!;
        return (new System.WeakReference(list), list.Layout.AbsoluteContentBox.Height);
    }

    /// <summary>The names on the Brief cells made, all columns.</summary>
    private static List<string> BriefCellNames(DiffViewTests.Fixture t) =>
        t.Field<Ref<ScrollViewElement>>("_briefScrollL").Current!.Children[0].Children
            .SelectMany(column => column.Children)
            .Select(cell => cell.Children.OfType<TextElement>().Single().Content)
            .ToList();

    private static void WritePng(string path, int w, int h)
    {
        using var bmp = new SkiaSharp.SKBitmap(w, h);
        using (var canvas = new SkiaSharp.SKCanvas(bmp)) canvas.Clear(SkiaSharp.SKColors.SlateBlue);
        using var img = SkiaSharp.SKImage.FromBitmap(bmp);
        using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90);
        using var fs = File.Create(path);
        data.SaveTo(fs);
    }
}
