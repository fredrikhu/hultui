using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Reactivity;
using HultUI.Headless;
using Xunit;

namespace VesperCommander.Tests;

/// <summary>
/// A sideways step through the unwrapped reader (Shift+F3) or compare view (F3), by Right, Left,
/// Ctrl+Right or the sideways wheel, moves the code cells on screen: no build, no element made, one
/// frame, and the pixels a build that makes every row on screen again at the offset draws. Each
/// step built the view and made every row on screen again at the new offset: about 300 KB a step
/// in the reader and 540 KB in the compare view, over a 1,000-line file (plan 17 round 21).
/// </summary>
public class PanStepTests
{
    [Fact]
    public void AStepThroughTheReader_MakesNothing_AndDrawsWhatAFullBuildDraws()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(90));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.PutCursorOn('L', "a.txt");
        t.Press(KeyCode.F3, KeyModifiers.Shift);
        t.Session.PumpUntil(() => t.Field<object>("_viewerState").ToString() != "Loading", System.TimeSpan.FromSeconds(30));
        Steps(t, "_viewerPan", "_viewerScrollRef", "the reader");
    }

    [Fact]
    public void AStepThroughTheCompareView_MakesNothing_AndDrawsWhatAFullBuildDraws()
    {
        using var t = new DiffViewTests.Fixture();
        t.WriteLeft("a.txt", LongLines(90));
        t.WriteRight("a.txt", LongLines(90).Replace("word1 ", "WORD1 "));
        t.Open(wrap: false);
        t.Session.Window.SetClientSize(1440, 820);
        t.Session.PumpFrames(3);
        t.OpenDiffOn("a.txt");
        Assert.Equal("Ok", t.DiffState);
        Steps(t, "_diffPan", "_diffScrollRef", "the compare view");
    }

    private static void Steps(DiffViewTests.Fixture t, string panField, string scrollRef, string view)
    {
        var pan = t.Field<HorizontalPan>(panField);
        Assert.True(pan.CanPan, $"{view}: nothing to pan");
        Quiet(t);
        var box = t.Field<Ref<ScrollViewElement>>(scrollRef).Current!.ScreenBorderBox;
        float x = box.X + box.Width / 2, y = box.Y + box.Height / 2;
        foreach (var (what, step) in new (string, System.Action)[]
        {
            ("Right", () => t.Session.Window.PressKey(KeyCode.Right)),
            ("the sideways wheel", () => t.Session.Window.Wheel(x, y, -1, 0)),
            ("Left", () => t.Session.Window.PressKey(KeyCode.Left)),
            ("Ctrl+Right", () => t.Session.Window.PressKey(KeyCode.Right, KeyModifiers.Ctrl)),
            ("the sideways wheel back", () => t.Session.Window.Wheel(x, y, 1, 0)),
        })
        {
            string when = $"{view}, {what}";
            float was = pan.Offset;
            int builds = t.Field<int>("_builds");
            ulong made = Made();
            step();
            Assert.Equal(1, Quiet(t));
            Assert.True(pan.Offset != was, $"{when}: the step did not move the offset from {was}");
            Assert.True((t.Field<int>("_builds") - builds, Made() - made) == (0, 0UL),
                $"{when}: {t.Field<int>("_builds") - builds} builds, {Made() - made} elements made");

            var drawn = Pixels(t.Session);
            float offset = pan.Offset;
            var list = t.Field<Ref<ScrollViewElement>>(scrollRef).Current!;
            list.GetType().GetMethod("InvalidateRows")!.Invoke(list, null);
            t.MarkDirty();
            Quiet(t);
            Assert.Equal(offset, pan.Offset);
            Assert.True(drawn.AsSpan().SequenceEqual(Pixels(t.Session)), $"{when}: the step draws other pixels than a full build's at offset {offset}");
        }
    }

    private static readonly FieldInfo NextId = typeof(ElementId).GetField("_next", BindingFlags.NonPublic | BindingFlags.Static)!;

    /// <summary>Elements made so far, in this process.</summary>
    private static ulong Made() => (ulong)NextId.GetValue(null)!;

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

    /// <summary>Every third line about 300 characters, wider than the code column; the rest short.</summary>
    private static string LongLines(int count) =>
        string.Join("\n", System.Linq.Enumerable.Range(0, count).Select(k => k % 3 == 0
            ? $"{k:000} " + string.Join(" ", System.Linq.Enumerable.Range(0, 50).Select(x => $"word{(k * 31 + x) % 97}"))
            : $"{k:000} short")) + "\n";
}
