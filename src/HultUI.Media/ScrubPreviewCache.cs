using HultUI.Core.Rendering;

namespace HultUI.Media;

/// <summary>Somewhere a still can be got for a position in a file. One implementation
/// decodes with mpv; a test supplies its own.</summary>
public interface IScrubFrameSource : IDisposable
{
    /// <summary>Prepares for a file. False means no stills can be made for it, which is not
    /// an error — a player without a decoder, or a stream that cannot be seeked twice.
    ///
    /// <para>Called again on the same source for every file opened after the first. A second
    /// open replaces the first: whatever was held for the previous file (a decoder, its
    /// threads, the file itself) is let go, not kept until the source is disposed. The run
    /// for the previous file may still be inside a grab, cancelled, when the next open
    /// starts.</para></summary>
    Task<bool> OpenAsync(string path, CancellationToken cancellationToken);

    /// <summary>The frame at that position, encoded, or null when it could not be had.</summary>
    Task<byte[]?> GrabAsync(TimeSpan position, CancellationToken cancellationToken);
}

/// <summary>
/// A source that hands a still over as pixels, ready to draw, instead of as an encoded image for
/// the app to decode. The mpv one does: a decoded frame is pixels already, and encoding it only for
/// the app to decode it again cost an encoder that the trimmed libmpv builds do not have (FFmpeg is
/// configured with <c>--disable-encoders</c>), so every still failed and the card never showed.
/// <see cref="ScrubPreviewCache"/> takes this path when its source offers it and never calls the
/// app's decode. Internal: an app writing its own source still hands over encoded bytes.
/// </summary>
internal interface IScrubStillSource
{
    /// <summary>The frame at that position, at most <paramref name="width"/> pixels wide (a smaller
    /// video at its own size), or null when it could not be had. The image is the cache's to keep.</summary>
    Task<IImageSource?> GrabStillAsync(TimeSpan position, int width, CancellationToken cancellationToken);
}

/// <summary>
/// Scrubber stills for a local file, generated in the background and handed to
/// <see cref="VideoPlayer.PreviewFrame"/>.
///
/// <para>A server has these already: Jellyfin renders a sprite sheet when a film is added,
/// and Aperture just fetches it. A file on disk has nothing of the sort, so they have to be
/// made here — which is why this exists at all, and why it is a cache rather than a lookup.
/// Decoding a frame costs a seek, so the stills are made once, slowly, off the UI thread,
/// and the scrubber shows whatever has arrived so far.</para>
///
/// <para><b>Nothing waits.</b> <see cref="Frame"/> is called from a build, so it never
/// blocks and never starts work: it returns the nearest still already in hand, or null, and
/// the label reads the time that still stands for rather than the pointer's, which would
/// claim a precision the picture has not got.</para>
/// </summary>
public sealed class ScrubPreviewCache : IDisposable
{
    /// <summary>At most this many stills for a file, however long it is. A three-hour film
    /// at 120 stills is one every 90 seconds, which is the resolution of "roughly where"
    /// rather than of a frame-accurate edit — and the whole set of 16:9 stills is 8 MB at
    /// 176 pixels wide (<see cref="StillWidth"/>), 33 MB at 352.</summary>
    public const int MaxFrames = 120;

    /// <summary>The <see cref="StillWidth"/> nobody has set: twice the 176 points the player's card
    /// draws a still (<see cref="VideoPlayer.PreviewWidth"/>), sharp up to a display at 200 %.</summary>
    internal const int DefaultStillWidth = 352;

    /// <summary>No closer together than this. Below a couple of seconds the stills stop
    /// telling you anything a neighbouring one did not, and a two-minute clip does not need
    /// 120 of them.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(2);

    private readonly IScrubFrameSource _source;
    private readonly Func<byte[], IImageSource?> _decode;
    private readonly Action? _onFrame;
    private readonly Dictionary<int, Still> _frames = [];
    private readonly Lock _gate = new();

    /// <summary>A still and the width it was asked at, which says whether a wider ask needs it made again.</summary>
    private readonly record struct Still(IImageSource Image, int Width);

    private CancellationTokenSource? _work;
    /// <summary>The open file, for a run started again by a wider <see cref="StillWidth"/>; null when none is.</summary>
    private string? _path;
    private TimeSpan _interval;
    private int _count;
    private int _stillWidth = DefaultStillWidth;

    /// <param name="source">Where stills come from.</param>
    /// <param name="decode">Encoded bytes to something drawable, at most <see cref="StillWidth"/>
    /// wide. The app's, because decoding is the renderer's business and this assembly has no
    /// opinion on it. Not called for the mpv source, whose stills arrive as pixels ready to
    /// draw.</param>
    /// <param name="onFrame">Called on the worker when a still lands, so the window can
    /// repaint. Marshal it yourself.</param>
    public ScrubPreviewCache(IScrubFrameSource source, Func<byte[], IImageSource?> decode,
        Action? onFrame = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(decode);
        _source = source;
        _decode = decode;
        _onFrame = onFrame;
    }

    /// <summary>How far apart the stills are for the open file; zero before one is open.</summary>
    public TimeSpan Interval { get { lock (_gate) return _interval; } }

    /// <summary>How many stills the open file will have once the run finishes.</summary>
    public int Count { get { lock (_gate) return _count; } }

    /// <summary>How many have been made so far — for a test, and for anything that wants to
    /// say "still working".</summary>
    public int Ready { get { lock (_gate) return _frames.Count; } }

    /// <summary>
    /// How wide a still is made, at most, in pixels; a smaller video keeps its own size. 352 when
    /// nothing sets it: twice the 176 points the player's card draws a still
    /// (<see cref="VideoPlayer.PreviewWidth"/>), so it stays sharp up to a display at 200 %.
    ///
    /// <para>Set it to the width the card draws, times the window's display scale
    /// (<c>Window.DisplayScale</c>), and every still is drawn pixel for pixel: on a display at
    /// 100 % that is 176, a quarter of the pixels of 352. A 16:9 still is then about 70 KB rather
    /// than 280 KB, and a film's 120 are 8 MB rather than 33 MB. Reel does this
    /// (ReelApp.Preview.cs).</para>
    ///
    /// <para><b>Changing it.</b> Read for every still, so it can change while the stills are being
    /// made, as when the window moves to a display at another scale: the stills made from then on
    /// are made at the new width. Wider than before, the stills already made narrower than it are
    /// made again, each shown until the one replacing it lands, since a still drawn larger than it
    /// is goes soft. Narrower, the ones already made stay: they are sharp, only larger than they
    /// need be. Set it on the thread that calls <see cref="Start"/>.</para>
    ///
    /// <para><b>Who honours it.</b> The mpv source (<c>MpvFrameSource</c>) makes each still at
    /// this width. A source of your own hands over encoded images, which this cache cannot size:
    /// the <c>decode</c> passed to the constructor does, and reads this width to know at what.</para>
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Set to less than 1.</exception>
    public int StillWidth
    {
        get => Volatile.Read(ref _stillWidth);
        set
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            int was = Interlocked.Exchange(ref _stillWidth, value);
            // A run still going makes the rest at the new width without being told; only stills
            // already made narrower need a run of their own.
            if (value > was && _path is { } path && AnyNarrowerThan(value)) Run(path);
        }
    }

    private bool AnyNarrowerThan(int width)
    {
        lock (_gate)
        {
            foreach (var still in _frames.Values)
                if (still.Width < width) return true;
            return false;
        }
    }

    /// <summary>
    /// The spacing for a file of that length: the cap spread evenly across it, but never
    /// closer than <see cref="MinInterval"/>.
    ///
    /// <para>There is deliberately no upper bound. One looks reasonable — "never further
    /// apart than twenty seconds" — and is wrong, because the cap and the ceiling then fight:
    /// 120 stills twenty seconds apart cover forty minutes, so every film longer than that
    /// would have no stills for its second half. The spacing has to grow with the film.</para>
    /// </summary>
    public static TimeSpan IntervalFor(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) return MinInterval;
        var even = TimeSpan.FromSeconds(duration.TotalSeconds / MaxFrames);
        return even < MinInterval ? MinInterval : even;
    }

    /// <summary>
    /// Begins making stills for a file. Any run for a previous file is cancelled and its
    /// stills dropped — they are about a film nobody is watching any more.
    /// </summary>
    public void Start(string path, TimeSpan duration)
    {
        Stop();

        var interval = IntervalFor(duration);
        int count = duration <= TimeSpan.Zero
            ? 0
            : Math.Min(MaxFrames, (int)(duration.TotalSeconds / interval.TotalSeconds) + 1);

        lock (_gate)
        {
            _frames.Clear();
            _interval = interval;
            _count = count;
        }
        if (count == 0) return;

        _path = path;
        Run(path);
    }

    /// <summary>Cancels the run and forgets the stills.</summary>
    public void Stop()
    {
        CancelRun();
        _path = null;
        lock (_gate)
        {
            _frames.Clear();
            _count = 0;
        }
    }

    /// <summary>Starts a run through the open file in place of the one going, if any. It makes the
    /// stills that are missing or narrower than <see cref="StillWidth"/> and keeps the rest.</summary>
    private void Run(string path)
    {
        CancelRun();
        TimeSpan interval;
        int count;
        lock (_gate)
        {
            interval = _interval;
            count = _count;
        }
        var work = new CancellationTokenSource();
        _work = work;
        _ = Task.Run(() => RunAsync(path, interval, count, work.Token), work.Token);
    }

    private void CancelRun()
    {
        var work = _work;
        _work = null;
        if (work is not null)
        {
            work.Cancel();
            work.Dispose();
        }
    }

    private async Task RunAsync(string path, TimeSpan interval, int count, CancellationToken token)
    {
        try
        {
            if (!await _source.OpenAsync(path, token).ConfigureAwait(false)) return;

            for (int i = 0; i < count && !token.IsCancellationRequested; i++)
            {
                int width = StillWidth;
                lock (_gate)
                    if (_frames.TryGetValue(i, out var made) && made.Width >= width) continue;

                var at = interval * i;
                IImageSource? image;
                if (_source is IScrubStillSource pixels)
                    image = await pixels.GrabStillAsync(at, width, token).ConfigureAwait(false);
                else if (await _source.GrabAsync(at, token).ConfigureAwait(false) is { } bytes)
                    image = _decode(bytes);
                else
                    continue;
                if (image is null) continue;

                lock (_gate)
                {
                    // Cancelled while it was being made: the set is a new file's now, or a newer run's.
                    if (token.IsCancellationRequested) return;
                    _frames[i] = new Still(image, width);
                }
                _onFrame?.Invoke();
            }
        }
        catch (OperationCanceledException) { /* a new file, a wider still, or the window closing */ }
    }

    /// <summary>
    /// The still to show for a position: the one made for the nearest interval, or the
    /// closest already made on either side of it, so the card is not empty while the run is
    /// still working through the film. Null when nothing has been made yet.
    /// </summary>
    public VideoPreviewFrame? Frame(TimeSpan position)
    {
        lock (_gate)
        {
            if (_count == 0 || _frames.Count == 0 || _interval <= TimeSpan.Zero) return null;

            int wanted = (int)Math.Round(position.TotalSeconds / _interval.TotalSeconds);
            wanted = Math.Clamp(wanted, 0, _count - 1);

            if (_frames.TryGetValue(wanted, out var exact))
                return new VideoPreviewFrame(exact.Image, null, _interval * wanted);

            // Outward from what was asked for, so an early scrub shows the nearest thing
            // that exists rather than nothing at all.
            for (int step = 1; step < _count; step++)
            {
                if (wanted - step >= 0 && _frames.TryGetValue(wanted - step, out var before))
                    return new VideoPreviewFrame(before.Image, null, _interval * (wanted - step));
                if (wanted + step < _count && _frames.TryGetValue(wanted + step, out var after))
                    return new VideoPreviewFrame(after.Image, null, _interval * (wanted + step));
            }
            return null;
        }
    }

    public void Dispose()
    {
        Stop();
        _source.Dispose();
    }
}
