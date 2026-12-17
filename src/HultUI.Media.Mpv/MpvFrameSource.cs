using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using HultUI.Core.Rendering;

namespace HultUI.Media.Mpv;

/// <summary>
/// Scrubber stills from a second, silent mpv.
///
/// <para>The playing backend cannot be asked for these: seeking it to make a thumbnail is
/// seeking the film the viewer is watching. So this opens its own handle with no video
/// output, no audio and no subtitles, seeks it around, and takes each frame as pixels —
/// <c>screenshot-raw video</c>, the decoded frame rather than what a window is showing, so it
/// needs no window, and handed back in memory, so it needs no image encoder. The trimmed libmpv
/// builds have none (FFmpeg is built with <c>--disable-encoders</c>): writing each frame to a PNG,
/// as this did, failed for every still, and the scrubber never showed one.</para>
///
/// <para>Deliberately one frame at a time and in order. A seek plus a decode is a few
/// milliseconds of one core, and this is background work for a picture nobody has asked to
/// see yet; running it flat out would steal from the decode that is actually on screen.</para>
///
/// <para>One mpv at a time. Each open closes the handle of the file before it: a paused mpv
/// keeps its threads, its demuxer's read-ahead and its file open, so one left behind a file
/// is a few threads and ten or twenty megabytes, for every file played until the app closes,
/// and the user cannot move or delete an episode they have finished watching.</para>
/// </summary>
public sealed class MpvFrameSource : IScrubFrameSource, IScrubStillSource
{
    /// <summary>
    /// The shrink to at most <paramref name="width"/> pixels wide, as a filter on the decoder's frames.
    /// mpv shrinks each frame before it is taken: a 4K frame is 33 MB as pixels, and 120 of them would
    /// be gigabytes for a picture the card's size; a smaller video is kept at its own size. The width
    /// follows the picture's display shape (<c>iw*sar</c>), and <c>setsar=1</c> leaves square pixels, so
    /// an anamorphic frame comes out the shape it is seen and mpv has nothing left to stretch. One
    /// filter thread: libavfilter's default is a pool of one a core, which here was 22 threads and twice
    /// the time a still, for a scale of one small frame at a time.
    /// </summary>
    private static string Shrink(int width) => string.Create(CultureInfo.InvariantCulture,
        $"lavfi=[scale=w='min({width},iw*sar)':h='trunc(ow/dar/2)*2',setsar=1]:o=[threads=1]");

    /// <summary>The width the handle's filter shrinks to: the one the last still was asked at
    /// (<see cref="ScrubPreviewCache.StillWidth"/>), kept for the next file's handle, and 352 before
    /// any was. Only with <see cref="_use"/> held.</summary>
    private int _width = ScrubPreviewCache.DefaultStillWidth;

    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SeekTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Held around everything that uses the handle: an open, a grab, a close. A run
    /// cancelled for the next file can still be inside a grab when that file's open starts,
    /// and must neither have its handle destroyed under it nor seek the new file's.</summary>
    private readonly Lock _use = new();
    private nint _handle;
    private volatile bool _disposed;
    /// <summary>The reply id of the last seek, so a grab waits for its own seek and not for one before it.</summary>
    private ulong _seeks;

    /// <summary>Whether a decoder is present at all — the same check the playing backend makes.</summary>
    public static bool IsAvailable => MpvBackend.IsAvailable;

    public Task<bool> OpenAsync(string path, CancellationToken cancellationToken)
    {
        if (_disposed || !IsAvailable) return Task.FromResult(false);

        // On a worker, which is also where the previous file's handle is destroyed: that joins
        // mpv's threads, and the caller may be the UI thread.
        return Task.Run(() =>
        {
            lock (_use)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed) return false;
                Close();

                _handle = Mpv.mpv_create();
                if (_handle == 0) return false;

                // Everything off that is not a decoded video frame. hwdec in particular: a
                // second hardware decoder context competes with the one drawing the picture,
                // and software decoding one frame at a time is cheap enough.
                Mpv.mpv_set_option_string(_handle, "vo", "null");
                Mpv.mpv_set_option_string(_handle, "audio", "no");
                Mpv.mpv_set_option_string(_handle, "sub", "no");
                Mpv.mpv_set_option_string(_handle, "hwdec", "no");
                // One decoder thread. FFmpeg's default is one a core (16 at most), and frame
                // threads only help a stream of frames: a still is one frame decoded alone after
                // a seek, and each extra thread is one more frame to feed in before it comes out.
                Mpv.mpv_set_option_string(_handle, "vd-lavc-threads", "1");
                Mpv.mpv_set_option_string(_handle, "pause", "yes");
                Mpv.mpv_set_option_string(_handle, "input-default-bindings", "no");
                Mpv.mpv_set_option_string(_handle, "osc", "no");
                Mpv.mpv_set_option_string(_handle, "load-scripts", "no");
                // Best effort: without it the stills are the video's own size, which is correct
                // and costs more memory than the card is worth.
                Mpv.mpv_set_option_string(_handle, "vf", Shrink(_width));

                if (Mpv.mpv_initialize(_handle) < 0) { Close(); return false; }
                if (Mpv.Command(_handle, "loadfile", path) < 0) { Close(); return false; }

                // The open is done once the first frame is shown, not when the file is loaded: the
                // load's own playback-restart comes after, and a grab waiting for its seek's restart
                // would take that one and the frame before the seek.
                return Pump(Mpv.MPV_EVENT_FILE_LOADED, LoadTimeout, cancellationToken)
                    && Pump(Mpv.MPV_EVENT_PLAYBACK_RESTART, SeekTimeout, cancellationToken);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// The frame at that position as an uncompressed 32-bit BMP: the plainest encoded image, which
    /// every decoder reads and which needs no encoder to write. At most as wide as the last still a
    /// <see cref="ScrubPreviewCache"/> asked of this source (its <see cref="ScrubPreviewCache.StillWidth"/>),
    /// 352 pixels before any did. The cache does not use this; it takes the pixels themselves.
    /// </summary>
    public Task<byte[]?> GrabAsync(TimeSpan position, CancellationToken cancellationToken)
        => Grab<byte[]>(position, 0, cancellationToken, Bmp);

    /// <summary>The frame at that position, as pixels ready to draw, at most that wide.</summary>
    Task<IImageSource?> IScrubStillSource.GrabStillAsync(TimeSpan position, int width, CancellationToken cancellationToken)
        => Grab<IImageSource>(position, width, cancellationToken, Still);

    /// <summary>What becomes of a frame mpv took: its size, its row pitch and its pixels, B, G, R and
    /// a byte to ignore. The pixels are mpv's, and gone once this returns.</summary>
    private delegate T Take<out T>(int width, int height, int stride, ReadOnlySpan<byte> bgr0);

    /// <summary>Seeks to the position and takes the frame there, at most <paramref name="width"/>
    /// pixels wide (0 for the width the filter has), as <paramref name="take"/> makes it.</summary>
    private Task<T?> Grab<T>(TimeSpan position, int width, CancellationToken cancellationToken, Take<T> take) where T : class
    {
        if (_disposed || _handle == 0) return Task.FromResult<T?>(null);

        return Task.Run<T?>(() =>
        {
            lock (_use)
            {
                // A run cancelled while it waited here belongs to a file nobody is watching:
                // the handle may already be the next file's.
                cancellationToken.ThrowIfCancellationRequested();
                if (_disposed || _handle == 0) return null;
                if (width > 0 && width != _width) Resize(width);
                return Seek(position, cancellationToken) ? Screenshot(take) : null;
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Points the filter at another width, for the frame the next seek decodes and every one after.
    /// A filter change on a paused mpv also asks for the frame on show to be decoded again, which is a
    /// seek of mpv's own; the grab's seek, made after it, replaces it, and a grab waits for its own
    /// seek's reply and the restart after that, so it never takes that one's frame. If mpv refuses the
    /// filter it keeps the one it had, and the stills come at the old width until a grab tries again.
    /// </summary>
    private void Resize(int width)
    {
        if (Mpv.mpv_set_property_string(_handle, "vf", Shrink(width)) >= 0) _width = width;
    }

    /// <summary>Seeks and waits until the frame there is the one on the (null) video output.</summary>
    private bool Seek(TimeSpan position, CancellationToken cancellationToken)
    {
        var seconds = position.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        // "absolute" and not "exact": a keyframe seek is far cheaper, and a still that is
        // a second out is still the right scene. Precision here would cost a full decode
        // from the previous keyframe for every thumbnail.
        ulong tag = ++_seeks;
        if (Mpv.CommandAsync(_handle, tag, "seek", seconds, "absolute+keyframes") < 0) return false;
        // Its playback-restart is the first after its reply: anything earlier is another seek's.
        return Pump(Mpv.MPV_EVENT_PLAYBACK_RESTART, SeekTimeout, cancellationToken, afterReply: tag);
    }

    /// <summary>The frame on the video output, as <paramref name="take"/> makes it; null when mpv has
    /// none or hands back one this cannot read.</summary>
    private unsafe T? Screenshot<T>(Take<T> take) where T : class
    {
        Mpv.mpv_node result = default;
        try
        {
            // "video": the decoded frame after the filters, without subtitles or the OSD. Its
            // default format, bgr0, is the one every libmpv has; asking for another is newer.
            if (Mpv.CommandRet(_handle, &result, "screenshot-raw", "video") < 0
                || result.format != Mpv.MPV_FORMAT_NODE_MAP)
                return null;

            long width = 0, height = 0, stride = 0;
            string? format = null;
            Mpv.mpv_byte_array* data = null;
            var map = result.list;
            for (int i = 0; i < map->num; i++)
            {
                var value = map->values[i];
                switch (Marshal.PtrToStringUTF8((nint)map->keys[i]))
                {
                    case "w" when value.format == Mpv.MPV_FORMAT_INT64: width = value.int64; break;
                    case "h" when value.format == Mpv.MPV_FORMAT_INT64: height = value.int64; break;
                    case "stride" when value.format == Mpv.MPV_FORMAT_INT64: stride = value.int64; break;
                    case "format" when value.format == Mpv.MPV_FORMAT_STRING: format = Marshal.PtrToStringUTF8((nint)value.str); break;
                    case "data" when value.format == Mpv.MPV_FORMAT_BYTE_ARRAY: data = value.ba; break;
                }
            }

            // Anything else is a frame this cannot read: another format, or rows bottom-up (a
            // negative stride).
            long length = stride * (height - 1) + width * 4;
            if (format != "bgr0" || data is null || data->data is null || width <= 0 || height <= 0
                || stride < width * 4 || length > int.MaxValue || (ulong)data->size < (ulong)length)
                return null;
            return take((int)width, (int)height, (int)stride, new ReadOnlySpan<byte>(data->data, (int)length));
        }
        finally { Mpv.mpv_free_node_contents(&result); }
    }

    /// <summary>A still for the cache: the pixels copied once, into the buffer that is drawn.</summary>
    private static IImageSource Still(int width, int height, int stride, ReadOnlySpan<byte> bgr0)
    {
        var still = new PixelFrameSink();
        still.Write(width, height, PixelFormat.Bgrx8888, bgr0, stride);
        return still;
    }

    /// <summary>The pixels behind the two headers of a BMP. The height is negative, for rows top-down as
    /// mpv hands them over; 32 bits a pixel with no compression, whose fourth byte the format says to
    /// ignore, as bgr0's is.</summary>
    private static byte[] Bmp(int width, int height, int stride, ReadOnlySpan<byte> bgr0)
    {
        const int headers = 14 + 40;
        int row = width * 4;
        var bmp = new byte[headers + row * height];
        var span = bmp.AsSpan();
        span[0] = (byte)'B';
        span[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(span[2..], bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(span[10..], headers);
        BinaryPrimitives.WriteInt32LittleEndian(span[14..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(span[18..], width);
        BinaryPrimitives.WriteInt32LittleEndian(span[22..], -height);
        BinaryPrimitives.WriteInt16LittleEndian(span[26..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(span[28..], 32);
        for (int y = 0; y < height; y++)
            bgr0.Slice(y * stride, row).CopyTo(span.Slice(headers + y * row, row));
        return bmp;
    }

    /// <summary>Pumps the handle's events until <paramref name="wanted"/> arrives (after the reply to
    /// <paramref name="afterReply"/>, when one is given), or it gives up.</summary>
    private unsafe bool Pump(int wanted, TimeSpan timeout, CancellationToken cancellationToken, ulong afterReply = 0)
    {
        bool replied = afterReply == 0;
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var evt = Mpv.mpv_wait_event(_handle, 0.05);
            if (evt is null) continue;

            int id = evt->event_id;
            if (id == Mpv.MPV_EVENT_COMMAND_REPLY && !replied && evt->reply_userdata == afterReply)
            {
                if (evt->error < 0) return false;
                replied = true;
            }
            else if (id == wanted && replied) return true;
            // The file could not be opened, or ended while we were seeking past its end.
            else if (id is Mpv.MPV_EVENT_END_FILE or Mpv.MPV_EVENT_SHUTDOWN) return false;
        }
        return false;
    }

    /// <summary>Destroys the handle, if there is one. Only with <see cref="_use"/> held, and never
    /// on the UI thread: it joins the handle's threads, a decoder's among them.</summary>
    private void Close()
    {
        if (_handle != 0)
        {
            Mpv.mpv_terminate_destroy(_handle);
            _handle = 0;
        }
    }

    /// <summary>
    /// Closes the handle on a thread of its own: the caller is the UI thread when a window closes,
    /// and a grab still finishing has the handle until it returns. A foreground thread, so an app
    /// that exits right after still gets it done.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        new Thread(() =>
        {
            lock (_use) Close();
        }) { IsBackground = false, Name = "mpv stills close" }.Start();
    }
}
