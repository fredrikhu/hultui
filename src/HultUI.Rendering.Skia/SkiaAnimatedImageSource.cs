using HultUI.Core.Animation;
using HultUI.Core.Primitives;
using HultUI.Core.Rendering;
using SkiaSharp;

namespace HultUI.Rendering.Skia;

/// <summary>
/// A picture that moves: a GIF or an animated WebP, for the Skia renderer. Give it to an
/// <c>Image</c> as any other source and it plays.
///
/// <para><b>It plays where it is drawn.</b> In an image, on a canvas, in a document, in as many places
/// as you like: they all show the same frame. Scrolled out of view, in a closed or minimized window, or
/// in no tree at all, it stands still and costs nothing, and goes on from there when it is drawn
/// again.</para>
///
/// <para><b>Less motion.</b> For a user who asked the desktop for less motion
/// (<see cref="Animate.ReducedMotion"/>) it shows its first frame, until <see cref="Play"/> is called:
/// do that when the user asks for it, with a click on the picture or a button. Anything that moves for
/// more than five seconds needs a way to pause it (WCAG 2.2.2): the same click,
/// <see cref="Pause"/>.</para>
///
/// <para><b>Memory.</b> It holds the file and the two or three frames it is working on, not the whole
/// animation. The next frame is decoded on the thread pool while this one shows; when a frame takes
/// longer to decode than the one before it shows, the animation slows down and no frame is
/// skipped.</para>
///
/// <para>Make it on any thread. From then on it belongs to the UI thread, where it is disposed
/// too.</para>
/// </summary>
public sealed class SkiaAnimatedImageSource : IImageSource, IDisposable
{
    private readonly AnimationFrames _frames;
    private SkiaImageSource? _shown;
    private int _index;

    // The frame being decoded, or decoded and not shown yet. One at a time: the decoder is one thread's.
    private Task<SKBitmap?>? _next;
    private int _nextIndex;

    private bool? _asked;          // what Play and Pause last said; null when neither has
    private int _played;           // whole plays behind it
    private bool _ended;
    private int? _plays;
    private Clock? _clock;
    private double _left;          // seconds the shown frame has to go
    private bool _waiting;         // its time is up, and the next is not decoded yet

    // The windows that have drawn it since it last changed: whom the next change is for. Nearly always one.
    private readonly List<RepaintHandle> _drawnIn = [];

    /// <summary>Set by a headless session: a frame whose time has come is waited for, so what a pump
    /// shows follows from the clock alone.</summary>
    internal static bool WaitsForFrames { get; set; }

    private SkiaAnimatedImageSource(AnimationFrames frames, string? alternateText)
    {
        _frames = frames;
        AlternateText = alternateText;
        _plays = frames.Plays;
        var first = frames.Decode(0) ?? throw new InvalidOperationException("The image's first frame cannot be decoded.");
        _shown = new SkiaImageSource(first);
        _left = frames.Seconds(0);
    }

    /// <summary>Reads the file at <paramref name="path"/>, which is then free: nothing holds it open. One
    /// of a single frame is a picture that never moves.</summary>
    /// <exception cref="InvalidOperationException">It is not a picture that can be decoded.</exception>
    public static SkiaAnimatedImageSource FromFile(string path, string? alternateText = null)
    {
        using var data = SKData.CreateCopy(File.ReadAllBytes(path));
        return From(data, alternateText) ?? throw new InvalidOperationException($"Failed to decode image: {path}");
    }

    /// <summary>A copy of a file in memory: see <see cref="FromFile"/>.</summary>
    /// <exception cref="InvalidOperationException">It is not a picture that can be decoded.</exception>
    public static SkiaAnimatedImageSource FromBytes(ReadOnlySpan<byte> data, string? alternateText = null)
    {
        using var copy = SKData.CreateCopy(data);
        return From(copy, alternateText) ?? throw new InvalidOperationException("Failed to decode image from bytes.");
    }

    private static SkiaAnimatedImageSource? From(SKData data, string? alternateText)
    {
        var codec = SKCodec.Create(data);   // holds the data itself
        return codec is null ? null : From(codec, alternateText);
    }

    internal static SkiaAnimatedImageSource From(SKCodec codec, string? alternateText)
    {
        var frames = new AnimationFrames(codec);
        try { return new SkiaAnimatedImageSource(frames, alternateText); }
        catch { frames.Dispose(); throw; }
    }

    public Size IntrinsicSize => _shown is null ? Size.Zero : new Size(_frames.Width, _frames.Height);
    public bool IsLoaded => _shown is not null;
    public string? AlternateText { get; set; }

    /// <summary>How many frames it has.</summary>
    public int FrameCount => _frames.Count;

    /// <summary>How long one play of it takes, as it is played: a frame whose file gives it 10 ms or less
    /// shows for 100 ms, as in the browsers.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds(_frames.Total);

    /// <summary>How many times it plays before it stops on its last frame; null for ever. What the file
    /// says, until you set it.</summary>
    public int? Plays
    {
        get => _plays;
        set
        {
            if (value is { } plays) ArgumentOutOfRangeException.ThrowIfNegativeOrZero(plays);
            _plays = value;
            if (_ended && (value is null || value > _played))
            {
                // On from the first frame: the last has had its time.
                _ended = false;
                _played--;
                _left = 0;
                Resume();
            }
        }
    }

    /// <summary>Whether it moves where it is drawn: not when it is paused, has ended or has one frame, nor
    /// for a user who asked for less motion, unless <see cref="Play"/> was called.</summary>
    public bool IsPlaying => _shown is not null && !_ended && _frames.Count > 1 && (_asked ?? !Animate.ReducedMotion);

    /// <summary>Raised on the UI thread when it has played as often as it does (<see cref="Plays"/>).</summary>
    public event Action? Ended;

    /// <summary>Plays from where it stands, or from the start when it had ended, also for a user who asked
    /// for less motion: call it when they ask to see this one.</summary>
    public void Play()
    {
        _asked = true;
        if (_ended) Restart();
        else Resume();
    }

    /// <summary>Stands still on the frame it shows, until <see cref="Play"/>.</summary>
    public void Pause()
    {
        _asked = false;
        StopClock();
    }

    /// <summary>Goes to the first frame, with all its plays to go. It plays on if it was playing.</summary>
    public void Restart()
    {
        _played = 0;
        _ended = false;
        CurrentFrame = 0;
    }

    /// <summary>The frame it shows, from 0. Set it to go to another, which is decoded here and now: the
    /// one after this is at hand, and one far on needs those in between.</summary>
    public int CurrentFrame
    {
        get => _index;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(value, _frames.Count);
            if (_shown is null) return;
            _waiting = false;
            _left = _frames.Seconds(value);
            if (value != _index)
            {
                Ask(value);
                Show(wait: true);
            }
            if (_ended && value < _frames.Count - 1)
            {
                _ended = false;
                _played = Math.Max(0, _played - 1);
            }
            Resume();
        }
    }

    // ──── Drawing ────

    /// <summary>The frame to draw now. Drawn in a window, it plays.</summary>
    internal SkiaImageSource? FrameToDraw()
    {
        if (_shown is not null && IFrameWindow.Drawing is { } window)
        {
            var handle = window.RepaintHandle;
            if (!_drawnIn.Contains(handle))
            {
                if (_drawnIn.Count > 0) _drawnIn.RemoveAll(static h => h.IsClosed);
                _drawnIn.Add(handle);
            }
            Resume();
        }
        return _shown;
    }

    private void Repaint()
    {
        foreach (var handle in _drawnIn) handle.Repaint();
        _drawnIn.Clear();
    }

    // ──── The clock ────

    /// <summary>A frame's time is up when this little of it is left: the loop's clock and the sum of the
    /// frames' times do not meet to the last digit.</summary>
    private const double Slack = 0.0005;

    private void Resume()
    {
        if (_clock is not null || !IsPlaying || _drawnIn.Count == 0) return;
        _clock = new Clock(this);
        AnimationManager.Add(_clock);
        if (!_waiting) Ask(After(_index));
    }

    private void StopClock()
    {
        _clock?.Cancel();
        _clock = null;
    }

    private int After(int index) => (index + 1) % _frames.Count;

    private void Tick(double seconds)
    {
        if (!IsPlaying)
        {
            StopClock();
            return;
        }

        // The clock stands while it waits for a frame, so a slow one makes the animation slow.
        if (_waiting)
        {
            Show(wait: WaitsForFrames);
            return;
        }

        _left -= seconds;
        if (_left > Slack) return;
        if (_drawnIn.Count == 0)
        {
            // Out of sight since it last changed. It goes on from this frame when it is drawn again.
            _left = _frames.Seconds(_index);
            StopClock();
            return;
        }

        // Mostly the next frame. Further when the loop stood still for longer than one shows: a laptop
        // that slept, a test that pumps half a second.
        int to = _index, last = _frames.Count - 1;
        if (-_left > _frames.Total)
        {
            double rounds = Math.Floor(-_left / _frames.Total);
            if (_plays is { } plays) rounds = Math.Min(rounds, Math.Max(0, plays - 1 - _played));
            _left += rounds * _frames.Total;
            _played += _plays is null ? 0 : (int)rounds;
        }
        while (_left <= Slack)
        {
            if (to == last)
            {
                if (_plays is { } plays && ++_played >= plays)
                {
                    _ended = true;
                    _left = _frames.Seconds(last);
                    break;
                }
                to = 0;
            }
            else
            {
                to++;
            }
            _left += _frames.Seconds(to);
        }

        if (to != _index)
        {
            Ask(to);
            _waiting = true;
            Show(wait: WaitsForFrames || _ended);
        }
        if (_ended)
        {
            StopClock();
            Ended?.Invoke();
        }
    }

    // ──── Decoding ────

    /// <summary>Has the frame at <paramref name="index"/> decoded on the thread pool, unless it is already
    /// being.</summary>
    private void Ask(int index)
    {
        if (_next is not null)
        {
            if (_nextIndex == index) return;
            DropNext();
        }
        _nextIndex = index;
        var frames = _frames;
        _next = Task.Run(() => frames.Decode(index));
    }

    private void DropNext()
    {
        // The decoder is free once it is done.
        try { _next?.GetAwaiter().GetResult()?.Dispose(); }
        finally { _next = null; }
    }

    /// <summary>Shows the frame asked for, if it is decoded or is to be waited for, and has the one after it
    /// decoded.</summary>
    private void Show(bool wait)
    {
        if (_next is null || (!wait && !_next.IsCompleted)) return;
        var pixels = _next.GetAwaiter().GetResult();
        _next = null;
        _waiting = false;
        _index = _nextIndex;
        // A damaged frame: the one before it stays for its time.
        if (pixels is not null)
        {
            _shown?.Dispose(frame: true);
            _shown = new SkiaImageSource(pixels);
            Repaint();
        }
        if (IsPlaying) Ask(After(_index));
    }

    public void Dispose()
    {
        if (_shown is null) return;
        StopClock();
        _shown.Dispose();
        _shown = null;
        _drawnIn.Clear();
        // A frame still being decoded is waited for where nobody waits.
        var frames = _frames;
        if (_next is null) { frames.Dispose(); return; }
        _next.ContinueWith(next =>
        {
            if (next.IsCompletedSuccessfully) next.Result?.Dispose();
            frames.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        _next = null;
    }

    /// <summary>What the frame loop steps while it plays: it wakes the loop when the next frame is due, and
    /// not in between.</summary>
    private sealed class Clock(SkiaAnimatedImageSource source) : ITween
    {
        private bool _over;

        public bool IsComplete => _over;
        public bool Started { get; private set; }
        // Its first step starts its time, as a timer's does.
        public float Delay => NextChangeIn;
        public float NextChangeIn => source._waiting ? 0f : Math.Max(0f, (float)source._left);

        public void Tick(float deltaSeconds)
        {
            if (_over) return;
            Started = true;
            source.Tick(deltaSeconds);
        }

        public void Cancel() => _over = true;
    }
}
