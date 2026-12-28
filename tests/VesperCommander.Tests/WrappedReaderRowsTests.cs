using System.Reflection;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// The wrapped reader (Shift+F3 with W on) measures only the rows on or near the screen: every other
/// row's height is a guess from its line's length, replaced by the measured one when the row comes
/// near the screen, and the line at the top of the view stays at the top as the guesses above it
/// are replaced (WrappedRowIndex, CommanderApp.FitViewerHeights).
///
/// <para>Until plan 17 round 22 every line was measured at every width: a 1 MB markdown file of
/// 6,021 lines cost 2.6 MB a resize step on the UI thread (51–53 MB for a 20-step drag in a real
/// window) and the W toggle 13.5 MB, and the view kept its offset in pixels, so the line at the top
/// moved by hundreds of lines as the lines above it wrapped again. Suite scenario (n) is the first
/// test here: a resize of a wrapped file over 1 MB measures what is on screen, and its bytes do not
/// grow with the file.</para>
/// </summary>
public class WrappedReaderRowsTests
{
    // ── Suite scenario (n) ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A width step of the wrapped reader over a file of 1 MB or more measures the rows the list makes
    /// (those on screen, the one above them and a few more each way), not the file's lines, and a step's
    /// bytes stay what the rows on screen cost: a file four times as long costs no more.
    /// </summary>
    [Fact]
    public void AWidthStepOnABigWrappedFile_MeasuresTheRowsNearTheScreen_AndItsBytesDoNotGrowWithTheFile()
    {
        var small = Steps(lines: 1_000);
        var big = Steps(lines: 4_400);
        Assert.True(big.Bytes >= 1 << 20, $"the big file is {big.Bytes:N0} bytes: not a 1 MB file");

        foreach (var (what, run) in new[] { ("1,000 lines", small), ("4,400 lines", big) })
        {
            Assert.True(run.MaxMeasures <= run.RowsOnScreen + 16,
                $"{what}: a step measured up to {run.MaxMeasures} rows with {run.RowsOnScreen} on screen");
            Assert.True(run.MaxMeasures > 0, $"{what}: nothing measured: not a wrap test");
        }
        // The rows off screen cost nothing a step: no array the length of the file, no measure.
        Assert.True(big.KbPerStep <= small.KbPerStep * 1.5 + 4,
            $"a step of the 4,400-line file allocated {big.KbPerStep:0.0} KB, of the 1,000-line file {small.KbPerStep:0.0} KB");
        Assert.True(big.KbPerStep < 256, $"a step of the 4,400-line file allocated {big.KbPerStep:0.0} KB");
    }

    private static (long Bytes, int MaxMeasures, int RowsOnScreen, double KbPerStep) Steps(int lines)
    {
        using var t = new DiffViewTests.Fixture();
        string text = Text(lines);
        t.WriteLeft("big.txt", text);
        t.Open(wrap: true);
        OpenViewer(t, "big.txt");
        Settle(t);
        // Into the middle, where rows above and below are guesses.
        for (int i = 0; i < 20; i++) t.Press(KeyCode.PageDown);
        int max = 0;
        // Two warm passes over the widths (each width's lines laid out once), then the one counted.
        for (int pass = 0; pass < 3; pass++)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            for (int s = 0; s < 20; s++) max = System.Math.Max(max, Step(t, 1236 - 8 * (s + 1)));
            for (int s = 0; s < 20; s++) max = System.Math.Max(max, Step(t, 1236 - 8 * (19 - s)));
            long bytes = System.GC.GetAllocatedBytesForCurrentThread() - before;
            if (pass == 2)
                return (System.Text.Encoding.UTF8.GetByteCount(text), max, OnScreen(t).Count, bytes / 1024.0 / 40);
        }
        throw new System.InvalidOperationException();
    }

    private static int Step(DiffViewTests.Fixture t, int width)
    {
        int measures = Measures(t);
        t.Session.Window.SetClientSize(width, 820);
        Quiet(t);
        Assert.Equal(0, t.App.ViewerLateRows);
        return Measures(t) - measures;
    }

    // ── The line at the top ───────────────────────────────────────────────────────────────────────

    /// <summary>The line at the top of the view stays at the top through a resize, narrower and wider,
    /// and the share of it scrolled past stays. The view kept its offset in pixels, so in the middle of a
    /// long file the line at the top moved by hundreds of lines as the lines above it wrapped again.</summary>
    [Fact]
    public void TheLineAtTheTop_StaysAtTheTop_ThroughAResize()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("big.txt", Text(3_000));
        t.Open(wrap: true);
        OpenViewer(t, "big.txt");
        Settle(t);
        for (int i = 0; i < 30; i++) t.Press(KeyCode.PageDown);
        t.Press(KeyCode.Down);
        var (top, share) = TopLine(t);
        Assert.True(top > 100, $"only at line {top}: not the middle of the file");

        foreach (int width in Widths)
        {
            t.Session.Window.SetClientSize(width, 820);
            Quiet(t);
            var (now, nowShare) = TopLine(t);
            Assert.True(now == top && System.MathF.Abs(nowShare - share) < 0.01f,
                $"at {width} px line {now} ({nowShare:0.00} of it) is at the top, line {top} ({share:0.00}) was");
            AssertRowsOnScreenAreMeasured(t, $"at {width} px");
        }
    }

    /// <summary>A selection made on screen before a resize is there after it, and still on screen.</summary>
    [Fact]
    public void ASelectionOnScreen_IsThereAfterAResize_AndStillOnScreen()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("big.txt", Text(3_000));
        t.Open(wrap: true);
        OpenViewer(t, "big.txt");
        Settle(t);
        for (int i = 0; i < 30; i++) t.Press(KeyCode.PageDown);
        int top = TopLine(t).Row;
        var group = t.Field<TextSelectionGroup>("_viewerGroup");
        group.Anchor(top + 1, 3);
        group.ExtendTo(top + 3, 9);
        Quiet(t);
        string selected = group.SelectedText;
        Assert.True(selected.Length > 20);

        foreach (int width in Widths)
        {
            t.Session.Window.SetClientSize(width, 820);
            Quiet(t);
            Assert.True(group.HasSelection && group.SelectedText == selected, $"at {width} px the selection is gone");
            var lines = OnScreen(t).Select(r => r.Line).ToHashSet();
            Assert.True(lines.Contains(top + 1) && lines.Contains(top + 3),
                $"at {width} px the selected lines {top + 1}–{top + 3} are off screen ({lines.Min()}–{lines.Max()} are on it)");
        }
    }

    // ── Moves to far rows ─────────────────────────────────────────────────────────────────────────

    /// <summary>Find reveals a match far down the file on screen, with every row it brings on screen
    /// drawn at its measured height from the first frame.</summary>
    [Fact]
    public void Find_RevealsAFarMatchOnScreen_WithItsRowsMeasured()
    {
        using var t = new DiffViewTests.Fixture();
        var lines = Text(3_000).Split('\n');
        lines[2_710] = lines[2_710] + " needle";
        t.WriteLeft("big.txt", string.Join("\n", lines));
        t.Open(wrap: true);
        OpenViewer(t, "big.txt");
        Settle(t);

        t.Press(KeyCode.F, KeyModifiers.Ctrl);
        t.Session.Window.TypeText("needle");
        t.Session.PumpFrame();
        Quiet(t);

        Assert.Equal(0, t.App.ViewerLateRows);
        var rows = OnScreen(t);
        var hit = rows.SingleOrDefault(r => r.Line == 2_710);
        float viewport = Body(t).Layout.AbsoluteContentBox.Height;
        Assert.True(hit.Height > 0 && hit.Y >= -0.5f && hit.Y + hit.Height <= viewport + 0.5f,
            $"the match's line sits at {hit.Y:0.#}–{hit.Y + hit.Height:0.#} of a {viewport:0.#} px view ({rows.Count} rows on screen)");
        AssertRowsOnScreenAreMeasured(t, "after the reveal");
    }

    /// <summary>End and Ctrl+End reach the last line, its bottom at the view's bottom, and Home goes
    /// back to the first.</summary>
    [Fact]
    public void EndAndCtrlEnd_ReachTheLastLine_AndHomeGoesBack()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("big.txt", Text(3_000));
        t.Open(wrap: true);
        OpenViewer(t, "big.txt");
        Settle(t);
        int last = t.Field<string[]>("_viewerLines").Length - 1;

        foreach (var mods in new[] { KeyModifiers.Ctrl, KeyModifiers.None })
        {
            t.Press(KeyCode.End, mods);
            Quiet(t);
            Assert.Equal(0, t.App.ViewerLateRows);
            var rows = OnScreen(t);
            float viewport = Body(t).Layout.AbsoluteContentBox.Height;
            var end = rows.SingleOrDefault(r => r.Line == last);
            Assert.True(end.Height > 0 && System.MathF.Abs(end.Y + end.Height - viewport) <= 0.5f,
                $"{mods}+End: the last line ends at {end.Y + end.Height:0.#} of a {viewport:0.#} px view (lines {rows.Min(r => r.Line)}–{rows.Max(r => r.Line)} on screen)");
            AssertRowsOnScreenAreMeasured(t, $"{mods}+End");

            t.Press(KeyCode.Home);
            Quiet(t);
            Assert.Equal(0f, Body(t).ScrollOffsetY);
            Assert.Equal(0, OnScreen(t).Min(r => r.Line));
        }
    }

    // ── W ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>W on and off at the top of the file shows the rows a measure of every line shows, at
    /// their measured heights from the first frame; in the middle of the file it keeps the line at the
    /// top, where the view's offset in pixels had W on show a line far above it.</summary>
    [Fact]
    public void WOnAndOff_ShowsTheRowsAMeasureOfEveryLineShows_AndKeepsTheLineAtTheTop()
    {
        using var t = new DiffViewTests.Fixture();
        string text = Text(3_000);
        t.WriteLeft("big.txt", text);
        t.Open(wrap: false);
        OpenViewer(t, "big.txt", wrapped: false);
        Settle(t);

        t.Press(KeyCode.W);
        Assert.True(t.Wrap);
        var on = OnScreen(t);
        AssertStackedFromTheTop(t, on, "W on");
        Quiet(t);
        Assert.Equal(0, t.App.ViewerLateRows);

        t.Press(KeyCode.W);
        Assert.False(t.Wrap);
        var off = OnScreen(t);
        Assert.Equal(Enumerable.Range(0, off.Count), off.Select(r => r.Line));
        float lineHeight = (float)t.Invoke("get_DiffLineH")!;
        Assert.All(off, r => Assert.Equal(lineHeight, r.Height));

        // In the middle: the line at the top stays through W on and W off.
        for (int i = 0; i < 40; i++) t.Press(KeyCode.PageDown);
        Quiet(t);
        int top = TopLine(t).Row;
        t.Press(KeyCode.W);
        Quiet(t);
        Assert.Equal(top, TopLine(t).Row);
        AssertRowsOnScreenAreMeasured(t, "W on in the middle");
        t.Press(KeyCode.W);
        Quiet(t);
        Assert.Equal(top, TopLine(t).Row);
        Assert.Equal(0, t.App.ViewerLateRows);
    }

    /// <summary>The rows on screen from the top, each as tall as its line measured at the code width,
    /// each starting where the one before it ends: what measuring every line draws at the top.</summary>
    private static void AssertStackedFromTheTop(DiffViewTests.Fixture t, List<(int Line, float Y, float Height)> rows, string when)
    {
        Assert.True(rows.Count > 5, $"{when}: {rows.Count} rows on screen");
        float y = 0f;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            Assert.Equal(i, r.Line);
            Assert.True(System.MathF.Abs(r.Y - y) < 0.01f, $"{when}: line {i} starts at {r.Y}, the rows above end at {y}");
            Assert.True(System.MathF.Abs(MeasuredHeight(t, r.Line) - r.Height) < 0.01f, $"{when}: line {i} is {r.Height} px tall, it measures {MeasuredHeight(t, r.Line)}");
            y += r.Height;
        }
    }

    // ── harness ───────────────────────────────────────────────────────────────────────────────────

    // Narrower and wider, a few pixels and a few hundred, from the 1,236 px Settle leaves.
    private static readonly int[] Widths = [1232, 1228, 1200, 1100, 940, 1000, 1180, 1300, 1236];

    /// <summary>Lines of short words, long enough to take two to four rows, with a short line now and
    /// then; numbered, so no two are alike.</summary>
    private static string Text(int lines) =>
        string.Join("\n", Enumerable.Range(0, lines).Select(k => k % 7 == 3
            ? $"{k:00000} a short line"
            : $"{k:00000} " + string.Join(" ", Enumerable.Range(0, 30 + k % 23).Select(x => $"word{(k * 31 + x) % 97}")))) + "\n";

    private static void OpenViewer(DiffViewTests.Fixture t, string name, bool wrapped = true)
    {
        t.PutCursorOn('L', name);
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        Quiet(t);
        Assert.Equal("Ok", t.Field<object>("_viewerState").ToString());
        Assert.Equal(wrapped, t.Wrap);
    }

    /// <summary>A size change first, so the steps start from a body laid out at a width a resize gave it.</summary>
    private static void Settle(DiffViewTests.Fixture t)
    {
        t.Session.Window.SetClientSize(1236, 820);
        Quiet(t);
    }

    private static void Quiet(DiffViewTests.Fixture t)
    {
        for (int i = 0, idle = 0; i < 64 && idle < 3; i++)
            idle = t.Session.PumpFrame(System.TimeSpan.FromMilliseconds(16)) ? 0 : idle + 1;
    }

    private static int Measures(DiffViewTests.Fixture t) => t.App.ViewerRowMeasures;

    private static ScrollViewElement Body(DiffViewTests.Fixture t) => t.Field<Ref<ScrollViewElement>>("_viewerScrollRef").Current!;

    /// <summary>The line at the top of the view and the share of it scrolled past.</summary>
    private static (int Row, float Share) TopLine(DiffViewTests.Fixture t)
    {
        var tops = t.Field<float[]>("_viewerTops");
        float y = Body(t).ScrollOffsetY;
        int lo = 0, hi = tops.Length - 2;
        while (lo < hi) { int mid = (lo + hi + 1) / 2; if (tops[mid] <= y) lo = mid; else hi = mid - 1; }
        float height = tops[lo + 1] - tops[lo];
        return (lo, height > 0 ? (y - tops[lo]) / height : 0f);
    }

    /// <summary>The rows the view shows, by line, with their tops in the view and their heights as drawn.</summary>
    private static List<(int Line, float Y, float Height)> OnScreen(DiffViewTests.Fixture t)
    {
        var body = Body(t);
        var box = body.Layout.AbsoluteContentBox;
        var rows = new List<(int, float, float)>();
        foreach (var row in body.Children.Skip(1))
        {
            if (row.Children.Count < 2 || row.Children[0].Children.Count == 0) continue;
            if (row.Children[0].Children[0] is not TextElement number || !int.TryParse(number.Content, out int n)) continue;
            var b = row.Layout.AbsoluteBorderBox;
            float top = b.Y - box.Y - body.ScrollOffsetY;
            if (top + b.Height <= 0 || top >= box.Height) continue;
            rows.Add((n - 1, top, b.Height));
        }
        return rows;
    }

    /// <summary>What a row of <paramref name="line"/> measures to at the code width the body is laid out
    /// at: the reader's own measure, which is what measuring every line used for every row.</summary>
    private static float MeasuredHeight(DiffViewTests.Fixture t, int line)
    {
        float width = (float)t.Invoke("ViewerCodeWidth")!;
        return (float)t.Invoke("ViewerRowHeight", line, width)!;
    }

    /// <summary>Every row on screen is drawn at its measured height, and was measured before it was drawn.</summary>
    private static void AssertRowsOnScreenAreMeasured(DiffViewTests.Fixture t, string when)
    {
        Assert.Equal(0, t.App.ViewerLateRows);
        var rows = OnScreen(t);
        Assert.True(rows.Count > 5, $"{when}: {rows.Count} rows on screen");
        foreach (var r in rows)
            Assert.True(System.MathF.Abs(MeasuredHeight(t, r.Line) - r.Height) < 0.01f,
                $"{when}: line {r.Line} is drawn {r.Height:0.#} px tall, it measures {MeasuredHeight(t, r.Line):0.#}");
    }
}
