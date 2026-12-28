namespace HultUI.Core.Animation;

public sealed class TweenBuilder<T>
{
    private readonly T _from;
    private readonly T _to;
    private readonly Func<T, T, float, T> _lerp;
    private readonly Action<T> _setter;

    private float _duration = 0.3f;
    private float _delay;
    private Func<float, float> _easing = Easing.EaseOutCubic;
    private Action? _onComplete;
    private Action? _markDirty;
    private int _cycles = 1;
    private bool _yoyo;
    private bool _essential;

    internal TweenBuilder(T from, T to, Func<T, T, float, T> lerp, Action<T> setter)
    {
        _from = from;
        _to = to;
        _lerp = lerp;
        _setter = setter;
    }

    public TweenBuilder<T> Duration(float seconds) { _duration = seconds; return this; }
    public TweenBuilder<T> Delay(float seconds) { _delay = seconds; return this; }
    public TweenBuilder<T> Ease(Func<float, float> easing) { _easing = easing; return this; }
    public TweenBuilder<T> OnComplete(Action callback) { _onComplete = callback; return this; }
    internal TweenBuilder<T> MarkDirty(Action markDirty) { _markDirty = markDirty; return this; }

    /// <summary>
    /// Runs the tween <paramref name="times"/> times over. Zero or less means forever —
    /// the shape of every busy indicator, which has to run until the work it stands for
    /// finishes rather than for a duration known up front. Cancel the returned
    /// <see cref="TweenHandle"/> to stop one.
    /// </summary>
    /// <remarks>The delay applies once, before the first cycle, and each later cycle
    /// carries over whatever the frame overshot the end by — so a repeat holds its
    /// period instead of drifting a frame longer every time round.</remarks>
    public TweenBuilder<T> Repeat(int times) { _cycles = times; return this; }

    /// <summary>Repeats forever. Shorthand for <c>Repeat(0)</c>.</summary>
    public TweenBuilder<T> Loop() { _cycles = 0; return this; }

    /// <summary>Makes every second cycle run backwards, so a repeat eases to and fro
    /// instead of snapping back to the start. Only meaningful with a repeat.</summary>
    public TweenBuilder<T> Yoyo(bool yoyo = true) { _yoyo = yoyo; return this; }

    /// <summary>
    /// Keeps the tween for a user who asked the desktop for less motion
    /// (<see cref="Animate.ReducedMotion"/>), where any other jumps to its end: for one whose steps
    /// are what the user is there to see, or that counts time rather than moves something.
    /// </summary>
    public TweenBuilder<T> Essential() { _essential = true; return this; }

    /// <summary>
    /// Starts the tween. For a user who asked for less motion it waits out its
    /// <see cref="Delay"/>, goes to the value it would have ended with and completes, with no frame
    /// between; see <see cref="Essential"/>.
    /// </summary>
    public TweenHandle Start()
    {
        // The tweens that say what they mark write an element's own property. Any other writes
        // what its app says, and one of those that never ends may be a clock or a busy mark: it has
        // no end to jump to, and goes on.
        bool ofElement = _markDirty is not null;
        bool jumps = !_essential && (_cycles > 0 || ofElement);
        // Two tweens that start each other as they complete, a pulse, would jump to and fro at every
        // frame: a flicker, for those who asked for less. One started by a jump's completion
        // completes when it would have.
        float hold = AnimationManager.CompletingJump ? _duration * Math.Max(1, _cycles) : 0f;
        var tween = new Tween<T>(_from, _to, _duration, _delay, _easing, _lerp, _setter, _onComplete, _markDirty,
            _cycles, _yoyo, jumps, hold);
        // Its first step comes before the next frame, except where a build starts it: that frame
        // would draw the start.
        if (jumps && ofElement && _delay <= 0f && AnimationManager.ReducedMotion) tween.SetEnd();
        AnimationManager.Add(tween);
        return new TweenHandle(tween);
    }
}
