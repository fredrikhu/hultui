using System.Reflection;
using System.Web;
using HultUI.Core.Accessibility;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Platform;
using HultUI.Headless;
using HultUI.Rendering.Skia;
using HultUI.Tests.Shared;
using Junction.Git;
using Junction.GitLab;
using Xunit;

namespace Junction.Tests.GitLab;

/// <summary>
/// Phase 4, hosted against recordings and a real local origin carrying the merge request's
/// head: the review opens as a base-to-head compare with the threads woven into the diff, a
/// thread card is exactly as tall as the row the virtualised list gives it, the caret and the
/// range are placed from the keyboard and posted with the position GitLab expects, the
/// composer keeps its focus through a rebuild, comments and replies are written as rich text
/// and sent as Markdown, and a review's drafts stay pending until they are submitted together.
/// </summary>
public class ReviewTests
{
    private const string Api = "/api/v4";
    private const string File = "src/api/Orders.cs";
    private const string MrList = $"GET {Api}/projects/7781/merge_requests?state=opened&order_by=updated_at&sort=desc&with_merge_status_recheck=true&per_page=100&page=1";
    private const string Discussions = $"GET {Api}/projects/7781/merge_requests/412/discussions?per_page=100&page=1";
    private const string Drafts = $"GET {Api}/projects/7781/merge_requests/412/draft_notes?per_page=100&page=1";
    private const string Thread1 = "6a9c1e0f3d2b4a5c6d7e8f9012345678abcdef01";

    [Fact]
    public void ALineCodeIsTheShaOfThePathAndBothCounters()
    {
        // sha1("abc") is a9993e36…, the textbook vector.
        Assert.Equal("a9993e364706816aba3e25717850c26c9cd0d89d_12_14", JunctionApp.LineCode("abc", 12, 14));
    }

    [Fact]
    public void APositionCarriesTheSideAndTheRangeGitLabExpects()
    {
        var context = new JunctionApp.ReviewLine(true, 19, 19, "x_19_19", null);
        var added = new JunctionApp.ReviewLine(true, null, 21, "x_19_21", "new");
        var single = JunctionApp.PositionFor("b", "h", "s", File, File, context, context);
        Assert.Equal(19, single.NewLine);
        Assert.Equal(19, single.OldLine);          // a context line is on both sides
        Assert.Null(single.LineRange);

        var range = JunctionApp.PositionFor("b", "h", "s", File, File, context, added);
        Assert.Equal(21, range.NewLine);
        Assert.Null(range.OldLine);                // an added line has no old number
        Assert.Equal("x_19_19", range.LineRange!.Start!.LineCode);
        Assert.Null(range.LineRange.Start.Type);   // unchanged: no type, as GitLab reports it
        Assert.Equal("new", range.LineRange.End!.Type);

        var deleted = new JunctionApp.ReviewLine(false, 30, null, "x_30_31", "old");
        var old = JunctionApp.PositionFor("b", "h", "s", File, File, deleted, deleted);
        Assert.Equal(30, old.OldLine);
        Assert.Null(old.NewLine);
    }

    [Fact]
    public void TheReviewOpensOnTheRequestsRefsAndShowsItsThreads()
    {
        Hosted((repo, origin, session, app) =>
        {
            app.StartReview(repo.Path, 412);
            try { session.PumpUntil(() => app.ReviewReady, TimeSpan.FromSeconds(20)); }
            catch (TimeoutException) { throw new Xunit.Sdk.XunitException("review never became ready: " + app.ReviewState); }
            // The head came down under the remote's namespace, as Checkout locally leaves it.
            Assert.Equal(origin.Head, repo.Git("rev-parse", "refs/remotes/origin/merge-requests/412").Stdout.Trim());

            session.PumpUntil(() => ById(session, "review-thread") is not null, TimeSpan.FromSeconds(20));
            Assert.True(TreeHas(session, "2 threads · 1 unresolved"));
            Assert.NotNull(ById(session, "review-mark"));         // the thread's line carries the mark
            Assert.NotNull(ById(session, "review-plus"));         // every other line the +
            Assert.NotNull(ById(session, "review-legend"));
            Assert.True(TreeHas(session, "Refunds should not count voided tenders."));
            // The tree's pill: Orders.cs has one thread and it is unresolved.
            Assert.NotNull(ById(session, "review-file-pill"));
        });
    }

    /// <summary>A refresh that brings a thread the reader has not seen tags it <i>new</i>
    /// until the card is opened; the threads the review started with never are.</summary>
    [Fact]
    public void AThreadARefreshBringsInIsNewUntilOpened()
    {
        int loads = 0;
        var handler = Routes()
            .Map(Discussions, _ =>
            {
                loads++;
                var json = FakeGitLabHandler.Recording("discussions");
                if (loads > 1)
                    json = "[" + "{\"id\":\"late\",\"individual_note\":false,\"notes\":[{\"id\":7001,\"type\":\"DiffNote\",\"body\":\"Late to the party.\",\"author\":{\"id\":9,\"username\":\"tbrandt\",\"name\":\"Tomas Brandt\"},\"created_at\":\"2026-09-12T12:00:00.000Z\",\"system\":false,\"resolvable\":true,\"resolved\":false,\"position\":{\"position_type\":\"text\",\"old_path\":\"src/api/Orders.cs\",\"new_path\":\"src/api/Orders.cs\",\"new_line\":20}}]},"
                        + json.TrimStart('[');
                return FakeGitLabHandler.Json(json);
            });
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            Assert.Null(Tag(session, "new"));

            app.RefreshHosted(repo.Path);
            session.PumpUntil(() => TreeHas(session, "Late to the party."), TimeSpan.FromSeconds(20));
            session.PumpFrames(2);
            Assert.NotNull(Tag(session, "new"));

            // Opening it is having seen it.
            var card = LayoutProbe.Descendants<Element>(Root(session)!, e => e.AutomationId == "review-thread").First();
            session.Window.Click(card);
            session.PumpUntil(() => Tag(session, "new") is null, TimeSpan.FromSeconds(10));
        }, handler);

        static TextElement? Tag(HeadlessSession session, string word) =>
            Root(session) is { } root ? LayoutProbe.Descendants<TextElement>(root, t => t.Content == word).FirstOrDefault() : null;
    }

    [Fact]
    public void AThreadCardIsExactlyAsTallAsTheRowTheListGivesIt()
    {
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            session.PumpFrames(2);

            // Collapsed first, then opened: both heights are measured, both must hold.
            AssertCardFitsItsRow(session);
            session.Window.Click(ById(session, "review-thread")!);
            session.PumpUntil(() => TreeHas(session, "Good catch, fixed in the next push."), TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.True(TreeHas(session, "Thread on lines 23–25 (new)"));
            AssertCardFitsItsRow(session);
        });
    }

    /// <summary>A note written in markdown — a heading, a paragraph long and bold enough that
    /// its weight changes its height, nested and task lists, a quote and a fenced block — is
    /// measured the way it is drawn, so its card still fits the row it was given. Measured
    /// without its spans the same card comes out ~4px taller than its row.</summary>
    [Fact]
    public void AMarkdownNoteIsMeasuredTheWayItIsDrawn()
    {
        var bold = string.Join(" ", Enumerable.Repeat("**a refund that splits across tenders must skip the voided ones**", 120));
        var note = string.Join("\n", [
            "## Voided tenders",
            "",
            bold + " and _then_ `Refunds()` counts what is left.",
            "",
            "- one item",
            "- two",
            "  1. nested",
            "- [x] checked",
            "",
            "> quoted reply",
            "",
            "```csharp",
            "var refunds = tenders.Where(t => !t.Voided);",
            "```",
        ]);
        var handler = Routes().Map(Discussions, _ => FakeGitLabHandler.Json(FakeGitLabHandler.Recording("discussions")
            .Replace("\"Refunds should not count voided tenders.\"", System.Text.Json.JsonSerializer.Serialize(note))));
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            session.PumpFrames(2);
            AssertCardFitsItsRow(session);

            session.Window.Click(ById(session, "review-thread")!);
            session.PumpUntil(() => TreeHas(session, "Good catch, fixed in the next push."), TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.True(TreeHas(session, "var refunds = tenders"));    // the fence's code…
            Assert.False(TreeHas(session, "```"));                      // …without the fence
            Assert.False(TreeHas(session, "## "));
            var paragraph = LayoutProbe.Descendants<TextElement>(Root(session)!, t => t.Content.StartsWith("a refund that splits")).Single();
            Assert.Contains(paragraph.Spans!, s => s.Weight == HultUI.Core.Styling.FontWeight.SemiBold);
            Assert.True(LayoutProbe.Painted(paragraph).Height > 40f, "the bold paragraph wraps");
            AssertCardFitsItsRow(session);
        }, handler);
    }

    /// <summary>
    /// A window resize measures the review's cards again at the new width with lines unwrapped,
    /// once a step and with no build (the rows fitted in place), so a card whose note wraps still
    /// fits its row. Until plan 17 round 15 only a wrapped diff was measured again on a resize: each
    /// card kept the height of the width it was first measured at and laid its text out at the new
    /// one, until something else built the view; until round 16 each step built the view for it.
    /// The widths cross no breakpoint, so nothing else builds.
    /// </summary>
    [Fact]
    public void AResizeMeasuresTheCardsAgain_WithLinesUnwrapped()
    {
        var note = string.Join(" ", Enumerable.Repeat("a refund that splits across tenders must skip the voided ones", 24));
        var handler = Routes().Map(Discussions, _ => FakeGitLabHandler.Json(FakeGitLabHandler.Recording("discussions")
            .Replace("\"Refunds should not count voided tenders.\"", System.Text.Json.JsonSerializer.Serialize(note))));
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            session.PumpFrames(2);
            session.Window.Click(ById(session, "review-thread")!);
            session.PumpUntil(() => TreeHas(session, "Good catch, fixed in the next push."), TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            AssertCardFitsItsRow(session);
            float tall = LayoutProbe.Painted(ById(session, "review-thread")!).Height;
            // Until the review's loads have all landed: a build of their own inside a step is not the step's.
            // (The repository's watcher, which would reload it after the review's fetch, is let go in Hosted.)
            DiffScrollTests.Quiet(session, app);

            foreach (int width in new[] { 1600, 1520, 1500, 1460, 1900, 1440 })
            {
                int builds = app.Builds, chrome = app.ChromeBuilds, passes = app.DiffHeightPasses;
                session.Window.SetClientSize(width, 900);
                int frames = FramesDrawn(session);
                Assert.True((frames, app.Builds - builds, app.ChromeBuilds - chrome, app.DiffHeightPasses - passes) == (1, 0, 0, 1),
                    $"at {width} px: {frames} frames, {app.Builds - builds} builds, {app.ChromeBuilds - chrome} chrome part builds, {app.DiffHeightPasses - passes} measures of the rows");
                AssertCardFitsItsRow(session);
            }

            // The Commit view's file list splitter dragged beside the cards: the same, each step
            // measured at the width the step leaves the diff (before round 15, at the width of the
            // frame before, and the check after the frame built and drew it again; until round 16
            // each step built the view).
            var files = ((HultUI.Core.Reactivity.Ref<ScrollViewElement>)typeof(JunctionApp)
                .GetField("_fileScrollRef", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!).Current!;
            float edge = files.Layout.AbsoluteBorderBox.Right;
            var handle = LayoutProbe.Descendants<SplitterHandleElement>(Root(session), h => h.Layout.AbsoluteBorderBox.Height > 0)
                .MinBy(h => MathF.Abs(h.Layout.AbsoluteBorderBox.X - edge))!;
            var box = handle.ScreenBorderBox;
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            session.Window.MoveMouse(x, y);
            session.Window.MouseDown(x, y);
            DiffScrollTests.Quiet(session, app);
            foreach (var step in new[] { 40f, 40f, -120f, 60f })
            {
                int builds = app.Builds, chrome = app.ChromeBuilds;
                x += step;
                session.Window.MoveMouse(x, y);
                Assert.Equal(1, FramesDrawn(session));
                Assert.Equal((0, 0), (app.Builds - builds, app.ChromeBuilds - chrome));
                AssertCardFitsItsRow(session);
            }
            session.Window.MouseUp(x, y);
            FramesDrawn(session);

            // The steps moved the card's height, or they prove nothing.
            session.Window.SetClientSize(1900, 900);
            FramesDrawn(session);
            Assert.True(LayoutProbe.Painted(ById(session, "review-thread")!).Height < tall - 10f, "the note wraps the same at every width");
        }, handler);
    }

    /// <summary>Frames drawn over sixteen pumps of 16 ms, so whatever runs after a frame and asks
    /// for another is inside the count.</summary>
    private static int FramesDrawn(HeadlessSession session)
    {
        int frames = 0;
        for (int i = 0; i < 16; i++)
            if (session.PumpFrame(TimeSpan.FromMilliseconds(16))) frames++;
        return frames;
    }

    /// <summary>
    /// A card whose height changes after it was measured: its picture arrives a frame after
    /// the card opens, and its section opens on a click. Each time the row is measured again,
    /// so the card fits it throughout. Without the layout generation in the row signature the
    /// picture lands in a row still sized for its "loading" line.
    /// </summary>
    [Fact]
    public void ACardFitsItsRowAsItsPictureArrivesAndItsSectionOpens()
    {
        var note = string.Join("\n", [
            "Before and after:",
            "",
            "![shot](/uploads/0a1b2c3d/shot.png)",
            "",
            "| Tender | Note |",
            "|--------|------|",
            "| card | " + string.Join(" ", Enumerable.Repeat("a cell long enough to wrap inside its share of the card", 6)) + " |",
            "",
            "<details><summary>Logs</summary>",
            "",
            "hidden line one",
            "",
            "hidden line two",
            "",
            "</details>",
        ]);
        var handler = Routes()
            .Map(Discussions, _ => FakeGitLabHandler.Json(FakeGitLabHandler.Recording("discussions")
                .Replace("\"Refunds should not count voided tenders.\"", System.Text.Json.JsonSerializer.Serialize(note))))
            .Map($"GET {Api}/projects/7781/uploads/0a1b2c3d/shot.png", _ => FakeGitLabHandler.Bytes(FakeGitLabHandler.Png(800, 400)));
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            session.PumpFrames(2);
            session.Window.Click(ById(session, "review-thread")!);
            session.PumpUntil(() => ById(session, "md-image") is not null, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            // Wider than the card's text column, so scaled down to it with its ratio kept.
            var picture = LayoutProbe.Painted(ById(session, "md-image")!);
            Assert.True(picture.Width < 800f, $"picture {picture.Width} wide");
            Assert.Equal(MathF.Floor(picture.Width / 2), picture.Height);
            AssertCardFitsItsRow(session);

            Assert.False(TreeHas(session, "hidden line one"));
            // The picture pushed the section's summary below the window: scroll to it.
            for (int i = 0; i < 20 && LayoutProbe.Painted(ById(session, "md-details")!).Bottom > 860; i++)
            {
                session.Window.Wheel(900, 500, 0, -3);
                session.PumpFrames(2);
            }
            session.Window.Click(ById(session, "md-details")!);
            session.PumpFrames(2);
            Assert.True(TreeHas(session, "hidden line two"));
            AssertCardFitsItsRow(session);
        }, handler);
    }

    /// <summary>A GIF in a comment plays, with a button on it that pauses it; an SVG file is a picture too.</summary>
    [Fact]
    public void AGifPlaysAndPausesAndAnSvgIsShown()
    {
        var gif = GifFile.Write(80, 60, [0xFF0000, 0x00FF00, 0x0000FF], 0,
            [GifFrame.Fill(0, 0, 0, 80, 60), GifFrame.Fill(1, 0, 0, 80, 60), GifFrame.Fill(2, 0, 0, 80, 60)]);
        var note = "![moving](/uploads/0a1b2c3d/clip.gif)\n\n![badge](/uploads/0a1b2c3d/badge.svg)";
        var handler = Routes()
            .Map(Discussions, _ => FakeGitLabHandler.Json(FakeGitLabHandler.Recording("discussions")
                .Replace("\"Refunds should not count voided tenders.\"", System.Text.Json.JsonSerializer.Serialize(note))))
            .Map($"GET {Api}/projects/7781/uploads/0a1b2c3d/clip.gif", _ => FakeGitLabHandler.Bytes(gif, "image/gif"))
            .Map($"GET {Api}/projects/7781/uploads/0a1b2c3d/badge.svg", _ => FakeGitLabHandler.Bytes(
                "<svg xmlns='http://www.w3.org/2000/svg' width='90' height='20'><rect width='90' height='20' fill='green'/></svg>"u8.ToArray(), "image/svg+xml"));
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-thread") is not null);
            session.PumpFrames(2);
            session.Window.Click(ById(session, "review-thread")!);
            List<ImageElement> Shown() => LayoutProbe.Descendants<ImageElement>(Root(session)!, i => i.AutomationId == "md-image");
            session.PumpUntil(() => Shown().Count == 2, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            AssertCardFitsItsRow(session);
            Assert.Equal(new HultUI.Core.Primitives.Size(90, 20), Assert.IsType<SkiaSvgImageSource>(Shown()[1].Source).IntrinsicSize);

            var moving = Assert.IsType<SkiaAnimatedImageSource>(Shown()[0].Source);
            int frame = moving.CurrentFrame;
            session.PumpFrame(TimeSpan.FromMilliseconds(100));
            session.PumpFrame(TimeSpan.FromMilliseconds(1));
            Assert.Equal((frame + 1) % 3, moving.CurrentFrame);

            session.Window.Click(Named(session, "Pause the picture"));
            session.PumpFrames(2);
            Assert.False(moving.IsPlaying);
            frame = moving.CurrentFrame;
            for (int i = 0; i < 5; i++) session.PumpFrame(TimeSpan.FromMilliseconds(100));
            Assert.Equal(frame, moving.CurrentFrame);
            AssertCardFitsItsRow(session);

            session.Window.Click(Named(session, "Play the picture"));
            session.PumpFrames(2);
            Assert.True(moving.IsPlaying);
        }, handler);
    }

    private static void AssertCardFitsItsRow(HeadlessSession session) => AssertCardFitsItsRow(ById(session, "review-thread")!);

    /// <summary>The same for the card row <paramref name="inside"/> is, or is in: a thread's
    /// or the composer's.</summary>
    private static void AssertCardFitsItsRow(Element inside)
    {
        var outer = inside;
        while (outer.AutomationId is not ("review-thread" or "review-composer")) outer = outer.Parent!;
        var card = outer.Children[0];
        float row = LayoutProbe.Painted(outer).Height;
        float inner = LayoutProbe.Painted(card).Height;
        // The row is the card plus its 4px top and 8px bottom margin, to the pixel — a row
        // shorter than the card clips it, a taller one leaves a gap under it.
        Assert.True(Math.Abs(row - 12f - inner) <= 1f, $"row {row} vs card {inner}");
        Assert.True(inner > 30f, "the card has content");
    }

    [Fact]
    public void ArrowsPlaceTheCaretShiftExtendsTheRangeAndTheCommentIsPostedWhereGitLabExpectsIt()
    {
        var handler = Routes();
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);

            // Down lands on the first line (the hunk header is skipped); Shift+Down twice
            // extends over three context lines, 19–21 new.
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            Assert.Equal(1, app.ReviewCaret);
            Assert.NotNull(ById(session, "review-caret-row"));
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
            session.PumpFrames(2);
            Assert.Equal((1, 3), app.ReviewRange);

            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => ById(session, "review-composer") is not null, TimeSpan.FromSeconds(10));
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
            Assert.True(TreeHas(session, "New comment on lines 19–21 (new)"));
            var editor = (RichTextEditorElement)Focused(session)!;
            Assert.True(editor.SpellCheck);
            AssertCardFitsItsRow(editor);

            // Written as rich text: Markdown's own shortcut makes the word bold.
            session.Window.TypeText("Looks **wrong**");
            session.PumpFrames(2);
            Assert.Equal("Looks wrong", editor.Document.ToPlainText());

            // A rebuild of the whole tree — what every hosted refresh causes — leaves the
            // same editor focused with its text: the keyed row was kept, not replaced.
            app.RefreshHosted(repo.Path);
            session.PumpFrames(4);
            Assert.Same(editor, Focused(session));
            Assert.Equal("Looks wrong", editor.Document.ToPlainText());

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => handler.Seen.Any(s => s.Request.Method == System.Net.Http.HttpMethod.Post), TimeSpan.FromSeconds(10));
            var post = handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post);
            Assert.Equal($"{Api}/projects/7781/merge_requests/412/discussions", post.Request.RequestUri!.AbsolutePath);
            var form = HttpUtility.ParseQueryString(post.Body!);
            Assert.Equal("Looks **wrong**", form["body"]);   // the Markdown GitLab reads
            Assert.Equal("text", form["position[position_type]"]);
            Assert.Equal(repo.Git("rev-parse", "HEAD").Stdout.Trim(), form["position[base_sha]"]);
            Assert.Equal(File, form["position[new_path]"]);
            Assert.Equal("21", form["position[new_line]"]);
            Assert.Equal("21", form["position[old_line]"]);
            Assert.Equal(JunctionApp.LineCode(File, 19, 19), form["position[line_range][start][line_code]"]);
            Assert.Equal(JunctionApp.LineCode(File, 21, 21), form["position[line_range][end][line_code]"]);
            Assert.Equal("19", form["position[line_range][start][new_line]"]);
            Assert.Equal("21", form["position[line_range][end][old_line]"]);
            Assert.Null(form["position[line_range][start][type]"]);   // context: no side

            // Posted: the composer is gone and the range cleared.
            session.PumpUntil(() => ById(session, "review-composer") is null, TimeSpan.FromSeconds(10));
            Assert.Null(app.ReviewRange);
        }, handler);
    }

    /// <summary>The rows hear the pointer only while a range is dragged (plan 17, round 4: their
    /// move handler is passive and listens only then). A move along an idle row draws no frame;
    /// a drag from the + still grows the range over every row it crosses, and the release opens
    /// the composer.</summary>
    [Fact]
    public void DraggingFromThePlusGrowsTheRangeOverTheRowsCrossed_AndAnIdleMoveDrawsNoFrame()
    {
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);

            var plus = ById(session, "review-plus")!;
            var box = plus.WindowBorderBox;
            float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
            float rowHeight = plus.Parent!.Parent!.WindowBorderBox.Height;

            // Along the code of a line, nothing pressed: nothing changes, so nothing is drawn.
            session.Window.MoveMouse(x + 200, y);
            session.PumpFrames(2);
            session.Window.MoveMouse(x + 203, y);
            Assert.False(session.PumpFrame(), "a move along an idle review row drew a frame");

            session.Window.MoveMouse(x, y);
            session.PumpFrame();
            session.Window.MouseDown(x, y);
            session.PumpFrame();
            int first = app.ReviewCaret;
            Assert.True(first >= 0, "the press on the + placed no caret");
            session.Window.MoveMouse(x, y + rowHeight);
            session.PumpFrame();
            session.Window.MoveMouse(x, y + 2 * rowHeight);
            session.PumpFrame();
            Assert.Equal((first, first + 2), app.ReviewRange);

            session.Window.MouseUp(x, y + 2 * rowHeight);
            session.PumpUntil(() => ById(session, "review-composer") is not null, TimeSpan.FromSeconds(10));
            Assert.True(TreeHas(session, "New comment on lines 19–21 (new)"));
        });
    }

    [Fact]
    public void ARangeStopsWhereTheSideChanges()
    {
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);
            // Lines 19–21 are context, 22–26 old deletions then new additions. From line 21
            // (new side) Shift+Down cannot cross into the deletions.
            session.Window.PressKey(KeyCode.Down);
            session.Window.PressKey(KeyCode.Down);
            session.Window.PressKey(KeyCode.Down);
            session.Window.PressKey(KeyCode.Down, KeyModifiers.Shift);
            session.PumpFrames(2);
            Assert.Equal((3, 3), app.ReviewRange);
            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => ById(session, "review-composer") is not null, TimeSpan.FromSeconds(10));
            Assert.True(TreeHas(session, "range stops at the side boundary"));
        });
    }

    [Fact]
    public void StartReviewKeepsCommentsAsDraftsUntilTheyAreSubmittedTogether()
    {
        var drafts = new List<string>();
        var handler = Routes(drafts);
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.Down);
            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
            session.Window.TypeText("Keep for later");
            session.PumpFrames(2);

            session.Window.Click(Named(session, "Start review"));
            session.PumpUntil(() => handler.Seen.Any(s => s.Request.Method == System.Net.Http.HttpMethod.Post), TimeSpan.FromSeconds(10));
            var post = handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Post);
            Assert.Equal($"{Api}/projects/7781/merge_requests/412/draft_notes", post.Request.RequestUri!.AbsolutePath);
            Assert.Equal("Keep for later", HttpUtility.ParseQueryString(post.Body!)["note"]);

            // The strip counts the draft, the header says the review is on, the card is pending.
            session.PumpUntil(() => TreeHas(session, "1 comment pending"), TimeSpan.FromSeconds(10));
            Assert.NotNull(ById(session, "review-pending"));
            Assert.True(TreeHas(session, "Reviewing · 1 pending"));
            Assert.True(TreeHas(session, "not published yet") || TreeHas(session, "pending"));

            app.SubmitOpenReview(null);
            session.PumpUntil(() => handler.Seen.Any(s => s.Request.RequestUri!.AbsolutePath.EndsWith("/bulk_publish")), TimeSpan.FromSeconds(10));
            session.PumpUntil(() => ById(session, "review-pending") is null, TimeSpan.FromSeconds(10));
            // The reload lands after the submit; the drafts it no longer carries must not
            // resurrect the review from the value loaded before it.
            session.PumpUntil(() => !TreeHas(session, "Reviewing ·"), TimeSpan.FromSeconds(10));
            session.PumpFrames(5);
            Assert.False(TreeHas(session, "Reviewing ·"));
            Assert.Null(ById(session, "review-pending"));
        }, handler);
    }

    [Fact]
    public void AReplyAndAResolveGoToTheThread()
    {
        var handler = Routes();
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-reply") is not null, focusThread: Thread1);
            session.PumpFrames(2);

            // The field opens an editor in the card, focused, and the card grows to fit it.
            // Esc drops it, and leaves the review where it was.
            session.Window.Click(ById(session, "review-reply")!);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-reply-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            AssertCardFitsItsRow(Focused(session)!);
            session.Window.PressKey(KeyCode.Escape);
            session.PumpFrames(2);
            Assert.Null(ById(session, "review-reply-text"));
            Assert.NotNull(ById(session, "review-reply"));
            Assert.True(app.ReviewOpen);
            AssertCardFitsItsRow(ById(session, "review-reply")!);

            // Written as rich text, sent as Markdown: the backticks make code.
            session.Window.Click(ById(session, "review-reply")!);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-reply-text" }, TimeSpan.FromSeconds(10));
            session.Window.TypeText("Agreed, with `Refunds()`");
            session.PumpFrames(2);
            Assert.Equal("Agreed, with Refunds()", ((RichTextEditorElement)Focused(session)!).Document.ToPlainText());
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => handler.Seen.Any(s => s.Request.RequestUri!.AbsolutePath.EndsWith($"/discussions/{Thread1}/notes")), TimeSpan.FromSeconds(10));
            var post = handler.Seen.Single(s => s.Request.RequestUri!.AbsolutePath.EndsWith($"/discussions/{Thread1}/notes"));
            Assert.Equal("Agreed, with `Refunds()`", HttpUtility.ParseQueryString(post.Body!)["body"]);

            // Posted: the editor closes back into the field.
            session.PumpUntil(() => ById(session, "review-reply") is not null, TimeSpan.FromSeconds(10));
            Assert.Null(ById(session, "review-reply-text"));
            session.PumpFrames(2);
            session.Window.Click(Named(session, "Resolve"));
            session.PumpUntil(() => handler.Seen.Any(s => s.Request.Method == System.Net.Http.HttpMethod.Put), TimeSpan.FromSeconds(10));
            var put = handler.Seen.Single(s => s.Request.Method == System.Net.Http.HttpMethod.Put);
            Assert.Equal($"{Api}/projects/7781/merge_requests/412/discussions/{Thread1}", put.Request.RequestUri!.AbsolutePath);
            Assert.Equal("true", HttpUtility.ParseQueryString(put.Body!)["resolved"]);
        }, handler);
    }

    /// <summary>A picture pasted into a comment is uploaded and linked. The comment is not posted
    /// without it, and the editor keeps the focus and its text as the button goes busy and comes
    /// back and as the picture shows. A refused upload says why in the card, which grows for it.</summary>
    [Fact]
    public void APictureInACommentIsUploaded_AndTheCommentWaitsForIt()
    {
        using var arrives = new ManualResetEventSlim();
        var handler = Routes().MapJson(UploadRoute, "<html></html>", 413);
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            var editor = (RichTextEditorElement)Focused(session)!;
            session.Window.TypeText("See");

            PastePicture(session);
            session.PumpUntil(() => TreeHas(session, "Could not upload the picture: it is larger than gitlab.com allows"), TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.Same(editor, Focused(session));
            AssertCardFitsItsRow(editor);

            handler.Map(UploadRoute, _ => { arrives.Wait(TimeSpan.FromSeconds(30)); return Uploaded(); });
            PastePicture(session);
            Assert.False(TreeHas(session, "Could not upload the picture"));
            Assert.True(TreeHas(session, "Uploading picture…"));
            AssertCardFitsItsRow(editor);
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            Assert.True(TreeHas(session, "The picture is still uploading"));
            Assert.DoesNotContain(handler.Seen, Comments);
            Assert.Same(editor, Focused(session));

            arrives.Set();
            session.PumpUntil(() => !TreeHas(session, "Uploading picture…"), TimeSpan.FromSeconds(10));
            session.PumpUntil(() => editor.ImageResolver!("/uploads/0a1b2c/image.png") is { IsLoaded: true }, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.Same(editor, Focused(session));

            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => handler.Seen.Any(Comments), TimeSpan.FromSeconds(10));
            Assert.Equal("See\n\n![image](/uploads/0a1b2c/image.png)", HttpUtility.ParseQueryString(handler.Seen.Single(Comments).Body!)["body"]);
        }, handler);

        static bool Comments((System.Net.Http.HttpRequestMessage Request, string? Body) s) =>
            s.Request.Method == System.Net.Http.HttpMethod.Post && s.Request.RequestUri!.AbsolutePath.EndsWith("/discussions", StringComparison.Ordinal);
    }

    /// <summary>A reply likewise: held while the picture uploads, then sent with it.</summary>
    [Fact]
    public void APictureInAReplyIsUploaded_AndTheReplyWaitsForIt()
    {
        using var arrives = new ManualResetEventSlim();
        var handler = Routes().Map(UploadRoute, _ => { arrives.Wait(TimeSpan.FromSeconds(30)); return Uploaded(); });
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-reply") is not null, focusThread: Thread1);
            session.PumpFrames(2);
            session.Window.Click(ById(session, "review-reply")!);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-reply-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            var editor = (RichTextEditorElement)Focused(session)!;
            Assert.True(editor.SpellCheck);

            PastePicture(session);
            Assert.True(TreeHas(session, "Uploading picture…"));
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpFrames(2);
            Assert.DoesNotContain(handler.Seen, Replies);

            arrives.Set();
            session.PumpUntil(() => !TreeHas(session, "Uploading picture…"), TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            Assert.Same(editor, Focused(session));
            session.Window.PressKey(KeyCode.Enter, KeyModifiers.Ctrl);
            session.PumpUntil(() => handler.Seen.Any(Replies), TimeSpan.FromSeconds(10));
            Assert.Equal("![image](/uploads/0a1b2c/image.png)", HttpUtility.ParseQueryString(handler.Seen.Single(Replies).Body!)["body"]);
        }, handler);

        static bool Replies((System.Net.Http.HttpRequestMessage Request, string? Body) s) =>
            s.Request.RequestUri!.AbsolutePath.EndsWith($"/discussions/{Thread1}/notes", StringComparison.Ordinal);
    }

    /// <summary>Scrolled away with its row, the editor goes and the upload with it. The comment keeps
    /// its text, and says that the picture is not in it.</summary>
    [Fact]
    public void ACommentScrolledAwayWhileItsPictureUploads_SaysThePictureIsNotIn()
    {
        using var arrives = new ManualResetEventSlim();
        var handler = Routes().Map(UploadRoute, _ => { arrives.Wait(TimeSpan.FromSeconds(30)); return Uploaded(); });
        Hosted((repo, _, session, app) =>
        {
            session.Window.SetClientSize(1440, 420);
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(2);
            session.Window.TypeText("See");
            PastePicture(session);
            Assert.True(TreeHas(session, "Uploading picture…"));

            // Beside the card: over the editor the wheel is the editor's, once its text is taller than it.
            var row = ById(session, "review-composer")!.WindowBorderBox;
            void Wheel(int by, Func<bool> until)
            {
                for (int i = 0; i < 60 && !until(); i++) { session.Window.Wheel(row.X + 20, row.Y + 20, 0, by); session.PumpFrames(2); }
                Assert.True(until());
            }
            Wheel(-1, () => ById(session, "review-composer") is null);
            arrives.Set();
            Wheel(1, () => ById(session, "review-composer") is not null);

            session.PumpUntil(() => TreeHas(session, "Could not upload the picture: the text left the screen meanwhile"), TimeSpan.FromSeconds(10));
            Assert.Equal("See", ((RichTextEditorElement)ById(session, "review-composer-text")!).Document.ToPlainText());
            Assert.False(TreeHas(session, "Uploading picture…"));
        }, handler);
    }

    private const string UploadRoute = $"POST {Api}/projects/7781/uploads";

    private static System.Net.Http.HttpResponseMessage Uploaded() => FakeGitLabHandler.Json(
        """{"id":5,"alt":"image","url":"/uploads/0a1b2c/image.png","markdown":"![image](/uploads/0a1b2c/image.png)"}""", 201);

    private static void PastePicture(HeadlessSession session)
    {
        session.Window.Clipboard.SetData(new Dictionary<string, byte[]> { [ClipboardFormats.Png] = FakeGitLabHandler.Png(40, 30) });
        session.Window.PressKey(KeyCode.V, KeyModifiers.Ctrl);
        session.PumpFrames(2);
    }

    /// <summary>A caret or range move keeps the woven rows: the list makes again only the rows
    /// whose caret or range marks changed — two per key — and keeps every other row and its
    /// label. Anything else (here: expanding the threads) still makes them all again.</summary>
    [Fact]
    public void ACaretMove_MakesTheRowsItMovedBetween_AndKeepsTheRest()
    {
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
            session.PumpFrames(4);
            session.Window.PressKey(KeyCode.Down);
            session.PumpFrames(2);
            Assert.Equal(1, app.ReviewCaret);

            // Lines 1-3 are context (19-21, new side), 4 on are deletions: two Shift+Down band the
            // three, then a plain move clears the band onto line 4, and another moves on.
            void Step(KeyModifiers mods, int expected, string what)
            {
                var before = Rows(session);
                var caretBefore = ById(session, "review-caret-row");
                var label = Label(session);
                int made = app.DiffRowsMade;

                session.Window.PressKey(KeyCode.Down, mods);
                session.PumpFrames(2);

                Assert.True(app.DiffRowsMade - made == expected,
                    $"{what}: {app.DiffRowsMade - made} rows made, caret {app.ReviewCaret}, range {app.ReviewRange}");
                var after = Rows(session);
                Assert.Equal(before.Count, after.Count);
                Assert.Equal(before.Count - expected, before.Zip(after).Count(p => ReferenceEquals(p.First, p.Second)));
                var caret = ById(session, "review-caret-row");
                Assert.NotNull(caret);
                Assert.NotSame(caretBefore, caret);
                Assert.Same(label, Label(session));
            }

            Step(KeyModifiers.Shift, 2, "Shift+Down from line 1");
            Step(KeyModifiers.Shift, 2, "Shift+Down from line 2");
            Assert.Equal((1, 3), app.ReviewRange);
            Assert.Equal(3, Rows(session).Count(r => r is BoxElement { BackgroundColor: var c } && c == Junction.Theme.Nocturne.Accent900));
            Step(KeyModifiers.None, 4, "Down out of the band");
            Assert.Null(app.ReviewRange);
            Assert.Equal(0, Rows(session).Count(r => r is BoxElement { BackgroundColor: var c } && c == Junction.Theme.Nocturne.Accent900));
            Step(KeyModifiers.None, 2, "Down");
            Assert.Equal(5, app.ReviewCaret);

            // Expanding the threads changes what the cards show: the rows are made again.
            int beforeExpand = app.DiffRowsMade;
            session.Window.PressKey(KeyCode.E);
            session.PumpFrames(2);
            Assert.True(app.DiffRowsMade - beforeExpand > 10, $"{app.DiffRowsMade - beforeExpand} rows made after expanding");
        });
    }

    /// <summary>Typing in a comment — the composer's or a reply's — builds nothing while its
    /// formatting bar stays as it is: the card's row is kept, with the editor's focus, caret and
    /// undo, and every other row and label. When a button moves (the caret into a bold word), the
    /// window builds once, without the chrome, the list makes again the one card holding the
    /// editor, and the element in it is still the editor.</summary>
    [Fact]
    public void TypingAComment_KeepsItsCard_AndAButtonMovingMakesOnlyThatCardAgain()
    {
        Hosted((repo, _, session, app) =>
        {
            OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null && ById(session, "review-reply") is not null, focusThread: Thread1);
            session.PumpFrames(4);

            void TypeAndCheck(string text, string card)
            {
                SettleColours(session, app);
                int quiet = 0;
                foreach (var ch in text)
                {
                    var before = Rows(session);
                    var label = Label(session);
                    var editor = Focused(session);
                    int builds = app.Builds, made = app.DiffRowsMade;
                    session.Window.TypeText(ch.ToString());
                    session.PumpFrames(2);
                    Assert.Same(editor, Focused(session));
                    // Something outside the typing — the repository's watcher seeing the review's
                    // fetch — may rebuild the window meanwhile, and that weaves again; and the
                    // first character may build, the bar having been built before the editor was
                    // on screen. Otherwise a character builds nothing and makes no row.
                    if (app.Builds != builds) continue;
                    quiet++;
                    Assert.Equal(made, app.DiffRowsMade);
                    Assert.Equal(before, Rows(session));
                    Assert.Same(label, Label(session));
                }
                Assert.True(quiet >= text.Length - 3, $"{quiet} of {text.Length} characters typed without a rebuild from elsewhere");
                Assert.Contains(text.Replace("*", ""), ((RichTextEditorElement)Focused(session)!).Document.ToPlainText());
                Assert.NotNull(ById(session, card));
            }

            // A reply's editor is in its thread's card, and that card is the one made again.
            session.Window.Click(ById(session, "review-reply")!);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-reply-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(4);
            TypeAndCheck("Agreed", "review-reply-text");

            // The composer, on the caret's line.
            session.Window.Click(ById(session, "review-plus")!);
            session.PumpFrames(2);
            session.Window.PressKey(KeyCode.C);
            session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
            session.PumpFrames(4);
            TypeAndCheck("Not **this**", "review-composer");

            // The caret moving into the bold word lights the card's Bold button: the bar is in the
            // card made again, and it reads the editor on screen. That one key builds, once and
            // without the chrome, and makes the one row.
            var boldButton = () => LayoutProbe.Descendants<ButtonElement>(ById(session, "review-composer")!, b => b.AutomationId == "richtext-bold").Single();
            Assert.NotEqual(true, boldButton().AccessibleToggled);
            var typedIn = Focused(session);
            SettleColours(session, app);
            int moved = 0;
            for (int i = 0; i < 2; i++)
            {
                int builds = app.Builds, chrome = app.ChromeBuilds, made = app.DiffRowsMade;
                session.Window.PressKey(KeyCode.Left);
                Assert.Equal(0, app.ChromeBuilds - chrome);
                session.PumpFrames(2);
                if (app.Builds == builds) { Assert.Equal(made, app.DiffRowsMade); continue; }
                moved++;
                Assert.Equal(1, app.Builds - builds);
                Assert.Equal(1, app.DiffRowsMade - made);
            }
            Assert.Equal(1, moved);
            Assert.True(boldButton().AccessibleToggled);
            Assert.Same(typedIn, Focused(session));
        });
    }

    /// <summary>The diff list's realized rows, top to bottom (its first child is the spacer).</summary>
    private static List<Element> Rows(HeadlessSession session) =>
        Root(session) is { } root
            ? LayoutProbe.Descendants<Element>(root, e => e.Key == "diff:" + File).Single().Children.Skip(1).ToList()
            : [];

    /// <summary>The diff list's item label delegate.</summary>
    private static object? Label(HeadlessSession session)
    {
        var list = LayoutProbe.Descendants<Element>(Root(session)!, e => e.Key == "diff:" + File).Single();
        return list.GetType().GetProperty("AccessibleLabel")!.GetValue(list);
    }

    // ── Hosting ──────────────────────────────────────────────────────────────────────

    private static string MrJson(string baseSha, string headSha) =>
        "{\"id\":90412,\"iid\":412,\"project_id\":7781,\"title\":\"PC-1042: refund splitting\",\"state\":\"opened\"," +
        "\"source_branch\":\"feature/2.4.0/payments/PC-1042-refund-splitting\",\"target_branch\":\"main\"," +
        $"\"sha\":\"{headSha}\",\"web_url\":\"https://gitlab.com/acme/core-api/-/merge_requests/412\"," +
        "\"author\":{\"id\":42,\"username\":\"dosei\",\"name\":\"Dana Osei\"},\"updated_at\":\"2026-09-12T09:44:00.000Z\"," +
        $"\"diff_refs\":{{\"base_sha\":\"{baseSha}\",\"head_sha\":\"{headSha}\",\"start_sha\":\"{baseSha}\"}}}}";

    private static FakeGitLabHandler Routes(List<string>? drafts = null)
    {
        drafts ??= [];
        var h = new FakeGitLabHandler()
            .Map($"GET {Api}/projects/acme%2Fcore-api", "project")
            .Map($"GET {Api}/projects/7781/protected_branches?per_page=100&page=1", "protected_branches")
            .Map(MrList, "merge_requests_page1")
            .Map($"GET {Api}/projects/7781/merge_requests/412/approvals", "approvals")
            .Map(Discussions, "discussions")
            .MapJson($"GET {Api}/projects/7781/merge_requests/412/diffs?per_page=100&page=1",
                "[{\"old_path\":\"src/api/Orders.cs\",\"new_path\":\"src/api/Orders.cs\",\"new_file\":false,\"renamed_file\":false,\"deleted_file\":false}]")
            .MapJson($"GET {Api}/projects/7781/pipelines?order_by=updated_at&sort=desc&per_page=100&page=1", "[]")
            .Map(Drafts, _ => FakeGitLabHandler.Json("[" + string.Join(",", drafts) + "]"))
            .MapJson($"POST {Api}/projects/7781/merge_requests/412/discussions",
                "{\"id\":\"newthread\",\"individual_note\":false,\"notes\":[{\"id\":9001,\"type\":\"DiffNote\",\"body\":\"Looks wrong\",\"system\":false,\"resolvable\":true,\"resolved\":false}]}", 201)
            .Map($"POST {Api}/projects/7781/merge_requests/412/draft_notes", req =>
            {
                var body = req.Content!.ReadAsStringAsync().Result;
                var note = HttpUtility.ParseQueryString(body)["note"] ?? "";
                var json = "{\"id\":77,\"author_id\":42,\"merge_request_id\":90412,\"note\":\"" + note + "\",\"position\":{\"position_type\":\"text\"," +
                    "\"new_path\":\"src/api/Orders.cs\",\"old_path\":\"src/api/Orders.cs\",\"new_line\":19,\"old_line\":19}}";
                drafts.Add(json);
                return FakeGitLabHandler.Json(json, 201);
            })
            .Map($"POST {Api}/projects/7781/merge_requests/412/draft_notes/bulk_publish", _ =>
            {
                drafts.Clear();
                return new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.NoContent);
            })
            .MapJson($"POST {Api}/projects/7781/merge_requests/412/discussions/{Thread1}/notes",
                "{\"id\":9002,\"type\":\"DiscussionNote\",\"body\":\"Agreed\",\"system\":false,\"resolvable\":true,\"resolved\":false}", 201)
            .MapJson($"PUT {Api}/projects/7781/merge_requests/412/discussions/{Thread1}",
                "{\"id\":\"" + Thread1 + "\",\"individual_note\":false,\"notes\":[]}");
        return h;
    }

    private static AccessibilityNode? NodeOf(AccessibilityNode? node, ElementId id)
    {
        if (node is null) return null;
        if (node.ElementId == id) return node;
        foreach (var child in node.Children)
            if (NodeOf(child, id) is { } found) return found;
        return null;
    }

    private static IEnumerable<string?> Names(AccessibilityNode node) =>
        node.Children.SelectMany(c => Names(c).Prepend(c.Name));

    /// <summary>The composer is a row of the diff's list, whose items stand for its rows: nothing
    /// in it had a node, so a reader was told of no focus and could not read what was typed. The
    /// row that holds the focus is read through its elements now, and the other rows as they
    /// were.</summary>
    [Fact]
    public void AReaderReachesTheCommentBeingTyped()
    {
        Hosted((repo, _, session, app) =>
        {
            var bridge = session.Window.InstallAccessibilityBridge();
            AccessibilityClients.Force = true;
            try
            {
                OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
                session.PumpFrames(2);
                session.Window.PressKey(KeyCode.Down);
                session.PumpFrames(2);
                session.Window.PressKey(KeyCode.C);
                session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
                session.PumpFrames(4);

                // Its role and name, and the focus on it, told.
                var editor = (RichTextEditorElement)Focused(session)!;
                var node = NodeOf(bridge.CurrentTree, editor.Id)!;
                Assert.NotNull(node);
                Assert.Equal((AccessibilityRole.TextInput, "Comment"), (node.Role, node.Name));
                Assert.True(node.IsFocused);
                Assert.Equal(editor.Id, bridge.FocusedNode?.ElementId);

                // In the composer's item, with what the card holds, and every other row its item.
                var item = node.Parent!;
                Assert.Equal((AccessibilityRole.ListItem, "new comment"), (item.Role, item.Name));
                var names = Names(item).ToList();
                Assert.Contains(names, n => n?.StartsWith("New comment on ", StringComparison.Ordinal) == true);
                Assert.Contains("Add comment", names);
                Assert.Contains("Cancel comment", names);
                Assert.Contains("Bold", names);
                var list = item.Parent!;
                Assert.All(list.Children.Where(c => c != item), row =>
                {
                    Assert.Equal(AccessibilityRole.ListItem, row.Role);
                    Assert.Empty(row.Children);
                });
                Assert.Contains(list.Children, row => row.Name?.StartsWith("hunk", StringComparison.Ordinal) == true);

                // The first key brings Undo to life and makes the card again, which stays open; the
                // rest build no tree, and a reader reads what was typed, with the caret after it.
                session.Window.TypeText("L");
                session.PumpFrames(2);
                Assert.Same(editor, Focused(session));
                session.PumpFrame(TimeSpan.FromMilliseconds(120));
                session.PumpFrame(TimeSpan.FromMilliseconds(120));
                Assert.NotNull(NodeOf(bridge.CurrentTree, editor.Id));
                bridge.ClearDiffs();
                foreach (char c in "ooks")
                {
                    int trees = session.Window.AccessibilityTreesBuilt, builds = app.Builds;
                    session.Window.TypeText(c.ToString());
                    session.PumpFrames(2);
                    // Something outside the typing, the repository's watcher, may rebuild meanwhile.
                    if (app.Builds == builds) Assert.Equal(trees, session.Window.AccessibilityTreesBuilt);
                }
                Assert.Equal(4, bridge.Diffs.SelectMany(d => d.PropertyChanged)
                    .Count(c => c.PropertyName == AccessibilityProperties.Text && c.Node.ElementId == editor.Id));
                node = NodeOf(bridge.CurrentTree, editor.Id)!;
                Assert.Equal(("Looks", 5), (node.Text!.Text, node.Text.Caret));
                session.PumpFrame(TimeSpan.FromMilliseconds(120));
                session.PumpFrame(TimeSpan.FromMilliseconds(120));
                var fresh = AccessibilityTreeDiffer.Diff(bridge.CurrentTree, session.Window.AccessibilityTree);
                Assert.True(fresh.IsEmpty, "the tree is stale: " + string.Join(", ", fresh.PropertyChanged.Select(c => c.PropertyName)));
            }
            finally { AccessibilityClients.Force = null; }
        });
    }

    /// <summary>A comment being written with the focus elsewhere is its item, and Tab reaches
    /// it.</summary>
    [Fact]
    public void TheKeyboardReachesTheCommentAgain()
    {
        Hosted((repo, _, session, app) =>
        {
            var bridge = session.Window.InstallAccessibilityBridge();
            AccessibilityClients.Force = true;
            try
            {
                OpenReview(session, app, repo.Path, () => ById(session, "review-plus") is not null);
                session.PumpFrames(2);
                session.Window.PressKey(KeyCode.Down);
                session.PumpFrames(2);
                session.Window.PressKey(KeyCode.C);
                session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-composer-text" }, TimeSpan.FromSeconds(10));
                session.PumpFrames(4);
                var editor = (RichTextEditorElement)Focused(session)!;
                Element list = editor;
                while (list is not ScrollViewElement { IsFocusable: true }) list = list.Parent!;

                // The focus on the diff: the composer is its item.
                list.Focus();
                session.PumpFrames(2);
                Assert.Null(NodeOf(bridge.CurrentTree, editor.Id));
                Assert.Equal(list.Id, bridge.FocusedNode?.ElementId);

                // Tab walks the rows' controls, each one told with its node, up to the composer's.
                for (int i = 0; i < 20 && NodeOf(bridge.CurrentTree, editor.Id) is null; i++)
                {
                    session.Window.PressKey(KeyCode.Tab);
                    session.PumpFrames(2);
                    Assert.Equal(Focused(session)!.Id, bridge.FocusedNode?.ElementId);
                }
                var node = NodeOf(bridge.CurrentTree, editor.Id)!;
                Assert.NotNull(node);
                Assert.Equal("new comment", node.Parent!.Name);
            }
            finally { AccessibilityClients.Force = null; }
        });
    }

    /// <summary>A control focused in a review's row keeps the focus when the diff's colours land
    /// after the rows' first frame: the woven rows are kept and recoloured where they are (plan 17
    /// round 17). The landing used to weave again and make every row on screen again, and the focus
    /// went with its row (found by ae2020d2's diagnosis: the control Tab had just focused was in a
    /// remade row). The control is a code label, focused as a click focuses it: since plan 17 round
    /// 22 no code label is a Tab stop, and a press on a review's line begins a range.</summary>
    [Fact]
    public void AControlFocusedInARow_KeepsTheFocus_WhenTheColoursLand()
    {
        var colours = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Hosted((repo, _, session, app) =>
        {
            app.HighlightHold = colours.Task;
            app.StartReview(repo.Path, 412);
            session.PumpUntil(() => ById(session, "review-plus") is not null, TimeSpan.FromSeconds(20));
            DiffScrollTests.Quiet(session, app);
            Assert.True(app.HighlightsPending > 0, "the colours were not held");
            Assert.False(Coloured(session), "the rows were coloured before the colours were let land");

            // A control in a row with no key (a keyed card is kept by its key whatever the landing
            // does): a line's code label.
            Element list = ById(session, "review-plus")!;
            while (list is not ScrollViewElement { IsFocusable: true }) list = list.Parent!;
            Element? focused = LayoutProbe.Descendants<TextElement>(list, t => t.Selectable && t.IsFocusable)
                .FirstOrDefault(t => RowOf(list, t) is { Key: null });
            Assert.NotNull(focused);
            focused!.Focus();
            session.PumpFrames(2);
            Assert.Same(focused, Focused(session));
            int made = app.DiffRowsMade;

            colours.SetResult();
            session.PumpUntil(() => app.HighlightsPending == 0 && Coloured(session), TimeSpan.FromSeconds(20));
            DiffScrollTests.Quiet(session, app);

            Assert.Same(focused, Focused(session));
            Assert.True(focused!.IsHosted, "the focused control left the window");
            Assert.True(app.DiffRowsMade == made, $"{app.DiffRowsMade - made} rows made by the colours");
        });

        static Element? RowOf(Element list, Element? e)
        {
            for (; e?.Parent is { } parent; e = parent)
                if (ReferenceEquals(parent, list)) return e;
            return null;
        }

        static bool Coloured(HeadlessSession session) =>
            Root(session) is { } root && LayoutProbe.Descendants<TextElement>(root,
                t => t.Selectable && t.Content.StartsWith("changed ", StringComparison.Ordinal) && t.Spans is { Count: > 0 } s && s.Any(x => x.Color.A > 0)).Count > 0;
    }

    /// <summary>A reply is read the same way, in its thread's item.</summary>
    [Fact]
    public void AReaderReachesAReply_InItsThreadsItem()
    {
        Hosted((repo, _, session, app) =>
        {
            var bridge = session.Window.InstallAccessibilityBridge();
            AccessibilityClients.Force = true;
            try
            {
                OpenReview(session, app, repo.Path, () => ById(session, "review-reply") is not null, focusThread: Thread1);
                session.PumpFrames(2);
                session.Window.Click(ById(session, "review-reply")!);
                session.PumpUntil(() => Focused(session) is RichTextEditorElement { AutomationId: "review-reply-text" }, TimeSpan.FromSeconds(10));
                session.PumpFrames(4);

                var reply = (RichTextEditorElement)Focused(session)!;
                var node = NodeOf(bridge.CurrentTree, reply.Id)!;
                Assert.Equal("Reply to thread", node.Name);
                Assert.Equal(reply.Id, bridge.FocusedNode?.ElementId);
                var card = node.Parent!;
                Assert.Equal(AccessibilityRole.Group, card.Role);
                Assert.StartsWith("Thread on ", card.Name, StringComparison.Ordinal);
                Assert.Equal(AccessibilityRole.ListItem, card.Parent!.Role);
                Assert.Contains("thread", card.Parent.Name, StringComparison.Ordinal);
            }
            finally { AccessibilityClients.Force = null; }
        });
    }

    /// <summary>A local clone whose origin carries <c>refs/merge-requests/412/head</c>: the
    /// base commit writes forty lines of Orders.cs, the head rewrites lines 22–26, so the one
    /// hunk spans new lines 19–29 and the recorded thread on 23–25 has a line to sit on.</summary>
    /// <summary>
    /// Opens the review of request 412 and waits for <paramref name="ready"/>, then for what the opening
    /// set off to land (<see cref="SettleColours"/>), so a test starts from a review at rest.
    /// </summary>
    private static void OpenReview(HeadlessSession session, JunctionApp app, string path, Func<bool> ready, string? focusThread = null)
    {
        app.StartReview(path, 412, focusThread: focusThread);
        session.PumpUntil(ready, TimeSpan.FromSeconds(20));
        SettleColours(session, app);
    }

    /// <summary>
    /// Waits until the diff's colours have landed and the window has built nothing for a while. The
    /// colours are tokenized off the UI thread, and their landing builds the view and makes the rows on
    /// screen again, in colour. Left to the clock it lands a frame or two after the review shows, inside
    /// whatever a test does next: a key that makes two rows made 18-22, a focus held in a row's control
    /// was lost with the row, a typed character built twice (plan 17 round 15, 3 of 14 class runs on
    /// Windows: ACaretMove..., TheKeyboardReachesTheCommentAgain; TypingAComment... before ed2d0fb6's
    /// fix of its own).
    /// </summary>
    private static void SettleColours(HeadlessSession session, JunctionApp app)
    {
        session.PumpUntil(() => app.HighlightsPending == 0, TimeSpan.FromSeconds(20));
        DiffScrollTests.Quiet(session, app);
    }

    private static void Hosted(Action<TempRepo, TempRepo, HeadlessSession, JunctionApp> body, FakeGitLabHandler? handler = null)
    {
        using var repo = TempRepo.CreateWithInitialCommit();
        repo.Write(File, string.Join("", Enumerable.Range(1, 40).Select(i => $"line {i};\n")));
        repo.Git("add", "-A");
        repo.Git("commit", "-q", "-m", "orders");
        var baseSha = repo.Head;

        // The remote is gitlab.com as far as detection is concerned, and the local origin as
        // far as git is concerned: the same insteadOf a corporate mirror would use.
        using var origin = TempRepo.CreateEmpty();
        origin.Git("config", "receive.denyCurrentBranch", "ignore");
        repo.Git("remote", "add", "origin", "https://gitlab.com/acme/core-api.git");
        repo.Git("config", $"url.{origin.Path.Replace('\\', '/')}.insteadOf", "https://gitlab.com/acme/core-api.git");
        repo.Git("push", "-q", "origin", "main:main");

        repo.Git("checkout", "-q", "-b", "feature/2.4.0/payments/PC-1042-refund-splitting");
        repo.Write(File, string.Join("", Enumerable.Range(1, 40).Select(i => i is >= 22 and <= 26 ? $"changed {i};\n" : $"line {i};\n")));
        repo.Git("commit", "-q", "-am", "rewrite the refund split");
        var headSha = repo.Head;
        repo.Git("push", "-q", "origin", "HEAD:refs/merge-requests/412/head");
        origin.Git("update-ref", "HEAD", headSha);
        repo.Git("checkout", "-q", "main");
        repo.Git("branch", "-q", "-D", "feature/2.4.0/payments/PC-1042-refund-splitting");
        // Else src\api and refs\heads report a change when the app's git first lists them, and
        // the watcher reloads the repository 300 ms after it opened, inside the test.
        repo.Settle();

        handler ??= Routes();
        handler.MapJson($"GET {Api}/projects/7781/merge_requests/412", MrJson(baseSha, headSha));

        var store = new InMemoryCredentialStore();
        store.Write(GitLabAccounts.Service("gitlab.com"), GitLabAccounts.TokenAccount, "glpat-test");
        var settings = new JunctionSettingsData
        {
            RepositoryPaths = [repo.Path],
            ActiveRepoPath = repo.Path,
            Workspaces = [new WorkspaceData { Id = "w1", Name = "Tests", RepoPaths = [repo.Path] }],
            ActiveWorkspaceId = "w1",
        };
        settings.GitLabAccounts.Add(new GitLabAccountData
        {
            Host = "gitlab.com", WebBaseUrl = "https://gitlab.com", UserId = 42, Username = "dosei", Name = "Dana Osei",
            Kind = GitLabTokenKind.Pat, Scopes = ["api"], ExpiresAt = DateTimeOffset.UtcNow.AddDays(200),
        });

        using var session = HeadlessSession.Create(1440, 900);
        JunctionApp? app = null;
        try
        {
            app = new JunctionApp(session.Application, session.Window.Window, settings,
                credentialStore: store, gitLabHandler: _ => handler);
            session.Application.SetRoot(app.Mount());
            // The history and the GitLab mark. The mark says the repository's summary, which reads
            // its remotes, has landed: a review asked for before it fails at once ("not on
            // GitLab"), and in the app every way into one stands behind the mark. The history
            // alone did not say so: its log and the summary load apart, and a working-tree event
            // re-keys the summary and not the log.
            session.PumpUntil(() => TreeHas(session, "orders") && ById(session, "gitlab-mark") is not null,
                TimeSpan.FromSeconds(15));
            // A review fetches the request's head into the repository (refs/remotes/origin/merge-requests/
            // 412), and the repository's watcher tells that a debounce (300 ms) after the last file event:
            // the repository reloads, and the window builds again as five loads land. Left alone, that
            // lands inside whatever a test counts then: on Fedora, whose git starts in a few
            // milliseconds, in AResizeMeasuresTheCardsAgain's first splitter step every time, three builds
            // and three frames where the step makes one (9e470e7d, that test's own fix until this one). No
            // test here is about the repository changing on disk, so the watchers are let go before any
            // body runs (disposed, still listed, so a build does not start them again), as
            // ChromePartTests does; what the fetch brings, the review reads itself.
            foreach (var w in ((System.Collections.IDictionary)typeof(JunctionApp)
                         .GetField("_watchers", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(app)!).Values)
                ((IDisposable)w!).Dispose();
            body(repo, origin, session, app);
        }
        finally { app?.Dispose(); }
    }

    private static Element? Root(HeadlessSession session) =>
        (Element?)typeof(HultUI.Window)
            .GetField("_root", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(session.Window.Window);

    private static Element? Focused(HeadlessSession session) => session.Window.Window.FocusedElement;

    private static bool TreeHas(HeadlessSession session, string text) =>
        Root(session) is { } root &&
        LayoutProbe.Descendants<TextElement>(root, t => t.Content.Contains(text, StringComparison.Ordinal)).Count > 0;

    private static Element? ById(HeadlessSession session, string id) =>
        Root(session) is { } root
            ? LayoutProbe.Descendants<Element>(root, e => e.AutomationId == id).FirstOrDefault()
            : null;

    private static Element Named(HeadlessSession session, string name)
    {
        var el = Root(session) is { } root
            ? LayoutProbe.Descendants<Element>(root, e => e.AccessibleName == name).FirstOrDefault()
            : null;
        return el ?? throw new Xunit.Sdk.XunitException($"nothing on screen is named \"{name}\"");
    }
}
