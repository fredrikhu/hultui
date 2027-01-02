using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using HultUI.Rendering.Skia.Svg;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// What an SVG file draws. Each file is small enough to say by hand what colour a point has; all of it was
/// also compared with what Chromium draws (docs/release-notes/2027-01.md).
/// </summary>
public class SvgDrawingTests
{
    private const string Head = "<svg xmlns='http://www.w3.org/2000/svg' xmlns:xlink='http://www.w3.org/1999/xlink' width='100' height='100'>";

    private static SKBitmap Draw(string body, int scale = 1, SKColor? tint = null, SKColor? color = null) =>
        DrawFile(Head + body + "</svg>", scale, tint, color);

    private static SKBitmap DrawFile(string svg, int scale = 1, SKColor? tint = null, SKColor? color = null)
    {
        var document = SvgDocument.Read(Encoding.UTF8.GetBytes(svg));
        var size = SvgPainter.Size(document);
        var bitmap = new SKBitmap(Math.Max(1, (int)MathF.Ceiling(size.Width * scale)), Math.Max(1, (int)MathF.Ceiling(size.Height * scale)));
        bitmap.Erase(SKColors.White);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale(scale);
        using var shaper = new SkiaTextShaper();
        using var painter = new SvgPainter(document, canvas, color ?? SKColors.Black, new SkiaFontCollection(), shaper) { Tint = tint };
        painter.DrawAll();
        return bitmap;
    }

    private static void Points(string body, params (int X, int Y, string Color)[] points)
    {
        using var drawn = Draw(body);
        foreach (var (x, y, color) in points)
        {
            Assert.True(SvgColor.TryParse(color, out var expected));
            Assert.True(Near(expected, drawn.GetPixel(x, y)), $"at {x}, {y}: {drawn.GetPixel(x, y)}, not {color} in {body}");
        }
    }

    private static bool Near(SKColor a, SKColor b) =>
        Math.Abs(a.Red - b.Red) <= 2 && Math.Abs(a.Green - b.Green) <= 2 && Math.Abs(a.Blue - b.Blue) <= 2;

    private static int Count(SKBitmap bitmap, Func<SKColor, bool> which) => bitmap.Pixels.Count(which);

    // ──── Shapes ────

    [Fact]
    public void Shapes()
    {
        Points("<rect x='10' y='10' width='20' height='20' fill='red'/>", (10, 10, "red"), (29, 29, "red"), (30, 30, "white"), (9, 9, "white"));
        Points("<rect x='10' y='10' width='60' height='40' rx='20' fill='red'/>", (11, 11, "white"), (40, 11, "red"), (11, 30, "red"));
        Points("<circle cx='50' cy='50' r='40' fill='blue'/>", (50, 11, "blue"), (14, 14, "white"));
        Points("<ellipse cx='50' cy='50' rx='40' ry='10' fill='blue'/>", (12, 50, "blue"), (50, 35, "white"));
        Points("<line x1='0' y1='50' x2='100' y2='50' stroke='green' stroke-width='10'/>", (50, 46, "green"), (50, 54, "green"), (50, 56, "white"));
        Points("<polygon points='0,0 100,0 0,100' fill='red'/>", (20, 20, "red"), (80, 80, "white"));
        Points("<polyline points='10,10 90,10 90,90' fill='none' stroke='red' stroke-width='4'/>", (50, 10, "red"), (90, 50, "red"), (50, 50, "white"));
    }

    [Fact]
    public void Lengths_HaveUnits_AndSharesOfTheView()
    {
        Points("<rect x='50%' y='25%' width='.5in' height='10mm' fill='red'/>", (50, 25, "red"), (97, 30, "red"), (55, 61, "red"), (55, 64, "white"), (99, 30, "white"));
        Points("<g font-size='10'><rect width='2em' height='2em' fill='red'/></g>", (19, 19, "red"), (21, 19, "white"));
    }

    [Theory]
    [InlineData("M10 10h20v20h-20z", "M10 10L30 10L30 30L10 30Z")]
    [InlineData("m10 10 20 0 0 20zm50 0l5 5", "M10 10L30 10L30 30ZM60 10L65 15")]
    [InlineData("M.5.5-1-1", "M0.5 0.5L-1 -1")]
    [InlineData("M1e1,1E1L2e+1 20", "M10 10L20 20")]
    [InlineData("M0 0C0 10 10 10 10 0S20-10 20 0", "M0 0C0 10 10 10 10 0C10 -10 20 -10 20 0")]
    [InlineData("M0 0Q5 10 10 0T20 0", "M0 0Q5 10 10 0Q15 -10 20 0")]
    [InlineData("M0 0z L5 5", "M0 0ZM0 0L5 5")]
    // Up to the first mistake.
    [InlineData("M10 10L20 20L30", "M10 10L20 20")]
    [InlineData("M10 10L20 20 foo", "M10 10L20 20")]
    [InlineData("L10 10 20 20", "")]
    [InlineData("M10 10Z20 20", "M10 10Z")]
    public void PathData(string data, string drawn)
    {
        using var outline = new SvgOutline(vertices: false);
        outline.Data(data);
        using var path = outline.Detach();
        using var expected = SKPath.ParseSvgPathData(drawn);
        Assert.Equal(expected.Points, path.Points);
        Assert.Equal(expected.VerbCount, path.VerbCount);
    }

    [Fact]
    public void AnArcsFlags_NeedNoSpaceAfterThem()
    {
        using var close = new SvgOutline(vertices: false);
        close.Data("M100 20a80 80 0 00-50 20a80 80 0 1150-20");
        using var apart = new SvgOutline(vertices: false);
        apart.Data("M100 20a80 80 0 0 0 -50 20a80 80 0 1 1 50 -20");
        using SKPath a = close.Detach(), b = apart.Detach();
        Assert.Equal(b.Points, a.Points);
        Assert.Equal(new SKPoint(100, 20), a.LastPoint);
    }

    [Fact]
    public void Transforms_ApplyTheLastFirst()
    {
        Points("<rect width='10' height='10' fill='red' transform='translate(50 50) scale(2)'/>", (51, 51, "red"), (69, 69, "red"), (71, 71, "white"));
        Points("<rect width='10' height='10' fill='red' transform='scale(2),translate(10)'/>", (21, 1, "red"), (39, 19, "red"), (19, 1, "white"));
        Points("<rect x='40' y='40' width='20' height='20' fill='red' transform='rotate(45 50 50)'/>", (50, 38, "red"), (41, 41, "white"));
        Points("<rect x='40' y='40' width='20' height='20' fill='red' style='transform-box:fill-box;transform-origin:center;transform:rotate(45deg)'/>", (50, 38, "red"), (41, 41, "white"));
        // One that is not written right is none.
        Points("<rect width='10' height='10' fill='red' transform='translate(50) spin(3)'/>", (5, 5, "red"));
        Points("<rect width='10' height='10' fill='red' transform='scale(0)'/>", (5, 5, "white"));
    }

    [Fact]
    public void Fills_AndStrokes()
    {
        Points("<path d='M10 10H90V90H10zM30 30H70V70H30z' fill='red' fill-rule='evenodd'/>", (20, 20, "red"), (50, 50, "white"));
        Points("<path d='M10 10H90V90H10zM30 30H70V70H30z' fill='red'/>", (50, 50, "red"));
        Points("<path d='M10 50H90' stroke='red' stroke-width='10' stroke-dasharray='20'/>", (20, 50, "red"), (40, 50, "white"), (60, 50, "red"));
        Points("<path d='M10 50H90' stroke='red' stroke-width='10' stroke-dasharray='1' pathLength='4'/>", (20, 50, "red"), (40, 50, "white"), (60, 50, "red"));
        Points("<path d='M50 50h0' stroke='red' stroke-width='40' stroke-linecap='round'/>", (50, 35, "red"), (33, 33, "white"));
        Points("<rect x='20' y='20' width='60' height='60' fill='red' stroke='blue' stroke-width='20' paint-order='stroke'/>", (25, 50, "red"), (15, 50, "blue"));
        Points("<g transform='scale(10)'><path d='M0 5H10' stroke='red' stroke-width='4' vector-effect='non-scaling-stroke'/></g>", (50, 49, "red"), (50, 53, "white"));
        Points("<rect width='100' height='100' fill='red' fill-opacity='.5'/>", (50, 50, "#ff7f7f"));
        Points("<rect width='100' height='100' fill='red' stroke='none' opacity='50%'/>", (50, 50, "#ff7f7f"));
        // Together, not one after the other: no line where they overlap.
        Points("<g opacity='.5'><rect width='60' height='60' fill='red'/><rect x='40' width='60' height='60' fill='red'/></g>", (20, 20, "#ff7f7f"), (50, 20, "#ff7f7f"));
    }

    // ──── Colours and styles ────

    [Theory]
    [InlineData("#f80", 0xFFFF8800)]
    [InlineData("#f808", 0x88FF8800)]
    [InlineData("#12345678", 0x78123456)]
    [InlineData("rgb(255, 128, 0)", 0xFFFF8000)]
    [InlineData("rgb(100% 50% 0%)", 0xFFFF8000)]
    [InlineData("rgba(255,128,0,.5)", 0x80FF8000)]
    [InlineData("rgb(255 128 0 / 50%)", 0x80FF8000)]
    [InlineData("hsl(120, 100%, 50%)", 0xFF00FF00)]
    [InlineData("hsl(-120deg 100% 50%)", 0xFF0000FF)]
    [InlineData("RebeccaPurple", 0xFF663399)]
    [InlineData("transparent", 0u)]
    public void Colors(string text, uint argb)
    {
        Assert.True(SvgColor.TryParse(text, out var color));
        Assert.Equal(new SKColor(argb), color);
    }

    [Theory]
    [InlineData("#12")]
    [InlineData("#gggggg")]
    [InlineData("reddish")]
    [InlineData("rgb(1,2)")]
    [InlineData("")]
    public void NotColors(string text) => Assert.False(SvgColor.TryParse(text, out _));

    [Fact]
    public void AStyleSheet_WinsOverAttributes_AndTheMoreExactRuleOverTheOther()
    {
        const string Rect = "width='100' height='100'";
        void Is(string color, string sheet, string rest) => Points($"<style>{sheet}</style>{rest}", (50, 50, color));

        Is("red", ".a{fill:red}", $"<rect class='b a' fill='blue' {Rect}/>");
        Is("lime", "#i{fill:lime}.a{fill:red}", $"<rect class='a' id='i' {Rect}/>");
        Is("red", ".a{fill:lime}.a{fill:red}", $"<rect class='a' {Rect}/>");
        Is("blue", ".a{fill:red}", $"<rect class='a' style='fill:blue' {Rect}/>");
        Is("red", ".a{fill:red !important}", $"<rect class='a' style='fill:blue' {Rect}/>");
        Is("red", "g > .a{fill:red}", $"<g><rect class='a' {Rect}/></g>");
        Is("black", "g > .a{fill:red}", $"<g><a><rect class='a' {Rect}/></a></g>");
        Is("red", "g .a{fill:red}", $"<g><a><rect class='a' {Rect}/></a></g>");
        Is("red", "circle, rect[width='100']{fill:red}", $"<rect {Rect}/>");
        Is("red", "path + rect{fill:red}", $"<path/> <rect {Rect}/>");
        Is("red", ".a.b{fill:red}.a{fill:blue}", $"<rect class='a b' {Rect}/>");
        Is("red", "<![CDATA[ /* { */ .a{fill:red} ]]>", $"<rect class='a' {Rect}/>");
        Is("red", "@import url(x.css); @media print{.a{fill:blue}} @media screen{.a{fill:red}}", $"<rect class='a' {Rect}/>");
        Is("black", ".a:hover{fill:red}", $"<rect class='a' {Rect}/>");
        Is("lime", ":root{--c:lime}.a{fill:var(--c)}", $"<rect class='a' {Rect}/>");
        Is("lime", ".a{fill:var(--c, lime)}", $"<rect class='a' {Rect}/>");
    }

    [Fact]
    public void AVariableThatIsItself_Ends() =>
        Points("<style>:root{--a:var(--b);--b:var(--a)}</style><rect width='100' height='100' style='fill:var(--a)'/>", (50, 50, "black"));

    [Fact]
    public void CurrentColor_ComesFromColor_OrFromOutside()
    {
        using var drawn = Draw("<rect width='50' height='100' fill='currentColor'/><g color='red'><rect x='50' width='50' height='100' fill='currentColor'/></g>", color: SKColors.Blue);
        Assert.Equal(SKColors.Blue, drawn.GetPixel(25, 50));
        Assert.Equal(SKColors.Red, drawn.GetPixel(75, 50));
    }

    [Fact]
    public void ATint_TakesTheColours_AndLeavesHowSeeThroughTheyAre()
    {
        using var drawn = Draw("<linearGradient id='g'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient>"
            + "<mask id='m'><rect width='100' height='50' fill='#fff'/></mask>"
            + "<rect width='50' height='50' fill='url(#g)'/><rect x='50' width='50' height='50' fill='black' fill-opacity='.5'/>"
            + "<rect y='0' width='50' height='100' fill='green' mask='url(#m)'/>", tint: SKColors.Lime);
        Assert.Equal(SKColors.Lime, drawn.GetPixel(25, 25));
        Assert.True(Near(new SKColor(127, 255, 127), drawn.GetPixel(75, 25)));
        Assert.Equal(SKColors.White, drawn.GetPixel(25, 75));    // the mask's own white still lets through, and its nothing nothing
    }

    // ──── Gradients and patterns ────

    [Fact]
    public void Gradients()
    {
        const string Stops = "<stop offset='0' stop-color='red'/><stop offset='1' stop-color='blue'/>";
        Points($"<linearGradient id='g'>{Stops}</linearGradient><rect width='100' height='100' fill='url(#g)'/>", (0, 50, "#fe0001"), (50, 50, "#7f0080"), (99, 50, "#0100fe"));
        Points($"<linearGradient id='a'>{Stops}</linearGradient><linearGradient id='g' xlink:href='#a' x2='0' y2='1'/><rect width='100' height='100' fill='url(#g)'/>", (50, 0, "#fe0001"), (50, 99, "#0100fe"));
        Points($"<linearGradient id='g' gradientUnits='userSpaceOnUse' x1='0' x2='25' spreadMethod='reflect'>{Stops}</linearGradient><rect width='100' height='100' fill='url(#g)'/>", (25, 50, "#0500fa"), (50, 50, "#fa0005"));
        Points($"<radialGradient id='g'>{Stops}</radialGradient><rect width='100' height='100' fill='url(#g)'/>", (50, 50, "#fc0003"), (1, 1, "blue"));
        Points("<linearGradient id='g'><stop stop-color='teal'/></linearGradient><rect width='100' height='100' fill='url(#g)'/>", (50, 50, "teal"));
        Points("<rect width='100' height='100' fill='url(#no) orange'/>", (50, 50, "orange"));
        Points("<rect width='100' height='100' fill='url(#no)'/>", (50, 50, "white"));
    }

    [Fact]
    public void APattern_BeginsWhereItsTileDoes()
    {
        const string Dot = "<rect width='5' height='5' fill='red'/>";
        Points($"<pattern id='p' width='10' height='10' patternUnits='userSpaceOnUse'>{Dot}</pattern><rect width='100' height='100' fill='url(#p)'/>", (2, 2, "red"), (7, 2, "white"), (42, 92, "red"));
        // In shares of the shape's box, from its corner.
        Points($"<pattern id='p' width='.5' height='.5'>{Dot}</pattern><rect x='13' y='13' width='40' height='40' fill='url(#p)'/>", (14, 14, "red"), (19, 14, "white"), (34, 34, "red"), (12, 12, "white"));
        Points("<pattern id='p' width='.5' height='.5' viewBox='0 0 2 2'><rect width='1' height='1' fill='red'/></pattern><rect width='40' height='40' fill='url(#p)'/>", (5, 5, "red"), (15, 5, "white"), (25, 25, "red"));
    }

    // ──── Clips, masks, markers, filters ────

    [Fact]
    public void Clips()
    {
        const string Red = "<rect width='100' height='100' fill='red' clip-path='url(#c)'/>";
        Points($"<clipPath id='c'><rect width='50' height='50'/><rect x='60' y='60' width='20' height='20'/></clipPath>{Red}", (25, 25, "red"), (70, 70, "red"), (55, 55, "white"));
        Points($"<clipPath id='c' clipPathUnits='objectBoundingBox'><rect width='.5' height='1'/></clipPath>{Red}", (49, 90, "red"), (51, 90, "white"));
        Points($"<clipPath id='d'><rect width='50' height='100'/></clipPath><clipPath id='c' clip-path='url(#d)'><rect width='100' height='50'/></clipPath>{Red}", (25, 25, "red"), (75, 25, "white"), (25, 75, "white"));
        Points($"<clipPath id='c'/>{Red}", (50, 50, "white"));
        Points(Red, (50, 50, "red"));       // none of the name
        Points("<rect width='100' height='100' fill='red' style='clip-path:circle(20px)'/>", (50, 50, "red"), (80, 50, "white"));
    }

    [Fact]
    public void Masks_GoByLight_OrByAlpha()
    {
        const string Red = "<rect width='100' height='100' fill='red' mask='url(#m)'/>";
        Points($"<mask id='m'><rect width='50' height='100' fill='white'/><rect x='50' width='25' height='100' fill='black'/></mask>{Red}", (25, 50, "red"), (60, 50, "white"), (90, 50, "white"));
        Points($"<mask id='m' mask-type='alpha'><rect width='50' height='100' fill='black'/></mask>{Red}", (25, 50, "red"), (60, 50, "white"));
        Points($"<mask id='m' maskContentUnits='objectBoundingBox'><rect width='.5' height='1' fill='white'/></mask>{Red}", (25, 50, "red"), (60, 50, "white"));
    }

    [Fact]
    public void Markers_StandAtTheEnds_AndTurnWithTheLine()
    {
        // An arrow head as wide as it is long, its back in red.
        const string Marker = "<marker id='m' viewBox='0 0 10 10' refX='5' refY='5' markerWidth='10' markerHeight='10' orient='auto' markerUnits='userSpaceOnUse'>"
            + "<rect width='5' height='10' fill='red'/><rect x='5' width='5' height='10' fill='blue'/></marker>";
        Points(Marker + "<path d='M20 50H80' stroke='black' marker-end='url(#m)'/>", (76, 47, "red"), (83, 47, "blue"), (22, 47, "white"));
        Points(Marker + "<path d='M50 20V80' stroke='black' marker-end='url(#m)'/>", (47, 76, "red"), (47, 83, "blue"));
        Points(Marker.Replace("'auto'", "'auto-start-reverse'") + "<path d='M20 50H80' stroke='black' marker-start='url(#m)'/>", (17, 47, "blue"), (23, 47, "red"));
        Points(Marker + "<polyline points='20,20 50,20 50,50' fill='none' stroke='black' marker-mid='url(#m)'/>", (53, 19, "blue"), (47, 21, "red"));
    }

    [Fact]
    public void Filters()
    {
        using var blurred = Draw("<filter id='f'><feGaussianBlur stdDeviation='5'/></filter><rect x='30' y='30' width='40' height='40' fill='red' filter='url(#f)'/>");
        Assert.NotEqual(SKColors.White, blurred.GetPixel(28, 50));
        Assert.NotEqual(SKColors.Red, blurred.GetPixel(32, 50));
        Assert.Equal(SKColors.White, blurred.GetPixel(24, 50));     // past the filter's own region, a tenth around the box

        Points("<filter id='f'><feOffset dx='20'/></filter><rect x='20' y='20' width='20' height='20' fill='red' filter='url(#f)'/>", (25, 25, "white"));
        Points("<filter id='f' x='0' width='3'><feFlood flood-color='blue'/><feComposite in2='SourceAlpha' operator='in' result='b'/><feOffset in='b' dx='20' result='o'/><feMerge><feMergeNode in='o'/><feMergeNode in='SourceGraphic'/></feMerge></filter>"
            + "<rect x='20' y='20' width='20' height='20' fill='red' filter='url(#f)'/>", (25, 25, "red"), (50, 25, "blue"));
        // In linear light unless the file says otherwise.
        Points("<filter id='f'><feColorMatrix values='.5 0 0 0 0 0 .5 0 0 0 0 0 .5 0 0 0 0 0 1 0'/></filter><rect width='100' height='100' fill='white' filter='url(#f)'/>", (50, 50, "#bcbcbc"));
        Points("<filter id='f' color-interpolation-filters='sRGB'><feColorMatrix values='.5 0 0 0 0 0 .5 0 0 0 0 0 .5 0 0 0 0 0 1 0'/></filter><rect width='100' height='100' fill='white' filter='url(#f)'/>", (50, 50, "#808080"));
        Points("<filter id='f'/><rect width='100' height='100' fill='red' filter='url(#f)'/>", (50, 50, "white"));
        Points("<rect width='100' height='100' fill='red' filter='url(#no)'/>", (50, 50, "red"));
        Points("<rect width='100' height='100' fill='red' style='filter:invert(1)'/>", (50, 50, "cyan"));
    }

    [Fact]
    public void AShapeBlends_WithWhatTheFileDrewUnderIt_AndNotWithThePage()
    {
        Points("<rect width='50' height='100' fill='yellow'/><rect width='100' height='100' fill='cyan' style='mix-blend-mode:multiply'/>", (25, 50, "lime"), (75, 50, "cyan"));
        using var onRed = new SKBitmap(100, 100);
        onRed.Erase(SKColors.Red);
        using var canvas = new SKCanvas(onRed);
        using var painter = new SvgPainter(SvgDocument.Read(Head + "<rect width='100' height='100' fill='cyan' style='mix-blend-mode:multiply'/></svg>"), canvas, SKColors.Black, null, null);
        painter.DrawAll();
        Assert.Equal(SKColors.Cyan, onRed.GetPixel(50, 50));
    }

    // ──── Use, symbols, views ────

    [Fact]
    public void Use_DrawsAPartAgain_InTheStyleItIsUsedIn()
    {
        Points("<defs><rect id='r' width='20' height='20'/></defs><use href='#r' x='10' y='10' fill='red'/><use xlink:href='#r' x='50' y='50' fill='blue'/>",
            (15, 15, "red"), (55, 55, "blue"), (5, 5, "white"));
        Points("<symbol id='s' viewBox='0 0 2 2'><rect width='1' height='2' fill='red'/></symbol><use href='#s' x='20' y='20' width='40' height='40'/>", (25, 25, "red"), (45, 25, "white"));
        Points("<symbol id='s'><rect width='90' height='90' fill='red'/></symbol>", (5, 5, "white"));
    }

    [Fact]
    public void Views_FitAsTheFileSays()
    {
        static string View(string how) => $"<svg x='10' y='10' width='80' height='40' viewBox='0 0 10 10' {how}><rect width='10' height='10' fill='red'/></svg>";
        Points(View(""), (50, 30, "red"), (25, 30, "white"), (75, 30, "white"));
        Points(View("preserveAspectRatio='xMinYMid'"), (11, 30, "red"), (55, 30, "white"));
        Points(View("preserveAspectRatio='none'"), (11, 11, "red"), (89, 49, "red"), (50, 51, "white"));
        Points(View("preserveAspectRatio='xMidYMid slice'"), (11, 11, "red"), (50, 51, "white"));
    }

    [Theory]
    [InlineData("width='40' height='20'", 40, 20)]
    [InlineData("viewBox='0 0 24 12'", 24, 12)]
    [InlineData("width='48' viewBox='0 0 24 12'", 48, 24)]
    [InlineData("height='6' viewBox='0 0 24 12'", 12, 6)]
    [InlineData("width='100%' height='100%' viewBox='0 0 24 12'", 24, 12)]
    [InlineData("width='1in' height='72pt'", 96, 96)]
    [InlineData("style='width:40px;height:20px'", 40, 20)]
    [InlineData("", 300, 150)]
    public void Size(string attributes, float width, float height) =>
        Assert.Equal(new SKSize(width, height), SvgPainter.Size(SvgDocument.Read($"<svg xmlns='http://www.w3.org/2000/svg' {attributes}/>")));

    [Fact]
    public void Switch_TakesTheFirstThatIsForUs() =>
        Points("<switch><rect requiredExtensions='http://ns.adobe.com/x' width='100' height='100' fill='red'/><foreignObject/>"
            + "<rect systemLanguage='xx' width='100' height='100' fill='red'/><rect width='100' height='100' fill='lime'/><rect width='100' height='100' fill='red'/></switch>", (50, 50, "lime"));

    [Fact]
    public void WhatIsHidden()
    {
        Points("<g display='none'><rect width='100' height='100'/></g>", (50, 50, "white"));
        Points("<g visibility='hidden'><rect width='50' height='100'/><rect x='50' width='50' height='100' visibility='visible' fill='red'/></g>", (25, 50, "white"), (75, 50, "red"));
    }

    // ──── Text ────

    private static (int Left, int Right, int Top, int Bottom) Ink(SKBitmap bitmap)
    {
        int left = int.MaxValue, right = -1, top = int.MaxValue, bottom = -1;
        for (int y = 0; y < bitmap.Height; y++)
            for (int x = 0; x < bitmap.Width; x++)
                if (bitmap.GetPixel(x, y) != SKColors.White)
                    (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        return (left, right, top, bottom);
    }

    [Fact]
    public void Text_StandsOnItsBaseline_AndByItsAnchor()
    {
        using var start = Draw("<text x='50' y='50' font-size='20'>HH</text>");
        using var middle = Draw("<text x='50' y='50' font-size='20' text-anchor='middle'>HH</text>");
        using var end = Draw("<text x='50' y='50' font-size='20' text-anchor='end'>HH</text>");
        var (left, right, top, bottom) = Ink(start);
        Assert.InRange(left, 50, 53);
        Assert.InRange(bottom, 48, 50);
        Assert.InRange(top, 33, 37);
        Assert.InRange(Ink(end).Right, 46, 50);
        Assert.InRange(Ink(middle).Left + Ink(middle).Right, 97, 102);
    }

    [Fact]
    public void Text_TakesALength_PlacesAndGradients()
    {
        using var natural = Draw("<text x='0' y='50' font-size='10'>HHHH</text>");
        using var spaced = Draw("<text x='0' y='50' font-size='10' textLength='90'>HHHH</text>");
        Assert.True(Ink(natural).Right < 40);
        Assert.InRange(Ink(spaced).Right, 86, 90);

        using var placed = Draw("<text x='0 60' y='20 90' font-size='20'>HH</text>");
        Assert.NotEqual(SKColors.White, Enumerable.Range(60, 20).Select(x => placed.GetPixel(x, 80)).Min(c => c.Red) == 255 ? SKColors.White : SKColors.Black);
        Assert.Equal(SKColors.White, placed.GetPixel(30, 15));

        using var painted = Draw("<linearGradient id='g'><stop stop-color='red'/><stop offset='1' stop-color='blue'/></linearGradient><text y='80' font-size='60' font-weight='bold' fill='url(#g)'>HH</text>");
        Assert.True(Count(painted, c => c.Red > 180 && c.Blue < 80) > 50);
        Assert.True(Count(painted, c => c.Blue > 180 && c.Red < 80) > 50);
    }

    [Fact]
    public void Text_LosesTheSpaceTheFileIsLaidOutWith()
    {
        using var laidOut = Draw("<text x='10' y='50' font-size='20'>\n      a\n   b\n  </text>");
        using var plain = Draw("<text x='10' y='50' font-size='20'>a b</text>");
        using var kept = Draw("<text x='10' y='50' font-size='20' xml:space='preserve'>  a b</text>");
        Assert.Equal(plain.Bytes, laidOut.Bytes);
        Assert.NotEqual(plain.Bytes, kept.Bytes);
    }

    [Fact]
    public void Text_InUnitsSmallerThanAPixel_IsAsSharp()
    {
        // FreeType gives outlines in 64ths of a pixel: a letter of a tenth of a unit would be six steps high.
        using var large = Draw("<text x='10' y='50' font-size='40'>Rg</text>");
        using var small = Draw("<g transform='scale(400)'><text x='.025' y='.125' font-size='.1'>Rg</text></g>");
        int differ = large.Pixels.Zip(small.Pixels).Count(p => Math.Abs(p.First.Red - p.Second.Red) > 24);
        Assert.True(differ < 10, $"{differ} pixels differ");
    }

    [Fact]
    public void Text_FollowsAPath()
    {
        using var drawn = Draw("<path id='p' d='M50 10V90' fill='none'/><text font-size='12'><textPath href='#p'>HHHH</textPath></text>");
        var (left, right, top, bottom) = Ink(drawn);
        Assert.True(bottom - top > 2 * (right - left));
        Assert.InRange(left, 49, 52);       // the letters stand on the line, which goes down
    }

    // ──── Files as they come ────

    [Fact]
    public void AFile_MayBePacked_HaveEntities_ANamespaceOfItsOwn_OrNone()
    {
        static SKColor At(byte[] file)
        {
            var document = SvgDocument.Read(file);
            using var bitmap = new SKBitmap(10, 10);
            using var canvas = new SKCanvas(bitmap);
            using var painter = new SvgPainter(document, canvas, SKColors.Black, null, null);
            painter.DrawAll();
            return bitmap.GetPixel(5, 5);
        }
        const string Body = "width='10' height='10'><rect width='10' height='10' fill='red'/></svg>";
        byte[] plain = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' " + Body);
        Assert.Equal(SKColors.Red, At(plain));
        Assert.Equal(SKColors.Red, At(Encoding.UTF8.GetBytes("<svg " + Body)));
        Assert.Equal(SKColors.Red, At(Encoding.UTF8.GetBytes("\n  <?xml version='1.0'?><svg xmlns='http://www.w3.org/2000/svg' " + Body)));
        Assert.Equal(SKColors.Red, At([.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' " + Body)]));
        Assert.Equal(SKColors.Red, At(Encoding.UTF8.GetBytes("<s:svg xmlns:s='http://www.w3.org/2000/svg' width='10' height='10'><s:rect width='10' height='10' fill='red'/></s:svg>")));
        Assert.Equal(SKColors.Red, At(Encoding.UTF8.GetBytes("<!DOCTYPE svg [<!ENTITY c 'red'><!ENTITY ns 'http://www.w3.org/2000/svg'>]><svg xmlns='&ns;' width='10' height='10'><rect width='10' height='10' fill='&c;'/></svg>")));
        // xlink without saying what it is, as hand-made files have it.
        Assert.Equal(SKColors.Red, At(Encoding.UTF8.GetBytes("<svg width='10' height='10'><defs><rect id='r' width='10' height='10' fill='red'/></defs><use xlink:href='#r'/></svg>")));

        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true)) gzip.Write(plain);
        Assert.True(SvgDocument.Looks(packed.ToArray()));
        Assert.Equal(SKColors.Red, At(packed.ToArray()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("<html><svg/></html>")]
    [InlineData("<svg><rect></svg>")]
    [InlineData("<svg>&undeclared;</svg>")]
    public void WhatIsNotSvg_IsRefused(string file) =>
        Assert.Throws<InvalidOperationException>(() => SvgDocument.Read(Encoding.UTF8.GetBytes(file)));

    [Fact]
    public void NothingOutsideTheFile_IsRead()
    {
        string secret = Path.GetTempFileName();
        try
        {
            File.WriteAllText(secret, "<rect width='100' height='100' fill='red'/>");
            string address = new Uri(secret).AbsoluteUri;
            // As an entity the file is either refused or empty, and as a picture it is not there.
            string entity = $"<!DOCTYPE svg [<!ENTITY x SYSTEM '{address}'>]><svg xmlns='http://www.w3.org/2000/svg' width='100' height='100'>&x;</svg>";
            try
            {
                using var drawn = DrawFile(entity);
                Assert.Equal(SKColors.White, drawn.GetPixel(50, 50));
            }
            catch (InvalidOperationException) { }

            File.WriteAllText(secret, Head + "<rect width='100' height='100' fill='red'/></svg>");
            Points($"<image href='{address}' width='100' height='100'/><use href='{address}#r'/>", (50, 50, "white"));
        }
        finally { File.Delete(secret); }
    }

    [Fact]
    public void APictureInTheFile_IsDrawn()
    {
        using var two = new SKBitmap(2, 1);
        two.SetPixel(0, 0, SKColors.Red);
        two.SetPixel(1, 0, SKColors.Blue);
        using var png = two.Encode(SKEncodedImageFormat.Png, 100);
        string data = "data:image/png;base64," + Convert.ToBase64String(png.ToArray());
        Points($"<image href='{data}' width='100' height='100' style='image-rendering:pixelated'/>", (20, 50, "red"), (80, 50, "blue"), (50, 20, "white"));
        Points($"<image xlink:href='{data}' width='100' height='100' preserveAspectRatio='none' style='image-rendering:pixelated'/>", (20, 5, "red"), (80, 95, "blue"));
        string inner = Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 2 2'><rect width='1' height='2' fill='red'/></svg>"));
        Points($"<image href='data:image/svg+xml;base64,{inner}' width='100' height='100'/>", (20, 50, "red"), (80, 50, "white"));
    }

    // ──── Files that mean harm ────

    private static void Ends(string file)
    {
        var clock = Stopwatch.StartNew();
        DrawFile(file).Dispose();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"{clock.Elapsed.TotalSeconds:0.0} s");
    }

    [Fact]
    public void PartsThatContainThemselves_EndThere()
    {
        Points("<g id='a'><rect width='10' height='10' fill='red'/><use href='#a' x='20'/></g>", (5, 5, "red"), (25, 5, "white"));
        Points("<g id='a'><use href='#b'/></g><g id='b'><use href='#a'/></g><rect width='10' height='10' fill='red'/>", (5, 5, "red"));
        Points("<pattern id='p' width='9' height='9' patternUnits='userSpaceOnUse'><rect width='9' height='9' fill='url(#p)'/></pattern><rect width='50' height='50' fill='url(#p)' stroke='red'/>", (20, 20, "white"));
        Points("<clipPath id='c' clip-path='url(#c)'><rect width='50' height='50'/></clipPath><rect width='90' height='90' clip-path='url(#c)'/>", (20, 20, "white"));
        Points("<mask id='m'><rect width='50' height='50' mask='url(#m)' fill='white'/></mask><rect width='90' height='90' mask='url(#m)'/>", (20, 20, "white"));
        Points("<linearGradient id='g' href='#h'/><linearGradient id='h' href='#g'/><rect width='90' height='90' fill='url(#g)'/>", (20, 20, "white"));
        Points("<marker id='m' markerWidth='9' markerHeight='9'><path d='M0 0H9' stroke='red' marker-end='url(#m)'/></marker><path d='M0 50H50' stroke='red' marker-end='url(#m)'/>", (20, 20, "white"));
    }

    [Fact]
    public void ABillionShapes_FromASmallFile_AreNotAllDrawn()
    {
        var file = new StringBuilder(Head).Append("<defs><rect id='u0' width='1' height='1'/>");
        for (int i = 1; i < 12; i++)
            file.Append($"<g id='u{i}'>").Insert(file.Length, $"<use href='#u{i - 1}'/>", 10).Append("</g>");
        Ends(file.Append("</defs><use href='#u11'/></svg>").ToString());
    }

    [Fact]
    public void AVeryLongChainOfUses_DoesNotRunOutOfStack()
    {
        var file = new StringBuilder(Head).Append("<defs><rect id='u0' width='10' height='10'/>");
        for (int i = 1; i < 30_000; i++) file.Append($"<g id='u{i}' opacity='.99'><use href='#u{i - 1}'/></g>");
        // The box of it goes down the same chain.
        Ends(file.Append("</defs><use href='#u29999'/><g clip-path='circle(50%)'><use href='#u29999'/></g></svg>").ToString());

        file = new StringBuilder(Head).Append("<rect id='u0' width='10' height='10'/>");
        for (int i = 1; i < 5_000; i++) file.Append($"<pattern id='p{i}' width='9' height='9' patternUnits='userSpaceOnUse'><rect width='9' height='9' fill='url(#p{i - 1})'/></pattern>");
        Ends(file.Append("<rect width='100' height='100' fill='url(#p4999)'/></svg>").ToString());

        file = new StringBuilder(Head);
        for (int i = 1; i < 30_000; i++) file.Append($"<clipPath id='c{i}' clip-path='url(#c{i - 1})'><rect width='10' height='10'/></clipPath>");
        Ends(file.Append("<rect width='100' height='100' clip-path='url(#c29999)'/></svg>").ToString());
    }

    [Fact]
    public void ElementsNestedVeryDeep_AreRefused() =>
        Assert.Throws<InvalidOperationException>(() => DrawFile(Head + new StringBuilder().Insert(0, "<g>", 100_000).Insert(300_000, "</g>", 100_000) + "</svg>"));

    [Fact]
    public void AFileThatUnpacksToGigabytes_IsRefused()
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var spaces = new byte[1 << 20];
            Array.Fill(spaces, (byte)' ');
            for (int i = 0; i < 300; i++) gzip.Write(spaces);
        }
        Assert.Throws<InvalidOperationException>(() => SvgDocument.Read(packed.ToArray()));
    }

    [Fact]
    public void DashesTooFineToSee_AreALine() =>
        Points("<path d='M0 50H100' stroke='red' stroke-width='10' stroke-dasharray='.0001' stroke-linecap='round'/>", (50, 50, "red"));
}
