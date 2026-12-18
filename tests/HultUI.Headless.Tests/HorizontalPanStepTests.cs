using System.Reflection;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Events;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Styling;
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

    /// <summary>Ten rows as a diff's: a fixed number column, the code in a panned cell (selectable,
    /// one line, clipped, with the 10 px of padding on the right Junction's code labels have), and
    /// a fixed column after it, so the cell's right edge is not the window's. Each line is about
    /// 2,550 px of monospace, panned through a 700 px cell.</summary>
    private sealed class Code : Component
    {
        public readonly HorizontalPan Pan;
        public readonly List<TextElement> Labels = [];

        public Code() => Pan = new HorizontalPan(MarkDirty) { ContentWidth = 2600, ViewportWidth = 700 };

        public override Element Build()
        {
            Labels.Clear();
            var column = Flex.Column(gap: 0);
            for (int i = 0; i < 10; i++)
            {
                var label = HultUI.Core.Builders.Text.New($"{i:00} " + string.Concat(Enumerable.Range(0, 60).Select(w => $"w{(i * 7 + w) % 31:00}x ")));
                label.Overflow = TextOverflow.Clip;
                label.FontFamily(FontFamilies.Monospace).Selectable().MaxLines(1)
                    .Padding(new Thickness(2, 10, 2, 0)).FlexGrow(1);
                Labels.Add(label);
                var row = Flex.Row(gap: 0);
                row.AddChild(HultUI.Core.Builders.Text.New($"{i + 1}").Width(Dimension.Px(40)).FlexShrink(0));
                row.AddChild(Pan.Cell(label));
                row.AddChild(Box.New().Width(Dimension.Px(60)).FlexShrink(0));
                column.AddChild(row);
            }
            return column;
        }
    }

    private static (HeadlessSession Session, Code Code) OpenCode(float offset)
    {
        var session = HeadlessSession.Create(800, 300, options: HeadlessOptions.Golden());
        var code = new Code();
        session.Window.SetRoot(code.Mount());
        FramesDrawn(session);
        code.Pan.PanTo(offset);
        FramesDrawn(session);
        Assert.Equal(offset, code.Pan.Offset);
        return (session, code);
    }

    /// <summary>A step moves text that is laid out already: every label keeps the paragraph it
    /// drew, and nothing is shaped. The content keeps the cell's width plus MaxOffset; until plan
    /// 17 round 22 it was the cell's plus the offset, so each step laid every line on screen out
    /// again at its new width (4–10 KB a step headless, 24–66 KB in real windows on long lines).</summary>
    [Fact]
    public void AStep_LaysNoTextOutAgain()
    {
        var (session, code) = OpenCode(offset: 1000);
        using var _ = session;
        var drawn = code.Labels.Select(label => label.DrawnParagraph).ToArray();
        Assert.All(drawn, Assert.NotNull);
        long shaped = session.Window.TextShaperCalls;

        foreach (var (what, step) in new (string, Func<bool>)[]
        {
            ("a key step", () => code.Pan.HandleKey(new KeyDownEvent { Key = KeyCode.Right })),
            ("a sideways wheel step", () => code.Pan.HandleScroll(new ScrollEvent { DeltaX = 1 })),
            ("a key step back", () => code.Pan.HandleKey(new KeyDownEvent { Key = KeyCode.Left })),
            ("a jump", () => code.Pan.PanTo(300)),
        })
        {
            Assert.True(step(), what);
            Assert.Equal(1, FramesDrawn(session));
            for (int i = 0; i < drawn.Length; i++)
                Assert.True(ReferenceEquals(drawn[i], code.Labels[i].DrawnParagraph), $"{what}: line {i} was laid out again");
        }
        Assert.Equal(shaped, session.Window.TextShaperCalls);
    }

    /// <summary>At a mid offset a drag lands on the characters under the pointer: in the middle
    /// of the cell, and in the last pixels before its right edge, where the label's own right
    /// padding used to end the line 10 px short. The selection's box is where the characters are.</summary>
    [Fact]
    public void AtAMidOffset_ADragSelectsTheCharactersUnderThePointer_UpToTheCellsEdge()
    {
        var (session, code) = OpenCode(offset: 1000);
        using var _ = session;
        var label = code.Labels[3];
        string text = label.Content!;
        var cell = label.Parent!.ScreenBorderBox;
        var content = label.ScreenContentBox;
        var paragraph = label.DrawnParagraph!;
        float advance = (paragraph.CaretX(0, 40) - paragraph.CaretX(0, 0)) / 40;
        float X(int boundary) => content.X + boundary * advance;
        float y = content.Y + content.Height / 2;

        int middle = (int)MathF.Round((cell.X + cell.Width / 2 - content.X) / advance);
        int edge = (int)MathF.Floor((cell.X + cell.Width - 1 - content.X) / advance);
        Assert.True(X(edge) > cell.X + cell.Width - 10, "the edge boundary lies in the strip the padding left empty");
        foreach (var (what, from, to, fromX, toX) in new (string, int, int, float, float)[]
        {
            ("in the middle", middle, middle + 8, X(middle) + 1, X(middle + 8) + 1),
            ("at the right edge", edge, edge - 4, X(edge) - 0.5f, X(edge - 4) + 1),
        })
        {
            session.Window.MouseDown(fromX, y);
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.MoveMouse(toX, y);
            session.PumpFrame(TimeSpan.FromMilliseconds(16));
            session.Window.MouseUp(toX, y);
            FramesDrawn(session);
            int lo = Math.Min(from, to), hi = Math.Max(from, to);
            Assert.Equal(text[lo..hi], label.SelectedText);

            var boxes = new List<Rect>();
            label.DrawnParagraph!.SelectionBoxes(lo, hi, boxes);
            var box = Assert.Single(boxes);
            Assert.True(Math.Abs(content.X + box.X - X(lo)) < 0.6f && Math.Abs(content.X + box.X + box.Width - X(hi)) < 0.6f,
                $"{what}: the selection's box {content.X + box.X:F1}..{content.X + box.X + box.Width:F1}, the characters {X(lo):F1}..{X(hi):F1}");
            session.Window.MoveMouse(2, 2);
            FramesDrawn(session);
        }
    }

    /// <summary>A line longer than the cell is drawn to the cell's right edge at any offset short of
    /// the end, under the label's own right padding: the content is the cell's width plus
    /// MaxOffset wide, so its padding sits past the edge. It was the cell's width plus the offset,
    /// and the padding ended every long line 10 px short of the edge (plan 17 round 22).</summary>
    [Theory]
    [InlineData(0f)]
    [InlineData(124f)]
    [InlineData(1000f)]
    public void ALongLine_IsDrawnToTheCellsRightEdge(float offset)
    {
        var (session, code) = OpenCode(offset);
        using var _ = session;
        foreach (var label in code.Labels)
        {
            var cell = label.Parent!.ScreenBorderBox;
            var (_, width, lines) = LayoutProbe.DrawnText(label);
            Assert.Equal(1, lines);
            Assert.True(label.ScreenContentBox.X + width >= cell.X + cell.Width,
                $"offset {offset}: the line ends at {label.ScreenContentBox.X + width:F1}, the cell at {cell.X + cell.Width:F1}");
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
