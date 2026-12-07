using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Headless;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// A window resize with the unwrapped reader (Shift+F3) or compare view (F3) open gives the
/// sideways pan the code column's new width, in the frame the resize lays out: the viewport, the
/// largest offset and the offset, and the frame drawn, are what a build from scratch at the new
/// width gives.
///
/// <para>Until plan 17 round 21 only a build gave the pan its viewport, and a resize of an
/// unwrapped view builds nothing. Widened with a line at its far right, the reader kept the old
/// offset, the line shifted with empty space after its end (a generated file with lines up to 307
/// characters, 1440 → 1700 px: viewport 1404, offset 541, where a build gives 1664 and 281);
/// narrowed again after a build, the compare view's pan stopped short of the line's end (largest
/// offset 1138 against 1268). The resize now leads the pan to the body's new width (LeadPanWidth)
/// and builds only when the scrollbar comes or goes; an offset the new width clamps moves the cells
/// on screen with no build (since step 8 of the same round: before it, a clamp built the view and
/// made every row on screen again, about 340 KB a 4 px step of the reader). The body's layout hook
/// (BodyLaidOut) checks the lead.</para>
/// </summary>
public class PanResizeTests
{
    [Fact]
    public void TheReader_WidenedAndNarrowedAtTheFarRight_PansAsAFreshBuildDoes_InOneFrame()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(60));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.PutCursorOn('L', "a.txt");
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        AtTheFarRight(t, "_viewerPan", "_viewerScrollRef");

        Resize(t, "_viewerPan", "_viewerScrollRef", 1700, builds: 0, "the reader widened at the far right");
        Resize(t, "_viewerPan", "_viewerScrollRef", 1440, builds: 0, "the reader narrowed again");
    }

    [Fact]
    public void TheCompareView_WidenedAndNarrowedBack_ReachesTheLineEndAgain_InOneFrame()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(60));
        t.WriteRight("a.txt", LongLines(60).Replace("word1 ", "WORD1 "));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.OpenDiffOn("a.txt");
        Assert.Equal("Ok", t.DiffState);
        AtTheFarRight(t, "_diffPan", "_diffScrollRef");
        var pan = t.Field<HorizontalPan>("_diffPan");
        float max = pan.MaxOffset;

        Resize(t, "_diffPan", "_diffScrollRef", 1700, builds: 0, "the compare view widened at the far right");
        Assert.True(pan.MaxOffset < max, "the wider window left the largest offset where it was: not a clamp test");
        Resize(t, "_diffPan", "_diffScrollRef", 1440, builds: 0, "the compare view narrowed back");
        // The line's end is in reach again: the largest offset is the narrow column's, and the view
        // went back to the end it was at.
        Assert.Equal(max, pan.MaxOffset);
        Assert.Equal(max, pan.Offset);
        float column = (float)typeof(CommanderApp).GetMethod("DiffCodeWidth", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(t.App, null)!;
        Assert.Equal(pan.ContentWidth - column, pan.MaxOffset, 2);
    }

    /// <summary>A resize that clamps no offset and keeps the scrollbar builds nothing: the pan takes
    /// the new viewport before the frame is laid out, and the thumb on screen takes its size from it
    /// in that frame, as a build at the new width draws it.</summary>
    [Fact]
    public void AResizeThatMovesNoCell_BuildsNothing_AndTheThumbTakesItsNewSizeInThatFrame()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(60));
        t.WriteRight("a.txt", LongLines(60).Replace("word1 ", "WORD1 "));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.PutCursorOn('L', "a.txt");
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        Fresh(t, "_viewerScrollRef");
        foreach (int width in new[] { 1460, 1500, 1380 })
            Resize(t, "_viewerPan", "_viewerScrollRef", width, builds: 0, $"the reader at the left margin, {width} px");

        t.Press(KeyCode.Escape);
        t.Session.PumpFrames(3);
        t.OpenDiffOn("a.txt");
        Assert.Equal("Ok", t.DiffState);
        Fresh(t, "_diffScrollRef");
        t.Session.Window.PressKey(KeyCode.Right);
        Quiet(t);
        foreach (int width in new[] { 1460, 1500, 1380 })
            Resize(t, "_diffPan", "_diffScrollRef", width, builds: 0, $"the compare view a step in, {width} px");
    }

    /// <summary>
    /// The lead is the body's last laid-out width plus what the window gained or lost since the
    /// body's layout hook read it. Here the hook is told the window was 60 px wider then than it
    /// was, so the lead comes out 60 px short, as it would wherever the body did not take all of the
    /// window's change: the resize moves the cells to the offset the short column clamps to, and
    /// the hook gives the pan the column laid out and moves them again, in the same frame, with no
    /// build (until step 8 of plan 17 round 21, two builds).
    /// </summary>
    [Fact]
    public void AWrongLead_IsCorrectedByTheBodysLayoutHook_InTheFrameItLaysOut()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(60));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.PutCursorOn('L', "a.txt");
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        AtTheFarRight(t, "_viewerPan", "_viewerScrollRef");

        var field = typeof(CommanderApp).GetField("_bodyLaidOutWindowWidth", BindingFlags.NonPublic | BindingFlags.Instance)!;
        float read = (float)field.GetValue(t.App)!;
        Assert.Equal(1440f, read);
        field.SetValue(t.App, read + 60f);

        Resize(t, "_viewerPan", "_viewerScrollRef", 1700, builds: 0, "the reader after a wrong lead", leadRight: false);
        // And the next resize leads from the width the hook read again.
        Resize(t, "_viewerPan", "_viewerScrollRef", 1440, builds: 0, "the reader narrowed after the corrected lead");
    }

    /// <summary>
    /// Widened until every line fits, the reader drops its scrollbar; narrowed again, the lines pan
    /// and it builds to bring the scrollbar back, with the footer's key hint. The build that
    /// dropped the scrollbar reconciled the footer into its place, so the old scrollbar element
    /// stayed in the tree: read as "a scrollbar on screen", it kept the narrowed view with none.
    /// </summary>
    [Fact]
    public void TheReader_WidenedUntilTheLinesFit_AndNarrowedAgain_BringsTheScrollbarBack()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", string.Join("\n", System.Linq.Enumerable.Range(0, 40).Select(k => $"{k:000} " + new string('x', 220))) + "\n");
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1100, 820);
        t.Session.PumpFrames(3);
        t.PutCursorOn('L', "a.txt");
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        Fresh(t, "_viewerScrollRef");
        var pan = t.Field<HorizontalPan>("_viewerPan");
        Assert.True(pan.CanPan, "the lines fit at 1,100 px: not a test of the scrollbar coming back");
        int wide = 1100 + (int)MathF.Ceiling(pan.MaxOffset) + 40;

        Resize(t, "_viewerPan", "_viewerScrollRef", wide, builds: 1, "the reader widened until the lines fit");
        Assert.False(pan.CanPan);
        Resize(t, "_viewerPan", "_viewerScrollRef", 1100, builds: 1, "the reader narrowed until the lines pan");
        Assert.True(pan.CanPan);
    }

    // ── harness ──────────────────────────────────────────────────────────

    /// <summary>Built at the width laid out, then panned as far right as the longest line goes.</summary>
    private static void AtTheFarRight(DiffViewTests.Fixture t, string panField, string scrollRef)
    {
        Fresh(t, scrollRef);
        t.Session.Window.PressKey(KeyCode.Right, KeyModifiers.Ctrl);
        Quiet(t);
        var pan = t.Field<HorizontalPan>(panField);
        Assert.True(pan.CanPan && pan.Offset > 0 && pan.Offset == pan.MaxOffset, "the view is not at the far right of a long line");
    }

    /// <summary>One resize: one frame drawn, <paramref name="builds"/> builds, and the pan and the
    /// frame what a build from scratch at the new width gives, every row on screen made again. The
    /// pan has its new viewport before the frame is laid out (the lead): the body's layout hook
    /// alone would give it too, in the same frame, but only after laying out the cells on screen
    /// at the new width, to lay them out again when the offset moved.</summary>
    private static void Resize(DiffViewTests.Fixture t, string panField, string scrollRef, int width, int builds, string what,
        bool leadRight = true)
    {
        var pan = t.Field<HorizontalPan>(panField);
        int before = Builds(t);
        t.Session.Window.SetClientSize(width, 820);
        float led = pan.ViewportWidth;
        Assert.Equal(1, Quiet(t));
        Assert.True(builds == Builds(t) - before, $"{what}: {Builds(t) - before} builds, expected {builds}");
        var resized = (pan.ViewportWidth, pan.MaxOffset, pan.Offset);
        var drawn = Pixels(t.Session);

        Fresh(t, scrollRef);
        var fresh = (pan.ViewportWidth, pan.MaxOffset, pan.Offset);
        Assert.True(resized == fresh,
            $"{what}: the resize left the pan at viewport {resized.ViewportWidth:0.#}, max {resized.MaxOffset:0.#}, offset {resized.Offset:0.#}; " +
            $"a build gives {fresh.ViewportWidth:0.#}, {fresh.MaxOffset:0.#}, {fresh.Offset:0.#}");
        Assert.True(drawn.AsSpan().SequenceEqual(Pixels(t.Session)), $"{what}: the frame drawn differs from a fresh build's");
        // A wrong lead (leadRight false) is a wrong viewport before the frame, which the frame corrects.
        Assert.True((led == fresh.ViewportWidth) == leadRight,
            $"{what}: before the frame was laid out the pan's viewport was {led:0.#}, a build gives {fresh.ViewportWidth:0.#}");
    }

    /// <summary>A build from scratch: every row on screen made again, and the whole window built.</summary>
    private static void Fresh(DiffViewTests.Fixture t, string scrollRef)
    {
        var list = t.Field<Ref<ScrollViewElement>>(scrollRef).Current!;
        list.GetType().GetMethod("InvalidateRows")!.Invoke(list, null);
        t.MarkDirty();
        Quiet(t);
    }

    private static int Quiet(DiffViewTests.Fixture t)
    {
        int frames = 0;
        for (int i = 0; i < 16; i++)
            if (t.Session.PumpFrame(System.TimeSpan.FromMilliseconds(16))) frames++;
        return frames;
    }

    private static byte[] Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelSpan().ToArray();
    }

    private static int Builds(DiffViewTests.Fixture t) => t.Field<int>("_builds");

    /// <summary>Every third line about 300 characters, wider than the code column at any width
    /// here; the rest short.</summary>
    private static string LongLines(int count) =>
        string.Join("\n", System.Linq.Enumerable.Range(0, count).Select(k => k % 3 == 0
            ? $"{k:000} " + string.Join(" ", System.Linq.Enumerable.Range(0, 50).Select(x => $"word{(k * 31 + x) % 97}"))
            : $"{k:000} short")) + "\n";
}
