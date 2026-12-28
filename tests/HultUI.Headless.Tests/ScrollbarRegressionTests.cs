using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Headless.Recording;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// The bar ScrollView, TextArea and the rich text editor share paints through
/// <c>Scrollbar.PaintAt</c> since ScrollbarElement needed a thumb placed by its own arithmetic.
/// The baselines below were captured before that extraction, so the move is proved to draw
/// exactly what it drew: the same rects, in the same order, at the same floats.
/// </summary>
public class ScrollbarRegressionTests
{
    private static string Frame(Element root, Action<HeadlessSession>? before = null, HeadlessOptions? options = null)
    {
        using var session = HeadlessSession.Create(width: 200, height: 150,
            options: options ?? HeadlessOptions.DeterministicRecording());
        session.Window.SetRoot(root);
        session.PumpFrames(2);
        before?.Invoke(session);
        session.Window.RenderLog.Clear();
        session.PumpFrame(session.DefaultFrameDelta, forceRender: true);
        return string.Join("\n", session.Window.RenderLog.Named("DrawRoundedRect").Select(o => o.ToString().Trim()));
    }

    private static ScrollViewElement TwoWayScroll()
    {
        var scroll = ScrollView.New().Height(150f).Width(200f).Children(
            Box.New().Width(700f).Height(900f).FlexShrink(0));
        scroll.ShowScrollbarX = true;
        return scroll;
    }

    [Fact]
    public void AScrollView_ScrolledBothWays_DrawsItsBarsAsBefore()
    {
        var scroll = TwoWayScroll();

        string log = Frame(scroll, _ =>
        {
            scroll.ScrollOffsetY = 300f;
            scroll.ScrollOffsetX = 120f;
        });

        Assert.Equal(Baselines.ScrollViewScrolled.ReplaceLineEndings("\n"), log);
    }

    [Fact]
    public void AScrollView_WithItsBarExpanded_DrawsItAsBefore()
    {
        var scroll = TwoWayScroll();

        string log = Frame(scroll, session =>
        {
            session.Window.MoveMouse(194, 60);
            session.PumpFrames(2);              // part-way through the widening
        });

        Assert.Equal(Baselines.ScrollViewExpanding.ReplaceLineEndings("\n"), log);
    }

    /// <summary>A text area takes its line height from the font it draws with, which the fixed
    /// measuring does not reach, so the bar's thumb was the system font's: 25.7 px where the baseline
    /// was taken, 26.31 on Windows. Drawn in the pinned fonts it is the same on every OS.</summary>
    [Fact]
    public void ATextArea_DrawsItsBarAsBefore()
    {
        var lines = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"line {i}"));
        var area = TextArea.New(lines).Width(200f).Height(150f);

        string log = Frame(area, options: new HeadlessOptions
        {
            RecordDrawCalls = true,
            MeasureContextOverride = new FixedMetricsMeasureContext(),
            PinnedText = true,
        });

        Assert.Equal(Baselines.TextArea.ReplaceLineEndings("\n"), log);
    }

    /// <summary>Captured at upstream 397d4d73, before the extraction; the text area's in the pinned
    /// fonts at a47b9ac3 (plan 17's branch, also before it). The scroll view's thumbs since the
    /// content of a view scrolled both ways takes room for each bar's press band (12 px) at its end,
    /// so the last of it is clear of the other bar: 912 by 712 of content, not 900 by 700, and the
    /// thumbs a little shorter (24.67 = 150 × 150 / 912, 56.18 = 200 × 200 / 712). The text area's
    /// outline since it is <see cref="HultUI.Core.Styling.Theme.ControlBorder"/> (plan 25, step 1.1). The
    /// thumbs' colour since it is the theme's (step 1.7).</summary>
    private static class Baselines
    {
        public const string ScrollViewScrolled = """
            DrawRoundedRect (194,0 6x150) r=3 fill=#80808064
            DrawRoundedRect (194,49.34 6x24.67) r=3 fill=#656E7E
            DrawRoundedRect (0,144 200x6) r=3 fill=#80808064
            DrawRoundedRect (33.71,144 56.18x6) r=3 fill=#656E7E
            """;

        public const string ScrollViewExpanding = """
            DrawRoundedRect (189.19,0 10.81x150) r=5.4 fill=#80808064
            DrawRoundedRect (191.6,0 6x24.67) r=3 fill=#656E7E
            DrawRoundedRect (0,144 200x6) r=3 fill=#80808064
            DrawRoundedRect (0,144 56.18x6) r=3 fill=#656E7E
            """;

        public const string TextArea = """
            DrawRoundedRect (0,0 200x150) r=4 fill=#FFFFFF stroke=#7E8A9E width=1
            DrawRoundedRect (185,5 6x140) r=3 fill=#80808064
            DrawRoundedRect (185,5 6x30.07) r=3 fill=#656E7E
            """;
    }
}
