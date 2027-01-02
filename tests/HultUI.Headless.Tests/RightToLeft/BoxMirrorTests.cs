using HultUI.Core.Builders;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Rendering.Skia;
using SkiaSharp;
using Xunit;
using Xunit.Sdk;

namespace HultUI.Headless.Tests.RightToLeft;

using Text = HultUI.Core.Builders.Text;

/// <summary>What every page is made of, from right to left: boxes with their corners and borders, text,
/// fields, pictures, what hangs out over the page, and the whole of it turned while it is open.</summary>
public class BoxMirrorTests
{
    private static readonly Color Fill = new(70, 90, 160), Edge = new(220, 180, 60);

    [Fact]
    public void CornersBordersAndPadding() => MirrorCheck.Same(() =>
    {
        var box = Box.New().Width(160).Height(60).Background(Fill).BorderColor(Edge).BorderWidth(new Thickness(1, 2, 3, 9))
            .CornerRadius(new CornerRadius(20, 4, 0, 10)).Padding(new Thickness(4, 6, 2, 21))
            .Children(Box.New().Size(30, 20).Background(Edge).CornerRadius(new CornerRadius(8, 0, 0, 0)));
        var hidden = Box.New().Width(90).Height(40).Background(Fill).CornerRadius(new CornerRadius(18, 0, 6, 0)).Overflow(Overflow.Hidden)
            .Children(Box.New().Size(200, 60).FlexShrink(0).Background(Edge));
        var placed = Box.New().Size(24, 24).Background(Edge);
        placed.Position.Type = PositionType.Absolute;
        placed.Position.Left = Dimension.Px(10);
        placed.Position.Top = Dimension.Px(140);
        return Flex.Column(gap: 9).Width(300).Height(200).AlignItems(AlignItems.FlexStart)
            .Children(box, hidden, placed, Text.New("2.4 MB"));
    }, hand => hand.Look("drawn"), width: 300, height: 200);

    /// <summary>A picture is the same both ways (a face, a map), but for one that says it points along the
    /// line, or is told to be turned.</summary>
    [Theory]
    [InlineData(false, false)] [InlineData(true, false)] [InlineData(false, true)] [InlineData(true, true)]
    public void APicture_IsTurned_WhenItPointsAlongTheLine(bool source, bool told)
    {
        using var ltr = Drawn(LayoutDirection.Ltr);
        using var rtl = Drawn(LayoutDirection.Rtl);
        var turned = Enumerable.Range(0, ltr.Height).SelectMany(y => ltr.Pixels.Skip(y * ltr.Width).Take(ltr.Width).Reverse()).ToArray();
        Assert.NotEqual(ltr.Pixels, turned);
        Assert.Equal(source || told ? turned : ltr.Pixels, rtl.Pixels);

        SKBitmap Drawn(LayoutDirection direction)
        {
            using var session = HeadlessSession.Create(32, 32);
            session.Application.LayoutDirection = direction;
            var bitmap = new SKBitmap(32, 32);
            using (var canvas = new SKCanvas(bitmap)) canvas.DrawRect(2, 5, 9, 20, new SKPaint { Color = SKColors.Orange });
            session.Window.SetRoot(Box.New().Size(32, 32).Children(
                new ImageElement { Source = new SkiaImageSource(bitmap) { MirroredWhenRightToLeft = source } }.Size(32, 32).MirroredWhenRightToLeft(told)));
            session.PumpFrames(2);
            using var image = session.Window.CapturePixels();
            return SKBitmap.FromImage(image);
        }
    }

    /// <summary>A language switched in the settings: every window and what is open over it turns, and turns back.</summary>
    [Fact]
    public void AnOpenPage_TurnsWithTheApplication()
    {
        using var session = HeadlessSession.Create(300, 200);
        Element first = Box.New().Size(40, 20), menu = Flex.Row(gap: 0).Width(100).Children(Box.New().Size(30, 20));
        var code = Box.New().Size(40, 20);
        var page = Flex.Column(gap: 0).AlignItems(AlignItems.FlexStart).Children(
            first, Flex.Row(gap: 0).Width(200).LayoutDirection(LayoutDirection.Ltr).Children(code));
        session.Window.SetRoot(page);
        session.PumpFrame();
        session.Window.Window.ShowOverlay(menu, 50, 50);
        session.PumpFrame();

        foreach (bool rtl in (bool[])[false, true, false])
        {
            session.Application.LayoutDirection = rtl ? LayoutDirection.Rtl : LayoutDirection.Ltr;
            session.PumpFrame();
            Assert.Equal(rtl ? 260f : 0f, first.Layout.AbsoluteX);
            Assert.Equal(rtl ? 100f : 0f, code.Layout.AbsoluteX);
            Assert.Equal(menu.Layout.AbsoluteX + (rtl ? 70f : 0f), menu.Children[0].Layout.AbsoluteX);
        }
    }

    /// <summary>What belongs to an element lies as the element does, and a dialog as the application.</summary>
    [Theory]
    [InlineData(LayoutDirection.Ltr, LayoutDirection.Rtl)] [InlineData(LayoutDirection.Rtl, LayoutDirection.Ltr)]
    public void WhatOpensOverThePage_LiesAsWhatItBelongsTo(LayoutDirection app, LayoutDirection part)
    {
        using var session = HeadlessSession.Create(300, 200);
        session.Application.LayoutDirection = app;
        var owner = Box.New().Size(40, 20).LayoutDirection(part);
        session.Window.SetRoot(Flex.Column().Children(owner));
        session.PumpFrame();
        Element list = Box.New().Size(40, 20), dialog = Box.New().Size(40, 20);
        session.Window.Window.ShowAnchoredOverlay(list, owner, (_, _) => new Point(50, 50));
        session.Window.Window.ShowOverlay(dialog, 50, 50);
        session.PumpFrame();
        Assert.Equal(part == LayoutDirection.Rtl, list.IsRightToLeft);
        Assert.Equal(app == LayoutDirection.Rtl, dialog.IsRightToLeft);
    }

    // ──── The check itself ────

    /// <summary>It sees an element that draws its mark on the left either way, one that is placed there,
    /// and a click that lands on the other side of it.</summary>
    [Fact]
    public void TheCheck_FindsWhatIsNotTurned()
    {
        Assert.Contains("pixels", Found(() => new LeftMark().Size(100, 40), hand => hand.Look("drawn")));
        Assert.Contains("element", Found(() => Box.New().Size(100, 40).LayoutDirection(LayoutDirection.Ltr).Children(Box.New().Size(10, 10)), hand => hand.Look("placed")));
        Assert.Contains("10", Found(() => Box.New().Size(100, 40), hand => hand.Look("said", hand.Root.Layout.AbsoluteX + hand.X(10))));

        static string Found(Func<Element> build, Action<MirrorHand> act) =>
            Assert.ThrowsAny<XunitException>(() => MirrorCheck.Same(build, act, width: 100, height: 40)).Message;
    }

    private sealed class LeftMark : Element
    {
        public override void Render(IRenderContext ctx)
        {
            var box = Layout.AbsoluteBorderBox;
            ctx.DrawRect(new Rect(box.X + 4, box.Y + 4, 10, 10), Edge);
        }
    }
}
