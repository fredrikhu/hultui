using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Primitives;
using Xunit;

namespace HultUI.Headless.Tests;

/// <summary>
/// A pan step, and a width that clamps the offset, move the content of the cells on screen: no
/// build, no element made, one frame, and that frame is what a build from scratch at the offset
/// draws. A step used to tell the owner, whose build made every cell again at the new offset:
/// about 250 KB and 240 elements a step in Junction's diff, 300 KB in Vesper's reader (plan 17
/// round 21).
/// </summary>
public class HorizontalPanStepTests
{
    /// <summary>Twelve lines far wider than the window, each in a cell, and the scrollbar.</summary>
    private sealed class Lines : Component
    {
        public readonly HorizontalPan Pan;
        public int Builds;

        public Lines(float viewport, float offset = 0)
        {
            Pan = new HorizontalPan(MarkDirty) { ContentWidth = 2000, ViewportWidth = viewport };
            Pan.PanTo(offset);
        }

        public override Element Build()
        {
            Builds++;
            var column = Flex.Column(gap: 0);
            for (int i = 0; i < 12; i++)
                column.AddChild(Pan.Cell(HultUI.Core.Builders.Text.New($"{i:00} " + string.Join(" ", Enumerable.Range(0, 80).Select(w => $"w{(i * 7 + w) % 31}")))
                    .MaxLines(1).Width(Dimension.Px(2000))));
            column.AddChild(Pan.Scrollbar(Color.Black, Color.White, Color.Black));
            return column;
        }
    }

    private static readonly FieldInfo NextId = typeof(ElementId).GetField("_next", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static ulong Made() => (ulong)NextId.GetValue(null)!;

    [Fact]
    public void AStep_MovesTheCellsOnScreen_BuildsNothing_AndDrawsWhatAFullBuildDraws()
    {
        using var session = HeadlessSession.Create(400, 300);
        var lines = new Lines(viewport: 400);
        var host = lines.Mount();
        session.Window.SetRoot(host);
        FramesDrawn(session);

        foreach (var (what, step) in new (string, Func<bool>)[]
        {
            ("a key step", () => lines.Pan.HandleKey(new KeyDownEvent { Key = KeyCode.Right })),
            ("a sideways wheel step", () => lines.Pan.HandleScroll(new ScrollEvent { DeltaX = -1 })),
            ("a key step back", () => lines.Pan.HandleKey(new KeyDownEvent { Key = KeyCode.Left })),
            ("Ctrl+Right", () => lines.Pan.HandleKey(new KeyDownEvent { Key = KeyCode.Right, Modifiers = KeyModifiers.Ctrl })),
        })
        {
            float was = lines.Pan.Offset;
            int builds = lines.Builds;
            ulong made = Made();
            Assert.True(step(), what);
            Assert.NotEqual(was, lines.Pan.Offset);
            Assert.Equal(1, FramesDrawn(session));
            Assert.True((lines.Builds - builds, Made() - made) == (0, 0UL),
                $"{what}: {lines.Builds - builds} builds, {Made() - made} elements made");
            AssertWhatAFullBuildDraws(session, lines, host, what);
        }
    }

    [Fact]
    public void AWidthThatClampsTheOffset_MovesTheCellsOnScreen_WithNoBuild()
    {
        using var session = HeadlessSession.Create(400, 300);
        var lines = new Lines(viewport: 400);
        var host = lines.Mount();
        session.Window.SetRoot(host);
        FramesDrawn(session);
        lines.Pan.PanTo(float.MaxValue);
        FramesDrawn(session);
        Assert.Equal(1600, lines.Pan.Offset);

        // Wider, then narrowed again: the owner gives the pan the width laid out, as an app's
        // resize does, and the offset clamps to 1,400, then goes back to the end it was at.
        foreach (int width in new[] { 600, 400 })
        {
            int builds = lines.Builds;
            session.Window.SetClientSize(width, 300);
            lines.Pan.ViewportWidth = width;
            Assert.Equal(1, FramesDrawn(session));
            Assert.Equal(2000 - width, lines.Pan.Offset);
            Assert.Equal(builds, lines.Builds);
            AssertWhatAFullBuildDraws(session, lines, host, $"{width} px");
        }
    }

    /// <summary>The pixels on screen are those of a new component, built from scratch at the
    /// pan's viewport and offset, in place of the old one; the old one goes back after.</summary>
    private static void AssertWhatAFullBuildDraws(HeadlessSession session, Lines lines, Element host, string what)
    {
        var drawn = Pixels(session);
        var fresh = new Lines(lines.Pan.ViewportWidth, lines.Pan.Offset);
        Assert.Equal(lines.Pan.Offset, fresh.Pan.Offset);
        session.Window.SetRoot(fresh.Mount());
        FramesDrawn(session);
        Assert.True(drawn.AsSpan().SequenceEqual(Pixels(session)), $"{what}: the frame drawn differs from a full build's at offset {lines.Pan.Offset}");
        session.Window.SetRoot(host);
        FramesDrawn(session);
    }

    private static int FramesDrawn(HeadlessSession session)
    {
        int frames = 0;
        for (int i = 0; i < 16; i++)
            if (session.PumpFrame(TimeSpan.FromMilliseconds(16))) frames++;
        return frames;
    }

    private static byte[] Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        using var pixmap = image.PeekPixels();
        return pixmap.GetPixelSpan().ToArray();
    }
}
