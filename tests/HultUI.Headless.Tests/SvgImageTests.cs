using System.Text;
using System.Text.RegularExpressions;
using HultUI.Core.Builders;
using HultUI.Core.Components;
using HultUI.Core.Elements;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Rendering.Skia;
using HultUI.Tests.Shared;
using SkiaSharp;
using Xunit;

namespace HultUI.Headless.Tests;

using Canvas = HultUI.Core.Builders.Canvas;

/// <summary>An SVG file in an app: sharp at every size and scale, in the colours the app gives it, and still
/// shapes in a PDF.</summary>
public class SvgImageTests
{
    private static SkiaSvgImageSource Svg(string body, string view = "viewBox='0 0 24 24'") =>
        SkiaSvgImageSource.FromText($"<svg xmlns='http://www.w3.org/2000/svg' {view}>{body}</svg>");

    /// <summary>As the icons of most sets: a grid of 24, and a square from 4 to 20 on it.</summary>
    private static SkiaSvgImageSource Icon(string paint = "fill='red'") => Svg($"<rect x='4' y='4' width='16' height='16' {paint}/>");

    private static Size Of(Element element) => new(element.Layout.Width, element.Layout.Height);

    private static BoxElement Hold(Element content) => Box.New().AlignItems(AlignItems.FlexStart).Children(content);

    private static HeadlessSession Show(Element content, float scale = 1f, int width = 200, int height = 200)
    {
        var session = HeadlessSession.Create(width, height, scale: scale);
        session.Window.SetRoot(content);
        session.PumpFrame();
        return session;
    }

    private static SKBitmap Pixels(HeadlessSession session)
    {
        using var image = session.Window.CapturePixels();
        return SKBitmap.FromImage(image);
    }

    /// <summary>The colours on one row, each once, in the order they come.</summary>
    private static List<SKColor> Row(SKBitmap bitmap, int y, int from, int to)
    {
        var row = new List<SKColor>();
        for (int x = from; x < to; x++)
            if (row.Count == 0 || row[^1] != bitmap.GetPixel(x, y)) row.Add(bitmap.GetPixel(x, y));
        return row;
    }

    [Fact]
    public void AnImage_HasTheFilesSize_UntilItIsGivenAnother()
    {
        using var icon = Icon();
        ImageElement own = Image.New(icon), large = Image.New(icon).Width(48).Height(48);
        using var session = Show(Hold(Flex.Column().AlignItems(AlignItems.FlexStart).Children(own, large)));
        Assert.Equal(new Size(24, 24), icon.IntrinsicSize);
        Assert.Equal(new Size(24, 24), Of(own));
        Assert.Equal(new Size(48, 48), Of(large));

        using var drawn = Pixels(session);
        Assert.Equal(SKColors.Red, drawn.GetPixel(4, 4));
        Assert.Equal(SKColors.Red, drawn.GetPixel(8, 24 + 8));
        Assert.Equal(SKColors.Red, drawn.GetPixel(39, 24 + 39));
        Assert.NotEqual(SKColors.Red, drawn.GetPixel(40, 24 + 40));
    }

    [Theory]
    [InlineData(1f, 0f)]
    [InlineData(1.25f, 0f)]
    [InlineData(1.5f, 0f)]
    [InlineData(1.5f, 10.3f)]
    [InlineData(2f, 7.7f)]
    [InlineData(3f, 3.1f)]
    public void AnEdgeOnTheGrid_IsSharp_AtEveryScaleAndPlace(float scale, float at)
    {
        using var icon = Icon();
        using var session = Show(Hold(Image.New(icon).Margin(new Thickness(at))), scale);
        using var drawn = Pixels(session);
        int left = (int)MathF.Round(at * scale, MidpointRounding.AwayFromZero), width = (int)(24 * scale);
        var row = Row(drawn, left + width / 2, left, left + width);
        // The page, the square and the page again: nothing half one and half the other between them.
        Assert.Equal(3, row.Count);
        Assert.Equal(SKColors.Red, row[1]);
        Assert.Equal(SKColors.Red, drawn.GetPixel(left + (int)(4 * scale), left + width / 2));
    }

    [Fact]
    public void ACrop_AFade_AndATurn()
    {
        using var halves = Svg("<rect width='12' height='24' fill='red'/><rect x='12' width='12' height='24' fill='blue'/>");
        using var session = Show(Flex.Row().AlignItems(AlignItems.FlexStart).Children(
            Canvas.New(c => c.DrawImage(halves, new Rect(0, 0, 40, 40), new Rect(12, 0, 12, 24))).Width(40).Height(40),
            Image.New(halves).Width(40).Height(40).Opacity(0.5f),
            Image.New(halves).Width(40).Height(40).Rotate(180)));
        using var drawn = Pixels(session);
        var page = drawn.GetPixel(20, 100);
        Assert.Equal(SKColors.Blue, drawn.GetPixel(2, 20));
        Assert.InRange(drawn.GetPixel(50, 20).Red, 255 / 2 + page.Red / 2 - 3, 255 / 2 + page.Red / 2 + 3);
        Assert.Equal(SKColors.Blue, drawn.GetPixel(90, 20));
        Assert.Equal(SKColors.Red, drawn.GetPixel(110, 20));
    }

    private sealed class Colored(SkiaSvgImageSource icon, Signal<Color> color) : Component
    {
        public override Element Build() => Hold(Image.New(icon.WithColor(color.Value)));
    }

    [Fact]
    public void CurrentColor_FollowsTheApp()
    {
        using var icon = Icon("fill='currentColor'");
        var color = new Signal<Color>(Color.Red);
        using var session = Show(new ComponentHost(new Colored(icon, color)));
        using (var drawn = Pixels(session)) Assert.Equal(SKColors.Red, drawn.GetPixel(12, 12));
        color.Value = Color.Blue;
        session.PumpFrame();
        using (var drawn = Pixels(session)) Assert.Equal(SKColors.Blue, drawn.GetPixel(12, 12));
    }

    private static PdfFile Pdf(Element content)
    {
        using var session = Show(content);
        string path = Path.GetTempFileName();
        try
        {
            session.PumpUntilCompleted(session.Window.Window.SavePdf(path));
            return new PdfFile(File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InAPdf_ItsShapesStayShapes()
    {
        using var icon = Svg("<rect x='4' y='4' width='16' height='16' fill='#336699'/><text x='2' y='22' font-size='4'>Abc</text>");
        var pdf = Pdf(Hold(Image.New(icon).Width(96).Height(96)));
        Assert.DoesNotContain("/Subtype /Image", pdf.Info);
        Assert.Empty(pdf.FontFiles);            // its letters are outlines
        Assert.Matches(new Regex(@"\.2 \.4\d* \.6\d* rg"), pdf.Commands);
    }

    [Fact]
    public void InAPdf_APatternIsAPictureOfOneTile_AsFineAsThePage()
    {
        using var dots = Svg("""
            <pattern id='p' width='6' height='3' patternUnits='userSpaceOnUse'><circle cx='2' cy='1.5' r='1'/></pattern>
            <rect width='24' height='24' fill='url(#p)'/>
            """);
        // Four layout units to one of the drawing's, and three device pixels to a layout unit.
        var pdf = Pdf(Hold(Image.New(dots).Width(96).Height(96)));
        Assert.Matches(new Regex(@"/Width 72\s*/Height 36\b"), pdf.Info);
    }

    [Fact]
    public void ALargePicture_IsNotMadeIntoPixelsForEverySizeOfAResize()
    {
        using var icon = Icon();
        var image = Image.New(icon).Width(200).Height(200);
        using var session = Show(Hold(image), width: 400, height: 400);
        Assert.Equal(1, icon.KeptSizesCount);
        for (int side = 201; side < 220; side++)
        {
            image.Width(side).Height(side);
            image.MarkLayoutDirty();
            session.PumpFrame();
            Assert.Equal(new Size(side, side), Of(image));
        }
        Assert.Equal(1, icon.KeptSizesCount);
        // Once it is drawn again at the same size it is.
        using var drawn = Pixels(session);
        Assert.Equal(2, icon.KeptSizesCount);
        Assert.Equal(SKColors.Red, drawn.GetPixel(109, 109));
        Assert.NotEqual(SKColors.Red, drawn.GetPixel(30, 30));    }

    [Fact]
    public void LargeSizes_AreNotAllKept()
    {
        using var icon = Icon();
        var picture = icon.Picture(null)!;
        var all = new SKRect(0, 0, 24, 24);
        Assert.NotNull(icon.Raster(picture, 3000, 3000, all));
        Assert.Null(icon.Raster(picture, 3100, 3100, all));         // perhaps on its way to another size
        Assert.NotNull(icon.Raster(picture, 3100, 3100, all));
        Assert.Equal(1, icon.KeptSizesCount);
        Assert.Null(icon.Raster(picture, 5000, 4000, all));         // drawn from its shapes
        for (int side = 10; side < 30; side++) Assert.NotNull(icon.Raster(picture, side, side, all));
        Assert.Equal(8, icon.KeptSizesCount);
    }

    [Fact]
    public void ItsText_IsInTheWindowsFonts()
    {
        using var words = Svg("<text x='0' y='20' font-size='20' font-family='monospace'>il</text>", "viewBox='0 0 60 24'");
        // The bundled faces of a golden image, and the machine's own.
        byte[] Drawn(bool pinned)
        {
            using var session = HeadlessSession.Create(100, 40, options: new HeadlessOptions { PinnedText = pinned });
            session.Window.SetRoot(Hold(Image.New(words)));
            session.PumpFrame();
            using var drawn = Pixels(session);
            return drawn.Bytes;
        }
        byte[] first = Drawn(true);
        Drawn(false);
        Assert.Equal(first, Drawn(true));
    }

    [Fact]
    public void AReader_IsToldWhatItShows()
    {
        using var icon = Icon();
        icon.AlternateText = "A red square";
        Assert.Equal("A red square", icon.WithColor(Color.Blue).AlternateText);
    }

    [Fact]
    public void TheSameColour_IsTheSameSource_AndGoesWithTheFirst()
    {
        var icon = Icon();
        var blue = icon.WithColor(Color.Blue);
        Assert.Same(blue, icon.WithColor(Color.Blue));
        Assert.Same(blue, icon.WithColor(Color.Red).WithColor(Color.Blue));
        Assert.Same(icon, blue.WithColor(Color.Black));
        Assert.NotSame(blue, icon.Tinted(Color.Blue));
        icon.Dispose();
        Assert.False(blue.IsLoaded);
        Assert.Equal(Size.Zero, icon.IntrinsicSize);
        using var session = Show(Hold(Image.New(blue)));        // draws nothing, and does not throw
    }

    [Fact]
    public void AFile_IsWhatItHolds_WhateverItsName()
    {
        using var bitmap = new SKBitmap(3, 2);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        byte[] gif = GifFile.Write(2, 2, [0xFF0000, 0x00FF00], 0, [GifFrame.Fill(0, 0, 0, 2, 2), GifFrame.Fill(1, 0, 0, 2, 2)]);
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".png");
        try
        {
            File.WriteAllText(path, "<?xml version='1.0'?>\n<!-- made by hand --><svg xmlns='http://www.w3.org/2000/svg' width='7' height='5'/>");
            Assert.Equal(new Size(7, 5), Assert.IsType<SkiaSvgImageSource>(SkiaImages.FromFile(path, "x")).IntrinsicSize);
            File.Delete(path);
            Assert.Equal(new Size(3, 2), Assert.IsType<SkiaImageSource>(SkiaImages.FromBytes(png.ToArray())).IntrinsicSize);
            Assert.IsType<SkiaAnimatedImageSource>(SkiaImages.FromBytes(gif));
            Assert.Throws<InvalidOperationException>(() => SkiaImages.FromBytes(Encoding.UTF8.GetBytes("<html><svg></svg></html>")));
            Assert.Throws<InvalidOperationException>(() => SkiaImages.FromBytes("no picture"u8));
        }
        finally { File.Delete(path); }
    }
}
