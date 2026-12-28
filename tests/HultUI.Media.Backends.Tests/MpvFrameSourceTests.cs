using System.Runtime.InteropServices;
using HultUI.Core.Rendering;
using HultUI.Media.Mpv;
using HultUI.Media.Testing;
using HultUI.Testing;
using SkiaSharp;
using Xunit;

namespace HultUI.Media.Backends.Tests;

/// <summary>
/// Reel's scrubber stills come from a second, silent mpv that is opened again for every file the
/// user plays. It must be one mpv, not one a file: each one left behind kept its threads, its
/// demuxer's read-ahead and its file open until the app closed (plan 17, round 22: 20 threads and
/// about 20 MB a file on an HEVC clip, and a watched episode that could not be moved or deleted).
///
/// <para>What is checked is whether the files are still open in this process, which is the leak
/// as a user meets it and does not depend on how many threads a libmpv build starts.</para>
/// </summary>
public class MpvFrameSourceTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);
    private readonly string[] _clips =
        [.. Enumerable.Range(0, 3).Select(_ => TestClip.WriteTempY4m(64, 36, fps: 10, frames: 20))];

    public void Dispose()
    {
        foreach (var clip in _clips)
        {
            try { File.Delete(clip); }
            catch (IOException) { }
        }
    }

    [MpvFact]
    public async Task OpeningTheNextFileLetsGoOfTheOneBefore()
    {
        if (!CanTell) return;
        var source = new MpvFrameSource();
        try
        {
            foreach (var clip in _clips)
                Assert.True(await source.OpenAsync(clip, CancellationToken.None));

            Assert.False(IsOpen(_clips[0]), "the first file is still open after two more were");
            Assert.False(IsOpen(_clips[1]), "the second file is still open after the third was");
            Assert.True(IsOpen(_clips[2]), "the file open now should be held, or this test proves nothing");
        }
        finally { source.Dispose(); }
        WaitUntilClosed(_clips[2]);
    }

    /// <summary>Disposing lets go of the file open last, once: a second Dispose and an open after
    /// it do nothing, and nothing is held afterwards.</summary>
    [MpvFact]
    public async Task DisposingLetsGoOfTheOpenFile()
    {
        if (!CanTell) return;
        var source = new MpvFrameSource();
        Assert.True(await source.OpenAsync(_clips[0], CancellationToken.None));
        Assert.True(IsOpen(_clips[0]));

        source.Dispose();
        source.Dispose();
        Assert.False(await source.OpenAsync(_clips[1], CancellationToken.None));

        WaitUntilClosed(_clips[0]);
        Assert.False(IsOpen(_clips[1]));
    }

    // ── Stills ───────────────────────────────────────────────────────────

    /// <summary>
    /// Reel's stills: the cache over this source makes every still the clip has room for, each the
    /// frame at its own time, shrunk by mpv to the card's width (352 × 198 for 640 × 360), as pixels
    /// that never pass through the app's decode. They used to be PNGs, which the trimmed libmpv
    /// cannot write (no image encoders), so every still failed and the card never showed. And each
    /// grab used to take the playback-restart of the seek before it, the file's load for the first,
    /// so a still for one time held the frame of the time before.
    /// </summary>
    [MpvFact]
    public void TheCacheGetsEachStillAtItsTime_AsPixelsAtTheCardsWidth()
    {
        var clip = ColourClip.Write(Path.Combine(Path.GetTempPath(), $"hultui-colours-{Guid.NewGuid():N}.y4m"), seconds: 8);
        int decodes = 0;
        var cache = new ScrubPreviewCache(new MpvFrameSource(), _ => { Interlocked.Increment(ref decodes); return null; });
        try
        {
            cache.Start(clip, TimeSpan.FromSeconds(7));     // stills at 0, 2, 4 and 6 s
            Assert.Equal(4, cache.Count);
            var deadline = DateTime.UtcNow + Wait;
            while (cache.Ready < cache.Count && DateTime.UtcNow < deadline) Thread.Sleep(10);
            Assert.Equal(cache.Count, cache.Ready);

            for (int i = 0; i < cache.Count; i++)
            {
                var at = TimeSpan.FromSeconds(2 * i);
                var frame = cache.Frame(at);
                Assert.NotNull(frame);
                Assert.Equal(at, frame.Value.Time);
                var still = Assert.IsAssignableFrom<IPixelImageSource>(frame.Value.Image);
                Assert.True(still.TryAcquire(out var pixels), $"the still for {at} has no pixels");
                try
                {
                    Assert.Equal((352, 198, PixelFormat.Bgrx8888), (pixels.Width, pixels.Height, pixels.Format));
                    int middle = pixels.Height / 2 * pixels.Stride + pixels.Width / 2 * 4;
                    var got = (Marshal.ReadByte(pixels.Pixels, middle + 2), Marshal.ReadByte(pixels.Pixels, middle + 1),
                        Marshal.ReadByte(pixels.Pixels, middle));
                    Assert.True(ColourClip.Near(ColourClip.At(at), got),
                        $"the still for {at} is {got}, not the clip's {ColourClip.At(at)} there");
                }
                finally { still.Release(pixels); }
            }
            Assert.Equal(0, decodes);
        }
        finally
        {
            cache.Dispose();
            WaitUntilClosed(clip);
            File.Delete(clip);
        }
    }

    /// <summary>The source's own grab, for an app that decodes stills itself: an uncompressed BMP,
    /// which any decoder reads (Skia's here) and which needs no encoder to write, of the frame at that
    /// time at the card's width. Back and forth, so a grab that took the frame of the one before it
    /// shows.</summary>
    [MpvFact]
    public async Task AGrabIsABmpOfTheFrameAtThatTime()
    {
        var clip = ColourClip.Write(Path.Combine(Path.GetTempPath(), $"hultui-colours-{Guid.NewGuid():N}.y4m"), seconds: 6);
        var source = new MpvFrameSource();
        try
        {
            Assert.True(await source.OpenAsync(clip, CancellationToken.None));
            foreach (int second in new[] { 3, 1, 5, 0 })
            {
                var at = TimeSpan.FromSeconds(second);
                var bytes = await source.GrabAsync(at, CancellationToken.None);
                Assert.NotNull(bytes);
                using var bitmap = SKBitmap.Decode(bytes);
                Assert.NotNull(bitmap);
                Assert.Equal((352, 198), (bitmap.Width, bitmap.Height));
                var colour = bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
                var got = (colour.Red, colour.Green, colour.Blue);
                Assert.True(ColourClip.Near(ColourClip.At(at), got), $"the grab at {at} is {got}, not the clip's {ColourClip.At(at)}");
                Assert.Equal(255, colour.Alpha);
            }
        }
        finally
        {
            source.Dispose();
            WaitUntilClosed(clip);
            File.Delete(clip);
        }
    }

    /// <summary>
    /// The cache's still width is the width mpv makes the stills at, each still the clip's colour at
    /// its time: 176 (176 × 98 for 640 × 360) is the card on a display at 100 %, a quarter of the
    /// pixels of the 352 that was the only width. Narrower partway through the run, the stills after
    /// it come narrower from the same mpv, its filter changed between two seeks, and still each at its
    /// own time (a filter change makes mpv decode the frame on show again, and a grab that took that
    /// frame would hold the time before). Wider afterwards, the whole set is made again at the new
    /// width, as when the window moves to a display at a larger scale.
    /// </summary>
    [MpvFact]
    public void AStillWidthMakesTheStillsThatWide_EachTheClipsColourAtItsTime()
    {
        var clip = ColourClip.Write(Path.Combine(Path.GetTempPath(), $"hultui-colours-{Guid.NewGuid():N}.y4m"), seconds: 8);
        ScrubPreviewCache? cache = null;
        int landed = 0;
        // On the run's own thread, between the still for 2 s landing and the one for 4 s being asked.
        cache = new ScrubPreviewCache(new MpvFrameSource(), _ => null,
            onFrame: () => { if (Interlocked.Increment(ref landed) == 2) cache!.StillWidth = 120; });
        try
        {
            Assert.Equal(352, cache.StillWidth);   // nothing set: the width it always had
            cache.StillWidth = 176;
            cache.Start(clip, TimeSpan.FromSeconds(7));     // stills at 0, 2, 4 and 6 s
            Assert.Equal(4, cache.Count);
            var deadline = DateTime.UtcNow + Wait;
            while (cache.Ready < cache.Count && DateTime.UtcNow < deadline) Thread.Sleep(10);
            Assert.Equal(cache.Count, cache.Ready);

            AssertStill(cache, 0, (176, 98));
            AssertStill(cache, 1, (176, 98));
            AssertStill(cache, 2, (120, 66));
            AssertStill(cache, 3, (120, 66));

            cache.StillWidth = 264;
            deadline = DateTime.UtcNow + Wait;
            while (Enumerable.Range(0, 4).Any(i => SizeOf(cache, i) != (264, 148)) && DateTime.UtcNow < deadline)
                Thread.Sleep(10);
            for (int i = 0; i < 4; i++) AssertStill(cache, i, (264, 148));
        }
        finally
        {
            cache.Dispose();
            WaitUntilClosed(clip);
            File.Delete(clip);
        }
    }

    /// <summary>The still for the cache's i-th time is that size, as pixels, and the clip's colour there.</summary>
    private static void AssertStill(ScrubPreviewCache cache, int i, (int Width, int Height) size)
    {
        var at = cache.Interval * i;
        var frame = cache.Frame(at);
        Assert.NotNull(frame);
        Assert.Equal(at, frame.Value.Time);
        var still = Assert.IsAssignableFrom<IPixelImageSource>(frame.Value.Image);
        Assert.True(still.TryAcquire(out var pixels), $"the still for {at} has no pixels");
        try
        {
            Assert.Equal((size.Width, size.Height, PixelFormat.Bgrx8888), (pixels.Width, pixels.Height, pixels.Format));
            int middle = pixels.Height / 2 * pixels.Stride + pixels.Width / 2 * 4;
            var got = (Marshal.ReadByte(pixels.Pixels, middle + 2), Marshal.ReadByte(pixels.Pixels, middle + 1),
                Marshal.ReadByte(pixels.Pixels, middle));
            Assert.True(ColourClip.Near(ColourClip.At(at), got),
                $"the still for {at} is {got}, not the clip's {ColourClip.At(at)} there");
        }
        finally { still.Release(pixels); }
    }

    private static (int Width, int Height) SizeOf(ScrubPreviewCache cache, int i)
    {
        var size = cache.Frame(cache.Interval * i)?.Image.IntrinsicSize ?? default;
        return ((int)size.Width, (int)size.Height);
    }

    /// <summary>Dispose hands the close to a thread of its own, so it is waited for.</summary>
    private static void WaitUntilClosed(string path)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (IsOpen(path) && DateTime.UtcNow < deadline) Thread.Sleep(10);
        Assert.False(IsOpen(path), "the file is still open after the source was disposed");
    }

    private static bool CanTell => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

    /// <summary>Whether this process has the file open. Windows: an open that shares nothing fails
    /// while any other handle has it. Linux: one of the process's descriptors points at it (a
    /// lock there is advisory, so the Windows check would always pass).</summary>
    private static bool IsOpen(string path)
    {
        var full = Path.GetFullPath(path);
        if (OperatingSystem.IsLinux())
        {
            foreach (var fd in Directory.EnumerateFileSystemEntries("/proc/self/fd"))
            {
                try { if (new FileInfo(fd).LinkTarget == full) return true; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return false;
        }

        try
        {
            using var exclusive = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
    }
}
