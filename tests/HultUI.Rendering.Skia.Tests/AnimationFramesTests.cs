using System.Diagnostics;
using HultUI.Core.Animation;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using HultUI.Tests.Shared;
using SkiaSharp;
using Xunit;

namespace HultUI.Rendering.Skia.Tests;

/// <summary>The frames of a GIF: each holds only what changed, over the frame its file says.</summary>
public class AnimationFramesTests
{
    private const int Red = 0, Green = 1, Blue = 2;
    private static readonly int[] Palette = [0xFF0000, 0x00FF00, 0x0000FF];
    private static readonly SKColor[] Colours = [SKColors.Red, SKColors.Lime, SKColors.Blue];

    private static AnimationFrames Open(byte[] gif)
    {
        using var data = SKData.CreateCopy(gif);
        return new AnimationFrames(SKCodec.Create(data)!);
    }

    private static SKColor[] Pixels(AnimationFrames frames, int index)
    {
        using var pixels = frames.Decode(index)!;
        return pixels.Pixels;
    }

    /// <summary>What a viewer shows for each frame, worked out from the rules of the format and not with Skia.</summary>
    private static List<SKColor[]> Expected(int width, int height, GifFrame[] frames)
    {
        var shown = new List<SKColor[]>();
        var canvas = new SKColor[width * height];
        foreach (var frame in frames)
        {
            var before = (SKColor[])canvas.Clone();
            Each(frame, (at, pixel) => { if (pixel >= 0) canvas[at] = Colours[pixel]; });
            shown.Add((SKColor[])canvas.Clone());
            if (frame.Disposal == GifDisposal.Restore) canvas = before;
            else if (frame.Disposal == GifDisposal.Clear) Each(frame, (at, _) => canvas[at] = SKColor.Empty);
        }
        return shown;

        void Each(GifFrame frame, Action<int, int> pixel)
        {
            for (int y = 0; y < frame.Height; y++)
                for (int x = 0; x < frame.Width; x++)
                    pixel((frame.Y + y) * width + frame.X + x, frame.Pixels[y * frame.Width + x]);
        }
    }

    private static GifFrame[] Scene(Random random, int width, int height, int count)
    {
        var frames = new GifFrame[count];
        for (int i = 0; i < count; i++)
        {
            int w = random.Next(1, width + 1), h = random.Next(1, height + 1);
            if (random.Next(5) == 0) (w, h) = (width, height);
            frames[i] = new GifFrame(random.Next(width - w + 1), random.Next(height - h + 1), w, h,
                [.. Enumerable.Range(0, w * h).Select(_ => random.Next(-1, 3))], 100, (GifDisposal)random.Next(1, 4));
        }
        return frames;
    }

    [Fact]
    public void EveryFrame_ShowsWhatTheFormatSays_InOrderAndOutOfIt()
    {
        var random = new Random(11);
        for (int scene = 0; scene < 60; scene++)
        {
            var frames = Scene(random, 7, 5, 9);
            var expected = Expected(7, 5, frames);
            using var decoded = Open(GifFile.Write(7, 5, Palette, 0, frames));
            Assert.Equal(frames.Length, decoded.Count);

            // Twice round, as it plays, and then here and there, as it is sought.
            for (int i = 0; i < frames.Length * 2; i++)
                Assert.Equal(expected[i % frames.Length], Pixels(decoded, i % frames.Length));
            for (int i = 0; i < 12; i++)
            {
                int at = random.Next(frames.Length);
                Assert.Equal(expected[at], Pixels(decoded, at));
            }
        }
    }

    [Fact]
    public void AFrameStaysAsItIs_WhenLaterOnesAreDecodedOverIt()
    {
        using var frames = Open(GifFile.Write(4, 4, Palette, 0,
            GifFrame.Fill(Red, 0, 0, 4, 4), GifFrame.Fill(Green, 0, 0, 2, 2), GifFrame.Fill(Blue, 0, 0, 1, 1)));
        using var first = frames.Decode(0)!;
        using var second = frames.Decode(1)!;
        using var third = frames.Decode(2)!;

        Assert.Equal(SKColors.Red, first.GetPixel(0, 0));
        Assert.Equal(SKColors.Lime, second.GetPixel(0, 0));
        Assert.Equal(SKColors.Blue, third.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, third.GetPixel(3, 3));
    }

    [Theory]
    [InlineData(null, 1)]     // nothing said: once
    [InlineData(0, null)]     // for ever
    [InlineData(2, 3)]        // twice again
    public void HowOftenItPlays_IsWhatTheFileSays(int? again, int? plays)
    {
        using var frames = Open(GifFile.Write(2, 2, Palette, again, GifFrame.Fill(Red, 0, 0, 2, 2), GifFrame.Fill(Green, 0, 0, 2, 2)));
        Assert.Equal(plays, frames.Plays);
    }

    [Fact]
    public void AFrameThatSaysNoTime_ShowsForATenthOfASecond_AsInABrowser()
    {
        using var frames = Open(GifFile.Write(2, 2, Palette, 0,
            GifFrame.Fill(Red, 0, 0, 2, 2, ms: 0), GifFrame.Fill(Green, 0, 0, 2, 2, ms: 10),
            GifFrame.Fill(Blue, 0, 0, 2, 2, ms: 20), GifFrame.Fill(Red, 0, 0, 2, 2, ms: 700)));
        Assert.Equal([0.1, 0.1, 0.02, 0.7], Enumerable.Range(0, 4).Select(frames.Seconds));
        Assert.Equal(0.92, frames.Total, 3);
    }

    [Fact]
    public void AFileCutShort_PlaysWhatThereIsOfIt()
    {
        var whole = GifFile.Write(40, 40, Palette, 0,
            GifFrame.Fill(Red, 0, 0, 40, 40), GifFrame.Fill(Green, 0, 0, 40, 40), GifFrame.Fill(Blue, 0, 0, 40, 40));
        for (int length = 600; length < whole.Length; length += 97)
        {
            using var source = SkiaImages.FromBytes(whole.AsSpan(0, length)) as IDisposable;
            if (source is not SkiaAnimatedImageSource animated) continue;
            for (int i = 0; i < animated.FrameCount; i++) animated.CurrentFrame = i;
            Assert.True(animated.IsLoaded);
        }
    }

    [Fact]
    public void ALoadedFile_IsWhatItHolds_NotWhatItIsCalled()
    {
        using var still = (SkiaImageSource)SkiaImages.FromBytes(GifFile.Write(3, 2, Palette, 0, GifFrame.Fill(Red, 0, 0, 3, 2)), "a red square");
        Assert.Equal(new Size(3, 2), still.IntrinsicSize);
        Assert.Equal("a red square", still.AlternateText);

        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".png");
        try
        {
            File.WriteAllBytes(path, GifFile.Write(3, 2, Palette, 0, GifFrame.Fill(Red, 0, 0, 3, 2), GifFrame.Fill(Green, 0, 0, 3, 2)));
            using var moving = (SkiaAnimatedImageSource)SkiaImages.FromFile(path, "a square that changes");
            Assert.Equal(2, moving.FrameCount);
            Assert.Equal("a square that changes", moving.AlternateText);
            File.Delete(path);   // nothing holds it
            moving.CurrentFrame = 1;
            Assert.Equal(1, moving.CurrentFrame);
        }
        finally { File.Delete(path); }

        Assert.Throws<InvalidOperationException>(() => SkiaImages.FromBytes("not a picture"u8));
        Assert.Throws<InvalidOperationException>(() => SkiaAnimatedImageSource.FromBytes("not a picture"u8));
    }

    /// <summary>Red, green and blue, 6 x 4, for 120, 80 and 200 ms; twice in all.</summary>
    private const string WebP =
        "UklGRrQAAABXRUJQVlA4WAoAAAACAAAABQAAAwAAQU5JTQYAAAAAAAAAAgBBTk1GKAAAAAAAAAAAAAUAAAMAAHgAAAJWUDhMDwAA" +
        "AC8FwAAABxD9j/4HIqL/AQBBTk1GKAAAAAAAAAAAAAUAAAMAAFAAAABWUDhMDwAAAC8FwAAAB9D/iP4HIqL/AQBBTk1GKAAAAAAA" +
        "AAAAAAUAAAMAAMgAAABWUDhMDwAAAC8FwAAABxDR//4HIqL/AQA=";

    [Fact]
    public void AnAnimatedWebP_MovesAsAGifDoes()
    {
        using var source = (SkiaAnimatedImageSource)SkiaImages.FromBytes(Convert.FromBase64String(WebP));
        Assert.Equal(3, source.FrameCount);
        Assert.Equal(TimeSpan.FromMilliseconds(400), source.Duration);
        Assert.Equal(2, source.Plays);
        for (int i = 0; i < 3; i++)
        {
            source.CurrentFrame = i;
            Assert.Equal(Colours[i], source.FrameToDraw()!.Bitmap!.GetPixel(3, 2));
        }
    }

    private sealed class Window : IFrameWindow
    {
        public RepaintHandle RepaintHandle { get; } = new(() => null);
    }

    [Fact]
    public void WithoutAHeadlessSession_AFrameNotDecodedYetIsNotWaitedFor_AndNoneIsSkipped()
    {
        bool waits = SkiaAnimatedImageSource.WaitsForFrames;
        SkiaAnimatedImageSource.WaitsForFrames = false;
        var outer = AnimationManager.Use(new AnimationSet());
        IFrameWindow.Drawing = new Window();
        try
        {
            using var source = SkiaAnimatedImageSource.FromBytes(GifFile.Write(300, 300, Palette, 0,
                [.. Enumerable.Range(0, 12).Select(i => GifFrame.Fill(i % 3, 0, 0, 300, 300, ms: 20))]));
            var seen = new List<int>();
            // Counted from the last new frame: they are decoded on the thread pool, which the rest of the suite keeps busy.
            var limit = TimeSpan.FromSeconds(20);
            for (long since = Stopwatch.GetTimestamp(); seen.Count < 30 && Stopwatch.GetElapsedTime(since) < limit; Thread.Yield())
            {
                source.FrameToDraw();
                if (seen.Count == 0 || seen[^1] != source.CurrentFrame)
                {
                    seen.Add(source.CurrentFrame);
                    since = Stopwatch.GetTimestamp();
                }
                AnimationManager.Tick(0.02f);
            }
            Assert.Equal(Enumerable.Range(0, 30).Select(i => i % 12), seen);

            // Disposed while the next is being decoded.
            source.Dispose();
            Assert.False(source.IsLoaded);
            Assert.Null(source.FrameToDraw());
        }
        finally
        {
            IFrameWindow.Drawing = null;
            AnimationManager.Use(outer);
            SkiaAnimatedImageSource.WaitsForFrames = waits;
        }
    }
}
