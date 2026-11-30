using HultUI.Core.Primitives;
using HultUI.Core.Reactivity;
using HultUI.Core.Rendering;
using HultUI.Core.Threading;

namespace HultUI.Media;

/// <summary>
/// One backend, one sink, and the reactive state the UI binds to. Every property is
/// signal-backed, so reading it inside a component's <c>Build</c> tracks it; every
/// command runs on the UI thread and is forwarded to the backend, whose events —
/// from whatever thread — are applied on the UI thread on the next frame.
/// </summary>
/// <remarks>
/// <para>State is the backend's word. <see cref="Play"/> does not set
/// <see cref="State"/> to <see cref="PlaybackState.Playing"/>; the backend does when it
/// is. The exceptions are the settings a backend does not echo — <see cref="Rate"/>,
/// <see cref="Volume"/>, <see cref="Muted"/> — and <see cref="Position"/> on a seek,
/// which moves at once so a scrubber lands where it was dropped.</para>
///
/// <para>Frames: the player owns a <see cref="PixelFrameSink"/>, hands it to the backend
/// and exposes it as <see cref="Frames"/> for a <see cref="VideoElement"/> to paint.
/// <see cref="FrameArrived"/> fires on the UI thread for each published frame; the
/// element uses it to mark itself dirty, so nothing else needs to.</para>
/// </remarks>
public sealed class MediaPlayer : IDisposable
{
    private readonly IMediaBackend _backend;
    private readonly PixelFrameSink _sink = new();
    private readonly VideoSink _videoSink;
    private GpuFrameSink? _gpuSink;
    private bool _disposed;
    private bool _playWhenLoaded;

    private readonly Signal<MediaSource?> _source = new(null);
    private readonly Signal<PlaybackState> _state = new(PlaybackState.NoMedia);
    private readonly Signal<TimeSpan> _position = new(TimeSpan.Zero);
    private readonly Signal<TimeSpan?> _duration = new(null);
    private readonly Signal<double> _rate = new(1.0);
    private readonly Signal<TimeSpan> _subtitleDelay = new(TimeSpan.Zero);
    private readonly Signal<TimeSpan> _audioDelay = new(TimeSpan.Zero);
    private readonly Signal<float> _volume = new(1f);
    private readonly Signal<bool> _muted = new(false);
    private readonly Signal<Size> _videoSize = new(Size.Zero);
    private readonly Signal<IReadOnlyList<MediaChapterMark>> _chapters = new([]);
    private readonly Signal<IReadOnlyList<MediaTrack>> _audioTracks = new([]);
    private readonly Signal<IReadOnlyList<MediaTrack>> _subtitleTracks = new([]);
    private readonly Signal<int?> _selectedAudioTrack = new(null);
    private readonly Signal<int?> _selectedSubtitleTrack = new(null);
    private readonly Signal<float?> _buffering = new(null);
    private readonly Signal<string?> _error = new(null);

    public MediaPlayer(IMediaBackend backend)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _videoSink = new VideoSink(_sink) { Owner = this };
        _repaintHop = new RepaintHop(this);
        _backend.Event += OnBackendEvent;
        _sink.FramePublished += OnFramePublished;
        _backend.Attach(_videoSink);
        _application = HultUI.Application.Current;
        if (_application is not null) _application.EnteringBackground += OnEnteringBackground;
    }

    // The application whose lifecycle this player follows: the one current where it was made.
    private readonly HultUI.Application? _application;

    /// <summary>
    /// The app is leaving the screen (Home, the app switcher, the screen lock on Android): playback
    /// pauses, and a load that was to start playing will not. Nothing resumes it on the return;
    /// the user does. Playing on in the background is a later opt-in
    /// (docs/design/APP-LIFECYCLE.md §6 and §7). Never happens on Windows or Linux.
    /// </summary>
    private void OnEnteringBackground()
    {
        _playWhenLoaded = false;
        if (IsPlaying) Pause();
    }

    public IMediaBackend Backend => _backend;
    public BackendCapabilities Capabilities => _backend.Capabilities;

    /// <summary>
    /// The frames, for an image element to draw. Never null; empty until the first frame.
    /// A backend that registered a GPU renderer is drawn through a <see cref="GpuFrameSink"/>,
    /// which is also this pixel ring on a surface without GL.
    /// </summary>
    public IPixelImageSource Frames => _gpuSink ?? (IPixelImageSource)_sink;

    /// <summary>How frames reach the screen; <see cref="GpuSinkMode.Pixels"/> for a backend with no GPU renderer.</summary>
    public GpuSinkMode SinkMode => _gpuSink?.Mode ?? GpuSinkMode.Pixels;

    /// <summary>A frame was published. UI thread. <see cref="VideoElement"/> subscribes.</summary>
    public event Action? FrameArrived;

    // ──── State ────

    public MediaSource? Source => _source.Value;
    public PlaybackState State => _state.Value;
    public TimeSpan Position => _position.Value;
    /// <summary>Null until known, and for a live stream.</summary>
    public TimeSpan? Duration => _duration.Value;
    /// <summary>The display size of the video (sample aspect applied); zero until known.</summary>
    public Size VideoSize => _videoSize.Value;
    /// <summary>The chapter marks the open media carries, in order; empty for a file with
    /// none (reactive read).</summary>
    public IReadOnlyList<MediaChapterMark> Chapters => _chapters.Value;
    public IReadOnlyList<MediaTrack> AudioTracks => _audioTracks.Value;
    public IReadOnlyList<MediaTrack> SubtitleTracks => _subtitleTracks.Value;
    public int? SelectedAudioTrack => _selectedAudioTrack.Value;
    public int? SelectedSubtitleTrack => _selectedSubtitleTrack.Value;
    /// <summary>Buffering fraction while the backend waits for data; null otherwise.</summary>
    public float? Buffering => _buffering.Value;
    /// <summary>Why the state is <see cref="PlaybackState.Failed"/>; null otherwise.</summary>
    public string? Error => _error.Value;

    /// <summary>The video's frame rate as its container states it, null until known or when it states
    /// none. Read by <see cref="VideoElement"/>, which hands it to its window for a TV's display to
    /// match (docs/design/TV-VIDEO.md §5). Plain, not reactive: the element reads it as frames
    /// arrive. UI thread.</summary>
    internal double? VideoFrameRate { get; private set; }

    public bool IsPlaying => State == PlaybackState.Playing;

    /// <summary><see cref="IsPlaying"/> changed. UI thread. <see cref="VideoElement"/> listens, to keep
    /// the display awake only while a film plays (docs/design/TV-VIDEO.md §7).</summary>
    internal event Action? PlayingChanged;

    private bool _playing;

    private void SetState(PlaybackState state)
    {
        _state.Value = state;
        bool playing = state == PlaybackState.Playing;
        if (playing == _playing) return;
        _playing = playing;
        PlayingChanged?.Invoke();
    }
    public bool HasMedia => State is not (PlaybackState.NoMedia or PlaybackState.Failed);
    public bool HasVideo => VideoSize.Width > 0 && VideoSize.Height > 0;

    public double Rate
    {
        get => _rate.Value;
        set
        {
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), value, "Rate must be positive.");
            UIThread.VerifyAccess("MediaPlayer.Rate");
            _rate.Value = value;
            _backend.SetRate(value);
        }
    }

    /// <summary>
    /// How much later than the file times them the subtitles show (positive) or how much earlier
    /// (negative), clamped to a minute either way. Zero again for each file <see cref="Open"/> opens:
    /// subtitle timing belongs to the file. Stays zero on a backend without
    /// <see cref="BackendCapabilities.SubtitleDelay"/>. Reactive; set on the UI thread.
    /// docs/design/SYNC-OFFSETS.md.
    /// </summary>
    public TimeSpan SubtitleDelay
    {
        get => _subtitleDelay.Value;
        set
        {
            UIThread.VerifyAccess("MediaPlayer.SubtitleDelay");
            if ((Capabilities & BackendCapabilities.SubtitleDelay) == 0) return;
            value = Clamp(value, MaxSubtitleDelay);
            if (value == _subtitleDelay.Peek()) return;
            _subtitleDelay.Value = value;
            _backend.SetSubtitleDelay(value);
        }
    }

    /// <summary>
    /// How much later than the picture the sound plays (positive) or how much earlier (negative),
    /// clamped to two seconds either way: for a television, soundbar or receiver that holds one back.
    /// It belongs to the room, not the file, so it stays across <see cref="Open"/>. Stays zero on a
    /// backend without <see cref="BackendCapabilities.AudioDelay"/>. Reactive; set on the UI thread.
    /// </summary>
    public TimeSpan AudioDelay
    {
        get => _audioDelay.Value;
        set
        {
            UIThread.VerifyAccess("MediaPlayer.AudioDelay");
            if ((Capabilities & BackendCapabilities.AudioDelay) == 0) return;
            value = Clamp(value, MaxAudioDelay);
            if (value == _audioDelay.Peek()) return;
            _audioDelay.Value = value;
            _backend.SetAudioDelay(value);
        }
    }

    internal static readonly TimeSpan MaxSubtitleDelay = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan MaxAudioDelay = TimeSpan.FromSeconds(2);

    private static TimeSpan Clamp(TimeSpan value, TimeSpan limit) =>
        value > limit ? limit : value < -limit ? -limit : value;

    public float Volume
    {
        get => _volume.Value;
        set
        {
            UIThread.VerifyAccess("MediaPlayer.Volume");
            value = Math.Clamp(value, 0f, 1f);
            _volume.Value = value;
            _backend.SetVolume(value);
        }
    }

    public bool Muted
    {
        get => _muted.Value;
        set
        {
            UIThread.VerifyAccess("MediaPlayer.Muted");
            _muted.Value = value;
            _backend.SetMuted(value);
        }
    }

    // ──── Commands ────

    /// <param name="source">What to open.</param>
    /// <param name="autoPlay">Start playing once the backend has loaded it. A backend
    /// loads asynchronously, so a <see cref="Play"/> straight after <c>Open</c> would
    /// land before there is anything to play; this waits for the load.</param>
    public void Open(MediaSource source, bool autoPlay = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        UIThread.VerifyAccess("MediaPlayer.Open");
        _playWhenLoaded = autoPlay;
        ReactiveRuntime.Batch(() =>
        {
            _source.Value = source;
            SetState(PlaybackState.Opening);
            _error.Value = null;
            _position.Value = TimeSpan.Zero;
            _duration.Value = null;
            _videoSize.Value = Size.Zero;
            VideoFrameRate = null;
            _audioTracks.Value = [];
            _subtitleTracks.Value = [];
            _selectedAudioTrack.Value = null;
            _selectedSubtitleTrack.Value = null;
            _buffering.Value = null;
        });
        // A new file brings its own subtitles, timed on their own; the sound's delay is the room's.
        if (_subtitleDelay.Peek() != TimeSpan.Zero)
        {
            _subtitleDelay.Value = TimeSpan.Zero;
            _backend.SetSubtitleDelay(TimeSpan.Zero);
        }
        _backend.Open(source);
    }

    public void Play()
    {
        UIThread.VerifyAccess("MediaPlayer.Play");
        if (!HasMedia) return;
        _backend.Play();
    }

    public void Pause()
    {
        UIThread.VerifyAccess("MediaPlayer.Pause");
        if (!HasMedia) return;
        _backend.Pause();
    }

    public void TogglePlay()
    {
        if (IsPlaying) Pause(); else Play();
    }

    public void Stop()
    {
        UIThread.VerifyAccess("MediaPlayer.Stop");
        if (!HasMedia) return;
        _position.Value = TimeSpan.Zero;
        _backend.Stop();
    }

    /// <summary>Moves the playhead; <see cref="Position"/> changes at once. Clamped to the media.</summary>
    public void Seek(TimeSpan position, bool precise = true)
    {
        UIThread.VerifyAccess("MediaPlayer.Seek");
        if (!HasMedia) return;
        if (position < TimeSpan.Zero) position = TimeSpan.Zero;
        if (Duration is { } duration && position > duration) position = duration;
        _position.Value = position;
        _backend.Seek(position, precise);
    }

    public void SeekBy(TimeSpan delta, bool precise = false) => Seek(Position + delta, precise);

    public void SelectAudioTrack(int? id)
    {
        UIThread.VerifyAccess("MediaPlayer.SelectAudioTrack");
        _selectedAudioTrack.Value = id;
        _backend.SelectAudioTrack(id);
    }

    public void SelectSubtitleTrack(int? id)
    {
        UIThread.VerifyAccess("MediaPlayer.SelectSubtitleTrack");
        _selectedSubtitleTrack.Value = id;
        _backend.SelectSubtitleTrack(id);
    }

    // ──── Backend → UI thread ────

    private void OnBackendEvent(BackendEvent e) => Dispatch(() => Apply(e));

    private void OnFramePublished(PixelFrameSink _) => Dispatch(() => FrameArrived?.Invoke());

    // A GPU renderer asks for a repaint from a thread of the decoder's, and often from
    // inside a callback its own Render waits on: mpv runs the update callback on the
    // thread that hands frames to mpv_render_context_render. Posting to the UI thread
    // from there deadlocks under live resize. A post wakes the loop with an SDL event
    // push, which waits for SDL's event-watcher lock; the UI thread holds that lock
    // while it renders a live-resize frame inside the watcher, and that frame is
    // waiting in Render for the very thread that is trying to post. So the request
    // only flips a flag, and a thread-pool item does the posting: the renderer's
    // thread never touches the platform, and requests that pile up while a post is
    // pending fold into it (the render pulls the newest frame anyway).
    //
    // Inside Win32's size/move loop the post waits for the loop to end, so the request is
    // also answered with a frame drawn from inside it (LiveFrameRequests: a PostMessage to
    // the window, which never waits).
    private void OnRepaintRequested()
    {
        if (_disposed) return;
        if (UIThread.IsCurrent) { FrameArrived?.Invoke(); return; }
        LiveFrameRequests.Request();
        if (Interlocked.Exchange(ref _repaintPending, 1) == 0)
            ThreadPool.UnsafeQueueUserWorkItem(_repaintHop, preferLocal: false);
    }

    private int _repaintPending;
    private readonly RepaintHop _repaintHop;

    private sealed class RepaintHop(MediaPlayer owner) : IThreadPoolWorkItem
    {
        private readonly Action _onUIThread = () =>
        {
            Volatile.Write(ref owner._repaintPending, 0);
            if (!owner._disposed) owner.FrameArrived?.Invoke();
        };

        public void Execute() => Application.InvokeOnMainThread(_onUIThread);
    }

    /// <summary>
    /// Runs on the UI thread: now when this is it (a backend that reports synchronously,
    /// or a unit test with no application), otherwise on the next frame — which the post
    /// wakes, so a decoded frame does not wait out the idle interval.
    /// </summary>
    private void Dispatch(Action apply)
    {
        if (_disposed) return;
        if (UIThread.IsCurrent) apply();
        else Application.InvokeOnMainThread(() => { if (!_disposed) apply(); });
    }

    private void Apply(BackendEvent e)
    {
        ReactiveRuntime.Batch(() =>
        {
            switch (e)
            {
                case BackendEvent.StateChanged s:
                    SetState(s.State);
                    if (s.State == PlaybackState.Paused && _playWhenLoaded)
                    {
                        _playWhenLoaded = false;
                        _backend.Play();
                    }
                    else if (s.State is PlaybackState.Failed or PlaybackState.NoMedia)
                    {
                        _playWhenLoaded = false;
                    }
                    break;
                case BackendEvent.PositionChanged p:
                    _position.Value = p.Position;
                    break;
                case BackendEvent.DurationChanged d:
                    _duration.Value = d.Duration;
                    break;
                case BackendEvent.VideoGeometry g:
                    _videoSize.Value = new Size((float)Math.Round(g.Width * g.SampleAspect), g.Height);
                    break;
                case BackendEvent.FrameRateChanged r:
                    VideoFrameRate = r.FramesPerSecond;
                    break;
                case BackendEvent.ChaptersChanged c:
                    _chapters.Value = c.Chapters;
                    break;
                case BackendEvent.TracksChanged t:
                    _audioTracks.Value = t.Audio;
                    _subtitleTracks.Value = t.Subtitles;
                    _selectedAudioTrack.Value = t.SelectedAudio;
                    _selectedSubtitleTrack.Value = t.SelectedSubtitle;
                    break;
                case BackendEvent.BufferingChanged b:
                    _buffering.Value = b.Fraction;
                    break;
                case BackendEvent.EndReached:
                    SetState(PlaybackState.Ended);
                    if (_duration.Value is { } end) _position.Value = end;
                    break;
                case BackendEvent.Failed f:
                    _error.Value = f.Message;
                    SetState(PlaybackState.Failed);
                    _buffering.Value = null;
                    break;
            }
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_application is not null) _application.EnteringBackground -= OnEnteringBackground;
        _backend.Event -= OnBackendEvent;
        _sink.FramePublished -= OnFramePublished;
        // The backend first: a GPU renderer frees its GL objects before the sink
        // deletes the framebuffer they drew into.
        _backend.Dispose();
        _gpuSink?.Dispose();
        _sink.Dispose();
    }

    private sealed class VideoSink(PixelFrameSink pixels) : IVideoSink
    {
        internal MediaPlayer? Owner { get; set; }
        public PixelFrameSink Pixels => pixels;

        public void UseGpuRenderer(IGpuFrameRenderer renderer)
        {
            ArgumentNullException.ThrowIfNull(renderer);
            var owner = Owner ?? throw new InvalidOperationException("The sink has no player.");
            if (owner._gpuSink is not null)
                throw new InvalidOperationException("A GPU renderer is already registered.");
            // The player asks for its frames inside Win32's size/move loop (OnRepaintRequested).
            owner._gpuSink = new GpuFrameSink(pixels, renderer, asksForLiveFrames: true);
        }

        public void RequestRepaint() => Owner?.OnRepaintRequested();
    }
}
