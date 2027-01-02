using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using HultUI.Core.DevTools;
using HultUI.Core.Rendering;
using static HultUI.Media.Mpv.Mpv;

namespace HultUI.Media.Mpv;

/// <summary>
/// An <see cref="IMediaBackend"/> over one libmpv instance. Commands are queued to mpv
/// without waiting, because the UI thread is also mpv's render thread; mpv's events and the
/// commands' replies are read on a thread of the backend's own and forwarded as
/// <see cref="BackendEvent"/>s; frames
/// come through the render API — into the sink's GL framebuffer on the render
/// thread, or as pixels into the sink's ring from a worker, whichever the surface
/// asked for first.
/// </summary>
public sealed unsafe class MpvBackend : IMediaBackend, IGpuFrameRenderer, IPictureRangeSource, IHdrMetadataSource
{
    private const ulong ObservePause = 1, ObservePosition = 2, ObserveDuration = 3, ObserveEof = 4,
        ObservePausedForCache = 5, ObserveCacheState = 6;

    // Android: through a P/Invoke, which loads the copy the player runs in (Mpv.LoadsForPInvoke).
    private static readonly Lazy<(bool Loaded, string? Error)> Available =
        new(() => OperatingSystem.IsAndroid() ? (LoadsForPInvoke(), null) : (TryLoad(out _, out var error), error));

    /// <summary>Whether a libmpv could be found and loaded; false means every <see cref="MpvBackend"/> constructor throws.</summary>
    public static bool IsAvailable => Available.Value.Loaded;

    private nint _mpv;
    private readonly Thread _eventThread;
    private volatile bool _stopping;
    private IVideoSink? _sink;
    private GCHandle _self;

    // Playback bookkeeping, touched on the event thread and read on the UI thread.
    private volatile bool _loaded;
    private volatile bool _eof;
    private bool _paused = true;
    private int _width, _height;
    private double _sampleAspect = 1;
    private long _lastPositionTicks;
    private double _time;                  // the playhead as mpv last said it, in seconds

    // Rendering.
    private GpuSinkMode _mode;
    private nint _render;                 // mpv_render_context, GL or sw
    private GCHandle _procAddressHandle;   // pins the resolver for mpv's callback
    private Func<string, nint>? _getProcAddress;
    private Thread? _swThread;
    private readonly AutoResetEvent _swWake = new(false);
    private volatile bool _swStopping;
    // Set by mpv's update callback, cleared when the render thread asks. Lets a frame with no
    // size to draw at skip only when mpv may be waiting, since entering GL costs a flush.
    private volatile bool _updateWaiting;
    // With vo=libmpv a file cannot start until a render context exists, and the
    // context's kind is only known once the element has been drawn. A source opened
    // before that waits here and loads the moment the context is up.
    private string? _pendingTarget;
    private readonly object _loadGate = new();

    public MpvBackend()
    {
        if (!IsAvailable)
            throw new DllNotFoundException(Available.Value.Error is { } error
                // Found, and would not load: the reason is what a person needs, not a hunt for
                // a file they already have. Usually a dependency of libmpv's own.
                ? $"libmpv was found but could not be loaded — {error}"
                : "libmpv was not found. Put libmpv-2.dll / libmpv.so.2 / libmpv.2.dylib beside the application, " +
                  "on the library path, or point HULTUI_MPV_PATH at it — see HultUI.Media.Mpv's README.");

        // Android: MediaCodec needs the app's Java VM in FFmpeg before anything opens.
        PrepareForAndroid();
        _mpv = mpv_create();
        if (_mpv == 0) throw new InvalidOperationException("mpv_create failed.");

        // The render API owns the picture; nothing else may open a window.
        Check(mpv_set_option_string(_mpv, "vo", "libmpv"));
        // A source loads paused and says what it is before anything moves.
        Check(mpv_set_option_string(_mpv, "pause", "yes"));
        // Reaching the end keeps the last frame instead of unloading the file.
        Check(mpv_set_option_string(_mpv, "keep-open", "yes"));
        Check(mpv_set_option_string(_mpv, "idle", "yes"));
        // Best effort: these options only exist in builds with the feature they
        // belong to (the OSC and ytdl hook are Lua scripts, "terminal" is the
        // command-line player's), and the trimmed LGPL build has none of them.
        mpv_set_option_string(_mpv, "input-default-bindings", "no");
        mpv_set_option_string(_mpv, "input-vo-keyboard", "no");
        mpv_set_option_string(_mpv, "osc", "no");
        mpv_set_option_string(_mpv, "terminal", "no");
        mpv_set_option_string(_mpv, "ytdl", "no");
        // "auto-safe" tries the zero-copy methods first — mpv imports the decoder's surface
        // into its own GL textures and renders from there, no trip through main memory — and
        // then the -copy methods "auto-copy" would have used, so it is never worse. On NVIDIA
        // the bundled libmpv lands on nvdec with CUDA interop, on both platforms; elsewhere on
        // Windows it lands on d3d11va-copy, because the DirectX interops would bridge at eight
        // bits and stay disabled (docs/design/HDR.md, Decode).
        //
        // "auto-safe" rather than "auto": the same on mpv 0.40 and later, but on an older
        // distribution libmpv loaded through HULTUI_MPV_PATH, "auto" skips the whitelist and
        // may pick methods known to be broken.
        //
        // Android: "auto-safe" lands on mediacodec-copy, which copies each decoded frame out of
        // MediaCodec and uploads it to a texture again. Zero-copy (mediacodec, through
        // AImageReader) is asked for first: at 4K HEVC on a Galaxy S25 the app took 30 % of a core
        // against 50 %, and the codec service 4 % against 9 %. Where it will not start (the
        // emulator), mpv goes on to the copy.
        //
        // HULTUI_MPV_HWDEC overrides it with any mode mpv understands. mpv falls back to
        // software on its own if the mode it is given cannot initialise.
        mpv_set_option_string(_mpv, "hwdec",
            Environment.GetEnvironmentVariable("HULTUI_MPV_HWDEC") is { Length: > 0 } mode ? mode
            : OperatingSystem.IsAndroid() ? "mediacodec,mediacodec-copy"
            : "auto-safe");
        // Android: AudioTrack (through JNI) first, as mpv-android has it; AAudio where it will not
        // open. mpv 0.41's AAudio output froze playback after a seek made while paused (a Galaxy
        // S25 and the emulator alike): the picture and the position stood still while the sound
        // ran on. Its delay is frames written less frames presented and discarded, the discarded
        // count is taken at start() from the timestamp before the pause, and the flush of the seek
        // makes AAudio count the dropped buffer as presented too. AudioTrack underran as playback
        // started and after each seek (a moment of silence) with mpv's 0.2 s buffer, and did not
        // with 0.5 s on the S25; the delay is accounted for, so the picture stays in sync.
        //
        // Chroma scaled bilinearly. On a Galaxy S25 (Adreno 830, GL ES 3.2) each separable scaler
        // tried (mpv's default lanczos, spline36, mitchell, catmull_rom, hermite) turned the two-channel
        // chroma plane of NV12, which MediaCodec decodes to, into speckled noise, while bilinear and
        // the polar ewa_lanczos drew it clean; three-plane I420 was clean either way. Bilinear is
        // the cheap one of the two, and chroma is at half resolution to begin with.
        // HULTUI_MPV_OPTIONS, applied after, still overrides it.
        if (OperatingSystem.IsAndroid())
        {
            mpv_set_option_string(_mpv, "ao", "audiotrack,aaudio");
            mpv_set_option_string(_mpv, "audio-buffer", "0.5");
            mpv_set_option_string(_mpv, "cscale", "bilinear");
            UseAndroidSubtitleFont();
        }
        // No headroom: mpv signals a frame when it is due, not early with a sleep in
        // the render call to make up the difference (see Render, which also turns
        // that sleep off). The loop then wakes and draws it.
        mpv_set_option_string(_mpv, "video-timing-offset", "0");
        // Android: a frame's worth of headroom after all. While a film plays there, the window's swaps
        // wait for the display (docs/design/TV-VIDEO.md §6), and the buffer queue keeps a frame or two
        // queued ahead of the screen: on a Shield at 23.976 Hz each frame reached it 110–120 ms after
        // it was queued. Handed over early, the frame goes into that queue a frame sooner, so it shows
        // about a frame closer to its time. mpv hands the next frame over only once the one before is
        // due, so the headroom is at most one frame whatever this says: 41.7 ms for 23.976 fps. The
        // render call still does not sleep (BLOCK_FOR_TARGET_TIME 0, Render).
        if (OperatingSystem.IsAndroid())
            mpv_set_option_string(_mpv, "video-timing-offset", "0.05");
        // HULTUI_MPV_LOG=warn|info|v|debug forwards mpv's own log to stderr: the
        // fastest way to learn why a source would not open.
        if (Environment.GetEnvironmentVariable("HULTUI_MPV_LOG") is { Length: > 0 } logLevel)
            mpv_request_log_messages(_mpv, logLevel);
        ApplyExtraOptions();
        Check(mpv_initialize(_mpv));

        // An FFmpeg built without TLS (Android's; Linux's unless built with GnuTLS or OpenSSL)
        // cannot open https://; such sources are read through HttpClient instead (MpvHttpStream).
        // A synchronous read, safe here: there is no render context yet for the core to wait on.
        bool ffmpegHttps = (GetString(_mpv, "protocol-list") ?? "").Split(',').Contains("https");
        _httpsThroughClient = !ffmpegHttps && MpvHttpStream.Register(_mpv, mpv_client_api_version().Value >= 0x1006A);

        Check(mpv_observe_property(_mpv, ObservePause, "pause", MPV_FORMAT_FLAG));
        Check(mpv_observe_property(_mpv, ObservePosition, "time-pos", MPV_FORMAT_DOUBLE));
        Check(mpv_observe_property(_mpv, ObserveDuration, "duration", MPV_FORMAT_DOUBLE));
        Check(mpv_observe_property(_mpv, ObserveEof, "eof-reached", MPV_FORMAT_FLAG));
        Check(mpv_observe_property(_mpv, ObservePausedForCache, "paused-for-cache", MPV_FORMAT_FLAG));
        Check(mpv_observe_property(_mpv, ObserveCacheState, "cache-buffering-state", MPV_FORMAT_INT64));

        _self = GCHandle.Alloc(this);
        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
        _eventThread.Start();
    }

    public BackendCapabilities Capabilities =>
        BackendCapabilities.PixelFrames | BackendCapabilities.GpuFrames | BackendCapabilities.Uris
        | BackendCapabilities.Rate | BackendCapabilities.Subtitles | BackendCapabilities.PreciseSeek
        | BackendCapabilities.SubtitleDelay | BackendCapabilities.AudioDelay;

    public event Action<BackendEvent>? Event;

    /// <summary>How frames are being delivered; undecided until the first draw.</summary>
    public GpuSinkMode Mode => _mode;

    // ──── Commands (UI thread) ────

    public void Attach(IVideoSink sink)
    {
        _sink = sink;
        sink.UseGpuRenderer(this);
    }

    public void Open(MediaSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _loaded = false;
        _eof = false;
        _pictureRange = (int)PictureRange.Unknown;
        _hdrMetadata = null;
        // The player forgets the rate on Open; the next file raises its own, the same or not.
        _frameRate = _frameRateRaised = null;
        Raise(new BackendEvent.StateChanged(PlaybackState.Opening));

        string? target = source.Kind switch
        {
            MediaSourceKind.File => source.Path,
            MediaSourceKind.Uri => source.Url,
            _ => null,
        };
        if (target is null)
        {
            Raise(new BackendEvent.Failed("The mpv backend plays files and URLs, not streams."));
            return;
        }
        // Read on the event thread when the file has loaded (AddSubtitles).
        Volatile.Write(ref _subtitles, source.Subtitles);

        lock (_loadGate)
        {
            if (_render == 0)
            {
                _pendingTarget = target;
                return;
            }
        }
        Load(target);
    }

    // ──── Commands (UI thread) ────
    //
    // The UI thread is also mpv's render thread, and mpv's render API forbids a render thread
    // from waiting on its core: after every seek and load the core waits for the render thread
    // to draw the first frame. A synchronous seek arriving in that window waited out mpv's
    // 200 ms timeout. Scrubbing at the rate a mouse drag sends seeks froze the UI for 200 ms on
    // nearly every one. So every command here is queued and answered on the event thread. mpv
    // runs them in the order they were queued.

    /// <summary>The reply tag of a loadfile, whose refusal is reported; other replies are ignored,
    /// as the synchronous calls' results were.</summary>
    private const ulong LoadReply = 0x100;

    /// <summary>https:// sources are read through <see cref="MpvHttpStream"/>: this libmpv's FFmpeg
    /// has no TLS.</summary>
    private readonly bool _httpsThroughClient;

    /// <summary>The cache was set to "yes" for a source read through <see cref="MpvHttpStream"/>.</summary>
    private bool _cacheForced;

    /// <summary>Whether https:// sources go through HttpClient. For tests.</summary>
    internal bool HttpsThroughClient => _httpsThroughClient;

    private void Load(string target)
    {
        // An https:// source this libmpv's FFmpeg cannot open goes through HttpClient. mpv caches
        // only what it knows to be a network stream, which a callback stream is not, so the cache
        // is asked for; queued before the load, it applies to this file.
        // An HLS playlist is not: FFmpeg fetches it and its segments from MpvLoopbackProxy, in plain
        // http, and the proxy asks the server over https.
        bool throughClient = _httpsThroughClient && MpvHttpStream.Carries(target);
        if (throughClient) target = MpvHttpStream.Wrap(target);
        else if (_httpsThroughClient && MpvLoopbackProxy.Carries(target))
        {
            try { target = MpvLoopbackProxy.Shared.Wrap(target); }
            // No loopback listener: FFmpeg is given the playlist, fails to open it, and the app
            // hears so as from any source that will not open.
            catch (Exception e) when (e is SocketException or InvalidOperationException) { }
        }
        if (throughClient != _cacheForced)
        {
            _cacheForced = throughClient;
            SetStringAsync(_mpv, 0, "cache", throughClient ? "yes" : "auto");
        }
        SetFlagAsync(_mpv, 0, "pause", true);
        int error = CommandAsync(_mpv, LoadReply, "loadfile", target, "replace");
        if (error < 0) Raise(new BackendEvent.Failed(ErrorString(error)));
    }

    /// <summary>Loads the source that was waiting for a render context, if any.</summary>
    private void LoadPending()
    {
        string? target;
        lock (_loadGate)
        {
            target = _pendingTarget;
            _pendingTarget = null;
        }
        if (target is not null) Load(target);
    }

    public void Play()
    {
        if (!_loaded) return;
        if (_eof)
        {
            // keep-open holds the last frame; unpausing there does nothing.
            CommandAsync(_mpv, 0, "seek", "0", "absolute");
            _eof = false;
        }
        SetFlagAsync(_mpv, 0, "pause", false);
    }

    public void Pause()
    {
        if (!_loaded) return;
        SetFlagAsync(_mpv, 0, "pause", true);
    }

    public void Stop()
    {
        if (!_loaded) return;
        SetFlagAsync(_mpv, 0, "pause", true);
        CommandAsync(_mpv, 0, "seek", "0", "absolute");
    }

    public void Seek(TimeSpan position, bool precise)
    {
        if (!_loaded) return;
        CommandAsync(_mpv, 0, "seek",
            position.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
            precise ? "absolute+exact" : "absolute+keyframes");
    }

    public void SetRate(double rate) => SetDoubleAsync(_mpv, 0, "speed", rate);
    public void SetVolume(float volume) => SetDoubleAsync(_mpv, 0, "volume", volume * 100);
    public void SetMuted(bool muted) => SetFlagAsync(_mpv, 0, "mute", muted);
    public void SelectAudioTrack(int? id) => SetStringAsync(_mpv, 0, "aid", id?.ToString() ?? "no");
    public void SelectSubtitleTrack(int? id) => SetStringAsync(_mpv, 0, "sid", id?.ToString() ?? "no");
    // mpv's own sign: a positive delay shows the subtitles, or plays the sound, later. Both are
    // options, so they hold across files until set again (MediaPlayer zeroes the subtitles' on Open).
    public void SetSubtitleDelay(TimeSpan delay) => SetDoubleAsync(_mpv, 0, "sub-delay", delay.TotalSeconds);
    public void SetAudioDelay(TimeSpan delay) => SetDoubleAsync(_mpv, 0, "audio-delay", delay.TotalSeconds);

    // ──── Events (mpv thread) ────

    /// <summary>
    /// mpv's events, on a thread of their own, waited for without a timeout.
    ///
    /// <para><b>No timeout, because nothing here needs one.</b> It waited half a second at a time,
    /// so an open player woke twice a second at rest: Reel paused on a clip, 2.0–2.2 wakes a second,
    /// the only thread of the app's own that woke at all. Everything the loop reads besides mpv's
    /// events is a flag set with an <c>mpv_wakeup</c> after it — <see cref="_stopping"/> (Dispose)
    /// and <see cref="_traceHwdec"/> (the first drawn frame) — and mpv keeps a wakeup that comes
    /// before the wait, so none is lost. The rest of what the handlers touch is read when an event
    /// arrives, and nothing is retried on a timer.</para>
    /// </summary>
    private void EventLoop()
    {
        while (!_stopping)
        {
            var e = mpv_wait_event(_mpv, -1);
            _eventWaits++;
            if (_traceHwdec)
            {
                _traceHwdec = false;
                StartupTrace.Mark($"mpv hwdec: asked {GetString(_mpv, "hwdec")}, " +
                    $"using {GetString(_mpv, "hwdec-current") ?? "(none)"}");
            }
            if (e is null || e->event_id == MPV_EVENT_NONE) continue;
            try { Handle(e); }
            catch (Exception ex) { Console.Error.WriteLine($"[HultUI.Media.Mpv] event handler failed: {ex}"); }
        }
    }

    /// <summary>How many times the event thread's wait has returned, for the tests: once per event
    /// or wakeup, and never on its own.</summary>
    private int _eventWaits;
    internal int EventWaits => Volatile.Read(ref _eventWaits);

    /// <summary>Whether the event thread is still running, for the tests.</summary>
    internal bool EventThreadAlive => _eventThread.IsAlive;

    private void Handle(mpv_event* e)
    {
        switch (e->event_id)
        {
            case MPV_EVENT_LOG_MESSAGE:
                var log = (mpv_event_log_message*)e->data;
                Console.Error.Write($"[mpv {Marshal.PtrToStringUTF8((nint)log->prefix)}] {Marshal.PtrToStringUTF8((nint)log->text)}");
                break;

            case MPV_EVENT_SET_PROPERTY_REPLY:
                HandlePropertyReply(e);
                break;

            case MPV_EVENT_COMMAND_REPLY:
                if (e->reply_userdata == LoadReply && e->error < 0)
                    Raise(new BackendEvent.Failed(ErrorString(e->error)));
                break;

            case MPV_EVENT_FILE_LOADED:
                AddSubtitles();
                ReadGeometry();
                // Usually not known yet: the video's parameters come with its first decoded frame.
                ReadPictureRange(unknownWithoutVideo: true);
                Raise(new BackendEvent.DurationChanged(ReadDuration()));
                RaiseGeometry();
                RaiseTracks();
                RaiseChapters();
                _loaded = true;
                _eof = false;
                Raise(new BackendEvent.StateChanged(_paused ? PlaybackState.Paused : PlaybackState.Playing));
                break;

            case MPV_EVENT_VIDEO_RECONFIG:
                if (_loaded)
                {
                    ReadGeometry();
                    ReadPictureRange(unknownWithoutVideo: false);
                    RaiseGeometry();
                    if (_mode == GpuSinkMode.Pixels) _swWake.Set();
                }
                break;

            case MPV_EVENT_PLAYBACK_RESTART:
                // Paused, no later position corrects one that fell to the throttle below.
                if (_loaded && _paused && GetDouble(_mpv, "time-pos") is { } stoodAt)
                    Raise(new BackendEvent.PositionChanged(TimeSpan.FromSeconds(stoodAt)));
                break;

            case MPV_EVENT_END_FILE:
                var end = (mpv_event_end_file*)e->data;
                if (end->reason == MPV_END_FILE_REASON_ERROR)
                {
                    _loaded = false;
                    Raise(new BackendEvent.Failed(ErrorString(end->error)));
                }
                // EOF never arrives with keep-open; a stop or replace is our own doing.
                break;

            case MPV_EVENT_PROPERTY_CHANGE:
                var prop = (mpv_event_property*)e->data;
                if (prop->data is null) break;
                switch (e->reply_userdata)
                {
                    case ObservePause:
                        _paused = *(int*)prop->data != 0;
                        if (_loaded && !_eof)
                            Raise(new BackendEvent.StateChanged(_paused ? PlaybackState.Paused : PlaybackState.Playing));
                        break;
                    case ObservePosition:
                        Volatile.Write(ref _time, *(double*)prop->data);
                        // mpv reports every frame; a scrubber needs a few a second.
                        long now = Stopwatch.GetTimestamp();
                        if (now - _lastPositionTicks < Stopwatch.Frequency / 10) break;
                        _lastPositionTicks = now;
                        Raise(new BackendEvent.PositionChanged(TimeSpan.FromSeconds(*(double*)prop->data)));
                        break;
                    case ObserveDuration:
                        if (_loaded) Raise(new BackendEvent.DurationChanged(TimeSpan.FromSeconds(*(double*)prop->data)));
                        break;
                    case ObserveEof:
                        bool eof = *(int*)prop->data != 0;
                        if (eof && _loaded && !_eof)
                        {
                            _eof = true;
                            Raise(new BackendEvent.EndReached());
                        }
                        else if (!eof && _eof && _loaded)
                        {
                            _eof = false;
                            Raise(new BackendEvent.StateChanged(_paused ? PlaybackState.Paused : PlaybackState.Playing));
                        }
                        break;
                    case ObservePausedForCache:
                        if (*(int*)prop->data == 0) Raise(new BackendEvent.BufferingChanged(null));
                        else Raise(new BackendEvent.BufferingChanged((GetInt64(_mpv, "cache-buffering-state") ?? 0) / 100f));
                        break;
                    case ObserveCacheState:
                        if (GetFlag(_mpv, "paused-for-cache") == true)
                            Raise(new BackendEvent.BufferingChanged(*(long*)prop->data / 100f));
                        break;
                }
                break;
        }
    }

    private TimeSpan? ReadDuration()
    {
        var seconds = GetDouble(_mpv, "duration");
        return seconds is { } s && s > 0 ? TimeSpan.FromSeconds(s) : null;
    }

    private void ReadGeometry()
    {
        _width = (int)(GetInt64(_mpv, "video-params/w") ?? 0);
        _height = (int)(GetInt64(_mpv, "video-params/h") ?? 0);
        _sampleAspect = GetDouble(_mpv, "video-params/par") is { } par && par > 0 ? par : 1;
        // The container's stated rate (23.976 for most films), for a TV's display to match; none for
        // a variable rate, or a stream that states none.
        _frameRate = GetDouble(_mpv, "container-fps") is { } fps && fps > 0 ? fps : null;
    }

    /// <summary>The video's frame rate as last raised (<see cref="BackendEvent.FrameRateChanged"/>).</summary>
    private double? _frameRate;
    private double? _frameRateRaised;

    // Written on the event thread (and by Open), read on the render thread.
    private volatile int _pictureRange = (int)PictureRange.Unknown;

    /// <inheritdoc />
    /// <remarks>The video's own transfer, never the target's: a Vulkan window draws through an
    /// 8-bit swapchain until an HDR picture is on screen, and asks mpv for an encoded picture there,
    /// so a range read from what mpv was asked to write would never say HDR.</remarks>
    PictureRange IPictureRangeSource.PictureRange => (PictureRange)_pictureRange;

    /// <summary>
    /// Reads the video's transfer from mpv, on the event thread: what the picture mpv renders
    /// starts from, after the video filters (<c>video-out-params</c>), so a clip tagged by a format
    /// filter (<c>HULTUI_MPV_OPTIONS</c>, as the HDR tests do) says what it was tagged as.
    /// </summary>
    /// <remarks>Never the decoder's <c>video-params</c> in their place. Events are handled after
    /// mpv sends them, so a file's FILE_LOADED can be read once its first frame is decoded but
    /// before the video output has taken it: the decoder's parameters are there, the filters' not
    /// yet, and a tag the filters add (or a conversion they make) is missing from them. That read
    /// SDR for a clip tagged PQ, then HDR at the reconfiguration a moment later, whenever the
    /// machine was busy enough (the natives build's Linux runner, 2026-11-27; half the runs in WSL
    /// with every core loaded). Until the output has parameters, the range stays not known.</remarks>
    /// <param name="unknownWithoutVideo">Whether no parameters yet means not known (a file just
    /// loaded, its first frame not through the filters) rather than no picture (a reconfiguration
    /// without one).</param>
    private void ReadPictureRange(bool unknownWithoutVideo)
    {
        string? gamma = GetString(_mpv, "video-out-params/gamma");
        if (gamma is null && unknownWithoutVideo) return;
        var range = gamma is null ? PictureRange.Sdr : RangeOfTransfer(gamma);
        HdrMetadata? metadata = null;
        if (range == PictureRange.Hdr)
        {
            string? primaries = GetString(_mpv, "video-params/primaries");
            metadata = MetadataOf(name => GetDouble(_mpv, "video-params/" + name), primaries);
            if (StartupTrace.Enabled)
                StartupTrace.Mark($"mpv HDR metadata: {metadata?.ToString() ?? "none"} (primaries {primaries}, " +
                    $"max-luma {GetDouble(_mpv, "video-params/max-luma")}, max-cll {GetDouble(_mpv, "video-params/max-cll")})");
        }
        if (metadata != _hdrMetadata?.Value) _hdrMetadata = metadata is { } m ? new(m) : null;
        if ((int)range == _pictureRange) return;
        _pictureRange = (int)range;
        StartupTrace.Mark($"mpv picture: transfer {gamma ?? "(none)"}, {range}");
        // A window drawing the paused picture learns of it on its next frame.
        _sink?.RequestRepaint();
    }

    /// <summary>Whether a transfer, as mpv names it in <c>video-params/gamma</c>, is a high
    /// dynamic range one: PQ (HDR10, Dolby Vision's base layer) or HLG.</summary>
    internal static PictureRange RangeOfTransfer(string gamma) =>
        gamma is "pq" or "hlg" ? PictureRange.Hdr : PictureRange.Sdr;

    // Written on the event thread (and by Open), read on the render thread: boxed, so a reader sees
    // one whole value.
    private volatile System.Runtime.CompilerServices.StrongBox<HdrMetadata>? _hdrMetadata;

    /// <inheritdoc />
    HdrMetadata? IHdrMetadataSource.HdrMetadata => _hdrMetadata?.Value;

    /// <summary>
    /// An HDR video's static metadata from mpv's <c>video-params</c> (the decoder's, from the stream's
    /// SEI or the container): the mastering display's primaries (<c>prim-red-x</c> ... <c>prim-white-y</c>)
    /// and luminance (<c>max-luma</c>, <c>min-luma</c>), and the light levels (<c>max-cll</c>,
    /// <c>max-fall</c>). mpv gives the primaries' coordinates only where they differ from the video's
    /// named <paramref name="primaries"/>, so where it gives none, those named ones are the mastering
    /// display's. Null when it states neither part.
    /// </summary>
    internal static HdrMetadata? MetadataOf(Func<string, double?> read, string? primaries = null)
    {
        float Read(string name) => read(name) is { } v && double.IsFinite(v) && v > 0 ? (float)v : 0f;
        // 10,000 nits is PQ's ceiling, which libplacebo puts in max-luma when the video states no
        // peak (a 4K HDR10 film through MediaCodec on a Shield: max-luma 10000, no light levels). No
        // mastering display reaches it; passed on, the television would tone-map for one that does.
        float peak = Read("max-luma");
        if (peak >= PqPeakNits) peak = 0f;
        var metadata = new HdrMetadata(
            Read("prim-red-x"), Read("prim-red-y"), Read("prim-green-x"), Read("prim-green-y"),
            Read("prim-blue-x"), Read("prim-blue-y"), Read("prim-white-x"), Read("prim-white-y"),
            peak, peak > 0f ? Read("min-luma") : 0f, Read("max-cll"), Read("max-fall"));
        if (metadata.MaxLuminance > 0f && metadata.RedX == 0f && NamedPrimaries(primaries) is { } named)
            metadata = metadata with
            {
                RedX = named.Rx, RedY = named.Ry, GreenX = named.Gx, GreenY = named.Gy,
                BlueX = named.Bx, BlueY = named.By, WhiteX = 0.3127f, WhiteY = 0.3290f,
            };
        return metadata.HasMasteringDisplay || metadata.HasLightLevels ? metadata : null;
    }

    private const float PqPeakNits = 10_000f;

    /// <summary>The CIE 1931 xy of the primaries mpv names in <c>video-params/primaries</c>, all with
    /// D65 white; null for one not listed.</summary>
    private static (float Rx, float Ry, float Gx, float Gy, float Bx, float By)? NamedPrimaries(string? name) => name switch
    {
        "bt.2020" => (0.708f, 0.292f, 0.170f, 0.797f, 0.131f, 0.046f),
        "display-p3" => (0.680f, 0.320f, 0.265f, 0.690f, 0.150f, 0.060f),
        "bt.709" => (0.640f, 0.330f, 0.300f, 0.600f, 0.150f, 0.060f),
        _ => null,
    };

    private void RaiseGeometry()
    {
        if (_width > 0 && _height > 0)
            Raise(new BackendEvent.VideoGeometry(_width, _height, _sampleAspect));
        if (_frameRate != _frameRateRaised)
        {
            _frameRateRaised = _frameRate;
            Raise(new BackendEvent.FrameRateChanged(_frameRate));
        }
    }

    /// <summary>
    /// The file's own chapter marks. mpv exposes them as a list property, the same shape
    /// as the track list; a container with none simply reports a count of zero.
    /// </summary>
    private void RaiseChapters()
    {
        long count = GetInt64(_mpv, "chapter-list/count") ?? 0;
        if (count <= 0)
        {
            Raise(new BackendEvent.ChaptersChanged([]));
            return;
        }

        var chapters = new List<MediaChapterMark>((int)count);
        for (int i = 0; i < count; i++)
        {
            string prefix = $"chapter-list/{i}/";
            double start = GetDouble(_mpv, prefix + "time") ?? 0;
            if (start < 0) continue;
            chapters.Add(new MediaChapterMark(TimeSpan.FromSeconds(start), GetString(_mpv, prefix + "title")));
        }
        Raise(new BackendEvent.ChaptersChanged(chapters));
    }

    /// <summary>The open source's subtitle files (<see cref="MediaSource.Subtitles"/>).</summary>
    private IReadOnlyList<ExternalSubtitle> _subtitles = [];

    /// <summary>
    /// Adds the source's subtitle files as tracks, on the event thread as the file loads and before
    /// its tracks are told: the player hears of them with the file's own, once, so a remembered
    /// language can pick one ("auto" selects none). Synchronous, so they are in the track list by
    /// then; this thread is not mpv's render thread, which is the one that must never wait on the
    /// core. A file that cannot be read is left out, and the video plays without it.
    /// </summary>
    private void AddSubtitles()
    {
        foreach (var subtitle in Volatile.Read(ref _subtitles))
        {
            string location = subtitle.Location;
            if (_httpsThroughClient && MpvHttpStream.Carries(location)) location = MpvHttpStream.Wrap(location);
            int error = subtitle.Language is { Length: > 0 } language
                ? Command(_mpv, "sub-add", location, "auto", subtitle.Name, language)
                : Command(_mpv, "sub-add", location, "auto", subtitle.Name);
            if (error < 0) Console.Error.WriteLine($"[mpv] a subtitle file was left out: {ErrorString(error)}");
        }
    }

    private void RaiseTracks()
    {
        var audio = new List<MediaTrack>();
        var subtitles = new List<MediaTrack>();
        long count = GetInt64(_mpv, "track-list/count") ?? 0;
        for (int i = 0; i < count; i++)
        {
            string prefix = $"track-list/{i}/";
            string? type = GetString(_mpv, prefix + "type");
            if (type is not ("audio" or "sub")) continue;
            int id = (int)(GetInt64(_mpv, prefix + "id") ?? 0);
            string? lang = GetString(_mpv, prefix + "lang");
            // Both halves, not whichever exists: a release with an English and a Japanese
            // track both titled "Stereo" is otherwise a menu of two identical entries.
            (type == "audio" ? audio : subtitles).Add(MediaTrack.FromMedia(id, GetString(_mpv, prefix + "title"), lang));
        }
        Raise(new BackendEvent.TracksChanged(audio, subtitles, ReadSelected("aid"), ReadSelected("sid")));
    }

    private int? ReadSelected(string property)
        => int.TryParse(GetString(_mpv, property), out int id) ? id : null;

    private void Raise(BackendEvent e) => Event?.Invoke(e);

    /// <summary>Reads a numeric mpv property, for tests.</summary>
    internal double Peek(string property) => GetDouble(_mpv, property) ?? double.NaN;

    /// <summary>Reads an mpv property as mpv prints it, for tests.</summary>
    internal string? PeekString(string property) => GetString(_mpv, property);

    private static void Check(int error)
    {
        if (error < 0) throw new InvalidOperationException($"libmpv: {ErrorString(error)}");
    }

    // ──── Frames: IGpuFrameRenderer ────

    public bool RendersBottomUp => false;   // without FLIP_Y mpv fills an FBO top row first

    public bool TryGetFrameSize(out int width, out int height)
    {
        width = _width;
        height = _height;
        return _loaded && width > 0 && height > 0;
    }

    public void OnModeDecided(GpuSinkMode mode)
    {
        _mode = mode;
        if (mode != GpuSinkMode.Pixels) return;   // GL waits for PrepareGL, inside the frame
        // Software rendering: mpv's sw renderer writes into the ring from a thread of
        // its own, woken by mpv's update callback, so the UI thread never waits on it.
        CreateSoftwareContext();
        _swThread = new Thread(SoftwareLoop) { IsBackground = true, Name = "mpv-sw-render" };
        _swThread.Start();
        _swWake.Set();
        LoadPending();
    }

    public void PrepareGL(Func<string, nint> getProcAddress)
    {
        if (_render == 0) CreateGLContext(getProcAddress);
        // The video ReleaseGL turned off, if this is a context after the first. mpv decodes from the
        // keyframe before the playhead up to it, paused or not, with a decoder it makes anew: a
        // hardware decoder is lost with the graphics.
        if (_released && _render != 0)
        {
            _released = false;
            SetStringAsync(_mpv, 0, "vid", "auto");
            // Paused, with sound, the picture would be that of the sound already buffered ahead. Ended,
            // it is the last one by itself, and a seek would start the file again as far as mpv says.
            if (_pausedAt is { } at && _paused && _loaded && !_eof)
                CommandAsync(_mpv, 0, "seek", at.ToString("R", CultureInfo.InvariantCulture), "absolute+exact");
        }
        LoadPending();
    }

    public bool Render(Func<string, nint> getProcAddress, in GpuFrameTarget target, int width, int height)
    {
        if (_render == 0)
            CreateGLContext(getProcAddress);
        if (_render == 0) return false;
        _updateWaiting = false;

        if (_colour.Update(target.WantsLinearLight, target.PeakNits, target.WideGamut, target.Pq)) ApplyTargetColour();

        // Nothing new, so the texture still holds the last frame — unless mpv has since
        // confirmed a change of target colour, in which case that frame was drawn for the old
        // options and is drawn again. Confirmed, not merely asked for: the options are set
        // asynchronously, and a redraw before mpv has them would draw the old picture again.
        if ((mpv_render_context_update(_render) & MPV_RENDER_UPDATE_FRAME) == 0 && _lastGLFrameDrawn
            && !_colour.AppliedSinceLastFrame)
            return false;

        // Passed for completeness: mpv 0.41 ignores it (ra_create_wrapped_fb hard-codes zero).
        // What stops it dithering a half-float target down to eight bits is DEPTH, below.
        var fbo = new mpv_opengl_fbo
        {
            fbo = (int)target.Framebuffer,
            w = width,
            h = height,
            internal_format = (int)target.InternalFormat,
        };
        int flip = 0;
        // By default mpv hands a frame over early and then sleeps inside this call
        // until the frame's display time — on the UI thread, inside the frame, so the
        // whole window ran at the video's rate (a resize at 24 fps). With blocking off
        // and video-timing-offset at 0 (set at start-up), mpv only signals when a frame
        // is due, and the loop draws it on the frame it wakes for. On Android it signals
        // up to a frame early, for the buffer queue ahead of the screen (start-up).
        int block = 0;
        int depth = DepthOf(target.InternalFormat);
        var parameters = stackalloc mpv_render_param[5];
        parameters[0] = new mpv_render_param { type = MPV_RENDER_PARAM_OPENGL_FBO, data = &fbo };
        parameters[1] = new mpv_render_param { type = MPV_RENDER_PARAM_FLIP_Y, data = &flip };
        parameters[2] = new mpv_render_param { type = MPV_RENDER_PARAM_BLOCK_FOR_TARGET_TIME, data = &block };
        parameters[3] = new mpv_render_param { type = MPV_RENDER_PARAM_DEPTH, data = &depth };
        parameters[4] = default;
        _lastGLFrameDrawn = mpv_render_context_render(_render, parameters) >= 0;
        if (_lastGLFrameDrawn) _colour.FrameDrawn();

        // What mpv actually chose, not what it was asked for. "auto-safe" falls back on its own
        // when a decoder or its interop will not initialise, and a silent fallback looks
        // exactly like the mode working — the CPU moves either way, because the fallback is
        // also hardware decoding. Read on the event thread, because this one must not wait on
        // mpv's core.
        if (_lastGLFrameDrawn && !_tracedHwdec && StartupTrace.Enabled)
        {
            _tracedHwdec = true;
            _traceHwdec = true;
            mpv_wakeup(_mpv);
        }
        return _lastGLFrameDrawn;
    }

    private bool _lastGLFrameDrawn;
    private bool _tracedHwdec;
    private volatile bool _traceHwdec;

    /// <inheritdoc />
    public bool FrameMayBeWaiting => _updateWaiting;

    /// <summary>
    /// Takes mpv's waiting frame without drawing it, so mpv stops waiting and the size can be
    /// read. After every load, and before its first frame is shown, mpv's core waits for that
    /// frame to be rendered, for up to 200 ms. The size comes from the core, so it cannot arrive
    /// while the core waits, and the app cannot render without it. Each side waited for the
    /// other until mpv timed out, logged "mpv_render_context_render() not being called or
    /// stuck", and counted the frame as dropped. Reopening a file took three of those timeouts,
    /// about 600 ms, before the picture came up.
    /// </summary>
    public void SkipFrame(Func<string, nint> getProcAddress)
    {
        _updateWaiting = false;
        if (_render == 0 || (mpv_render_context_update(_render) & MPV_RENDER_UPDATE_FRAME) == 0) return;
        if (TakeFrameWithoutDrawing())
            _lastGLFrameDrawn = false;   // so the first Render with a target draws it
    }

    private bool TakeFrameWithoutDrawing()
    {
        int skip = 1, block = 0;
        var parameters = stackalloc mpv_render_param[3];
        parameters[0] = new mpv_render_param { type = MPV_RENDER_PARAM_SKIP_RENDERING, data = &skip };
        parameters[1] = new mpv_render_param { type = MPV_RENDER_PARAM_BLOCK_FOR_TARGET_TIME, data = &block };
        parameters[2] = default;
        return mpv_render_context_render(_render, parameters) >= 0;
    }

    /// <summary>
    /// How many bits a channel the target holds, for <c>MPV_RENDER_PARAM_DEPTH</c>.
    ///
    /// <para><b>Omitting this is not neutral.</b> The render API says an absent or zero depth
    /// means the renderer assumes 8 and dithers to them, and it does not infer anything from
    /// <c>internal_format</c>: measured on a 10-bit ramp into an RGBA16F target, omitting the
    /// parameter and forcing it to 8 give byte-identical output — 256 distinct levels across
    /// 1024 pixels with 250 direction reversals, which is quantisation plus dither noise.
    /// Saying 16 gives 951 levels and 62 reversals. So the half-float image phase 4 exists to
    /// provide was being filled with a dithered 8-bit picture.</para>
    /// </summary>
    /// <remarks>Capped at 16. mpv computes <c>(1 &lt;&lt; depth) - 1</c> for its dither, which
    /// is undefined at 32 and zero on x86 — a division by zero in the shader. Dithering to 16
    /// bits inside a float target is invisible anyway.</remarks>
    internal static int DepthOf(uint internalFormat) => internalFormat switch
    {
        GlRgba16f or GlRgba32f => 16,
        GlRgb10A2 => 10, // an Android TV's PQ target (docs/design/TV-VIDEO.md §4)
        _ => 8,         // GL_RGBA8, and anything unrecognised: the safe assumption
    };

    private const uint GlRgba16f = 0x881A;
    private const uint GlRgba32f = 0x8814;
    private const uint GlRgb10A2 = 0x8059;

    private readonly MpvTargetColour _colour = new();

    /// <inheritdoc />
    /// <remarks>What the frame in the target was drawn with, which is not always what mpv has
    /// just been told — see <see cref="MpvTargetColour"/>.</remarks>
    public float ReferenceWhiteNits => _colour.ReferenceWhiteNits;

    /// <summary>
    /// <c>HULTUI_MPV_OPTIONS</c>: extra mpv options, <c>name=value</c> pairs separated by
    /// <c>;</c>, set before initialisation. Diagnostic: it is how a test clip is told what it is
    /// when its container cannot say — a Y4M of BT.2020 colour bars carries no primaries, and
    /// <c>vf=format=colormatrix=bt.2020-ncl:primaries=bt.2020:gamma=pq</c> supplies them. Only
    /// the first <c>=</c> of a pair splits, so values may contain their own. A pair mpv refuses
    /// is reported and skipped.
    /// </summary>
    /// <summary>
    /// Android: libass has no font provider there (Android has no fontconfig), so a subtitle drew
    /// nothing unless its file carried its fonts ("failed to find any fallback", seen on the
    /// emulator). It is given the system's Roboto through a folder of its own, the font linked, not
    /// copied, and Roboto is the default subtitle and OSD font. Not the whole of /system/fonts: libass
    /// reads every font in the folder into memory, and the CJK one alone is 32 MB. Fonts a file
    /// embeds (most ASS subtitles in MKV) are used as on any platform. Best effort: without it,
    /// such subtitles draw nothing, as before.
    /// </summary>
    private void UseAndroidSubtitleFont()
    {
        const string Roboto = "/system/fonts/Roboto-Regular.ttf";
        if (!File.Exists(Roboto)) return;
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hultui-mpv-fonts");
            Directory.CreateDirectory(dir);
            string link = Path.Combine(dir, "Roboto-Regular.ttf");
            if (!File.Exists(link)) File.CreateSymbolicLink(link, Roboto);
            mpv_set_option_string(_mpv, "sub-fonts-dir", dir);
            mpv_set_option_string(_mpv, "osd-fonts-dir", dir);
            mpv_set_option_string(_mpv, "sub-font-provider", "none");
            mpv_set_option_string(_mpv, "sub-font", "Roboto");
            mpv_set_option_string(_mpv, "osd-font", "Roboto");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private void ApplyExtraOptions()
    {
        if (Environment.GetEnvironmentVariable("HULTUI_MPV_OPTIONS") is not { Length: > 0 } extra) return;
        foreach (var pair in extra.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) { Console.Error.WriteLine($"[HultUI.Media.Mpv] HULTUI_MPV_OPTIONS: '{pair}' is not name=value"); continue; }
            int result = mpv_set_option_string(_mpv, pair[..eq], pair[(eq + 1)..]);
            if (result < 0)
                Console.Error.WriteLine($"[HultUI.Media.Mpv] HULTUI_MPV_OPTIONS: {pair[..eq]} refused: {ErrorString(result)}");
        }
    }

    /// <summary>
    /// Tells mpv what it is drawing into, after <see cref="MpvTargetColour.Update"/> said it
    /// changed.
    ///
    /// <para>There is no render parameter for this — <c>mpv_opengl_fbo</c> carries a
    /// framebuffer, a size and an internal format, and no <c>MPV_RENDER_PARAM</c> names a
    /// colour space, which is why <c>target-colorspace-hint</c> has never done anything
    /// through this API. The options are the way in, and they do reach libplacebo: an encoded
    /// mid-grey of 0.502 comes back at 0.192 under <c>target-trc=linear</c>, which is that
    /// value decoded through gamma 2.4.</para>
    ///
    /// <para>Without <c>target-peak</c> nothing exceeds 1.0 however the transfer is set, so
    /// this is the option that decides whether HDR content keeps its range or is tone-mapped
    /// away before it reaches the target.</para>
    /// </summary>
    private void ApplyTargetColour()
    {
        // Asynchronously, and this is not a detail. These run on the render thread inside a
        // frame, and a synchronous mpv_set_property waits for mpv's core — which, with a frame
        // due, is waiting on its video output, which is waiting for the render this thread is
        // holding up. Measured on the first HDR frame: 360 ms, released only by mpv's own
        // timeout, one "render() not being called or stuck" per property. Replies arrive on
        // the event thread; see HandlePropertyReply.
        long start = Stopwatch.GetTimestamp();
        int generation = _colour.Generation;
        bool linear = _colour.Linear;
        string prim = "auto", trc = "auto", peak = "auto";
        if (linear)
        {
            // scRGB's primaries are BT.709; the transfer is linear light; the peak is what
            // the display can show, which decides where tone mapping lands.
            prim = "bt.709";
            trc = "linear";
            peak = _colour.PeakNits.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        }
        else if (_colour.Pq)
        {
            // BT.2100 PQ, for an Android TV's surface (docs/design/TV-VIDEO.md §4). The peak stays
            // mpv's own, PQ's 10,000 nits for this target: an HDR10 film is written as it was
            // mastered and the television, told its metadata, tone-maps it to its panel.
            prim = "bt.2020";
            trc = "pq";
        }
        // "clip" is not a clamp in mpv's GL renderer: it skips the step that pulls a colour
        // outside the target's gamut back inside by desaturating it toward grey, so BT.2020 and
        // P3 colours arrive as negative BT.709 values, which scRGB shows as the colours they
        // are. "auto" is that desaturation — what an encoded target needs, since it has no
        // negative values to put them in.
        string gamut = _colour.WideGamut ? "clip" : "auto";
        int a = SetStringAsync(_mpv, MpvTargetColour.ReplyTag(generation, linear, 0), "target-prim", prim);
        int b = SetStringAsync(_mpv, MpvTargetColour.ReplyTag(generation, linear, 1), "target-trc", trc);
        int c = SetStringAsync(_mpv, MpvTargetColour.ReplyTag(generation, linear, 2), "target-peak", peak);
        int d = SetStringAsync(_mpv, MpvTargetColour.ReplyTag(generation, linear, 3), "gamut-mapping-mode", gamut);

        if (StartupTrace.Enabled)
            StartupTrace.Mark($"mpv {(linear ? "linear" : "encoded")} target {generation}: asked {prim}/{trc}/{peak}/{gamut}, " +
                $"queued {a}/{b}/{c}/{d} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.00} ms");
    }

    // Event thread only: how many of a change's options mpv has answered for.
    private int _replyGeneration;
    private int _repliesReceived;

    /// <summary>
    /// An answer to one of <see cref="ApplyTargetColour"/>'s options. When all of a change's
    /// have arrived the change is confirmed, and the frame is drawn again under it — the element
    /// may be sitting on a paused picture that nothing else would redraw.
    /// </summary>
    private void HandlePropertyReply(mpv_event* e)
    {
        if (!MpvTargetColour.TryReadReplyTag(e->reply_userdata, out int generation, out bool linear)) return;
        if (e->error < 0)
            Console.Error.WriteLine($"[HultUI.Media.Mpv] setting the target colour failed: {ErrorString(e->error)}");

        if (generation != _replyGeneration)
        {
            _replyGeneration = generation;
            _repliesReceived = 0;
        }
        if (++_repliesReceived < MpvTargetColour.OptionsPerChange) return;

        _colour.Applied(generation, linear);
        if (StartupTrace.Enabled)
            StartupTrace.Mark($"mpv {(linear ? "linear" : "encoded")} target {generation}: confirmed, " +
                $"reads back prim={GetString(_mpv, "target-prim")} trc={GetString(_mpv, "target-trc")} " +
                $"peak={GetString(_mpv, "target-peak")} gamut={GetString(_mpv, "gamut-mapping-mode")}");
        _sink?.RequestRepaint();
    }

    private void CreateGLContext(Func<string, nint> getProcAddress)
    {
        _getProcAddress = getProcAddress;
        _procAddressHandle = GCHandle.Alloc(getProcAddress);
        // GL ES: a still picture is copied out of mpv's cache, and mpv's own format may not copy
        // into the sink's texture there, or on an Adreno 5xx draw whole (GlesFboFormat). Queued
        // ahead of anything loading.
        if (GlesFboFormat.Choose(getProcAddress) is { } fboFormat)
        {
            SetStringAsync(_mpv, 0, "fbo-format", fboFormat);
            if (Environment.GetEnvironmentVariable("HULTUI_MPV_LOG") is { Length: > 0 })
                Console.Error.WriteLine($"[mpv] fbo-format={fboFormat}: {GlesFboFormat.Why}");
        }
        var apiType = "opengl\0"u8.ToArray();
        fixed (byte* api = apiType)
        {
            var init = new mpv_opengl_init_params
            {
                get_proc_address = &GetProcAddressThunk,
                get_proc_address_ctx = (void*)GCHandle.ToIntPtr(_procAddressHandle),
            };
            var parameters = stackalloc mpv_render_param[3];
            parameters[0] = new mpv_render_param { type = MPV_RENDER_PARAM_API_TYPE, data = api };
            parameters[1] = new mpv_render_param { type = MPV_RENDER_PARAM_OPENGL_INIT_PARAMS, data = &init };
            parameters[2] = default;
            nint context;
            int error = mpv_render_context_create(&context, _mpv, parameters);
            if (error < 0)
            {
                Raise(new BackendEvent.Failed($"mpv could not start GL rendering: {ErrorString(error)}"));
                return;
            }
            _render = context;
        }
        mpv_render_context_set_update_callback(_render, &UpdateThunk, (void*)GCHandle.ToIntPtr(_self));
    }

    private void CreateSoftwareContext()
    {
        var apiType = "sw\0"u8.ToArray();
        fixed (byte* api = apiType)
        {
            var parameters = stackalloc mpv_render_param[2];
            parameters[0] = new mpv_render_param { type = MPV_RENDER_PARAM_API_TYPE, data = api };
            parameters[1] = default;
            nint context;
            int error = mpv_render_context_create(&context, _mpv, parameters);
            if (error < 0)
            {
                Raise(new BackendEvent.Failed($"mpv could not start software rendering: {ErrorString(error)}"));
                return;
            }
            _render = context;
        }
        mpv_render_context_set_update_callback(_render, &UpdateThunk, (void*)GCHandle.ToIntPtr(_self));
    }

    private void SoftwareLoop()
    {
        var format = "rgb0\0"u8.ToArray();
        var size = stackalloc int[2];
        var parameters = stackalloc mpv_render_param[5];
        nuint stride = 0;
        // A frame taken without a size (see SkipFrame) and not yet drawn.
        bool owed = false;
        fixed (byte* fmt = format)
        {
            while (!_swStopping)
            {
                _swWake.WaitOne(500);
                if (_swStopping || _render == 0 || _sink is null) continue;
                bool newFrame = (mpv_render_context_update(_render) & MPV_RENDER_UPDATE_FRAME) != 0;
                if (!newFrame && !owed) continue;
                if (!TryGetFrameSize(out int width, out int height))
                {
                    if (newFrame && TakeFrameWithoutDrawing()) owed = true;
                    continue;
                }
                owed = false;

                using var writer = _sink.Pixels.BeginWrite(width, height, PixelFormat.Rgbx8888);
                size[0] = width;
                size[1] = height;
                stride = (nuint)writer.Stride;
                parameters[0] = new mpv_render_param { type = MPV_RENDER_PARAM_SW_SIZE, data = size };
                parameters[1] = new mpv_render_param { type = MPV_RENDER_PARAM_SW_FORMAT, data = fmt };
                parameters[2] = new mpv_render_param { type = MPV_RENDER_PARAM_SW_STRIDE, data = &stride };
                parameters[3] = new mpv_render_param { type = MPV_RENDER_PARAM_SW_POINTER, data = (void*)writer.Address };
                parameters[4] = default;
                if (mpv_render_context_render(_render, parameters) >= 0)
                    writer.Publish();
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void* GetProcAddressThunk(void* ctx, byte* name)
    {
        try
        {
            var resolve = (Func<string, nint>)GCHandle.FromIntPtr((nint)ctx).Target!;
            return (void*)resolve(Marshal.PtrToStringUTF8((nint)name) ?? "");
        }
        catch { return null; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void UpdateThunk(void* userdata)
    {
        try
        {
            if (GCHandle.FromIntPtr((nint)userdata).Target is MpvBackend self)
            {
                if (self._mode == GpuSinkMode.Pixels) self._swWake.Set();
                else
                {
                    self._updateWaiting = true;
                    self._sink?.RequestRepaint();
                }
            }
        }
        catch { /* never let an exception cross into mpv */ }
    }

    public void ReleaseGL()
    {
        if (_mode != GpuSinkMode.Gpu || _render == 0) return;
        // Freeing the context under a playing video is an error to mpv (MPV_ERROR_VO_INIT_FAILED): it
        // gives the video track up and plays the sound on, but ends a file that has none. So the video
        // is turned off first, which ends nothing. mpv's core runs the two in this order, and the free
        // waits for it, serving what the decoder asks of this thread meanwhile.
        _pausedAt = _paused && _loaded ? Volatile.Read(ref _time) : null;   // without a video it moves
        SetStringAsync(_mpv, 0, "vid", "no");
        mpv_render_context_free(_render);
        _render = 0;
        if (_procAddressHandle.IsAllocated) _procAddressHandle.Free();
        // mpv also draws when it has no frame yet, and that is black.
        _lastGLFrameDrawn = false;
        _updateWaiting = false;
        _released = true;
    }

    /// <summary>The GL context was freed with the graphics it was made for, and the video turned off
    /// until there is another (<see cref="PrepareGL"/>). UI thread.</summary>
    private bool _released;

    /// <summary>Where it was paused then, in seconds, to show the same picture again. UI thread.</summary>
    private double? _pausedAt;

    // ──── Teardown ────

    /// <summary>The most <see cref="Dispose"/> waits for each of the threads, which it has woken to end.</summary>
    internal static readonly TimeSpan MostForAThread = TimeSpan.FromSeconds(5);

    public void Dispose()
    {
        if (_mpv == 0) return;
        _stopping = true;
        _swStopping = true;
        _swWake.Set();
        mpv_wakeup(_mpv);
        _eventThread.Join(MostForAThread);
        _swThread?.Join(MostForAThread);

        // The render context goes before the core — mpv requires the order — and a GL
        // one needs the context current, which is why the sink calls ReleaseGL from the
        // UI thread first; this is the software one, or a GL one nobody released.
        if (_render != 0)
        {
            mpv_render_context_free(_render);
            _render = 0;
        }
        if (_procAddressHandle.IsAllocated) _procAddressHandle.Free();
        mpv_terminate_destroy(_mpv);
        _mpv = 0;
        if (_self.IsAllocated) _self.Free();
        _swWake.Dispose();
    }
}
