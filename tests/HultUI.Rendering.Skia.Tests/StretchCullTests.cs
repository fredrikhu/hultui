using System.Numerics;
using HultUI.Core.Layout;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Core.Styling;
using HultUI.Text;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>
/// A line in several colours skips the stretches wholly left or right of its clip. A panned line of
/// minified code is one line with thousands of them, a screen's width of it on screen: thirty rows of
/// 20,000 coloured characters took 140 ms a frame in Junction's diff cells, and take 20. What the clip
/// shows is the pixels of every stretch drawn: at any pan, on a translated, scaled or rotated canvas,
/// inside a layer, and where the line runs both ways.
/// </summary>
public class StretchCullTests
{
    private static readonly ResolvedInheritedStyle Base = new(
        FontFamily: "sans-serif", FontSize: 16f, FontWeight: FontWeight.Regular,
        TextColor: new(0, 0, 0, 255), TextDirection: TextDirection.Ltr, Cursor: CursorType.Default);

    private const float Width = 400f, Height = 80f;
    private const int Words = 400;

    /// <summary>Words of six characters and a space, every other one coloured, some on a background or
    /// underlined.</summary>
    private static (string Text, TextSpan[] Spans) Line(bool bothWays)
    {
        string text = string.Concat(Enumerable.Range(0, Words).Select(i => bothWays && i % 5 == 0 ? "שלוםאב " : $"fj{i:D3}y "));
        var spans = Enumerable.Range(0, Words / 2).Select(i => new TextSpan(i * 14, 6,
            new Color((byte)(40 + i % 5 * 40), 30, (byte)(200 - i % 4 * 40), 255),
            i % 7 == 0 ? new Color(250, 240, 180, 255) : default,
            Decoration: i % 6 == 0 ? TextDecoration.Underline : TextDecoration.None)).ToArray();
        return (text, spans);
    }

    [Fact]
    public void APannedLine_HandsSkiaOnlyTheStretchesItsClipReaches()
    {
        using var text = new SkiaTextServices();
        using var surface = new SkiaRasterRenderSurface(text);
        surface.Resize((int)Width, (int)Height, 1f);
        var ctx = (SkiaRenderContext)surface.RenderContext;
        var (line, spans) = Line(bothWays: false);

        long Glyphs(bool cull, float pan)
        {
            ctx.CullsTextLines = cull;
            long before = ctx.GlyphsDrawn;
            ctx.BeginFrame(Width, Height, 1f, Color.White);
            ctx.DrawText(line, new Rect(-pan, 10, 1e6f, 30), Base, TextOverflow.Clip, 1, spans);
            ctx.EndFrame();
            return ctx.GlyphsDrawn - before;
        }

        long every = Glyphs(cull: false, pan: 0);
        Assert.True(every >= Words * 6, $"{every} glyphs");
        foreach (float pan in new[] { 0f, 5_000f })
            Assert.InRange(Glyphs(cull: true, pan), 1, every / 20);
        Assert.Equal(0, Glyphs(cull: true, pan: 1e6f));
    }

    public enum Space { Plain, Translated, Scaled, Rotated, InALayer }

    public static TheoryData<Space, bool, bool> Cases()
    {
        var data = new TheoryData<Space, bool, bool>();
        foreach (var space in Enum.GetValues<Space>())
        foreach (bool bothWays in new[] { false, true })
        foreach (bool paragraph in new[] { false, true })
            data.Add(space, bothWays, paragraph);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void WhatTheClipShows_IsThePixelsOfEveryStretchDrawn(Space space, bool bothWays, bool paragraph)
    {
        using var text = new SkiaTextServices();
        using var surface = new SkiaRasterRenderSurface(text);
        float scale = space == Space.Scaled ? 1.5f : 1f;
        surface.Resize((int)(Width * scale), (int)(Height * scale), scale);
        var ctx = (SkiaRenderContext)surface.RenderContext;
        var (line, spans) = Line(bothWays);

        byte[] Frame(bool cull, float pan)
        {
            ctx.CullsTextLines = cull;
            ctx.BeginFrame(Width, Height, scale, Color.White);
            if (space == Space.Translated) ctx.PushTranslate(33.3f, -4.25f);
            if (space == Space.Rotated) ctx.PushTransform(Matrix3x2.CreateRotation(0.1f, new Vector2(200, 40)));
            ctx.PushClip(new Rect(50.4f, 0, 300.3f, Height));
            if (space == Space.InALayer) ctx.PushOpacity(0.6f);
            if (paragraph)
                ctx.DrawParagraph(ctx.LayoutParagraph(line, Base, float.PositiveInfinity, spans, 1), new Point(-pan, 20));
            else
                ctx.DrawText(line, new Rect(-pan, 20, 1e6f, 30), Base, TextOverflow.Clip, 1, spans);
            if (space == Space.InALayer) ctx.Pop();
            ctx.Pop();
            if (space is Space.Translated or Space.Rotated) ctx.Pop();
            ctx.EndFrame();
            return surface.ReadPixels(out _, out _, out _);
        }

        // Steps of a fraction of a pixel, so that the clip's edges fall everywhere in a stretch and beside one.
        for (int i = 0; i < 40; i++)
        {
            float pan = 3_000 + i * 2.3f;
            byte[] every = Frame(cull: false, pan);
            Assert.True(every.AsSpan().IndexOfAnyExcept((byte)255) >= 0, "no ink in the clip");
            Assert.True(every.AsSpan().SequenceEqual(Frame(cull: true, pan)), $"other pixels panned {pan}");
        }
    }
}
